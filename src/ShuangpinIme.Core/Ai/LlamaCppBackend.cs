using System.Runtime.InteropServices;
using System.Text;

namespace ShuangpinIme.Core.Ai;

/// <summary>
/// In-process llama.cpp inference backend using Q4_K_M quantized GGUF models.
/// Supports KV-cache prefix reuse for fast candidate reranking and streaming UTF-8 decoding for ghost text.
/// </summary>
public sealed unsafe class LlamaCppBackend : ILocalLlmBackend
{
    private readonly string _aiDir;
    private readonly Lock _sync = new();
    private readonly LlamaCppNative _native = new();

    private nint _model;
    private nint _ctx;
    private nint _vocab;
    private int _vocabSize;
    private int _ctxSize;
    private float[]? _baseLogitsBuf;

    public LlamaCppBackend(string aiDir)
    {
        _aiDir = aiDir;
    }

    public bool IsRuntimeAvailable => AiModelManager.IsRuntimeComplete(_aiDir);
    public bool IsLoaded { get { lock (_sync) return _model != 0 && _ctx != 0; } }
    public string? LoadedModelPath { get; private set; }
    public string? LastError { get; private set; }

    public bool TryLoad(string modelPath, int threads, int contextSize = 512)
    {
        lock (_sync)
        {
            if (_model != 0 && _ctx != 0 &&
                string.Equals(LoadedModelPath, modelPath, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            UnloadLocked();

            if (!File.Exists(modelPath))
            {
                LastError = "未找到本地模型文件 (.gguf)";
                return false;
            }

            if (!_native.TryLoad(_aiDir))
            {
                LastError = _native.LastError;
                return false;
            }

            try
            {
                var mparams = _native.ModelDefaultParams();
                mparams.n_gpu_layers = 0; // CPU-only predictable footprint

                byte[] pathBytes = Encoding.UTF8.GetBytes(modelPath + '\0');
                fixed (byte* pPath = pathBytes)
                {
                    _model = _native.ModelLoadFromFile(pPath, mparams);
                }

                if (_model == 0)
                {
                    LastError = "加载 GGUF 模型失败（文件可能损坏或不兼容）";
                    return false;
                }

                var cparams = _native.ContextDefaultParams();
                _ctxSize = Math.Clamp(contextSize, 256, 2048);
                cparams.n_ctx = (uint)_ctxSize;
                cparams.n_batch = 256;
                cparams.n_ubatch = 256;
                cparams.n_seq_max = 1;
                int useThreads = threads > 0 ? threads : Math.Clamp(Environment.ProcessorCount / 2, 2, 6);
                cparams.n_threads = useThreads;
                cparams.n_threads_batch = useThreads;
                cparams.no_perf = 1;

                _ctx = _native.InitFromModel(_model, cparams);
                if (_ctx == 0)
                {
                    _native.ModelFree(_model);
                    _model = 0;
                    LastError = "初始化 llama.cpp 推理上下文失败";
                    return false;
                }

                _vocab = _native.ModelGetVocab(_model);
                _vocabSize = _native.VocabNTokens(_vocab);
                _baseLogitsBuf = new float[_vocabSize];
                LoadedModelPath = modelPath;
                LastError = null;
                return true;
            }
            catch (Exception ex)
            {
                UnloadLocked();
                LastError = $"加载模型异常：{ex.Message}";
                return false;
            }
        }
    }

    public void Unload()
    {
        lock (_sync) UnloadLocked();
    }

    private void UnloadLocked()
    {
        if (_ctx != 0 && _native.IsLoaded)
        {
            try { _native.Free(_ctx); } catch { }
            _ctx = 0;
        }
        if (_model != 0 && _native.IsLoaded)
        {
            try { _native.ModelFree(_model); } catch { }
            _model = 0;
        }
        _vocab = 0;
        _vocabSize = 0;
        _baseLogitsBuf = null;
        LoadedModelPath = null;
    }

    public double[]? ScoreCandidates(string context, IReadOnlyList<string> candidates, CancellationToken ct)
    {
        if (candidates.Count == 0) return [];

        lock (_sync)
        {
            if (_ctx == 0 || _vocab == 0 || _baseLogitsBuf is null) return null;
            if (ct.IsCancellationRequested) return null;

            nint mem = _native.GetMemory(_ctx);
            _native.MemoryClear(mem, 1);

            int[] ctxTokens = string.IsNullOrEmpty(context)
                ? [Math.Max(0, _native.VocabBos(_vocab))]
                : TokenizeLocked(context, addSpecial: true);

            if (ctxTokens.Length == 0)
                ctxTokens = [Math.Max(0, _native.VocabBos(_vocab))];

            int maxCtxTokens = Math.Max(32, _ctxSize - 64);
            if (ctxTokens.Length > maxCtxTokens)
                ctxTokens = ctxTokens[^maxCtxTokens..];

            if (!DecodeSequenceLocked(ctxTokens, startPos: 0, allLogits: false))
                return null;

            float* lastLogits = _native.GetLogitsIth(_ctx, ctxTokens.Length - 1);
            if (lastLogits == null) return null;

            new ReadOnlySpan<float>(lastLogits, _vocabSize).CopyTo(_baseLogitsBuf);
            int basePos = ctxTokens.Length;
            var scores = new double[candidates.Count];

            for (int i = 0; i < candidates.Count; i++)
            {
                if (ct.IsCancellationRequested) return null;

                int[] candTokens = TokenizeLocked(candidates[i], addSpecial: false);
                if (candTokens.Length == 0)
                {
                    scores[i] = -20.0;
                    continue;
                }

                // Compute log-prob of first candidate token directly from cached context logits
                double totalLogProb = LogSoftmaxOfToken(_baseLogitsBuf, candTokens[0]);

                if (candTokens.Length > 1)
                {
                    // Trim KV cache back to end of context (instant prefix reuse)
                    _native.MemorySeqRm(mem, 0, basePos, -1);

                    int prefixLen = candTokens.Length - 1;
                    if (!DecodeSequenceLocked(candTokens.AsSpan(0, prefixLen), startPos: basePos, allLogits: true))
                    {
                        scores[i] = -20.0;
                        continue;
                    }

                    for (int t = 0; t < prefixLen; t++)
                    {
                        float* logits = _native.GetLogitsIth(_ctx, t);
                        if (logits == null) break;
                        totalLogProb += LogSoftmaxOfToken(new ReadOnlySpan<float>(logits, _vocabSize), candTokens[t + 1]);
                    }
                }

                // Use true joint conditional log-probability log P(cand | context).
                // NEVER divide by candTokens.Length: multi-token rare phrases get artificially inflated
                // per-token scores compared to single-token common words in BPE tokenizers.
                scores[i] = totalLogProb;
            }

            return scores;
        }
    }

    public string? PredictContinuation(string context, int maxTokens, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(context)) return null;
        string trimmedCtx = context.TrimEnd();
        if (CountMeaningfulChars(trimmedCtx) < 4) return null;

        // Never suggest a continuation right after a finished sentence
        char lastCh = trimmedCtx[^1];
        if (lastCh is '。' or '！' or '？' or '!' or '?' or ';' or '；')
            return null;

        lock (_sync)
        {
            if (_ctx == 0 || _vocab == 0) return null;
            if (ct.IsCancellationRequested) return null;

            nint mem = _native.GetMemory(_ctx);
            _native.MemoryClear(mem, 1);

            int[] ctxTokens = TokenizeLocked(context, addSpecial: true);
            if (ctxTokens.Length == 0) return null;

            int maxCtxTokens = Math.Max(32, _ctxSize - maxTokens - 16);
            if (ctxTokens.Length > maxCtxTokens)
                ctxTokens = ctxTokens[^maxCtxTokens..];

            if (!DecodeSequenceLocked(ctxTokens, startPos: 0, allLogits: false))
                return null;

            int curPos = ctxTokens.Length;
            int lastBatchIdx = ctxTokens.Length - 1;
            var recentTokens = new List<int>(maxTokens + 8);
            for (int k = Math.Max(0, ctxTokens.Length - 8); k < ctxTokens.Length; k++)
                recentTokens.Add(ctxTokens[k]);

            var utf8Decoder = Encoding.UTF8.GetDecoder();
            var sb = new StringBuilder(32);
            Span<byte> pieceBytes = stackalloc byte[128];
            Span<char> charBuf = stackalloc char[128];
            Span<int> singleTok = stackalloc int[1];

            int tokenLimit = Math.Clamp(maxTokens, 4, 24);
            for (int step = 0; step < tokenLimit; step++)
            {
                if (ct.IsCancellationRequested) return null;

                float* logits = _native.GetLogitsIth(_ctx, lastBatchIdx);
                if (logits == null) break;

                int nextToken = SampleGreedyWithPenalty(new ReadOnlySpan<float>(logits, _vocabSize), recentTokens, 1.18f);
                if (nextToken < 0 || _native.VocabIsEog(_vocab, nextToken) != 0)
                    break;

                int nBytes;
                fixed (byte* pBuf = pieceBytes)
                {
                    nBytes = _native.TokenToPiece(_vocab, nextToken, pBuf, pieceBytes.Length, 0, 0);
                }

                if (nBytes > 0)
                {
                    int nChars = utf8Decoder.GetChars(pieceBytes[..Math.Min(nBytes, pieceBytes.Length)], charBuf, flush: false);
                    bool stopNow = false;
                    for (int c = 0; c < nChars; c++)
                    {
                        char ch = charBuf[c];
                        if (ch is '\r' or '\n' or '\t' or '<' or '>' or '`' or '#')
                        {
                            stopNow = true;
                            break;
                        }
                        if (char.IsControl(ch)) continue;
                        sb.Append(ch);
                        if (sb.Length >= 14)
                        {
                            stopNow = true;
                            break;
                        }
                        if (sb.Length >= 4 && ch is '。' or '！' or '？' or '；' or '.' or '!' or '?')
                        {
                            stopNow = true;
                            break;
                        }
                    }

                    if (stopNow) break;
                }

                recentTokens.Add(nextToken);
                singleTok[0] = nextToken;
                if (!DecodeSequenceLocked(singleTok, startPos: curPos, allLogits: false))
                    break;

                curPos++;
                lastBatchIdx = 0;
            }

            string result = CleanContinuation(sb.ToString());
            // Require at least 3 meaningful characters and filter out chatbot/echo filler
            if (CountMeaningfulChars(result) < 3) return null;
            if (IsLowValueContinuation(trimmedCtx, result)) return null;
            return result;
        }
    }

    public IReadOnlyList<string>? PredictNextWords(string context, int topK, CancellationToken ct)
    {
        if (topK <= 0 || string.IsNullOrWhiteSpace(context)) return null;
        string trimmed = context.TrimEnd();

        char lastCh = trimmed[^1];
        if (lastCh is '。' or '！' or '？' or '!' or '?' or ';' or '；')
            return null;

        lock (_sync)
        {
            if (_ctx == 0 || _vocab == 0) return null;
            if (ct.IsCancellationRequested) return null;

            nint mem = _native.GetMemory(_ctx);
            _native.MemoryClear(mem, 1);

            int[] ctxTokens = TokenizeLocked(trimmed, addSpecial: true);
            if (ctxTokens.Length == 0) return null;

            int maxCtxTokens = Math.Max(32, _ctxSize - 16);
            if (ctxTokens.Length > maxCtxTokens)
                ctxTokens = ctxTokens[^maxCtxTokens..];

            if (!DecodeSequenceLocked(ctxTokens, startPos: 0, allLogits: false))
                return null;

            if (ct.IsCancellationRequested) return null;

            float* logitsPtr = _native.GetLogitsIth(_ctx, ctxTokens.Length - 1);
            if (logitsPtr == null) return null;

            var logits = new ReadOnlySpan<float>(logitsPtr, _vocabSize);

            // Pick top-64 candidate token IDs in a single linear pass (< 0.3 ms)
            const int poolSize = 64;
            Span<int> topIds = stackalloc int[poolSize];
            Span<float> topVals = stackalloc float[poolSize];
            topVals.Fill(float.NegativeInfinity);
            int filled = 0;
            float minInTop = float.NegativeInfinity;
            int minSlot = 0;

            for (int id = 0; id < logits.Length; id++)
            {
                float v = logits[id];
                if (filled < poolSize)
                {
                    topIds[filled] = id;
                    topVals[filled] = v;
                    filled++;
                    if (filled == poolSize)
                    {
                        minInTop = topVals[0];
                        minSlot = 0;
                        for (int k = 1; k < poolSize; k++)
                        {
                            if (topVals[k] < minInTop) { minInTop = topVals[k]; minSlot = k; }
                        }
                    }
                }
                else if (v > minInTop)
                {
                    topIds[minSlot] = id;
                    topVals[minSlot] = v;
                    minInTop = topVals[0];
                    minSlot = 0;
                    for (int k = 1; k < poolSize; k++)
                    {
                        if (topVals[k] < minInTop) { minInTop = topVals[k]; minSlot = k; }
                    }
                }
            }

            // Sort pool descending by logit and compute exact softmax normalizer over full vocab
            var ranked = new List<(int Id, float Val)>(filled);
            for (int i = 0; i < filled; i++) ranked.Add((topIds[i], topVals[i]));
            ranked.Sort((a, b) => b.Val.CompareTo(a.Val));

            float maxLogit = ranked.Count > 0 ? ranked[0].Val : 0f;
            double sumExp = 0.0;
            for (int i = 0; i < logits.Length; i++)
                sumExp += Math.Exp(logits[i] - maxLogit);
            if (!double.IsFinite(sumExp) || sumExp <= 0.0) return null;

            var multiChar = new List<string>(topK);
            var singleChar = new List<string>(topK);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            Span<byte> pieceBuf = stackalloc byte[64];
            string tail = trimmed.Length > 6 ? trimmed[^6..] : trimmed;
            double minLogit = maxLogit + Math.Log(sumExp * 0.008);
            double fallbackLogit = maxLogit + Math.Log(sumExp * 0.004);

            foreach (var (tokId, logitVal) in ranked)
            {
                bool isFallback = logitVal < minLogit;
                if (logitVal < fallbackLogit || (isFallback && (multiChar.Count > 0 || singleChar.Count > 0))) break;

                if (_native.VocabIsEog(_vocab, tokId) != 0) continue;

                int nBytes;
                fixed (byte* pBuf = pieceBuf)
                    nBytes = _native.TokenToPiece(_vocab, tokId, pBuf, pieceBuf.Length, 0, 0);

                if (nBytes <= 0 || nBytes > pieceBuf.Length) continue;

                string piece = Encoding.UTF8.GetString(pieceBuf[..nBytes]).Trim();
                if (!IsCleanChineseAssociationWord(piece)) continue;
                if (piece.Length == 1 && IsWeakSingleChar(piece[0])) continue;
                if (trimmed.EndsWith(piece, StringComparison.Ordinal)) continue;
                // Avoid echoing a word that already appeared at the very tail of the context
                if (piece.Length >= 2 && tail.Contains(piece, StringComparison.Ordinal)) continue;
                if (!seen.Add(piece)) continue;

                // Show at most one lower-confidence word when the ordinary cutoff yielded none.
                if (isFallback) return [piece];

                if (piece.Length >= 2)
                {
                    multiChar.Add(piece);
                    if (multiChar.Count >= topK) break;
                }
                else if (singleChar.Count < topK)
                {
                    singleChar.Add(piece);
                }
            }

            // Prefer 2-5 char complete words first, backfill with strong single chars if needed
            var results = new List<string>(topK);
            results.AddRange(multiChar);
            foreach (var ch in singleChar)
            {
                if (results.Count >= topK) break;
                results.Add(ch);
            }

            return results;
        }
    }

    private static bool IsWeakSingleChar(char ch) =>
        ch is '的' or '了' or '是' or '在' or '和' or '与' or '或' or '而' or '之' or '着' or '过' or '呢' or '吧' or '啊' or '呀' or '哦';

    internal static bool IsCleanChineseAssociationWord(string s)
    {
        if (s.Length == 0 || s.Length > 5) return false;
        foreach (char ch in s)
        {
            // Only pure CJK unified ideographs (no half-UTF8 replacement chars, no punctuation, no ASCII noise)
            if (ch < 0x4E00 || ch > 0x9FFF)
                return false;
        }
        return true;
    }

    private int[] TokenizeLocked(string text, bool addSpecial)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(text);
        int cap = utf8.Length + 8;
        int[] buf = new int[cap];
        fixed (byte* pText = utf8)
        fixed (int* pTok = buf)
        {
            int n = _native.Tokenize(_vocab, pText, utf8.Length, pTok, cap, addSpecial ? (byte)1 : (byte)0, 0);
            if (n < 0)
            {
                cap = -n + 4;
                buf = new int[cap];
                fixed (int* pTok2 = buf)
                    n = _native.Tokenize(_vocab, pText, utf8.Length, pTok2, cap, addSpecial ? (byte)1 : (byte)0, 0);
            }
            if (n <= 0) return [];
            Array.Resize(ref buf, n);
            return buf;
        }
    }

