using System.Text;
using ShuangpinIme.Core.Lexicon;
using ShuangpinIme.Core.Pinyin;

namespace ShuangpinIme.Core.Text;

/// <summary>
/// [Gemini] Acoustic post-corrector for offline ASR (SenseVoice).
/// Reuses the in-memory rime-ice LexiconStore to correct homophone and near-homophone
/// typos in 4-character idioms / fixed phrases and high-confidence 3-character phrases,
/// with strict boundary &amp; sub-word guards to avoid false positives on everyday speech.
/// </summary>
public sealed class VoicePhraseCorrector
{
    private const string FunctionChars = "的了是在有和与就也都还很太真好不能会要把被给让向往从到这那你我他她它吗呢吧啊呀哦嗯么着过";

    private static readonly (string A, string B)[] FuzzyInitials =
    [
        ("zh", "z"), ("ch", "c"), ("sh", "s"), ("n", "l"), ("f", "h")
    ];

    private static readonly (string A, string B)[] FuzzyFinals =
    [
        ("ang", "an"), ("eng", "en"), ("ing", "in")
    ];

    private readonly LexiconStore _lexicon;
    private readonly object _sync = new();
    private Dictionary<char, string[]>? _charPinyins;
    private int _indexedEntries = -1;

    public VoicePhraseCorrector(LexiconStore lexicon)
    {
        _lexicon = lexicon;
    }

    public string Correct(string text)
    {
        if (string.IsNullOrEmpty(text) || text.Length < 3 || _lexicon.TotalEntries == 0)
            return text;

        var charMap = EnsureCharPinyinIndex();
        if (charMap.Count == 0) return text;

        var result = new StringBuilder(text.Length);
        int i = 0;
        while (i < text.Length)
        {
            if (!IsCjk(text[i]))
            {
                result.Append(text[i++]);
                continue;
            }
            int start = i;
            while (i < text.Length && IsCjk(text[i])) i++;
            string run = text.Substring(start, i - start);
            result.Append(run.Length >= 3 ? CorrectRun(run, charMap) : run);
        }
        return result.ToString();
    }

    private string CorrectRun(string run, Dictionary<char, string[]> charMap)
    {
        var sb = new StringBuilder(run.Length);
        int i = 0;
        while (i < run.Length)
        {
            if (i + 4 <= run.Length && TryCorrectFourChar(run, i, charMap, out string fixed4))
            {
                sb.Append(fixed4);
                i += 4;
                continue;
            }
            if (i + 3 <= run.Length && TryCorrectThreeChar(run, i, charMap, out string fixed3))
            {
                sb.Append(fixed3);
                i += 3;
                continue;
            }
            sb.Append(run[i]);
            i++;
        }
        return sb.ToString();
    }

