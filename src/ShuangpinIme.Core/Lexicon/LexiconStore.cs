using System.Text;
using System.Text.Json;
using ShuangpinIme.Core.Models;
using ShuangpinIme.Core.Pinyin;

namespace ShuangpinIme.Core.Lexicon;

public struct WordEntry
{
    public string Text;
    public float BaseFreq;
    public string? ShapeCode;
    public bool IsUserWord;

    public WordEntry(string text, float baseFreq, string? shapeCode = null, bool isUserWord = false)
    {
        Text = text;
        BaseFreq = baseFreq;
        ShapeCode = shapeCode;
        IsUserWord = isUserWord;
    }
}

public sealed class LexiconStore : IDisposable
{
    private readonly Dictionary<string, List<WordEntry>> _byPinyin = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<WordEntry>> _byInitials = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<WordEntry>> _wubiByCode = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _charShapes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, int>> _bigrams = new(StringComparer.Ordinal);
    private readonly Dictionary<string, UserDictEntry> _userEntries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, int>> _userBigrams = new(StringComparer.Ordinal);
    private Dictionary<char, List<(string Pinyin, float Frequency)>>? _hanReadings;

    private readonly object _cacheBuildLock = new();
    private readonly object _mappingLock = new();
    private BinaryLexicon? _mmapLexicon;
    private string? _mappedPath;
    private bool _disposed;
    private int _memEntries;
    private int _memWubiEntries;

    public bool IsWubiLoaded => _memWubiEntries > 0 || (_mmapLexicon?.WubiEntryCount ?? 0) > 0;
    public int TotalEntries => _memEntries + (_mmapLexicon?.PinyinEntryCount ?? 0);
    public int WubiEntries => _memWubiEntries + (_mmapLexicon?.WubiEntryCount ?? 0);
    public int LoadedExternalFiles { get; private set; }
    public int UserLearnedCount => _userEntries.Count;
    public int NgramTotalCount => NgramModel.BuiltinCount + NgramModel.ExternalTotalCount + NgramModel.UserNgramCount;
    public NgramLanguageModel NgramModel { get; } = new();
    private int _unsavedLearningOps;
    public InputHabits Habits { get; } = new();
    public int UnsavedLearningOps => _unsavedLearningOps + Habits.UnsavedOps;

    public LexiconStore()
    {
        LoadBuiltInSeed();
    }

    private void LoadBuiltInSeed()
    {
        foreach (var line in BuiltinLexiconData.SeedChars)
        {
            var parts = line.Split('|');
            if (parts.Length < 3) continue;
            string ch = parts[0];
            string py = parts[1].Trim().ToLowerInvariant();
            double freq = double.TryParse(parts[2], out var f) ? f : 100;
            string? shape = parts.Length >= 4 && !string.IsNullOrWhiteSpace(parts[3]) ? parts[3].Trim().ToLowerInvariant() : null;
            if (shape is not null && !_charShapes.ContainsKey(ch))
                _charShapes[ch] = shape;
            AddWordToMap(_byPinyin, _byInitials, ch, py, freq, shape, isUser: false, ref _memEntries);
        }

        foreach (var line in BuiltinLexiconData.SeedWords)
        {
            var parts = line.Split('|');
            if (parts.Length < 3) continue;
            string word = parts[0];
            string py = NormalizePinyinKey(parts[1]);
            double freq = double.TryParse(parts[2], out var f) ? f : 1000;
            AddWordToMap(_byPinyin, _byInitials, word, py, freq, null, isUser: false, ref _memEntries);
        }

        foreach (var line in BuiltinLexiconData.SeedBigrams)
        {
            var parts = line.Split('|');
            if (parts.Length < 3) continue;
            int w = int.TryParse(parts[2], out var weight) ? weight : 100;
            AddBigramInternal(_bigrams, parts[0], parts[1], w);
        }
    }

    public static string NormalizePinyinKey(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        bool prevSpace = true;
        foreach (char c in raw)
        {
            if (char.IsAsciiLetter(c))
            {
                sb.Append(char.ToLowerInvariant(c));
                prevSpace = false;
            }
            else if (c == 'ü' || c == 'Ü')
            {
                sb.Append('v');
                prevSpace = false;
            }
            else if (!prevSpace && (c == ' ' || c == '\'' || c == '-' || c == '\t'))
            {
                sb.Append(' ');
                prevSpace = true;
            }
        }
        if (sb.Length > 0 && sb[^1] == ' ') sb.Length--;
        return sb.ToString();
    }

