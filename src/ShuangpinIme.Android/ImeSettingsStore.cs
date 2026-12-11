using Android.Content;
using Android.Content.Res;
using ShuangpinIme.Core.Models;
using ShuangpinIme.Core.Schemes;

namespace ShuangpinIme.Android;

internal enum KeyboardHeightPreset
{
    Compact = 0,
    Standard = 1,
    Comfortable = 2
}

internal sealed class ImeSettingsSnapshot
{
    public string SchemeId { get; init; } = "xiaohe";
    public InputMode InputMode { get; init; } = InputMode.HybridShuangpinAndQuanpin;
    public ThemeMode ThemeMode { get; init; } = ThemeMode.FollowSystem;
    public bool ShowHints { get; init; }
    public bool KeyPopupPreview { get; init; } = true;
    public bool HapticFeedback { get; init; } = true;
    public bool SmartLearning { get; init; } = true;
    public KeyboardHeightPreset HeightPreset { get; init; } = KeyboardHeightPreset.Standard;

    public bool ResolveDark(Resources? resources) => ThemeMode switch
    {
        ThemeMode.Dark => true,
        ThemeMode.Light => false,
        _ => (resources?.Configuration?.UiMode & UiMode.NightMask) == UiMode.NightYes
    };

    public float BodyHeightDp => HeightPreset switch
    {
        KeyboardHeightPreset.Compact => 204f,
        KeyboardHeightPreset.Comfortable => 240f,
        _ => 222f
    };
}

internal static class ImeSettingsStore
{
    public const string PrefsName = "ime";
    public const string KeySchemeId = "scheme_id";
    public const string KeyInputMode = "mode";
    public const string KeyThemeMode = "theme_mode";
    public const string KeyLegacyDark = "dark";
    public const string KeyShowHints = "hints";
    public const string KeyPopupPreview = "key_popup";
    public const string KeyHapticFeedback = "haptic";
    public const string KeySmartLearning = "smart_learning";
    public const string KeyHeightPreset = "height_preset";
    public const string KeyLexiconEntries = "lexicon_entries";

    public static ISharedPreferences Open(Context context) =>
        context.GetSharedPreferences(PrefsName, FileCreationMode.Private)!;

    public static ImeSettingsSnapshot Load(Context context) => Load(Open(context));

    public static ImeSettingsSnapshot Load(ISharedPreferences prefs)
    {
        string schemeId = prefs.GetString(KeySchemeId, "xiaohe") ?? "xiaohe";
        var mode = (InputMode)prefs.GetInt(KeyInputMode, (int)InputMode.HybridShuangpinAndQuanpin);
        if (mode is not (InputMode.HybridShuangpinAndQuanpin or InputMode.ShuangpinOnly or InputMode.QuanpinOnly))
            mode = InputMode.HybridShuangpinAndQuanpin;

        ThemeMode theme;
        if (prefs.Contains(KeyThemeMode))
        {
            int rawTheme = prefs.GetInt(KeyThemeMode, (int)ThemeMode.FollowSystem);
            theme = rawTheme is >= 0 and <= 2 ? (ThemeMode)rawTheme : ThemeMode.FollowSystem;
        }
        else if (prefs.Contains(KeyLegacyDark))
        {
            theme = prefs.GetBoolean(KeyLegacyDark, false) ? ThemeMode.Dark : ThemeMode.Light;
        }
        else
        {
            theme = ThemeMode.FollowSystem;
        }

        int rawHeight = prefs.GetInt(KeyHeightPreset, (int)KeyboardHeightPreset.Standard);
        var height = rawHeight is >= 0 and <= 2 ? (KeyboardHeightPreset)rawHeight : KeyboardHeightPreset.Standard;

        return new ImeSettingsSnapshot
        {
            SchemeId = schemeId,
            InputMode = mode,
            ThemeMode = theme,
            ShowHints = prefs.GetBoolean(KeyShowHints, false),
            KeyPopupPreview = prefs.GetBoolean(KeyPopupPreview, true),
            HapticFeedback = prefs.GetBoolean(KeyHapticFeedback, true),
            SmartLearning = prefs.GetBoolean(KeySmartLearning, true),
            HeightPreset = height
        };
    }

    public static List<ShuangpinScheme> GetSelectableSchemes() =>
        SchemeCatalog.GetBuiltIns()
            .Where(s => !s.Id.Equals("xiaohe_yx", StringComparison.OrdinalIgnoreCase))
            .ToList();

    public static ShuangpinScheme ResolveScheme(string schemeId)
    {
        foreach (ShuangpinScheme scheme in GetSelectableSchemes())
        {
            if (scheme.Id.Equals(schemeId, StringComparison.OrdinalIgnoreCase))
                return scheme;
        }
        return SchemeCatalog.CreateXiaohe();
    }

    public static string GetInputModeLabel(InputMode mode) => mode switch
    {
        InputMode.ShuangpinOnly => "纯双拼",
        InputMode.QuanpinOnly => "纯全拼",
        _ => "双拼 + 全拼混输"
    };

    public static string GetInputModeShortLabel(InputMode mode, ShuangpinScheme scheme) => mode switch
    {
        InputMode.ShuangpinOnly => $"{scheme.ShortName}·双拼",
        InputMode.QuanpinOnly => "全拼",
        _ => $"{scheme.ShortName}·混输"
    };

    public static string GetThemeLabel(ThemeMode mode) => mode switch
    {
        ThemeMode.Light => "浅色（经典白）",
        ThemeMode.Dark => "深色（暗夜灰）",
        _ => "跟随系统"
    };

    public static string GetHeightLabel(KeyboardHeightPreset preset) => preset switch
    {
        KeyboardHeightPreset.Compact => "紧凑",
        KeyboardHeightPreset.Comfortable => "舒适",
        _ => "标准"
    };

    public static void SaveSchemeId(ISharedPreferences prefs, string schemeId) =>
        prefs.Edit()!.PutString(KeySchemeId, schemeId)!.Apply();

    public static void SaveInputMode(ISharedPreferences prefs, InputMode mode) =>
        prefs.Edit()!.PutInt(KeyInputMode, (int)mode)!.Apply();

    public static void SaveThemeMode(ISharedPreferences prefs, ThemeMode mode) =>
        prefs.Edit()!.PutInt(KeyThemeMode, (int)mode)!.Remove(KeyLegacyDark)!.Apply();

    public static void SaveShowHints(ISharedPreferences prefs, bool value) =>
        prefs.Edit()!.PutBoolean(KeyShowHints, value)!.Apply();

    public static void SaveKeyPopupPreview(ISharedPreferences prefs, bool value) =>
        prefs.Edit()!.PutBoolean(KeyPopupPreview, value)!.Apply();

    public static void SaveHapticFeedback(ISharedPreferences prefs, bool value) =>
        prefs.Edit()!.PutBoolean(KeyHapticFeedback, value)!.Apply();

    public static void SaveSmartLearning(ISharedPreferences prefs, bool value) =>
        prefs.Edit()!.PutBoolean(KeySmartLearning, value)!.Apply();

    public static void SaveHeightPreset(ISharedPreferences prefs, KeyboardHeightPreset preset) =>
        prefs.Edit()!.PutInt(KeyHeightPreset, (int)preset)!.Apply();
}
