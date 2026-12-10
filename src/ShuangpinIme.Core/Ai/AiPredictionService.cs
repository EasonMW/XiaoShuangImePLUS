using System.Diagnostics;
using ShuangpinIme.Core.Models;

namespace ShuangpinIme.Core.Ai;

public enum AiRuntimeStatus
{
    Disabled,
    MissingRuntime,
    MissingModel,
    Standby,
    Loading,
    Ready,
    Error
}

public sealed record AiStatusSnapshot(
    AiRuntimeStatus Status,
    bool IsModelLoaded,
    string StatusText,
    long LastLatencyMs,
    int RerankCount,
    int GhostAcceptedCount,
    string? LastError);

/// <summary>
/// Orchestrates asynchronous local-LLM context reranking, Tab ghost-text completion,
/// sliding context window tracking, and automatic idle model unloading.
/// Never blocks the synchronous keystroke path.
/// </summary>
public sealed class AiPredictionService : IDisposable
{
    private readonly ILocalLlmBackend _backend;
    private readonly AiContextWindow _context = new(maxChars: 60);
    private readonly Lock _stateSync = new();

    private CancellationTokenSource? _rerankCts;
    private CancellationTokenSource? _ghostCts;
    private CancellationTokenSource? _assocCts;
    private DateTime _lastActivityUtc = DateTime.MinValue;
    private bool _isLoading;
    private long _lastLatencyMs;
    private int _rerankCount;
    private int _ghostAcceptedCount;
    private bool _disposed;

    public bool Enabled { get; set; }
    public bool SmartAssociationEnabled { get; set; } = true;
    public bool ContextRerankEnabled { get; set; } = false;
    public bool GhostCompletionEnabled { get; set; } = false;
    public int IdleUnloadMinutes { get; set; } = 5;
    public int TriggerDelayMs { get; set; } = 280;
    public int Threads { get; set; }
    public string? ModelPath { get; set; }

    public AiPredictionService(ILocalLlmBackend backend)
    {
        _backend = backend;
    }

    public string CurrentContext => _context.GetSnapshot();
    public bool IsModelLoaded => _backend.IsLoaded;

    public void RecordCommittedText(string? text)
    {
        _context.Append(text);
    }

    public void RecordGhostAccepted(string text)
    {
        _context.Append(text);
        Interlocked.Increment(ref _ghostAcceptedCount);
    }

    public void RecordBackspace()
    {
        _context.Backspace(1);
    }

    public void ResetContext()
    {
        _context.Clear();
        CancelPendingRequests();
    }

    public void CancelPendingRequests()
    {
        lock (_stateSync)
        {
            CancelAndDispose(ref _rerankCts);
            CancelAndDispose(ref _ghostCts);
            CancelAndDispose(ref _assocCts);
        }
    }

    public void UnloadNow()
    {
        CancelPendingRequests();
        _backend.Unload();
    }

    /// <summary>
    /// Checks if the loaded model has been idle longer than IdleUnloadMinutes and releases weights to reclaim RAM.
    /// Returns true if an unload actually occurred.
    /// </summary>
    public bool CheckIdleUnload(DateTime? utcNow = null)
    {
        if (!_backend.IsLoaded || IdleUnloadMinutes <= 0) return false;
        DateTime now = utcNow ?? DateTime.UtcNow;
        DateTime last;
        lock (_stateSync) last = _lastActivityUtc;
        if (last == DateTime.MinValue) return false;

        if ((now - last) >= TimeSpan.FromMinutes(IdleUnloadMinutes))
        {
            _backend.Unload();
            return true;
        }
        return false;
    }

    public AiStatusSnapshot GetStatusSnapshot()
    {
        if (!Enabled)
            return new(AiRuntimeStatus.Disabled, _backend.IsLoaded, "已关闭", _lastLatencyMs, _rerankCount, _ghostAcceptedCount, null);

        if (!_backend.IsRuntimeAvailable)
            return new(AiRuntimeStatus.MissingRuntime, false, "未安装推理引擎 (llama.dll)", _lastLatencyMs, _rerankCount, _ghostAcceptedCount, _backend.LastError);

        if (string.IsNullOrWhiteSpace(ModelPath) || !File.Exists(ModelPath))
            return new(AiRuntimeStatus.MissingModel, false, "未下载本地小模型 (.gguf)", _lastLatencyMs, _rerankCount, _ghostAcceptedCount, _backend.LastError);

        if (_isLoading)
            return new(AiRuntimeStatus.Loading, false, "正在加载本地模型...", _lastLatencyMs, _rerankCount, _ghostAcceptedCount, null);

        if (!string.IsNullOrEmpty(_backend.LastError) && !_backend.IsLoaded)
            return new(AiRuntimeStatus.Error, false, "模型加载异常", _lastLatencyMs, _rerankCount, _ghostAcceptedCount, _backend.LastError);

        if (_backend.IsLoaded)
            return new(AiRuntimeStatus.Ready, true, $"已就绪 · 上次推理 {_lastLatencyMs} ms", _lastLatencyMs, _rerankCount, _ghostAcceptedCount, null);

        return new(AiRuntimeStatus.Standby, false, "待机中（已自动释放内存，打字时按需唤醒）", _lastLatencyMs, _rerankCount, _ghostAcceptedCount, null);
    }

