namespace ShuangpinIme.Core.Lexicon;

/// <summary>
/// Unified offline Chinese N-gram language model combining:
/// 1. Personal adaptive 2-gram / 3-gram habits (learned from user commits)
/// 2. Zero-GC-heap memory-mapped external N-gram model (dicts/ngram.bin compiled from ARPA/TSV)
/// 3. Built-in high-frequency Chinese 2-gram / 3-gram grammar priors
/// All lookups run synchronously in microseconds (< 0.01 ms) inside Viterbi decoding.
/// </summary>
public sealed class NgramLanguageModel : IDisposable
{
    private readonly Lock _sync = new();
    private readonly Dictionary<string, float> _builtinBigrams = new(StringComparer.Ordinal);
    private readonly Dictionary<string, float> _builtinTrigrams = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, int>> _userBigrams = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, int>> _userTrigrams = new(StringComparer.Ordinal);

    private BinaryNgramModel? _externalMmap;
    private RimeGrammarModel? _rimeGrammar;

    public int BuiltinCount => _builtinBigrams.Count + _builtinTrigrams.Count;
    public bool HasRimeGrammar { get { lock (_sync) return _rimeGrammar is not null; } }
    public int ExternalBigramCount { get { lock (_sync) return _externalMmap?.BigramCount ?? 0; } }
    public int ExternalTrigramCount { get { lock (_sync) return _externalMmap?.TrigramCount ?? 0; } }
    public int ExternalTotalCount => ExternalBigramCount + ExternalTrigramCount;
    public int UserNgramCount
    {
        get
        {
            lock (_sync)
            {
                int n = 0;
                foreach (var kv in _userBigrams.Values) n += kv.Count;
                foreach (var kv in _userTrigrams.Values) n += kv.Count;
                return n;
            }
        }
    }

    public NgramLanguageModel()
    {
        foreach (var (prev, curr, score) in BuiltinNgramData.CoreBigrams)
            _builtinBigrams[$"{prev}\t{curr}"] = score;
        foreach (var (prev2, prev1, curr, score) in BuiltinNgramData.CoreTrigrams)
            _builtinTrigrams[$"{prev2}\t{prev1}\t{curr}"] = score;
    }

    public bool LoadExternalBinary(string binPath)
    {
        var opened = BinaryNgramModel.TryOpen(binPath);
        lock (_sync)
        {
            _externalMmap?.Dispose();
            _externalMmap = opened;
        }
        return opened is not null;
    }

    public bool LoadRimeGrammar(string path)
    {
        var opened = RimeGrammarModel.TryOpen(path);
        if (opened is null) return false;
        lock (_sync)
        {
            _rimeGrammar?.Dispose();
            _rimeGrammar = opened;
        }
        return true;
    }

    internal bool InstallRimeGrammar(string stagedPath, string path)
    {
        using (var validation = RimeGrammarModel.TryOpen(stagedPath))
        {
            if (validation is null) return false;
        }

        lock (_sync)
        {
            _rimeGrammar?.Dispose();
            _rimeGrammar = null;
            try
            {
                File.Move(stagedPath, path, overwrite: true);
            }
            finally
            {
                _rimeGrammar = RimeGrammarModel.TryOpen(path);
            }
            return _rimeGrammar is not null;
        }
    }

    /// <summary>
    /// Compiles an ARPA or TSV/TXT N-gram file into dicts/ngram.bin and immediately mounts it via mmap.
    /// </summary>
    public (int Bigrams, int Trigrams) ImportAndCompile(string sourceTextPath, string targetBinPath)
    {
        // Release existing mmap handle before replacing targetBinPath on Windows
        lock (_sync)
        {
            _externalMmap?.Dispose();
            _externalMmap = null;
        }

        var counts = BinaryNgramModel.CompileFromTextFile(sourceTextPath, targetBinPath);
        if (counts.Bigrams > 0 || counts.Trigrams > 0)
            LoadExternalBinary(targetBinPath);
        return counts;
    }

    public void RecordUserTransition(string? prev2, string? prev1, string curr, int weight = 1)
    {
        if (string.IsNullOrWhiteSpace(curr)) return;

        lock (_sync)
        {
            if (!string.IsNullOrWhiteSpace(prev1))
            {
                if (!_userBigrams.TryGetValue(prev1, out var inner))
                {
                    inner = new Dictionary<string, int>(StringComparer.Ordinal);
                    _userBigrams[prev1] = inner;
                }
                inner[curr] = inner.TryGetValue(curr, out int cur) ? cur + weight : weight;

                if (!string.IsNullOrWhiteSpace(prev2))
                {
                    string triCtx = $"{prev2}\t{prev1}";
                    if (!_userTrigrams.TryGetValue(triCtx, out var triInner))
                    {
                        triInner = new Dictionary<string, int>(StringComparer.Ordinal);
                        _userTrigrams[triCtx] = triInner;
                    }
                    triInner[curr] = triInner.TryGetValue(curr, out int tCur) ? tCur + weight : weight;
                }
            }
        }
    }

