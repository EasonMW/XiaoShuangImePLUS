using ShuangpinIme.Core.Models;

namespace ShuangpinIme.Core.Pinyin;

public sealed record SyllableSegmentation(string[] Syllables, string? TrailingPartial, string? ShapeFilter, bool IsShuangpin)
{
    internal int FirstShuangpinSyllableLength { get; init; } = 2;
}

public static class PinyinTable
{
    public static readonly HashSet<string> ValidSyllables = new(StringComparer.Ordinal)
    {
        "a","ai","an","ang","ao",
        "ba","bai","ban","bang","bao","bei","ben","beng","bi","bian","biao","bie","bin","bing","bo","bu",
        "ca","cai","can","cang","cao","ce","cen","ceng","cha","chai","chan","chang","chao","che","chen","cheng","chi","chong","chou","chu","chua","chuai","chuan","chuang","chui","chun","chuo","ci","cong","cou","cu","cuan","cui","cun","cuo",
        "da","dai","dan","dang","dao","de","dei","den","deng","di","dia","dian","diao","die","ding","diu","dong","dou","du","duan","dui","dun","duo",
        "e","ei","en","eng","er",
        "fa","fan","fang","fei","fen","feng","fo","fou","fu",
        "ga","gai","gan","gang","gao","ge","gei","gen","geng","gong","gou","gu","gua","guai","guan","guang","gui","gun","guo",
        "ha","hai","han","hang","hao","he","hei","hen","heng","hong","hou","hu","hua","huai","huan","huang","hui","hun","huo",
        "ji","jia","jian","jiang","jiao","jie","jin","jing","jiong","jiu","ju","juan","jue","jun",
        "ka","kai","kan","kang","kao","ke","kei","ken","keng","kong","kou","ku","kua","kuai","kuan","kuang","kui","kun","kuo",
        "la","lai","lan","lang","lao","le","lei","leng","li","lia","lian","liang","liao","lie","lin","ling","liu","lo","long","lou","lu","luan","lue","lun","luo","lv","lve",
        "ma","mai","man","mang","mao","me","mei","men","meng","mi","mian","miao","mie","min","ming","miu","mo","mou","mu",
        "na","nai","nan","nang","nao","ne","nei","nen","neng","ni","nian","niang","niao","nie","nin","ning","niu","nong","nou","nu","nuan","nue","nuo","nv","nve",
        "o","ou",
        "pa","pai","pan","pang","pao","pei","pen","peng","pi","pian","piao","pie","pin","ping","po","pou","pu",
        "qi","qia","qian","qiang","qiao","qie","qin","qing","qiong","qiu","qu","quan","que","qun",
        "ran","rang","rao","re","ren","reng","ri","rong","rou","ru","rua","ruan","rui","run","ruo",
        "sa","sai","san","sang","sao","se","sen","seng","sha","shai","shan","shang","shao","she","shei","shen","sheng","shi","shou","shu","shua","shuai","shuan","shuang","shui","shun","shuo","si","song","sou","su","suan","sui","sun","suo",
        "ta","tai","tan","tang","tao","te","tei","teng","ti","tian","tiao","tie","ting","tong","tou","tu","tuan","tui","tun","tuo",
        "wa","wai","wan","wang","wei","wen","weng","wo","wu",
        "xi","xia","xian","xiang","xiao","xie","xin","xing","xiong","xiu","xu","xuan","xue","xun",
        "ya","yan","yang","yao","ye","yi","yin","ying","yo","yong","you","yu","yuan","yue","yun",
        "za","zai","zan","zang","zao","ze","zei","zen","zeng","zha","zhai","zhan","zhang","zhao","zhe","zhei","zhen","zheng","zhi","zhong","zhou","zhu","zhua","zhuai","zhuan","zhuang","zhui","zhun","zhuo","zi","zong","zou","zu","zuan","zui","zun","zuo"
    };

    public static readonly HashSet<string> ValidPrefixes;

    private static readonly HashSet<string> ZeroInitialSyllables = new(StringComparer.Ordinal)
    {
        "a","ai","an","ang","ao","e","ei","en","eng","er","o","ou"
    };