    private bool TryCorrectFourChar(string run, int index, Dictionary<char, string[]> charMap, out string replacement)
    {
        replacement = "";
        string window = run.Substring(index, 4);

        // Guard 1: Keep any established 4-char dictionary word untouched unless a 20x more frequent
        // canonical idiom with 3/4 character overlap dominates it (e.g. 莫名奇妙 -> 莫名其妙, 世外桃园 -> 世外桃源).
        float existingFreq = GetExactWordFreq(window, charMap);
        if (existingFreq >= 3000f) return false;

        // Guard 2: Do not overwrite natural 2+2, 1+3, or 3+1 word combinations unless a canonical
        // ultra-high-frequency idiom (3/4 overlap, exact homophone) clearly dominates.
        float left2 = GetExactWordFreq(window[..2], charMap);
        float right2 = GetExactWordFreq(window[2..], charMap);
        bool bothTwoCharValid = left2 >= 1200f && right2 >= 1200f;
        if (GetExactWordFreq(window[..3], charMap) >= 1500f) return false;
        if (GetExactWordFreq(window[1..], charMap) >= 1500f) return false;

        // Guard 3: Avoid slicing across an existing high-frequency 2-char word at either boundary.
        if (index > 0 && !FunctionChars.Contains(run[index - 1]) && !FunctionChars.Contains(run[index]) &&
            GetExactWordFreq(run.Substring(index - 1, 2), charMap) >= 1500f)
            return false;
        if (index + 4 < run.Length && !FunctionChars.Contains(run[index + 3]) && !FunctionChars.Contains(run[index + 4]) &&
            GetExactWordFreq(run.Substring(index + 3, 2), charMap) >= 1500f)
            return false;

        string[][] pys = new string[4][];
        for (int k = 0; k < 4; k++)
        {
            if (!charMap.TryGetValue(window[k], out var list) || list.Length == 0) return false;
            pys[k] = list;
        }

        // Pass A: Exact 4-syllable homophone match.
        string? bestText = null;
        double bestScore = 0;
        double secondScore = 0;

        foreach (string key in EnumeratePinyinKeys(pys, maxKeys: 16))
        {
            EvaluateCandidates(key, window, minOverlap: bothTwoCharValid || existingFreq >= 200f ? 3 : 2,
                isFuzzy: false, existingFreq, bothTwoCharValid, left2, right2,
                ref bestText, ref bestScore, ref secondScore);
        }

        // Pass B: Single-syllable fuzzy near-homophone match (z/zh, c/ch, s/sh, n/l, f/h, an/ang, en/eng, in/ing).
        // Only runs when the window is not already a valid word or 2+2 pair, and requires 3/4 char overlap.
        if (bestText == null && existingFreq < 200f && !bothTwoCharValid)
        {
            for (int pos = 0; pos < 4; pos++)
            {
                string primary = pys[pos][0];
                foreach (string variant in GetFuzzySyllables(primary))
                {
                    string key = pos switch
                    {
                        0 => $"{variant} {pys[1][0]} {pys[2][0]} {pys[3][0]}",
                        1 => $"{pys[0][0]} {variant} {pys[2][0]} {pys[3][0]}",
                        2 => $"{pys[0][0]} {pys[1][0]} {variant} {pys[3][0]}",
                        _ => $"{pys[0][0]} {pys[1][0]} {pys[2][0]} {variant}"
                    };
                    EvaluateCandidates(key, window, minOverlap: 3, isFuzzy: true, existingFreq, false, left2, right2,
                        ref bestText, ref bestScore, ref secondScore);
                }
            }
        }

        if (bestText == null) return false;
        // Guard 4: Require clear dominance over any competing candidate.
        if (secondScore > 0 && bestScore < secondScore * 2.2) return false;

        replacement = bestText;
        return true;
    }

    private void EvaluateCandidates(
        string pinyinKey,
        string window,
        int minOverlap,
        bool isFuzzy,
        float existingFreq,
        bool bothTwoCharValid,
        float left2Freq,
        float right2Freq,
        ref string? bestText,
        ref double bestScore,
        ref double secondScore)
    {
        var entries = _lexicon.LookupExact(pinyinKey);
        foreach (var entry in entries)
        {
            if (entry.Text.Length != 4 || entry.Text == window) continue;
            int overlap = CountSameChars(window, entry.Text);
            if (overlap < minOverlap) continue;

            if (existingFreq >= 200f && entry.BaseFreq < Math.Max(4000f, existingFreq * 15f)) continue;
            if (bothTwoCharValid && entry.BaseFreq < 4000f) continue;

            float minFreq = isFuzzy ? 1200f : (overlap >= 3 ? 400f : 1500f);
            if (entry.BaseFreq < minFreq) continue;
            if (overlap == 2 && left2Freq >= 600f && right2Freq >= 600f) continue;

            double score = entry.BaseFreq * (overlap == 3 ? 2.0 : 1.0);
            if (bestText == null || entry.Text == bestText)
            {
                if (score > bestScore)
                {
                    bestText = entry.Text;
                    bestScore = score;
                }
            }
            else if (score > bestScore)
            {
                secondScore = Math.Max(secondScore, bestScore);
                bestText = entry.Text;
                bestScore = score;
            }
            else if (score > secondScore)
            {
                secondScore = score;
            }
        }
    }

