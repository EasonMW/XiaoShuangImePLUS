using System.Text;

namespace ShuangpinIme.Core.Text;

/// <summary>Clean recognition artifacts before joining speech segments or showing the preview.</summary>
public static class DictationText
{
    private const string Stops = "。！？!?，,、：:；;．…｡";

    private static bool Hidden(char c) => char.IsControl(c) ||
        char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format;

    public static bool StartsWithStop(string text)
    {
        foreach (char c in text)
            if (!Hidden(c) && !char.IsWhiteSpace(c)) return Stops.Contains(c);
        return false;
    }

    public static string RecoverStart(string original, string retry)
    {
        string first = CleanSegment(original), second = CleanSegment(retry);
        string tail = first.TrimEnd('。','，','！','？');
        if (tail.Length < 2 || StartsWithStop(retry)) return first;
        int prefix = second.TrimEnd('。','，','！','？').Length - tail.Length;
        if (prefix is < 1 or > 2 || !second.AsSpan(prefix).StartsWith(tail)) return first;
        for (int i = 0; i < prefix; i++)
            if (second[i] is < '一' or > '鿿') return first;
        return second[..prefix] + first;
    }

    public static string CleanSegment(string raw)
    {
        string s = raw.Trim();
        int start = 0;
        while (start < s.Length)
        {
            char c = s[start];
            if (c == '.' && start + 1 < s.Length && char.IsAsciiLetterOrDigit(s[start + 1])) break;
            if (!(char.IsWhiteSpace(c) || Hidden(c) || c == '.' || Stops.Contains(c))) break;
            start++;
        }
        if (start == s.Length) return "";
        var output = new StringBuilder(s.Length);
        for (int i = start; i < s.Length; i++)
        {
            char c = s[i];
            if (Stops.Contains(c))
            {
                int j = output.Length;
                while (j > 0 && (char.IsWhiteSpace(output[j-1]) || Hidden(output[j-1]))) j--;
                if (j > 0 && Stops.Contains(output[j-1])) output.Length = j;
            }
            if (output.Length > 0 && Stops.Contains(c) && Stops.Contains(output[^1]))
            {
                char prev = output[^1];
                if (prev == c && c != '…' || "，,".Contains(prev) && "，,".Contains(c)) continue;
                if ("，、；。".Contains(prev) && "。？！".Contains(c)) { output[^1] = c; continue; }
                if ("。！？".Contains(prev) && "。，、".Contains(c)) continue;
            }
            output.Append(c);
        }
        return output.ToString();
    }

    public static string Format(string text, bool punctuation, VoiceCorrectionTable? corrections = null)
    {
        string s = CleanSegment(text);
        if (s.Length == 0) return "";
        if (corrections is { RuleCount: > 0 })
            s = CleanSegment(corrections.Apply(s));
        if (s.Length == 0) return "";
        if (!punctuation)
        {
            var plain = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                bool betweenAscii = i > 0 && i + 1 < s.Length &&
                    char.IsAsciiLetterOrDigit(s[i-1]) && char.IsAsciiLetterOrDigit(s[i+1]);
                if ("。？！，、；：…．".Contains(c)) continue;
                if (c is '.' or ',' or '?' or '!' or ';' or ':' &&
                    !betweenAscii && !(c == ':' && s.AsSpan(i).StartsWith("://")) &&
                    !(c == '.' && i+1 < s.Length && char.IsAsciiLetterOrDigit(s[i+1]))) continue;
                plain.Append(c);
            }
            return plain.ToString().Trim();
        }

        // Keep short chat phrases natural. Do not turn every brief utterance into a sentence.
        s = s.TrimEnd('，', ',', '、');
        if (s.Length <= 11 && s.EndsWith('。') && s.AsSpan(0, s.Length-1).IndexOfAny("，。！？；：") < 0)
            return s[..^1].TrimEnd();
        return s;
    }
}

public sealed record VoiceCorrectionEntry(string[] Sources, string Target)
{
    public string DisplayLine => $"{string.Join(" / ", Sources)}  →  {Target}";
    public string FileLine => $"{string.Join("/", Sources)}={Target}";
}

/// <summary>
/// User-defined voice recognition correction / fuzzy alias table.
/// Supports multiple wrong variants per line: "小霜/小爽=小双" or "gbt -> GPT".
/// Applies single-pass longest-match replacement so rules never cascade or loop.
/// </summary>
public sealed class VoiceCorrectionTable
{
    public static readonly VoiceCorrectionTable Empty = new([], []);

    public const string DefaultTemplate = """
        # 小双输入法 PLUS · 语音纠错/模糊对应词表
        # 每行一条规则，格式：易错词=正确词（也支持 -> 或 →）
        # 一行可用 / 或 、 分隔多个易错词，映射到同一个正确词
        # 保存后自动生效，无需重启输入法
        #
        # 示例（去掉行首 # 即可生效）：
        # 小霜/小爽=小双
        # gbt=GPT
        # 安卓端/安桌=安卓
        """;

