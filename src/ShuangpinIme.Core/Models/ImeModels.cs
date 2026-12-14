using System.Text.Json.Serialization;

namespace ShuangpinIme.Core.Models;

public enum ZeroInitialMode
{
    FlypyStyle = 0, // 单字母双写(aa/oo/ee)，双字母直打(ai/an/er)，三字母首字+韵母(ah=ang, eg=eng)
    FixedO = 1      // 微软风格：O + 韵母键
}

public enum InputMode
{
    HybridShuangpinAndQuanpin = 0, // 双拼 + 全拼同时混合输入（类似搜狗）
    XiaoheYinXing = 1,             // 小鹤音形（双拼 + 鹤形辅助码，同时兼容双拼词组）
    ShuangpinOnly = 2,             // 纯双拼
    QuanpinOnly = 3,               // 只用全拼
    Wubi86 = 4,                    // 纯五笔86
    WubiAndPinyin = 5              // 五笔86 + 拼音混输
}

public enum ThemeMode
{
    FollowSystem = 0, // 跟随 Windows 系统深浅色
    Dark = 1,         // 深色模式
    Light = 2         // 浅色模式
}

public enum CornerStyle
{
    Compact = 0,      // 紧凑圆角
    Standard = 1,     // 标准圆角
    Rounded = 2       // 柔和圆润
}

public sealed class KeyMapping
{
    [JsonPropertyName("initial")]
    public string? Initial { get; set; }

    [JsonPropertyName("finals")]
    public string[] Finals { get; set; } = [];

    [JsonPropertyName("shapeHint")]
    public string? ShapeHint { get; set; }
}

public sealed class ShuangpinScheme
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("shortName")]
    public string ShortName { get; set; } = "";

    [JsonPropertyName("zeroInitialHint")]
    public string ZeroInitialHint { get; set; } = "";

    [JsonPropertyName("zeroInitialMode")]
    public ZeroInitialMode ZeroInitialMode { get; set; } = ZeroInitialMode.FlypyStyle;

    [JsonPropertyName("showSemicolonKey")]
    public bool ShowSemicolonKey { get; set; }

    [JsonPropertyName("supportsShapeAssist")]
    public bool SupportsShapeAssist { get; set; }

    [JsonPropertyName("keys")]
    public Dictionary<string, KeyMapping> Keys { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool IsBuiltIn { get; set; }

    [JsonIgnore]
    public string? SourcePath { get; set; }

    public KeyMapping? GetKey(string key)
    {
        if (Keys.TryGetValue(key, out var m)) return m;
        if (Keys.TryGetValue(key.ToUpperInvariant(), out m)) return m;
        if (Keys.TryGetValue(key.ToLowerInvariant(), out m)) return m;
        return null;
    }
}

public sealed class CandidateItem
{
    [JsonPropertyName("text")]
    public string Text { get; set; } = "";

    [JsonPropertyName("pinyin")]
    public string PinyinDisplay { get; set; } = "";

    [JsonPropertyName("shape")]
    public string? ShapeCode { get; set; }

    [JsonPropertyName("tag")]
    public string SourceTag { get; set; } = "";

    [JsonPropertyName("score")]
    public double Score { get; set; }

    [JsonPropertyName("consumed")]
    public int ConsumedLength { get; set; }
}

public sealed class ImeViewState
{
    [JsonPropertyName("rawInput")]
    public string RawInput { get; set; } = "";

    [JsonPropertyName("preedit")]
    public string PreeditDisplay { get; set; } = "";

    [JsonPropertyName("candidates")]
    public List<CandidateItem> Candidates { get; set; } = [];

    [JsonPropertyName("pageIndex")]
    public int PageIndex { get; set; }

    [JsonPropertyName("pageSize")]
    public int PageSize { get; set; } = 5;

    [JsonPropertyName("totalCandidates")]
    public int TotalCandidates { get; set; }

    [JsonPropertyName("totalPages")]
    public int TotalPages { get; set; }

    [JsonPropertyName("highlightIndex")]
    public int HighlightIndex { get; set; }