    private bool DecodeSequenceLocked(ReadOnlySpan<int> tokens, int startPos, bool allLogits)
    {
        if (tokens.Length == 0) return true;

        var batch = _native.BatchInit(tokens.Length, 0, 1);
        try
        {
            batch.n_tokens = tokens.Length;
            for (int i = 0; i < tokens.Length; i++)
            {
                batch.token[i] = tokens[i];
                batch.pos[i] = startPos + i;
                batch.n_seq_id[i] = 1;
                batch.seq_id[i][0] = 0;
                batch.logits[i] = (allLogits || i == tokens.Length - 1) ? (sbyte)1 : (sbyte)0;
            }

            return _native.Decode(_ctx, batch) == 0;
        }
        finally
        {
            _native.BatchFree(batch);
        }
    }

    private static double LogSoftmaxOfToken(ReadOnlySpan<float> logits, int targetToken)
    {
        if ((uint)targetToken >= (uint)logits.Length) return -20.0;

        float maxVal = float.NegativeInfinity;
        for (int i = 0; i < logits.Length; i++)
        {
            if (logits[i] > maxVal) maxVal = logits[i];
        }

        double sumExp = 0.0;
        for (int i = 0; i < logits.Length; i++)
            sumExp += Math.Exp(logits[i] - maxVal);

        return (logits[targetToken] - maxVal) - Math.Log(sumExp);
    }