    static PinyinTable()
    {
        ValidPrefixes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var syl in ValidSyllables)
        {
            for (int len = 1; len <= syl.Length; len++)
                ValidPrefixes.Add(syl[..len]);
        }
    }

    public static string NormalizeFinal(string f) =>
        f.Replace("ü", "v", StringComparison.Ordinal).ToLowerInvariant();

    /// <summary>
    /// Decodes a 2-character Shuangpin key pair into all valid full-pinyin syllables for the given scheme.
    /// </summary>
    public static List<string> DecodeShuangpinPair(ShuangpinScheme scheme, string pair)
    {
        var results = new List<string>(2);
        if (pair.Length != 2) return results;

        string k1 = pair[0].ToString().ToUpperInvariant();
        string k2 = pair[1].ToString().ToUpperInvariant();
        string lower = pair.ToLowerInvariant();

        // 1. Handle zero-initial rules
        if (scheme.ZeroInitialMode == ZeroInitialMode.FixedO)
        {
            if (k1 == "O")
            {
                var m2 = scheme.GetKey(k2);
                if (m2 is not null)
                {
                    foreach (var rawFinal in m2.Finals)
                    {
                        var f = NormalizeFinal(rawFinal);
                        if (ZeroInitialSyllables.Contains(f) && !results.Contains(f))
                            results.Add(f);
                    }
                }
            }
        }
        else // Flypy / Ziranma style
        {
            // Direct 2-letter zero-initial syllables: ai, an, ao, ei, en, er, ou
            if (ZeroInitialSyllables.Contains(lower))
                results.Add(lower);

            // Single-letter doubled: aa -> a, oo -> o, ee -> e
            if (lower[0] == lower[1] && (lower[0] == 'a' || lower[0] == 'o' || lower[0] == 'e'))
            {
                string single = lower[0].ToString();
                if (!results.Contains(single)) results.Add(single);
            }

            // 3-letter zero-initial: first letter + final key (e.g. ah -> ang, eg -> eng)
            if (lower[0] == 'a' || lower[0] == 'e' || lower[0] == 'o')
            {
                var m2 = scheme.GetKey(k2);
                if (m2 is not null)
                {
                    foreach (var rawFinal in m2.Finals)
                    {
                        var f = NormalizeFinal(rawFinal);
                        if (f.Length >= 3 && f[0] == lower[0] && ZeroInitialSyllables.Contains(f) && !results.Contains(f))
                            results.Add(f);
                    }
                }
            }
        }

        // 2. Standard initial + final
        var m1 = scheme.GetKey(k1);
        var mFinal = scheme.GetKey(k2);
        if (mFinal is not null)
        {
            string initial = !string.IsNullOrWhiteSpace(m1?.Initial)
                ? m1.Initial.ToLowerInvariant()
                : k1.ToLowerInvariant();

            if (initial is not ("a" or "e" or "o" or ";"))
            {
                foreach (var rawFinal in mFinal.Finals)
                {
                    var f = NormalizeFinal(rawFinal);
                    string candidate = initial + f;

                    // Handle j/q/x/y + v/ve -> ju/jue etc.
                    if ((initial is "j" or "q" or "x" or "y") && f.StartsWith('v'))
                    {
                        string uForm = initial + "u" + f[1..];
                        if (ValidSyllables.Contains(uForm) && !results.Contains(uForm))
                            results.Add(uForm);
                    }

                    if (ValidSyllables.Contains(candidate) && !results.Contains(candidate))
                        results.Add(candidate);
                }
            }
        }

        return results;
    }

    /// <summary>
    /// Segments a raw string strictly as Shuangpin (pairs of 2 chars, with optional trailing single initial).
    /// Returns top syllable sequences (capped to avoid combinatorial explosion).
    /// </summary>
    public static List<SyllableSegmentation> SegmentShuangpin(ShuangpinScheme scheme, string rawInput, bool allowShapeAssist)
    {
        var results = new List<SyllableSegmentation>();
        if (string.IsNullOrEmpty(rawInput)) return results;

        string input = rawInput.ToLowerInvariant();

        // 兼容小鹤的「欧姆」简码 zmu，常规编码仍按双键切分。
        if (input == "zmu" && scheme.IsBuiltIn && scheme.Id is "xiaohe" or "xiaohe_yx")
        {
            results.Add(new SyllableSegmentation(["ou", "mu"], null, null, IsShuangpin: true)
            {
                FirstShuangpinSyllableLength = 1
            });
        }

        // Special case: 3 or 4 chars in Xiaohe YinXing / Shape Assist mode -> 2-char Shuangpin + 1..2-char shape filter!
        if (allowShapeAssist && (input.Length == 3 || input.Length == 4))
        {
            var firstPair = DecodeShuangpinPair(scheme, input[..2]);
            string shape = input[2..];
            foreach (var syl in firstPair)
            {
                results.Add(new SyllableSegmentation([syl], null, shape, IsShuangpin: true));
            }
        }

        // Normal Shuangpin pair segmentation
        int pairCount = input.Length / 2;
        string? trailing = (input.Length % 2 == 1) ? input[^1].ToString() : null;

        // Build Cartesian product of decoded pairs (usually 1 option per pair)
        var paths = new List<List<string>> { new() };
        bool allValid = true;

        for (int i = 0; i < pairCount; i++)
        {
            var pair = input.Substring(i * 2, 2);
            var options = DecodeShuangpinPair(scheme, pair);
            if (options.Count == 0)
            {
                allValid = false;
                break;
            }

            var nextPaths = new List<List<string>>();
            foreach (var path in paths)
            {
                foreach (var opt in options)
                {
                    var clone = new List<string>(path) { opt };
                    nextPaths.Add(clone);
                    if (nextPaths.Count >= 16) break;
                }
                if (nextPaths.Count >= 16) break;
            }
            paths = nextPaths;
        }

        if (allValid && (pairCount > 0 || trailing is not null))
        {
            // Expand single trailing letter if it's a special initial (u->sh, i->ch, v->zh)
            string? resolvedTrailing = trailing;
            if (trailing is not null)
            {
                var tm = scheme.GetKey(trailing);
                if (!string.IsNullOrWhiteSpace(tm?.Initial))
                    resolvedTrailing = tm.Initial.ToLowerInvariant();
            }

            foreach (var p in paths)
            {
                results.Add(new SyllableSegmentation(p.ToArray(), resolvedTrailing, null, IsShuangpin: true));
            }
        }

        return results;
    }

    /// <summary>
    /// Segments a raw string as Full Pinyin (全拼) using DP/Beam search, preferring fewer/longer valid syllables.
    /// Also supports trailing partial syllable and 简拼 initials.
    /// </summary>
    public static List<SyllableSegmentation> SegmentFullPinyin(string rawInput, int maxResults = 6)
    {
        var results = new List<SyllableSegmentation>();
        if (string.IsNullOrEmpty(rawInput) || rawInput.Contains(';')) return results;

        string input = rawInput.ToLowerInvariant();
        int n = input.Length;

        // Beam search over positions 0..n
        // State: (pos, syllables, penalty)
        var dp = new List<(List<string> Syls, int Penalty)>[n + 1];
        for (int i = 0; i <= n; i++) dp[i] = [];
        dp[0].Add(([], 0));

        for (int i = 0; i < n; i++)
        {
            if (dp[i].Count == 0) continue;
            // Keep top beam states at position i
            if (dp[i].Count > 8)
            {
                dp[i].Sort((a, b) => a.Penalty.CompareTo(b.Penalty));
                dp[i].RemoveRange(8, dp[i].Count - 8);
            }

            if (input[i] == '\'')
            {
                if (i > 0) dp[i + 1].AddRange(dp[i]);
                continue;
            }

            foreach (var (syls, pen) in dp[i])
            {
                int maxLen = Math.Min(6, n - i);
                bool matchedFull = false;
                for (int len = maxLen; len >= 1; len--)
                {
                    string sub = input.Substring(i, len);
                    if (ValidSyllables.Contains(sub))
                    {
                        matchedFull = true;
                        // Prefer longer syllables (lower penalty for longer match)
                        int stepPen = 10 - len;
                        var next = new List<string>(syls) { sub };
                        dp[i + len].Add((next, pen + stepPen));
                    }
                }

                // Allow 2-letter zh/ch/sh initial abbreviation (e.g. "shm" -> ["sh","m"] -> 什么, "zhg" -> ["zh","g"] -> 中国)
                if (i + 2 <= n)
                {
                    string two = input.Substring(i, 2);
                    if (two is "zh" or "ch" or "sh")
                    {
                        var next2 = new List<string>(syls) { two };
                        dp[i + 2].Add((next2, pen + 12));
                    }
                }

                // Allow 1-letter initial abbreviation (简拼) even if a full syllable also matched (e.g. "wxhn", "nzmle", "wmjttqbc")
                if (ValidPrefixes.Contains(input.Substring(i, 1)))
                {
                    int initPen = matchedFull ? 18 : 14;
                    var next = new List<string>(syls) { input.Substring(i, 1) };
                    dp[i + 1].Add((next, pen + initPen));
                }
            }
        }

        if (dp[n].Count > 0)
        {
            dp[n].Sort((a, b) => a.Penalty.CompareTo(b.Penalty));
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (syls, _) in dp[n])
            {
                string key = string.Join('\'', syls);
                if (!seen.Add(key)) continue;

                // If every token is a valid full syllable OR a 1-2 letter initial (简拼 like "shm", "zhg", "zg")
                bool allFullOrInitial = syls.All(s => ValidSyllables.Contains(s) || s.Length == 1 || s is "zh" or "ch" or "sh");
                bool lastIsFull = ValidSyllables.Contains(syls[^1]);
                if (lastIsFull)
                {
                    results.Add(new SyllableSegmentation(syls.ToArray(), null, null, IsShuangpin: false));
                }
                else
                {
                    // Emit partial-trailing form (e.g. "shen'm" -> ["shen"] + "m")
                    results.Add(new SyllableSegmentation(syls.Take(syls.Count - 1).ToArray(), syls[^1], null, IsShuangpin: false));
                    // Also emit pure-initials form when 2+ tokens (e.g. "shm" -> ["sh","m"], "zg" -> ["z","g"])
                    if (allFullOrInitial && syls.Count >= 2)
                        results.Add(new SyllableSegmentation(syls.ToArray(), null, null, IsShuangpin: false));
                }

                if (results.Count >= maxResults) break;
            }
        }

        // Also check partial trailing prefix (e.g. "zhonggu" -> ["zhong", "gu"] already full, "zhongg" -> ["zhong"] + "g")
        if (results.Count == 0)
        {
            for (int cut = n - 1; cut >= 0; cut--)
            {
                if (dp[cut].Count == 0) continue;
                string rem = input[cut..];
                if (ValidPrefixes.Contains(rem))
                {
                    dp[cut].Sort((a, b) => a.Penalty.CompareTo(b.Penalty));
                    results.Add(new SyllableSegmentation(dp[cut][0].Syls.ToArray(), rem, null, IsShuangpin: false));
                    break;
                }
            }
        }

        return results;
    }
}