    private void AddWordToMap(
        Dictionary<string, List<WordEntry>> pyMap,
        Dictionary<string, List<WordEntry>> initMap,
        string text, string pinyinKey, double freq, string? shape, bool isUser, ref int counter)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(pinyinKey)) return;

        if (!pyMap.TryGetValue(pinyinKey, out var list))
        {
            list = new List<WordEntry>(2);
            pyMap[pinyinKey] = list;
        }

        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Text == text)
            {
                var existing = list[i];
                if (freq > existing.BaseFreq) existing.BaseFreq = (float)freq;
                if (shape is not null && existing.ShapeCode is null) existing.ShapeCode = shape;
                if (isUser) existing.IsUserWord = true;
                list[i] = existing;
                return;
            }
        }

        if (shape is null && text.Length == 1 && _charShapes.TryGetValue(text, out var knownShape))
            shape = knownShape;

        var entry = new WordEntry(text, (float)freq, shape, isUser);
        list.Add(entry);
        counter++;

        if (freq >= 5000 && text.Length >= 2 && text.Length <= 4 && pinyinKey.Contains(' '))
        {
            var initials = ExtractInitialsKey(pinyinKey);
            if (!string.IsNullOrEmpty(initials))
            {
                if (!initMap.TryGetValue(initials, out var initList))
                {
                    initList = new List<WordEntry>(8);
                    initMap[initials] = initList;
                }
                if (initList.Count < 128)
                    initList.Add(entry);
                else if (entry.BaseFreq > initList[^1].BaseFreq)
                    initList[^1] = entry;
            }
        }
    }

    private static string ExtractInitialsKey(string pinyinKey)
    {
        var parts = pinyinKey.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || parts.Length > 6) return "";
        var chars = new char[parts.Length * 2 - 1];
        for (int i = 0; i < parts.Length; i++)
        {
            chars[i * 2] = parts[i][0];
            if (i + 1 < parts.Length) chars[i * 2 + 1] = ' ';
        }
        return new string(chars);
    }

    private static void AddBigramInternal(Dictionary<string, Dictionary<string, int>> map, string prev, string next, int weight)
    {
        if (!map.TryGetValue(prev, out var inner))
        {
            inner = new Dictionary<string, int>(StringComparer.Ordinal);
            map[prev] = inner;
        }
        inner[next] = inner.TryGetValue(next, out var cur) ? Math.Max(cur, weight) : weight;
    }

    public string? GetShapeCode(string singleChar)
    {
        lock (_mappingLock)
            return GetShapeCodeCore(singleChar);
    }

    private string? GetShapeCodeCore(string singleChar) =>
        _mmapLexicon?.GetShapeCode(singleChar) ?? _charShapes.GetValueOrDefault(singleChar);

    public IReadOnlyList<WordEntry> LookupExact(string pinyinKey)
    {
        var result = new List<WordEntry>(16);
        if (_byPinyin.TryGetValue(pinyinKey, out var memList))
            result.AddRange(memList);

        int memCount = result.Count;
        lock (_mappingLock)
        {
            for (int i = 0; i < memCount; i++)
            {
                WordEntry entry = result[i];
                if (entry.Text.Length != 1) continue;
                entry.ShapeCode = GetShapeCodeCore(entry.Text) ?? entry.ShapeCode;
                result[i] = entry;
            }
            _mmapLexicon?.LookupPinyinExact(pinyinKey, result, _charShapes, 64);
        }
        if (memCount > 0 && result.Count > memCount)
            DeduplicateKeepHigherFreq(result);
        return result;
    }

    public IReadOnlyList<WordEntry> LookupInitials(string initialsKey)
    {
        var result = new List<WordEntry>(16);
        if (_byInitials.TryGetValue(initialsKey, out var memList))
            result.AddRange(memList);

        int memCount = result.Count;
        lock (_mappingLock)
        {
            _mmapLexicon?.LookupInitialsExact(initialsKey, result, 25);
        }
        if (memCount > 0 && result.Count > memCount)
            DeduplicateKeepHigherFreq(result);
        return result;
    }

    public IReadOnlyList<WordEntry> LookupWubiExact(string code)
    {
        var result = new List<WordEntry>(16);
        if (_wubiByCode.TryGetValue(code, out var memList))
            result.AddRange(memList);

        lock (_mappingLock)
            _mmapLexicon?.LookupWubiExact(code, result, 35);
        return result;
    }

    public IEnumerable<(string PinyinKey, WordEntry Entry)> LookupPrefix(string pinyinPrefix, int limit = 20,
        bool matchSameSyllableCount = false)
    {
        var list = new List<(string Key, WordEntry Entry)>(limit);
        lock (_mappingLock)
            _mmapLexicon?.LookupPinyinPrefix(pinyinPrefix, list, _charShapes, limit, matchSameSyllableCount);
        if (list.Count < limit)
        {
            foreach (var kv in _byPinyin)
            {
                if (kv.Key.StartsWith(pinyinPrefix, StringComparison.Ordinal) &&
                    (!matchSameSyllableCount || !kv.Key.AsSpan(pinyinPrefix.Length).Contains(' ')))
                {
                    foreach (var e in kv.Value)
                    {
                        var entry = e;
                        if (entry.Text.Length == 1)
                            entry.ShapeCode = GetShapeCode(entry.Text) ?? entry.ShapeCode;
                        list.Add((kv.Key, entry));
                        if (list.Count >= limit) break;
                    }
                }
                if (list.Count >= limit) break;
            }
        }
        return list;
    }

    public IEnumerable<(string Code, WordEntry Entry)> LookupWubiPrefix(string codePrefix, int limit = 25)
    {
        var list = new List<(string Code, WordEntry Entry)>(limit);
        lock (_mappingLock)
            _mmapLexicon?.LookupWubiPrefix(codePrefix, list, limit);
        if (list.Count < limit && _wubiByCode.Count > 0)
        {
            bool hasWildcard = codePrefix.Contains('z');
            foreach (var kv in _wubiByCode)
            {
                if (!hasWildcard)
                {
                    if (kv.Key.Length <= codePrefix.Length || !kv.Key.StartsWith(codePrefix, StringComparison.Ordinal))
                        continue;
                }
                else
                {
                    if (kv.Key.Length != codePrefix.Length) continue;
                    bool ok = true;
                    for (int i = 0; i < codePrefix.Length; i++)
                        if (codePrefix[i] != 'z' && kv.Key[i] != codePrefix[i]) { ok = false; break; }
                    if (!ok) continue;
                }
                foreach (var e in kv.Value)
                {
                    list.Add((kv.Key, e));
                    if (list.Count >= limit) break;
                }
                if (list.Count >= limit) break;
            }
        }
        return list;
    }

    private static void DeduplicateKeepHigherFreq(List<WordEntry> list)
    {
        var seen = new Dictionary<string, int>(list.Count, StringComparer.Ordinal);
        int write = 0;
        for (int i = 0; i < list.Count; i++)
        {
            var cur = list[i];
            if (seen.TryGetValue(cur.Text, out int idx))
            {
                if (cur.BaseFreq > list[idx].BaseFreq)
                {
                    var merged = list[idx];
                    merged.BaseFreq = cur.BaseFreq;
                    if (merged.ShapeCode is null) merged.ShapeCode = cur.ShapeCode;
                    list[idx] = merged;
                }
            }
            else
            {
                seen[cur.Text] = write;
                list[write++] = cur;
            }
        }
        if (write < list.Count)
            list.RemoveRange(write, list.Count - write);
    }

    public double GetEffectiveScore(WordEntry entry, string? pinyinKey = null)
    {
        double score = entry.Text.Length == 1
            ? Math.Log10(Math.Max(1.0, entry.BaseFreq) + 1.0) * 6.5
            : Math.Log10(Math.Max(1.0, entry.BaseFreq) + 1.0) * 9.0 + 18.0;

        if (_userEntries.Count > 0 && pinyinKey is not null)
        {
            string uKey = $"{entry.Text}|{pinyinKey}";
            if (_userEntries.TryGetValue(uKey, out var ue))
            {
                score += Math.Log2(ue.Frequency + 1.0) * 14.0;
                long ageHours = Math.Max(0, (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - ue.LastUsedUtc) / 3600);
                if (ageHours < 48) score += 8.0 * (1.0 - ageHours / 48.0);
            }
        }
        return score;
    }

    internal string[] ResolveHanReadings(string text, string[] hints)
    {
        // Most candidates carry exact readings. Build this fallback only for candidates
        // without them, such as ordinary post-commit associations or initial-only input.
        Dictionary<char, List<(string Pinyin, float Frequency)>> hanReadings;
        lock (_mappingLock)
            hanReadings = _hanReadings ??= BuildHanReadings();

        var result = new string[text.Length];
        for (int i = 0; i < text.Length; i++)
        {
            if (!hanReadings.TryGetValue(text[i], out var readings)) return [];
            string hint = hints.Length == text.Length ? hints[i] : "";
            var reading = readings.FirstOrDefault(option => option.Pinyin.StartsWith(hint, StringComparison.Ordinal));
            result[i] = reading.Pinyin ?? readings[0].Pinyin;
        }
        return result;
    }

    private Dictionary<char, List<(string Pinyin, float Frequency)>> BuildHanReadings()
    {
        var readings = new Dictionary<char, List<(string Pinyin, float Frequency)>>();
        foreach (string pinyin in PinyinTable.ValidSyllables)
        {
            foreach (var entry in LookupExact(pinyin))
            {
                if (entry.Text.Length != 1) continue;
                char character = entry.Text[0];
                if (!readings.TryGetValue(character, out var options))
                    readings.Add(character, options = []);
                options.Add((pinyin, entry.BaseFreq));
            }
        }
        foreach (var options in readings.Values)
            options.Sort((left, right) => right.Frequency.CompareTo(left.Frequency));
        return readings;
    }

    public double GetBigramBonus(string prevWord, string nextWord) =>
        GetNgramBonus(null, prevWord, nextWord);

    public double GetNgramBonus(string? prev2Word, string? prevWord, string nextWord)
    {
        if (string.IsNullOrEmpty(prevWord) || string.IsNullOrEmpty(nextWord))
            return 0;

        double bonus = NgramModel.GetTransitionBonus(prev2Word, prevWord, nextWord);
        if (_bigrams.TryGetValue(prevWord, out var map) && map.TryGetValue(nextWord, out var w))
            bonus = Math.Max(bonus, Math.Log10(w + 10.0) * 6.0);
        if (_userBigrams.TryGetValue(prevWord, out var uMap) && uMap.TryGetValue(nextWord, out var uw))
            bonus = Math.Max(bonus, 14.0 + Math.Log2(uw + 1.0) * 11.0);
        return bonus;
    }

    public List<(string Word, double Score)> GetNextWordAssociations(string prevWord, int maxCount = 9, string? prev2Word = null)
    {
        var scores = new Dictionary<string, double>(StringComparer.Ordinal);
        if (_bigrams.TryGetValue(prevWord, out var map))
        {
            foreach (var kv in map)
                scores[kv.Key] = Math.Log10(kv.Value + 10.0) * 10.0;
        }
        if (_userBigrams.TryGetValue(prevWord, out var uMap))
        {
            foreach (var kv in uMap)
                scores[kv.Key] = (scores.TryGetValue(kv.Key, out var cur) ? cur : 0) + Math.Log2(kv.Value + 1.0) * 18.0 + 15.0;
        }
        foreach (var (w, s) in NgramModel.GetNextWordSuggestions(prev2Word, prevWord, maxCount * 2))
        {
            if (!scores.TryGetValue(w, out double cur) || s > cur)
                scores[w] = s;
        }

        return scores
            .OrderByDescending(kv => kv.Value)
            .Take(maxCount)
            .Select(kv => (kv.Key, kv.Value))
            .ToList();
    }

    public void RecordCommit(string word, string pinyinKey, string? prevWord, int boostWeight = 1, string? prev2Word = null, bool learnWord = true)
    {
        if (string.IsNullOrWhiteSpace(word)) return;

        if (learnWord && !string.IsNullOrWhiteSpace(pinyinKey))
        {
            string normPy = NormalizePinyinKey(pinyinKey);
            AddWordToMap(_byPinyin, _byInitials, word, normPy, 35000, null, isUser: true, ref _memEntries);
            string uKey = $"{word}|{normPy}";
            if (!_userEntries.TryGetValue(uKey, out var ue))
            {
                ue = new UserDictEntry { Word = word, Pinyin = normPy, Frequency = 0 };
                _userEntries[uKey] = ue;
            }
            ue.Frequency += Math.Max(1, boostWeight);
            ue.LastUsedUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            _unsavedLearningOps++;
        }

        if (!string.IsNullOrWhiteSpace(prevWord) && prevWord != word)
        {
            int w = Math.Max(1, boostWeight);
            if (!_userBigrams.TryGetValue(prevWord, out var inner))
            {
                inner = new Dictionary<string, int>(StringComparer.Ordinal);
                _userBigrams[prevWord] = inner;
            }
            inner[word] = inner.TryGetValue(word, out var c) ? c + w : w;
            NgramModel.RecordUserTransition(prev2Word, prevWord, word, w);
            _unsavedLearningOps++;
        }
    }

    /// <summary>
    /// Reverts a mistakenly learned commit when the user immediately presses Backspace after committing.
    /// Prevents wrong candidates from gaining frequency weight.
    /// </summary>
    public void RevertCommitLearning(string word, string pinyinKey, string? prevWord, int boostWeight = 1, string? prev2Word = null, bool learnWord = true)
    {
        if (string.IsNullOrWhiteSpace(word)) return;
        int w = Math.Max(1, boostWeight);

        if (learnWord && !string.IsNullOrWhiteSpace(pinyinKey))
        {
            string normPy = NormalizePinyinKey(pinyinKey);
            string uKey = $"{word}|{normPy}";
            if (_userEntries.TryGetValue(uKey, out var ue))
            {
                ue.Frequency -= w;
                if (ue.Frequency <= 0)
                    _userEntries.Remove(uKey);
                _unsavedLearningOps++;
            }
        }

        if (!string.IsNullOrWhiteSpace(prevWord) && prevWord != word)
        {
            if (_userBigrams.TryGetValue(prevWord, out var inner) && inner.TryGetValue(word, out int c))
            {
                int next = c - w;
                if (next <= 0) inner.Remove(word);
                else inner[word] = next;
                if (inner.Count == 0) _userBigrams.Remove(prevWord);
            }
            NgramModel.RevertUserTransition(prev2Word, prevWord, word, w);
            _unsavedLearningOps++;
        }
    }

    public void ClearUserDict()
    {
        _userEntries.Clear();
        _userBigrams.Clear();

        RemoveUserWords(_byPinyin, decrementCounter: true);
        RemoveUserWords(_byInitials, decrementCounter: false);
        LoadBuiltInSeed();

        NgramModel.LoadUserTransitions(_userBigrams, null);
        Habits.Clear();
        Habits.MarkSaved();
        _unsavedLearningOps = 0;
    }

    private void RemoveUserWords(Dictionary<string, List<WordEntry>> map, bool decrementCounter)
    {
        List<string>? emptyKeys = null;
        foreach (var kv in map)
        {
            var list = kv.Value;
            int removed = list.RemoveAll(e => e.IsUserWord);
            if (decrementCounter && removed > 0)
                _memEntries = Math.Max(0, _memEntries - removed);
            if (list.Count == 0)
            {
                emptyKeys ??= [];
                emptyKeys.Add(kv.Key);
            }
        }
        if (emptyKeys is not null)
        {
            foreach (var key in emptyKeys)
                map.Remove(key);
        }
    }

    public void LoadUserDict(string userDictPath)
    {
        ClearUserDict();
        if (!File.Exists(userDictPath)) return;
        try
        {
            var json = File.ReadAllText(userDictPath);
            var file = JsonSerializer.Deserialize(json, CoreJsonContext.Default.UserDictFile);
            if (file is null) return;

            foreach (var ue in file.Entries)
            {
                string normPy = NormalizePinyinKey(ue.Pinyin);
                string uKey = $"{ue.Word}|{normPy}";
                _userEntries[uKey] = ue;
                AddWordToMap(_byPinyin, _byInitials, ue.Word, normPy, 35000 + ue.Frequency * 500, null, isUser: true, ref _memEntries);
            }

            foreach (var kv in file.Bigrams)
                _userBigrams[kv.Key] = new Dictionary<string, int>(kv.Value, StringComparer.Ordinal);

            NgramModel.LoadUserTransitions(_userBigrams, file.Trigrams);
            Habits.Load(file);
        }
        catch { }
    }

    public void SaveUserDict(string userDictPath)
    {
        try
        {
            var file = new UserDictFile
            {
                Entries = _userEntries.Values.ToList(),
                Bigrams = _userBigrams,
                Trigrams = NgramModel.ExportUserTrigrams()
            };
            Habits.Export(file);
            string temporaryPath = userDictPath + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(file, CoreJsonContext.Default.UserDictFile));
            File.Move(temporaryPath, userDictPath, overwrite: true);
            _unsavedLearningOps = 0;
            Habits.MarkSaved();
        }
        catch { }
    }

    // No-op when backed by mmap (both Pinyin & Wubi are zero-heap mapped!)
    public void EnsureWubiLoaded() { }
    public void UnloadWubi() { }

    /// <summary>
    /// Maps a prebuilt lexicon without reading source dictionaries or creating a cache.
    /// Returns the mapped entry count, or zero if the file cannot be opened.
    /// An optional prebuilt Rime grammar is loaded independently of dictionary lookup.
    /// </summary>
    public int LoadBinaryCache(string lexiconBinPath, string? grammarPath = null)
    {
        string binPath = Path.GetFullPath(lexiconBinPath);
        lock (_cacheBuildLock)
        {
            var opened = BinaryLexicon.TryOpen(binPath);
            lock (_mappingLock)
            {
                if (opened is null)
                {
                    ObjectDisposedException.ThrowIf(_disposed, this);
                    return 0;
                }

                int count = ReplaceMapping(opened, binPath, sourceFileCount: 1);
                if (grammarPath is not null)
                    NgramModel.LoadRimeGrammar(grammarPath);
                return count;
            }
        }
    }

    /// <summary>
    /// Opens or builds the zero-GC memory-mapped binary cache (dicts/lexicon.bin) for all dictionaries in dictsDirectory.
    /// </summary>
    public int LoadDirectory(string dictsDirectory, bool loadWubiImmediately = false)
    {
        lock (_cacheBuildLock)
            return LoadDirectoryCore(dictsDirectory);
    }

    private int LoadDirectoryCore(string dictsDirectory)
    {
        if (!Directory.Exists(dictsDirectory)) return 0;

        string ngramBin = Path.Combine(dictsDirectory, "ngram.bin");
        if (File.Exists(ngramBin))
            NgramModel.LoadExternalBinary(ngramBin);
        if (!NgramModel.HasRimeGrammar)
            NgramModel.LoadRimeGrammar(Path.Combine(dictsDirectory, RimeGrammarModel.FileName));

        var sourceFiles = Directory.EnumerateFiles(dictsDirectory)
            .Where(f =>
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                return ext is ".yaml" or ".yml" or ".scel" or ".txt" or ".tsv";
            })
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (sourceFiles.Count == 0) return 0;

        long fingerprint = ComputeFingerprint(sourceFiles);
        string binPath = Path.GetFullPath(Path.Combine(dictsDirectory, "lexicon.bin"));

        var opened = BinaryLexicon.TryOpen(binPath, fingerprint);
        if (opened is not null)
        {
            lock (_mappingLock)
                return ReplaceMapping(opened, binPath, sourceFiles.Count);
        }

        string stagingPath = $"{binPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            BuildBinaryCache(sourceFiles, stagingPath, fingerprint);
            using (var staged = BinaryLexicon.TryOpen(stagingPath, fingerprint))
            {
                if (staged is null)
                    throw new IOException("无法读取新建的词库缓存。");
            }

            lock (_mappingLock)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                long? previousFingerprint = _mmapLexicon?.Fingerprint;
                var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                if (string.Equals(_mappedPath, binPath, pathComparison))
                {
                    _mmapLexicon?.Dispose();
                    _mmapLexicon = null;
                }

                try
                {
                    File.Move(stagingPath, binPath, overwrite: true);
                }
                catch
                {
                    if (_mmapLexicon is null && previousFingerprint.HasValue)
                        _mmapLexicon = BinaryLexicon.TryOpen(binPath, previousFingerprint.Value);
                    throw;
                }

                opened = BinaryLexicon.TryOpen(binPath, fingerprint)
                    ?? throw new IOException("无法打开新的词库缓存。");
                return ReplaceMapping(opened, binPath, sourceFiles.Count);
            }
        }
        finally
        {
            // The build's temporary dictionaries and buffers are no longer referenced.
            // Return their heap pages after a rebuild, outside the lookup lock.
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            if (File.Exists(stagingPath)) File.Delete(stagingPath);
        }
    }

    private int ReplaceMapping(BinaryLexicon opened, string binPath, int sourceFileCount)
    {
        if (_disposed)
        {
            opened.Dispose();
            throw new ObjectDisposedException(nameof(LexiconStore));
        }

        _mmapLexicon?.Dispose();
        _mmapLexicon = opened;
        _hanReadings = null;
        _mappedPath = binPath;
        LoadedExternalFiles = sourceFileCount;
        return opened.PinyinEntryCount + opened.WubiEntryCount;
    }

    private void BuildBinaryCache(List<string> sourceFiles, string binPath, long fingerprint)
    {
        var tmpPy = new Dictionary<string, List<WordEntry>>(120000, StringComparer.Ordinal);
        var tmpInit = new Dictionary<string, List<WordEntry>>(32000, StringComparer.Ordinal);
        var tmpWubi = new Dictionary<string, List<WordEntry>>(64000, StringComparer.Ordinal);
        var shapes = new Dictionary<string, string>(StringComparer.Ordinal);
        int pyCnt = 0, wbCnt = 0;

        foreach (var file in sourceFiles)
            ParseDictionary(file, tmpPy, tmpInit, tmpWubi, shapes, ref pyCnt, ref wbCnt);

        BinaryLexicon.Build(binPath, fingerprint, tmpPy, tmpInit, tmpWubi, shapes);
    }

    private static long ComputeFingerprint(List<string> files)
    {
        unchecked
        {
            long hash = 1469598103934665603L;
            foreach (var f in files)
            {
                var fi = new FileInfo(f);
                foreach (char c in fi.Name) hash = (hash ^ c) * 1099511628211L;
                hash = (hash ^ fi.Length) * 1099511628211L;
                hash = (hash ^ fi.LastWriteTimeUtc.Ticks) * 1099511628211L;
            }
            return hash;
        }
    }

    public int LoadExternalDictionary(string filePath)
    {
        int before = _memEntries + _memWubiEntries;
        ParseDictionary(filePath, _byPinyin, _byInitials, _wubiByCode, _charShapes, ref _memEntries, ref _memWubiEntries);
        _hanReadings = null;

        int added = (_memEntries + _memWubiEntries) - before;
        if (added > 0) LoadedExternalFiles++;
        return added;
    }

    public int LoadRimeYaml(string filePath)
    {
        int before = _memEntries;
        ParseRimeYamlToMaps(filePath, _byPinyin, _byInitials, _charShapes, ref _memEntries);
        _hanReadings = null;
        return _memEntries - before;
    }

    public int CountDictionaryEntries(string filePath)
    {
        int pinyinCount = 0, wubiCount = 0;
        ParseDictionary(filePath, new(StringComparer.Ordinal), new(StringComparer.Ordinal),
            new(StringComparer.Ordinal), new(StringComparer.Ordinal), ref pinyinCount, ref wubiCount);
        return pinyinCount + wubiCount;
    }

    private void ParseDictionary(string filePath, Dictionary<string, List<WordEntry>> pyMap,
        Dictionary<string, List<WordEntry>> initMap, Dictionary<string, List<WordEntry>> wubiMap,
        Dictionary<string, string> shapes, ref int pinyinCount, ref int wubiCount)
    {
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        switch (ext)
        {
            case ".scel":
                ParseSogouScelToMaps(filePath, pyMap, initMap, ref pinyinCount);
                break;
            case ".yaml" or ".yml" when Path.GetFileName(filePath).Contains("wubi", StringComparison.OrdinalIgnoreCase):
                ParseWubiYamlToMap(filePath, wubiMap, ref wubiCount);
                break;
            case ".yaml" or ".yml":
                ParseRimeYamlToMaps(filePath, pyMap, initMap, shapes, ref pinyinCount);
                break;
            case ".txt" or ".tsv":
                ParsePlainTextToMaps(filePath, pyMap, initMap, shapes, ref pinyinCount);
                break;
        }
    }

    private void ParseRimeYamlToMaps(string filePath, Dictionary<string, List<WordEntry>> pyMap, Dictionary<string, List<WordEntry>> initMap, Dictionary<string, string> shapes, ref int counter)
    {
        bool inBody = false;
        foreach (var rawLine in File.ReadLines(filePath, Encoding.UTF8))
        {
            if (!inBody)
            {
                if (rawLine.Length >= 3 && rawLine[0] == '.' && rawLine.Trim() == "...") inBody = true;
                continue;
            }
            if (rawLine.Length == 0 || rawLine[0] == '#') continue;
            ParseTsvLineToMaps(rawLine, pyMap, initMap, shapes, ref counter);
        }
        if (!inBody)
            ParsePlainTextToMaps(filePath, pyMap, initMap, shapes, ref counter);
    }

    private void ParsePlainTextToMaps(string filePath, Dictionary<string, List<WordEntry>> pyMap, Dictionary<string, List<WordEntry>> initMap, Dictionary<string, string> shapes, ref int counter)
    {
        foreach (var rawLine in File.ReadLines(filePath, Encoding.UTF8))
        {
            if (rawLine.Length == 0 || rawLine[0] == '#') continue;
            ParseTsvLineToMaps(rawLine, pyMap, initMap, shapes, ref counter);
        }
    }

    private void ParseTsvLineToMaps(string line, Dictionary<string, List<WordEntry>> pyMap, Dictionary<string, List<WordEntry>> initMap, Dictionary<string, string> shapes, ref int counter)
    {
        int t1 = line.IndexOf('\t');
        if (t1 <= 0) return;
        string word = line[..t1].Trim();
        if (word.Length == 0 || word.Length > 8) return;

        int t2 = line.IndexOf('\t', t1 + 1);
        string rawPy = t2 < 0 ? line[(t1 + 1)..] : line[(t1 + 1)..t2];
        double freq = 5000;
        string? shape = null;

        if (t2 > 0)
        {
            int t3 = line.IndexOf('\t', t2 + 1);
            var freqSpan = (t3 < 0 ? line.AsSpan(t2 + 1) : line.AsSpan(t2 + 1, t3 - t2 - 1)).Trim();
            if (double.TryParse(freqSpan, out var f)) freq = f;
            if (t3 > 0)
            {
                var sh = line[(t3 + 1)..].Trim();
                if (sh.Length > 0) shape = sh.ToLowerInvariant();
            }
        }

        string py = NormalizePinyinKey(rawPy);
        if (py.Length == 0) return;
        if (shape is not null && word.Length == 1) shapes[word] = shape;

        AddWordToMap(pyMap, initMap, word, py, freq, shape, isUser: false, ref counter);
    }

    private static void ParseWubiYamlToMap(string filePath, Dictionary<string, List<WordEntry>> wbMap, ref int counter)
    {
        bool inBody = false;
        foreach (var rawLine in File.ReadLines(filePath, Encoding.UTF8))
        {
            if (!inBody)
            {
                if (rawLine.Length >= 3 && rawLine[0] == '.' && rawLine.Trim() == "...") inBody = true;
                continue;
            }
            if (rawLine.Length == 0 || rawLine[0] == '#') continue;
            int t1 = rawLine.IndexOf('\t');
            if (t1 <= 0) continue;
            string word = rawLine[..t1].Trim();
            if (word.Length == 0) continue;
            int t2 = rawLine.IndexOf('\t', t1 + 1);
            string code = (t2 < 0 ? rawLine[(t1 + 1)..] : rawLine[(t1 + 1)..t2]).Trim().ToLowerInvariant();
            if (code.Length == 0 || code.Length > 4) continue;
            double weight = 1000;
            if (t2 > 0)
            {
                int t3 = rawLine.IndexOf('\t', t2 + 1);
                var wSpan = (t3 < 0 ? rawLine.AsSpan(t2 + 1) : rawLine.AsSpan(t2 + 1, t3 - t2 - 1)).Trim();
                if (double.TryParse(wSpan, out var w)) weight = w;
            }

            if (!wbMap.TryGetValue(code, out var list))
            {
                list = new List<WordEntry>(4);
                wbMap[code] = list;
            }
            bool exists = false;
            for (int i = 0; i < list.Count; i++)
                if (list[i].Text == word) { exists = true; break; }
            if (!exists)
            {
                list.Add(new WordEntry(word, (float)weight));
                counter++;
            }
        }
    }

    private void ParseSogouScelToMaps(string filePath, Dictionary<string, List<WordEntry>> pyMap, Dictionary<string, List<WordEntry>> initMap, ref int counter)
    {
        byte[] data = File.ReadAllBytes(filePath);
        if (data.Length < 0x2628 || data[0] != 0x40 || data[1] != 0x15) return;

        var pyTable = new Dictionary<ushort, string>();
        int pos = 0x1544;
        while (pos + 4 <= 0x2628 && pos + 4 <= data.Length)
        {
            ushort idx = BitConverter.ToUInt16(data, pos);
            ushort len = BitConverter.ToUInt16(data, pos + 2);
            pos += 4;
            if (len == 0 || pos + len > data.Length) break;
            pyTable[idx] = Encoding.Unicode.GetString(data, pos, len);
            pos += len;
        }

        pos = 0x2628;
        var sb = new StringBuilder(32);
        while (pos + 4 <= data.Length)
        {
            ushort sameCount = BitConverter.ToUInt16(data, pos);
            ushort pyBytesLen = BitConverter.ToUInt16(data, pos + 2);
            pos += 4;
            if (pyBytesLen == 0 || pos + pyBytesLen > data.Length) break;

            sb.Clear();
            int pyCount = pyBytesLen / 2;
            for (int i = 0; i < pyCount; i++)
            {
                ushort pyIdx = BitConverter.ToUInt16(data, pos + i * 2);
                if (pyTable.TryGetValue(pyIdx, out var syl))
                {
                    if (sb.Length > 0) sb.Append(' ');
                    sb.Append(syl);
                }
            }
            pos += pyBytesLen;
            string pinyinKey = NormalizePinyinKey(sb.ToString());

            for (int c = 0; c < sameCount; c++)
            {
                if (pos + 2 > data.Length) break;
                ushort wordLen = BitConverter.ToUInt16(data, pos);
                pos += 2;
                if (pos + wordLen > data.Length) break;
                string word = Encoding.Unicode.GetString(data, pos, wordLen);
                pos += wordLen;

                if (pos + 2 > data.Length) break;
                ushort extLen = BitConverter.ToUInt16(data, pos);
                pos += 2;
                double freq = 8000;
                if (extLen >= 2 && pos + 2 <= data.Length)
                    freq = BitConverter.ToUInt16(data, pos) * 10.0 + 5000.0;
                pos += extLen;

                if (!string.IsNullOrEmpty(word) && !string.IsNullOrEmpty(pinyinKey))
                    AddWordToMap(pyMap, initMap, word, pinyinKey, freq, null, isUser: false, ref counter);
            }
        }
    }

    public void Dispose()
    {
        lock (_mappingLock)
        {
            _disposed = true;
            _mmapLexicon?.Dispose();
            _mmapLexicon = null;
        }
        NgramModel.Dispose();
    }
}