    /// <summary>
    /// Asynchronously reranks Top-K candidates using the sliding context window.
    /// Callback is only invoked when inference succeeds and wasn't superseded by newer keystrokes.
    /// </summary>
    public void RequestContextRerank(
        string rawInput,
        IReadOnlyList<CandidateItem> candidates,
        Action<string, List<CandidateItem>> onReranked)
    {
        if (_disposed || !Enabled || !ContextRerankEnabled) return;
        if (string.IsNullOrEmpty(rawInput) || rawInput.Length < 2 || candidates.Count < 2) return;
        if (!_backend.IsRuntimeAvailable || string.IsNullOrWhiteSpace(ModelPath) || !File.Exists(ModelPath)) return;

        string ctxSnapshot = _context.GetSnapshot(60);
        if (ctxSnapshot.Length < 2) return;

        // Only rerank top-6 full-consumption candidates to keep latency ultra-low (~20-60ms)
        int topK = Math.Min(6, candidates.Count);
        var topSlice = new List<CandidateItem>(topK);
        var texts = new List<string>(topK);
        for (int i = 0; i < topK; i++)
        {
            if (candidates[i].ConsumedLength == rawInput.Length)
            {
                topSlice.Add(candidates[i]);
                texts.Add(candidates[i].Text);
            }
        }
        if (topSlice.Count < 2) return;

        CancellationToken ct;
        lock (_stateSync)
        {
            CancelAndDispose(ref _rerankCts);
            _rerankCts = new CancellationTokenSource();
            ct = _rerankCts.Token;
        }

        string modelPath = ModelPath!;
        _ = Task.Run(() =>
        {
            try
            {
                if (ct.IsCancellationRequested) return;
                if (!EnsureModelLoaded(modelPath)) return;
                if (ct.IsCancellationRequested) return;

                var sw = Stopwatch.StartNew();
                double[]? llmScores = _backend.ScoreCandidates(ctxSnapshot, texts, ct);
                sw.Stop();

                if (llmScores is null || llmScores.Length != topSlice.Count || ct.IsCancellationRequested)
                    return;

                TouchActivity();
                _lastLatencyMs = sw.ElapsedMilliseconds;

                var reranked = FuseScores(topSlice, llmScores);
                if (reranked.Count > 0 && !ct.IsCancellationRequested)
                {
                    Interlocked.Increment(ref _rerankCount);
                    onReranked(rawInput, reranked);
                }
            }
            catch (OperationCanceledException) { }
            catch { }
        }, ct);
    }

    /// <summary>
    /// Runs a fast single-step forward pass (~30-50 ms) to propose Top-K context-aware next words
    /// for the association bar without hallucinating full sentences.
    /// </summary>
    public void RequestSmartAssociation(int topK, Action<string, IReadOnlyList<string>> onWordsReady)
    {
        if (_disposed || !Enabled || !SmartAssociationEnabled) return;
        if (!_backend.IsRuntimeAvailable || string.IsNullOrWhiteSpace(ModelPath) || !File.Exists(ModelPath)) return;

        string ctxSnapshot = _context.GetSnapshot(60);
        if (string.IsNullOrWhiteSpace(ctxSnapshot)) return;

        char lastCh = ctxSnapshot.AsSpan().TrimEnd()[^1];
        if (lastCh is '。' or '！' or '？' or '!' or '?' or ';' or '；') return;

        CancellationToken ct;
        lock (_stateSync)
        {
            CancelAndDispose(ref _assocCts);
            _assocCts = new CancellationTokenSource();
            ct = _assocCts.Token;
        }

        string modelPath = ModelPath!;
        _ = Task.Run(() =>
        {
            try
            {
                if (ct.IsCancellationRequested) return;
                if (!EnsureModelLoaded(modelPath)) return;
                if (ct.IsCancellationRequested) return;

                var sw = Stopwatch.StartNew();
                var words = _backend.PredictNextWords(ctxSnapshot, topK, ct);
                sw.Stop();

                if (ct.IsCancellationRequested || words is null || words.Count == 0) return;

                TouchActivity();
                _lastLatencyMs = sw.ElapsedMilliseconds;
                onWordsReady(ctxSnapshot, words);
            }
            catch (OperationCanceledException) { }
            catch { }
        }, ct);
    }