    private static int SampleGreedyWithPenalty(ReadOnlySpan<float> logits, List<int> recentTokens, float penalty)
    {
        int bestIdx = -1;
        float bestVal = float.NegativeInfinity;

        for (int i = 0; i < logits.Length; i++)
        {
            float val = logits[i];
            if (recentTokens.Contains(i))
                val = val > 0 ? val / penalty : val * penalty;

            if (val > bestVal)
            {
                bestVal = val;
                bestIdx = i;
            }
        }
        return bestIdx;
    }

    internal static string CleanContinuation(string raw)
    {
        string s = raw.Trim();
        // Trim leading punctuation if model immediately echoed a comma/colon
        s = s.TrimStart(' ', '\t', '，', ',', '：', ':', '、');
        if (s.Length > 15) s = s[..15];
        return s.Trim();
    }

    internal static int CountMeaningfulChars(string text)
    {
        int count = 0;
        foreach (char ch in text)
        {
            if (char.IsLetterOrDigit(ch) || ch >= 0x4E00 && ch <= 0x9FFF)
                count++;
        }
        return count;
    }

    internal static bool IsLowValueContinuation(string context, string continuation)
    {
        // Filter instruct-model chatbot replies when user is just typing a message
        string[] fillerPrefixes = ["好的", "是的", "当然", "请问", "你好", "您好", "谢谢", "抱歉"];
        foreach (string p in fillerPrefixes)
        {
            if (continuation.StartsWith(p, StringComparison.Ordinal))
                return true;
        }

        // Filter repetitive echoing of the last 2+ chars of context
        if (context.Length >= 2 && continuation.Length >= 2 &&
            continuation.StartsWith(context[^2..], StringComparison.Ordinal))
            return true;

        return false;
    }

    public void Dispose()
    {
        Unload();
        _native.Dispose();
    }
}