    private bool TryCorrectThreeChar(string run, int index, Dictionary<char, string[]> charMap, out string replacement)
    {
        replacement = "";
        string window = run.Substring(index, 3);

        if (GetExactWordFreq(window, charMap) >= 200f) return false;
        if (GetExactWordFreq(window[..2], charMap) >= 800f) return false;
        if (GetExactWordFreq(window[1..], charMap) >= 800f) return false;

        if (index > 0 && !FunctionChars.Contains(run[index - 1]) && !FunctionChars.Contains(run[index]) &&
            GetExactWordFreq(run.Substring(index - 1, 2), charMap) >= 1200f)
            return false;
        if (index + 3 < run.Length && !FunctionChars.Contains(run[index + 2]) && !FunctionChars.Contains(run[index + 3]) &&
            GetExactWordFreq(run.Substring(index + 2, 2), charMap) >= 1200f)
            return false;

        string[][] pys = new string[3][];
        for (int k = 0; k < 3; k++)
        {
            if (!charMap.TryGetValue(window[k], out var list) || list.Length == 0) return false;
            pys[k] = list;
        }

        string? bestText = null;
        double bestScore = 0;
        double secondScore = 0;

        foreach (string key in EnumeratePinyinKeys(pys, maxKeys: 12))
        {
            foreach (var entry in _lexicon.LookupExact(key))
            {
                if (entry.Text.Length != 3 || entry.Text == window) continue;
                if (CountSameChars(window, entry.Text) < 2) continue;
                if (entry.BaseFreq < 3000f) continue;

                double score = entry.BaseFreq;
                if (bestText == null || entry.Text == bestText)
                {
                    if (score > bestScore) { bestText = entry.Text; bestScore = score; }
                }
                else if (score > bestScore)
                {
                    secondScore = Math.Max(secondScore, bestScore);
                    bestText = entry.Text;
                    bestScore = score;
                }
                else if (score > secondScore)
                {
                    secondScore = score;
                }
            }
        }

        if (bestText == null) return false;
        if (secondScore > 0 && bestScore < secondScore * 3.0) return false;

        replacement = bestText;
        return true;
    }

    private float GetExactWordFreq(string word, Dictionary<char, string[]> charMap)
    {
        if (word.Length < 2) return 0f;
        string[][] pys = new string[word.Length][];
        for (int k = 0; k < word.Length; k++)
        {
            if (!charMap.TryGetValue(word[k], out var list) || list.Length == 0) return 0f;
            pys[k] = list;
        }

        float maxFreq = 0f;
        foreach (string key in EnumeratePinyinKeys(pys, maxKeys: 8))
        {
            foreach (var entry in _lexicon.LookupExact(key))
            {
                if (entry.Text == word && entry.BaseFreq > maxFreq)
                    maxFreq = entry.BaseFreq;
            }
            if (maxFreq >= 1500f) return maxFreq;
        }
        return maxFreq;
    }

