using ShuangpinIme.Core.Models;
using ShuangpinIme.Core.Pinyin;

namespace ShuangpinIme.Core.Lexicon;

public sealed class InputHabits
{
    private const int MaxSentences = 4096;
    private const int MaxSceneWords = 8192;
    private readonly Dictionary<(string Text, string Pinyin), LearnedSentence> _sentences = [];
    private readonly Dictionary<string, List<LearnedSentence>> _sentenceIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<(string Word, string Pinyin), int>> _appWords = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Scene, string Pinyin), HashSet<string>> _appPhrases = [];
    private readonly Dictionary<string, int> _fuzzyCounts = new(StringComparer.Ordinal);

    public int UnsavedOps { get; private set; }
    public int SentenceCount { get; private set; }

    public IReadOnlyList<LearnedSentence> GetSentences() => _sentences.Values
        .Where(s => s.Count >= 2)
        .OrderByDescending(s => s.Count)
        .ThenBy(s => s.Text, StringComparer.Ordinal)
        .ToArray();

    internal static bool IsHanText(string text) =>
        text.Length > 0 && text.All(c => c is >= '\u3400' and <= '\u4DBF' or >= '\u4E00' and <= '\u9FFF' or >= '\uF900' and <= '\uFAFF');

    internal static bool HasCompletePinyin(string text, string[] syllables) =>
        syllables.Length == text.Length && syllables.All(PinyinTable.ValidSyllables.Contains);

    internal void RecordSentence(string text, string pinyin)
    {
        if (!_sentences.TryGetValue((text, pinyin), out var sentence))
        {
            if (_sentences.Count >= MaxSentences)
            {
                var leastUsed = _sentences.Values.MinBy(s => s.Count)!;
                ForgetSentence(leastUsed.Text, leastUsed.Pinyin);
            }
            sentence = new LearnedSentence { Text = text, Pinyin = pinyin };
            _sentences.Add((text, pinyin), sentence);
        }
        if (sentence.Count == int.MaxValue) return;
        if (++sentence.Count == 2)
            IndexSentence(sentence);
        UnsavedOps++;
    }

    internal void RevertSentence(string text, string pinyin)
    {
        if (!_sentences.TryGetValue((text, pinyin), out var sentence)) return;
        if (sentence.Count == 2) UnindexSentence(sentence);
        if (--sentence.Count == 0) _sentences.Remove((text, pinyin));
        UnsavedOps++;
    }

    public void ForgetSentence(string text, string pinyin)
    {
        if (!_sentences.Remove((text, pinyin), out var sentence)) return;
        if (sentence.Count >= 2) UnindexSentence(sentence);
        UnsavedOps++;
    }

    private static IEnumerable<string> SentenceKeys(string pinyin)
    {
        var syllables = pinyin.Split(' ');
        yield return "p:" + string.Concat(syllables);
        yield return "i:" + new string(syllables.Select(s => s[0]).ToArray());
    }

    private void IndexSentence(LearnedSentence sentence)
    {
        foreach (string key in SentenceKeys(sentence.Pinyin).Distinct(StringComparer.Ordinal))
        {
            if (!_sentenceIndex.TryGetValue(key, out var matches))
                _sentenceIndex.Add(key, matches = []);
            matches.Add(sentence);
        }
        SentenceCount++;
    }

    private void UnindexSentence(LearnedSentence sentence)
    {
        foreach (string key in SentenceKeys(sentence.Pinyin).Distinct(StringComparer.Ordinal))
        {
            var matches = _sentenceIndex[key];
            matches.Remove(sentence);
            if (matches.Count == 0) _sentenceIndex.Remove(key);
        }
        SentenceCount--;
    }

    internal LearnedSentence? FindSentence(string input, bool allowFullPinyin, bool allowInitials = true)
    {
        if (allowFullPinyin && _sentenceIndex.TryGetValue("p:" + input, out var exact))
            return exact.MaxBy(s => s.Count);
        return allowInitials && _sentenceIndex.TryGetValue("i:" + input, out var initials)
            ? initials.MaxBy(s => s.Count)
            : null;
    }

    internal double GetAppBonus(string scene, string word, string pinyin) =>
        _appWords.TryGetValue(scene, out var words) && words.TryGetValue((word, pinyin), out int count)
            ? Math.Log2(count + 1.0) * 12.0
            : 0.0;

    internal int AdjustAppWord(string scene, string word, string pinyin, int delta)
    {
        if (!_appWords.TryGetValue(scene, out var words))
        {
            if (delta < 0) return 0;
            _appWords.Add(scene, words = []);
        }
        var key = (word, pinyin);
        int previous = words.GetValueOrDefault(key);
        if (previous == 0 && words.Count == MaxSceneWords && delta > 0)
        {
            var oldest = words.MinBy(entry => entry.Value).Key;
            words.Remove(oldest);
            RemoveAppPhrase(scene, oldest.Word, oldest.Pinyin);
        }
        int next = (int)Math.Clamp((long)previous + delta, 0, int.MaxValue);
        if (next == previous) return 0;
        if (next == 0)
        {
            words.Remove(key);
            RemoveAppPhrase(scene, word, pinyin);
        }
        else
        {
            words[key] = next;
            if (previous == 0 && word.Length > 1 && pinyin.Contains(' '))
            {
                if (!_appPhrases.TryGetValue((scene, pinyin), out var phrases))
                    _appPhrases.Add((scene, pinyin), phrases = new(StringComparer.Ordinal));
                phrases.Add(word);
            }
        }
        UnsavedOps++;
        return next - previous;
    }

    internal IReadOnlyCollection<string>? GetAppPhrases(string scene, string pinyin) =>
        _appPhrases.GetValueOrDefault((scene, pinyin));

    private void RemoveAppPhrase(string scene, string word, string pinyin)
    {
        if (_appPhrases.TryGetValue((scene, pinyin), out var phrases) && phrases.Remove(word) && phrases.Count == 0)
            _appPhrases.Remove((scene, pinyin));
    }

    public int GetFuzzyCount(string pair) => _fuzzyCounts.GetValueOrDefault(pair);

    internal void AdjustFuzzyCount(string pair, int delta)
    {
        int previous = GetFuzzyCount(pair);
        int next = (int)Math.Clamp((long)previous + delta, 0, int.MaxValue);
        if (next == previous) return;
        if (next == 0) _fuzzyCounts.Remove(pair);
        else _fuzzyCounts[pair] = next;
        UnsavedOps++;
    }

    public void Clear()
    {
        _sentences.Clear();
        _sentenceIndex.Clear();
        _appWords.Clear();
        _appPhrases.Clear();
        _fuzzyCounts.Clear();
        SentenceCount = 0;
        UnsavedOps++;
    }

    internal void Load(UserDictFile file)
    {
        foreach (var sentence in (file.Sentences ?? []).Take(MaxSentences))
        {
            if (sentence is null || sentence.Text is not { Length: >= 4 and <= 12 } ||
                !IsHanText(sentence.Text) || sentence.Count <= 0 || string.IsNullOrEmpty(sentence.Pinyin) ||
                !HasCompletePinyin(sentence.Text, sentence.Pinyin.Split(' ')) ||
                !_sentences.TryAdd((sentence.Text, sentence.Pinyin), sentence))
                continue;
            if (sentence.Count >= 2) IndexSentence(sentence);
        }

        foreach (var (scene, entries) in file.AppWordFreqs ?? [])
        {
            if (scene is not ("chat" or "code" or "doc" or "default") || entries is null) continue;
            foreach (var (key, count) in entries.Take(MaxSceneWords))
            {
                int split = key.LastIndexOf('|');
                if (split > 0 && split < key.Length - 1 && count > 0)
                    AdjustAppWord(scene, key[..split], key[(split + 1)..], count);
            }
        }

        foreach (string pair in FuzzyPinyin.PairNames)
            if (file.FuzzyCounts?.GetValueOrDefault(pair) is > 0 and int count)
                _fuzzyCounts[pair] = count;
        MarkSaved();
    }

    internal void Export(UserDictFile file)
    {
        file.Sentences = _sentences.Values.ToList();
        foreach (var (scene, entries) in _appWords)
            file.AppWordFreqs[scene] = entries.ToDictionary(e => $"{e.Key.Word}|{e.Key.Pinyin}", e => e.Value);
        file.FuzzyCounts = _fuzzyCounts;
    }

    internal void MarkSaved() => UnsavedOps = 0;
}