    public const string SampleRules = """
        小霜/小爽=小双
        gbt=GPT
        微新/威信=微信
        """;

    private readonly record struct FlatRule(string Source, string Target, bool AsciiWord);

    private readonly IReadOnlyList<VoiceCorrectionEntry> _entries;
    private readonly FlatRule[] _rules;

    private VoiceCorrectionTable(IReadOnlyList<VoiceCorrectionEntry> entries, FlatRule[] rules)
    {
        _entries = entries;
        _rules = rules;
    }

    public IReadOnlyList<VoiceCorrectionEntry> Entries => _entries;
    public int EntryCount => _entries.Count;
    public int RuleCount => _rules.Length;

    public static VoiceCorrectionTable Parse(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) return Empty;

        var entries = new List<VoiceCorrectionEntry>();
        var flat = new Dictionary<string, (string Source, string Target, bool AsciiWord)>(StringComparer.OrdinalIgnoreCase);

        using var reader = new StringReader(content);
        string? rawLine;
        while ((rawLine = reader.ReadLine()) != null)
        {
            if (!TryParseLine(rawLine, out var entry)) continue;
            entries.Add(entry);
            foreach (string src in entry.Sources)
            {
                bool asciiWord = IsPureAsciiWord(src);
                flat[src] = (src, entry.Target, asciiWord);
            }
        }

        if (flat.Count == 0) return Empty;

        var ordered = flat.Values
            .OrderByDescending(r => r.Source.Length)
            .ThenBy(r => r.Source, StringComparer.Ordinal)
            .Select(r => new FlatRule(r.Source, r.Target, r.AsciiWord))
            .ToArray();

        return new VoiceCorrectionTable(entries, ordered);
    }

    public static bool TryParseLine(string? line, out VoiceCorrectionEntry entry)
    {
        entry = null!;
        if (string.IsNullOrWhiteSpace(line)) return false;
        string trimmed = line.Trim();
        if (trimmed.StartsWith('#') || trimmed.StartsWith("//", StringComparison.Ordinal)) return false;

        int sepIndex = -1;
        int sepLen = 0;
        if ((sepIndex = trimmed.IndexOf("->", StringComparison.Ordinal)) >= 0) sepLen = 2;
        else if ((sepIndex = trimmed.IndexOf('→')) >= 0) sepLen = 1;
        else if ((sepIndex = trimmed.IndexOf('=')) >= 0) sepLen = 1;
        else if ((sepIndex = trimmed.IndexOf('＝')) >= 0) sepLen = 1;

        if (sepIndex <= 0) return false;

        string left = trimmed[..sepIndex].Trim();
        string target = trimmed[(sepIndex + sepLen)..].Trim();
        if (left.Length == 0 || target.Length == 0) return false;

        var sources = left.Split(['/', '|', '、', ',', '，'], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0 && !string.Equals(s, target, StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (sources.Length == 0) return false;
        entry = new VoiceCorrectionEntry(sources, target);
        return true;
    }

    public static string Serialize(IEnumerable<VoiceCorrectionEntry> entries)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# 小双输入法 PLUS · 语音纠错/模糊对应词表");
        sb.AppendLine("# 格式：易错词1/易错词2=正确词（保存后自动生效）");
        foreach (var e in entries)
            sb.AppendLine(e.FileLine);
        return sb.ToString();
    }

    public string Apply(string text)
    {
        if (string.IsNullOrEmpty(text) || _rules.Length == 0) return text;

        var sb = new StringBuilder(text.Length);
        int i = 0;
        while (i < text.Length)
        {
            bool matched = false;
            var remaining = text.AsSpan(i);
            foreach (var rule in _rules)
            {
                if (rule.Source.Length > remaining.Length) continue;
                var comparison = rule.AsciiWord || ContainsAsciiLetter(rule.Source)
                    ? StringComparison.OrdinalIgnoreCase
                    : StringComparison.Ordinal;
                if (!remaining.StartsWith(rule.Source.AsSpan(), comparison)) continue;

                // Pure ASCII word rules require ASCII-letter boundaries so "ai" does not corrupt "mail".
                if (rule.AsciiWord)
                {
                    if (i > 0 && char.IsAsciiLetter(text[i - 1])) continue;
                    int end = i + rule.Source.Length;
                    if (end < text.Length && char.IsAsciiLetter(text[end])) continue;
                }

                sb.Append(rule.Target);
                i += rule.Source.Length;
                matched = true;
                break;
            }
            if (!matched)
            {
                sb.Append(text[i]);
                i++;
            }
        }
        return sb.ToString();
    }

    private static bool IsPureAsciiWord(string s)
    {
        bool hasLetter = false;
        foreach (char c in s)
        {
            if (char.IsAsciiLetter(c)) hasLetter = true;
            else if (!char.IsAsciiDigit(c)) return false;
        }
        return hasLetter;
    }

    private static bool ContainsAsciiLetter(string s)
    {
        foreach (char c in s)
            if (char.IsAsciiLetter(c)) return true;
        return false;
    }
}