    private Dictionary<char, string[]> EnsureCharPinyinIndex()
    {
        int currentTotal = _lexicon.TotalEntries;
        if (_charPinyins != null && _indexedEntries == currentTotal)
            return _charPinyins;

        lock (_sync)
        {
            if (_charPinyins != null && _indexedEntries == _lexicon.TotalEntries)
                return _charPinyins;

            var acc = new Dictionary<char, List<(string Syllable, float Freq)>>(8192);
            foreach (string syllable in PinyinTable.ValidSyllables)
            {
                var entries = _lexicon.LookupExact(syllable);
                foreach (var entry in entries)
                {
                    if (entry.Text.Length != 1) continue;
                    char ch = entry.Text[0];
                    if (!IsCjk(ch)) continue;
                    if (!acc.TryGetValue(ch, out var list))
                    {
                        list = new List<(string, float)>(2);
                        acc[ch] = list;
                    }
                    int existingIdx = list.FindIndex(x => x.Syllable == syllable);
                    if (existingIdx >= 0)
                    {
                        if (entry.BaseFreq > list[existingIdx].Freq)
                            list[existingIdx] = (syllable, entry.BaseFreq);
                    }
                    else
                    {
                        list.Add((syllable, entry.BaseFreq));
                    }
                }
            }

            var built = new Dictionary<char, string[]>(acc.Count);
            foreach (var (ch, list) in acc)
            {
                list.Sort((a, b) => b.Freq.CompareTo(a.Freq));
                int take = Math.Min(3, list.Count);
                var arr = new string[take];
                for (int k = 0; k < take; k++) arr[k] = list[k].Syllable;
                built[ch] = arr;
            }

            _charPinyins = built;
            _indexedEntries = _lexicon.TotalEntries;
            return built;
        }
    }

    private static IEnumerable<string> EnumeratePinyinKeys(string[][] pys, int maxKeys)
    {
        int emitted = 0;
        int len = pys.Length;
        if (len == 2)
        {
            for (int a = 0; a < pys[0].Length && emitted < maxKeys; a++)
                for (int b = 0; b < pys[1].Length && emitted < maxKeys; b++)
                {
                    emitted++;
                    yield return $"{pys[0][a]} {pys[1][b]}";
                }
        }
        else if (len == 3)
        {
            for (int a = 0; a < pys[0].Length && emitted < maxKeys; a++)
                for (int b = 0; b < pys[1].Length && emitted < maxKeys; b++)
                    for (int c = 0; c < pys[2].Length && emitted < maxKeys; c++)
                    {
                        emitted++;
                        yield return $"{pys[0][a]} {pys[1][b]} {pys[2][c]}";
                    }
        }
        else if (len == 4)
        {
            for (int a = 0; a < pys[0].Length && emitted < maxKeys; a++)
                for (int b = 0; b < pys[1].Length && emitted < maxKeys; b++)
                    for (int c = 0; c < pys[2].Length && emitted < maxKeys; c++)
                        for (int d = 0; d < pys[3].Length && emitted < maxKeys; d++)
                        {
                            emitted++;
                            yield return $"{pys[0][a]} {pys[1][b]} {pys[2][c]} {pys[3][d]}";
                        }
        }
    }

    private static IEnumerable<string> GetFuzzySyllables(string syllable)
    {
        foreach (var (a, b) in FuzzyInitials)
        {
            if (syllable.StartsWith(a, StringComparison.Ordinal))
            {
                string cand = b + syllable[a.Length..];
                if (PinyinTable.ValidSyllables.Contains(cand)) yield return cand;
            }
            else if (syllable.StartsWith(b, StringComparison.Ordinal) &&
                     !(b.Length == 1 && syllable.Length > 1 && syllable[1] == 'h'))
            {
                string cand = a + syllable[b.Length..];
                if (PinyinTable.ValidSyllables.Contains(cand)) yield return cand;
            }
        }
        foreach (var (a, b) in FuzzyFinals)
        {
            if (syllable.EndsWith(a, StringComparison.Ordinal))
            {
                string cand = syllable[..^a.Length] + b;
                if (PinyinTable.ValidSyllables.Contains(cand)) yield return cand;
            }
            else if (syllable.EndsWith(b, StringComparison.Ordinal))
            {
                string cand = syllable[..^b.Length] + a;
                if (PinyinTable.ValidSyllables.Contains(cand)) yield return cand;
            }
        }
    }

    private static int CountSameChars(string a, string b)
    {
        int same = 0;
        for (int i = 0; i < a.Length; i++)
            if (a[i] == b[i]) same++;
        return same;
    }

    private static bool IsCjk(char c) => c is >= '\u4E00' and <= '\u9FFF';
}