    public void RevertUserTransition(string? prev2, string? prev1, string curr, int weight = 1)
    {
        if (string.IsNullOrWhiteSpace(curr) || string.IsNullOrWhiteSpace(prev1)) return;

        lock (_sync)
        {
            if (_userBigrams.TryGetValue(prev1, out var inner) && inner.TryGetValue(curr, out int cur))
            {
                int next = cur - Math.Max(1, weight);
                if (next <= 0) inner.Remove(curr);
                else inner[curr] = next;
                if (inner.Count == 0) _userBigrams.Remove(prev1);
            }

            if (!string.IsNullOrWhiteSpace(prev2))
            {
                string triCtx = $"{prev2}\t{prev1}";
                if (_userTrigrams.TryGetValue(triCtx, out var triInner) && triInner.TryGetValue(curr, out int tCur))
                {
                    int next = tCur - Math.Max(1, weight);
                    if (next <= 0) triInner.Remove(curr);
                    else triInner[curr] = next;
                    if (triInner.Count == 0) _userTrigrams.Remove(triCtx);
                }
            }
        }
    }

    public void LoadUserTransitions(
        Dictionary<string, Dictionary<string, int>>? bigrams,
        Dictionary<string, Dictionary<string, int>>? trigrams)
    {
        lock (_sync)
        {
            _userBigrams.Clear();
            _userTrigrams.Clear();
            if (bigrams is not null)
            {
                foreach (var (k, inner) in bigrams)
                    _userBigrams[k] = new Dictionary<string, int>(inner, StringComparer.Ordinal);
            }
            if (trigrams is not null)
            {
                foreach (var (k, inner) in trigrams)
                    _userTrigrams[k] = new Dictionary<string, int>(inner, StringComparer.Ordinal);
            }
        }
    }

    public Dictionary<string, Dictionary<string, int>> ExportUserTrigrams()
    {
        lock (_sync)
        {
            var copy = new Dictionary<string, Dictionary<string, int>>(_userTrigrams.Count, StringComparer.Ordinal);
            foreach (var (k, inner) in _userTrigrams)
                copy[k] = new Dictionary<string, int>(inner, StringComparer.Ordinal);
            return copy;
        }
    }

    /// <summary>
    /// Computes the combined 3-gram + 2-gram transition bonus for Viterbi decoding.
    /// Higher score means stronger grammatical & habitual cohesion.
    /// </summary>
    public double GetTransitionBonus(string? prev2, string? prev1, string curr)
    {
        if (string.IsNullOrEmpty(prev1) || string.IsNullOrEmpty(curr))
            return 0.0;

        double best = 0.0;

        // 1. User personal 3-gram / 2-gram habits (highest trust — adapts to user's own phrasing)
        lock (_sync)
        {
            if (!string.IsNullOrEmpty(prev2) &&
                _userTrigrams.TryGetValue($"{prev2}\t{prev1}", out var triMap) &&
                triMap.TryGetValue(curr, out int triCnt))
            {
                best = Math.Max(best, 22.0 + Math.Log2(triCnt + 1.0) * 14.0);
            }

            if (_userBigrams.TryGetValue(prev1, out var biMap) &&
                biMap.TryGetValue(curr, out int biCnt))
            {
                best = Math.Max(best, 14.0 + Math.Log2(biCnt + 1.0) * 11.0);
            }

            // 2. External zero-GC mmap N-gram model (3-gram preferred, smooth backoff to 2-gram)
            if (_externalMmap is { IsLoaded: true })
            {
                if (!string.IsNullOrEmpty(prev2) && _externalMmap.TryGetTrigramScore(prev2, prev1, curr, out float extTri))
                    best = Math.Max(best, extTri * 1.15);
                else if (_externalMmap.TryGetBigramScore(prev1, curr, out float extBi))
                    best = Math.Max(best, extBi);
            }

            if (_rimeGrammar is not null)
                best = Math.Max(best, _rimeGrammar.GetTransitionBonus(prev2, prev1, curr));
        }

        // 3. Built-in core Chinese 3-gram / 2-gram grammar priors
        if (!string.IsNullOrEmpty(prev2) && _builtinTrigrams.TryGetValue($"{prev2}\t{prev1}\t{curr}", out float bTri))
            best = Math.Max(best, bTri);
        else if (_builtinBigrams.TryGetValue($"{prev1}\t{curr}", out float bBi))
            best = Math.Max(best, bBi);

        return best;
    }

    /// <summary>
    /// Returns top next-word suggestions from personal 3-gram/2-gram habits and built-in grammar priors.
    /// </summary>
    public List<(string Word, double Score)> GetNextWordSuggestions(string? prev2, string prev1, int maxCount)
    {
        var merged = new Dictionary<string, double>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(prev1)) return [];

        lock (_sync)
        {
            if (!string.IsNullOrWhiteSpace(prev2) &&
                _userTrigrams.TryGetValue($"{prev2}\t{prev1}", out var triMap))
            {
                foreach (var (w, cnt) in triMap)
                    merged[w] = 100.0 + cnt * 20.0;
            }

            if (_userBigrams.TryGetValue(prev1, out var biMap))
            {
                foreach (var (w, cnt) in biMap)
                {
                    double s = 60.0 + cnt * 12.0;
                    if (!merged.TryGetValue(w, out double old) || s > old) merged[w] = s;
                }
            }
        }

        string prefix = prev1 + "\t";
        foreach (var (k, sc) in _builtinBigrams)
        {
            if (!k.StartsWith(prefix, StringComparison.Ordinal)) continue;
            string next = k[prefix.Length..];
            if (!merged.TryGetValue(next, out double old) || sc > old)
                merged[next] = sc;
        }

        return merged
            .OrderByDescending(kv => kv.Value)
            .Take(maxCount)
            .Select(kv => (kv.Key, kv.Value))
            .ToList();
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _externalMmap?.Dispose();
            _externalMmap = null;
            _rimeGrammar?.Dispose();
            _rimeGrammar = null;
        }
    }
}
