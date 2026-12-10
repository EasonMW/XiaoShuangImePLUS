namespace ShuangpinIme.Core.Ai;

public interface ILocalLlmBackend : IDisposable
{
    bool IsRuntimeAvailable { get; }
    bool IsLoaded { get; }
    string? LoadedModelPath { get; }
    string? LastError { get; }

    bool TryLoad(string modelPath, int threads, int contextSize = 512);
    void Unload();

    /// <summary>
    /// Computes length-normalized conditional log-probability scores for each candidate given the preceding context.
    /// Higher (less negative) score means better semantic fit in context.
    /// </summary>
    double[]? ScoreCandidates(string context, IReadOnlyList<string> candidates, CancellationToken ct);

    /// <summary>
    /// Generates a short natural continuation (5-15 chars) following the given context.
    /// </summary>
    string? PredictContinuation(string context, int maxTokens, CancellationToken ct);

    /// <summary>
    /// Runs a single forward pass and extracts the Top-K highest-probability Chinese word tokens
    /// directly from next-token logits for fast, zero-hallucination smart association.
    /// </summary>
    IReadOnlyList<string>? PredictNextWords(string context, int topK, CancellationToken ct);
}