    [JsonPropertyName("isAssociation")]
    public bool IsAssociationMode { get; set; }

    [JsonPropertyName("isChinese")]
    public bool IsChineseMode { get; set; } = true;

    [JsonPropertyName("schemeName")]
    public string ActiveSchemeName { get; set; } = "";

    [JsonPropertyName("inputMode")]
    public InputMode InputMode { get; set; }

}

public sealed class LearnedSentence
{
    [JsonPropertyName("text")]
    public string Text { get; init; } = "";

    [JsonPropertyName("pinyin")]
    public string Pinyin { get; init; } = "";

    [JsonPropertyName("count")]
    public int Count { get; set; }
}

public sealed class UserDictEntry
{
    [JsonPropertyName("word")]
    public string Word { get; set; } = "";

    [JsonPropertyName("pinyin")]
    public string Pinyin { get; set; } = "";

    [JsonPropertyName("freq")]
    public int Frequency { get; set; } = 1;

    [JsonPropertyName("lastUsedUtc")]
    public long LastUsedUtc { get; set; }
}

public sealed class UserDictFile
{
    [JsonPropertyName("entries")]
    public List<UserDictEntry> Entries { get; set; } = [];

    [JsonPropertyName("bigrams")]
    public Dictionary<string, Dictionary<string, int>> Bigrams { get; set; } = new(StringComparer.Ordinal);

    [JsonPropertyName("trigrams")]
    public Dictionary<string, Dictionary<string, int>> Trigrams { get; set; } = new(StringComparer.Ordinal);

    [JsonPropertyName("sentences")]
    public List<LearnedSentence> Sentences { get; set; } = [];

    [JsonPropertyName("appWordFreqs")]
    public Dictionary<string, Dictionary<string, int>> AppWordFreqs { get; set; } = new(StringComparer.Ordinal);

    [JsonPropertyName("fuzzyCounts")]
    public Dictionary<string, int> FuzzyCounts { get; set; } = new(StringComparer.Ordinal);
}

public sealed class AppConfig
{
    [JsonPropertyName("activeSchemeId")]
    public string ActiveSchemeId { get; set; } = "xiaohe";

    [JsonPropertyName("inputMode")]
    public InputMode InputMode { get; set; } = InputMode.HybridShuangpinAndQuanpin;

    [JsonPropertyName("imeEnabled")]
    public bool ImeEnabled { get; set; } = true;

    [JsonPropertyName("voiceModifiers")]
    public uint VoiceModifiers { get; set; } = 3;

    [JsonPropertyName("voiceKey")]
    public uint VoiceKey { get; set; } = 'V';

    public int LenovoWebKeyMode { get; set; }
    public int VoiceSource { get; set; }
    public string VoiceDevice { get; set; } = "";
    public int VoiceTrigger { get; set; } = 2;
    public int VoiceHoldMs { get; set; } = 300;
    public int VoiceSeconds { get; set; }
    public bool VoiceSplit { get; set; } = true;
    public bool VoicePunctuation { get; set; } = true;
    public bool VoiceInsert { get; set; } = true;
    public bool VoiceOverlay { get; set; } = true;
    public bool VoiceCorrection { get; set; } = true;

    [JsonPropertyName("showHud")]
    public bool ShowHud { get; set; } = true;

    [JsonPropertyName("autoHideHudWhenIdle")]
    public bool AutoHideHudWhenIdle { get; set; } = true;

    [JsonPropertyName("showShapeHintsOnHud")]
    public bool ShowShapeHintsOnHud { get; set; } = false;

    [JsonPropertyName("windowX")]
    public int WindowX { get; set; } = -1;

    [JsonPropertyName("windowY")]
    public int WindowY { get; set; } = -1;

    [JsonPropertyName("opacity")]
    public byte Opacity { get; set; } = 232;

    [JsonPropertyName("clickThrough")]
    public bool ClickThrough { get; set; } = false;

    [JsonPropertyName("alwaysOnTop")]
    public bool AlwaysOnTop { get; set; } = true;

    [JsonPropertyName("liveHighlight")]
    public bool LiveHighlight { get; set; } = true;