    /// <summary>
    /// Debounces typing pause (~280ms) and asynchronously predicts a 5-15 char Tab continuation.
    /// </summary>
    public void RequestGhostCompletion(Action<string, string> onGhostReady, string? pendingCompositionPreview = null)
    {
        if (_disposed || !Enabled || !GhostCompletionEnabled) return;
        if (!_backend.IsRuntimeAvailable || string.IsNullOrWhiteSpace(ModelPath) || !File.Exists(ModelPath)) return;

        string baseCtx = _context.GetSnapshot(60);
        string fullCtx = string.IsNullOrEmpty(pendingCompositionPreview)
            ? baseCtx
            : (baseCtx + pendingCompositionPreview);
        if (fullCtx.Length > 60) fullCtx = fullCtx[^60..];
        if (fullCtx.Length < 2) return;

        CancellationToken ct;
        lock (_stateSync)
        {
            CancelAndDispose(ref _ghostCts);
            _ghostCts = new CancellationTokenSource();
            ct = _ghostCts.Token;
        }

        int delay = Math.Clamp(TriggerDelayMs, 0, 1500);
        string modelPath = ModelPath!;
        _ = Task.Run(async () =>
        {
            try
            {
                if (delay > 0)
                    await Task.Delay(delay, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested) return;

                if (!EnsureModelLoaded(modelPath)) return;
                if (ct.IsCancellationRequested) return;

                var sw = Stopwatch.StartNew();
                string? ghost = _backend.PredictContinuation(fullCtx, maxTokens: 16, ct);
                sw.Stop();

                if (ct.IsCancellationRequested || string.IsNullOrWhiteSpace(ghost)) return;

                TouchActivity();
                _lastLatencyMs = sw.ElapsedMilliseconds;
                onGhostReady(fullCtx, ghost);
            }
            catch (OperationCanceledException) { }
            catch { }
        }, ct);
    }

    private bool EnsureModelLoaded(string modelPath)
    {
        if (_backend.IsLoaded && string.Equals(_backend.LoadedModelPath, modelPath, StringComparison.OrdinalIgnoreCase))
            return true;

        _isLoading = true;
        try
        {
            bool ok = _backend.TryLoad(modelPath, Threads, contextSize: 512);
            if (ok) TouchActivity();
            return ok;
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void TouchActivity()
    {
        lock (_stateSync) _lastActivityUtc = DateTime.UtcNow;
    }

    internal static List<CandidateItem> FuseScores(IReadOnlyList<CandidateItem> original, double[] llmLogProbs)
    {
        if (original.Count < 2 || llmLogProbs.Length != original.Count)
            return [];

        // Protect user-learned top candidate from being overridden unless semantic advantage is overwhelming
        double baseLlm = llmLogProbs[0];
        double baseLex = original[0].Score;
        bool topIsUserLearned = original[0].SourceTag == "自学习";

        // Find the strongest semantic candidate relative to the current top candidate.
        // llmLogProbs are true joint log-probabilities: a +2.0 delta means e^2.0 (~7.4x) more probable in context.
        double minPromoteDelta = topIsUserLearned ? 4.0 : 1.8;
        int bestPromoteIdx = -1;
        double bestPromoteComposite = double.NegativeInfinity;

        for (int i = 1; i < original.Count; i++)
        {
            double deltaLlm = llmLogProbs[i] - baseLlm;
            if (deltaLlm < minPromoteDelta) continue;

            // Do not promote extreme low-frequency/noise candidates far below top lexicon score
            double lexGap = baseLex - original[i].Score;
            if (lexGap > 90.0 && deltaLlm < 5.0) continue;

            double composite = deltaLlm - Math.Max(0.0, lexGap) * 0.035;
            if (composite > 1.2 && composite > bestPromoteComposite)
            {
                bestPromoteComposite = composite;
                bestPromoteIdx = i;
            }
        }

        // If the original top candidate already fits the context well, do NOT shuffle or hijack selection!
        if (bestPromoteIdx < 0)
            return [];

        var result = new List<CandidateItem>(original.Count);
        var promoted = original[bestPromoteIdx];
        result.Add(new CandidateItem
        {
            Text = promoted.Text,
            PinyinDisplay = promoted.PinyinDisplay,
            ShapeCode = promoted.ShapeCode,
            SourceTag = "AI",
            Score = baseLex + 10.0,
            ConsumedLength = promoted.ConsumedLength
        });

        for (int i = 0; i < original.Count; i++)
        {
            if (i == bestPromoteIdx) continue;
            result.Add(original[i]);
        }
        return result;
    }

    private static void CancelAndDispose(ref CancellationTokenSource? cts)
    {
        if (cts is null) return;
        try { cts.Cancel(); } catch { }
        try { cts.Dispose(); } catch { }
        cts = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CancelPendingRequests();
        _backend.Dispose();
    }
}