    [JsonPropertyName("scalePercent")]
    public int ScalePercent { get; set; } = 100;

    [JsonPropertyName("pageSize")]
    public int PageSize { get; set; } = 5;

    [JsonPropertyName("autoUpdateDicts")]
    public bool AutoUpdateDicts { get; set; } = true;

    [JsonPropertyName("autoUpdateIntervalDays")]
    public int AutoUpdateIntervalDays { get; set; } = 7;

    [JsonPropertyName("lastDictUpdateUtc")]
    public long LastDictUpdateUtc { get; set; } = 0;

    [JsonPropertyName("autoStartInitialized")]
    public bool AutoStartInitialized { get; set; } = false;

    [JsonPropertyName("chinesePunctuation")]
    public bool ChinesePunctuation { get; set; } = true;

    [JsonPropertyName("fullWidthMode")]
    public bool FullWidthMode { get; set; } = false;

    [JsonPropertyName("traditionalChinese")]
    public bool TraditionalChinese { get; set; } = false;

    [JsonPropertyName("sentenceMemoryEnabled")]
    public bool SentenceMemoryEnabled { get; set; } = true;

    [JsonPropertyName("appHabitsEnabled")]
    public bool AppHabitsEnabled { get; set; } = true;

    [JsonPropertyName("adaptiveFuzzyEnabled")]
    public bool AdaptiveFuzzyEnabled { get; set; } = true;

    [JsonPropertyName("symbolCandidatesEnabled")]
    public bool SymbolCandidatesEnabled { get; set; } = true;

    [JsonPropertyName("fuzzyOverrides")]
    public Dictionary<string, bool> FuzzyOverrides { get; set; } = new(StringComparer.Ordinal);

    [JsonPropertyName("themeMode")]
    public ThemeMode ThemeMode { get; set; } = ThemeMode.FollowSystem;

    [JsonPropertyName("themePreset")]
    public string ThemePreset { get; set; } = "default";

    [JsonPropertyName("cornerStyle")]
    public CornerStyle CornerStyle { get; set; } = CornerStyle.Standard;

    [JsonPropertyName("candidateScalePercent")]
    public int CandidateScalePercent { get; set; } = 100;

    [JsonPropertyName("candidateOpacity")]
    public byte CandidateOpacity { get; set; } = 248;

    [JsonPropertyName("candidateBgColor")]
    public string? CandidateBgColor { get; set; }

    [JsonPropertyName("candidateTextColor")]
    public string? CandidateTextColor { get; set; }

    [JsonPropertyName("candidateAccentColor")]
    public string? CandidateAccentColor { get; set; }

    [JsonPropertyName("hudBgColor")]
    public string? HudBgColor { get; set; }

    [JsonPropertyName("hudKeyColor")]
    public string? HudKeyColor { get; set; }

    [JsonPropertyName("hudAccentColor")]
    public string? HudAccentColor { get; set; }
}

public sealed class AppReleaseManifest
{
    [JsonPropertyName("version")]
    public string Version { get; set; } = "";

    [JsonPropertyName("notes")]
    public string Notes { get; set; } = "";

    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = "";

    [JsonPropertyName("size")]
    public long Size { get; set; }
}

public sealed class GitHubReleaseInfo
{
    [JsonPropertyName("tag_name")]
    public string TagName { get; set; } = "";

    [JsonPropertyName("body")]
    public string Body { get; set; } = "";

    [JsonPropertyName("assets")]
    public List<GitHubReleaseAsset> Assets { get; set; } = [];
}

public sealed class GitHubReleaseAsset
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("digest")]
    public string? Digest { get; set; }

    [JsonPropertyName("size")]
    public long Size { get; set; }
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(ShuangpinScheme))]
[JsonSerializable(typeof(AppConfig))]
[JsonSerializable(typeof(ImeViewState))]
[JsonSerializable(typeof(UserDictFile))]
[JsonSerializable(typeof(AppReleaseManifest))]
[JsonSerializable(typeof(GitHubReleaseInfo))]
public partial class CoreJsonContext : JsonSerializerContext
{
}
