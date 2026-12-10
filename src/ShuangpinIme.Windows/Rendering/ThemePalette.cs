using System.Globalization;
using ShuangpinIme.Core.Models;
using ShuangpinIme.Windows.Native;
using static ShuangpinIme.Windows.Native.GdiPlus;

namespace ShuangpinIme.Windows.Rendering;

internal readonly record struct RgbColor(byte R, byte G, byte B)
{
    public uint ToArgb(byte a = 255) => Argb(a, R, G, B);
    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";
    public float Luminance => (0.299f * R + 0.587f * G + 0.114f * B) / 255f;
    public bool IsLight => Luminance > 0.56f;

    public RgbColor Blend(RgbColor target, float amount)
    {
        float t = Math.Clamp(amount, 0f, 1f);
        return new RgbColor(
            (byte)Math.Clamp(MathF.Round(R + (target.R - R) * t), 0, 255),
            (byte)Math.Clamp(MathF.Round(G + (target.G - G) * t), 0, 255),
            (byte)Math.Clamp(MathF.Round(B + (target.B - B) * t), 0, 255));
    }

    public RgbColor Lighten(float amount) => Blend(new RgbColor(255, 255, 255), amount);
    public RgbColor Darken(float amount) => Blend(new RgbColor(0, 0, 0), amount);
}

internal readonly record struct ThemePresetInfo(string Id, string Name, RgbColor Swatch);

internal sealed class CandidateTheme
{
    public bool IsLight { get; init; }
    public float CornerRadius { get; init; }
    public float ItemCornerRadius { get; init; }
    public RgbColor BaseBg { get; init; }
    public RgbColor BaseText { get; init; }
    public RgbColor BaseAccent { get; init; }

    public uint Bg { get; init; }
    public uint Border { get; init; }
    public uint InnerHighlight { get; init; }
    public uint Shadow { get; init; }
    public uint Divider { get; init; }

    public uint Preedit { get; init; }
    public uint PreeditAssoc { get; init; }
    public uint ModeBadge { get; init; }
    public uint PageText { get; init; }

    public uint PageBtnBg { get; init; }
    public uint PageBtnDisabledBg { get; init; }
    public uint PageBtnFg { get; init; }
    public uint PageBtnDisabledFg { get; init; }

    public uint HighlightBg { get; init; }
    public uint HighlightBorder { get; init; }
    public uint HighlightText { get; init; }
    public uint HighlightIndex { get; init; }
    public uint HighlightShape { get; init; }

    public uint CandText { get; init; }
    public uint CandIndex { get; init; }
    public uint CandShape { get; init; }
}

internal sealed class HudTheme
{
    public bool IsLight { get; init; }
    public float CornerRadius { get; init; }
    public float KeyCornerRadius { get; init; }
    public RgbColor BaseBg { get; init; }
    public RgbColor BaseKey { get; init; }
    public RgbColor BaseAccent { get; init; }

    public uint Bg { get; init; }
    public uint Border { get; init; }
    public uint InnerHighlight { get; init; }
    public uint Divider { get; init; }

    public uint KeyBg { get; init; }
    public uint KeySpecialBg { get; init; }
    public uint KeyPressedBg { get; init; }
    public uint KeyBorder { get; init; }
    public uint KeySpecialBorder { get; init; }
    public uint KeyPressedBorder { get; init; }

    public uint KeyLetter { get; init; }
    public uint KeyLetterPressed { get; init; }
    public uint KeyInitial { get; init; }
    public uint KeyInitialPressed { get; init; }
    public uint KeyFinal1 { get; init; }
    public uint KeyFinal2 { get; init; }
    public uint KeyFinalPressed1 { get; init; }
    public uint KeyFinalPressed2 { get; init; }
    public uint KeyShape { get; init; }
    public uint WubiLine1 { get; init; }
    public uint WubiLine2 { get; init; }

    public uint PillActiveBg { get; init; }
    public uint PillActiveBorder { get; init; }
    public uint PillActiveFg { get; init; }
    public uint PillIdleBg { get; init; }
    public uint PillIdleBorder { get; init; }
    public uint PillIdleFg { get; init; }

    public uint QuanpinActiveBg { get; init; }
    public uint QuanpinActiveBorder { get; init; }
    public uint WubiActiveBg { get; init; }
    public uint WubiActiveBorder { get; init; }

    public uint SettingsBtnBg { get; init; }
    public uint SettingsBtnBorder { get; init; }
    public uint SettingsBtnFg { get; init; }
    public uint CloseBtnBg { get; init; }
    public uint CloseBtnFg { get; init; }

    public uint ClickThroughActiveBg { get; init; }
    public uint ClickThroughActiveFg { get; init; }
    public uint ClickThroughIdleBg { get; init; }
    public uint ClickThroughIdleFg { get; init; }

    public uint ImeCnBg { get; init; }
    public uint ImeCnFg { get; init; }
    public uint ImeOffBg { get; init; }
    public uint ImeOffFg { get; init; }

    public uint FooterLeft { get; init; }
    public uint FooterRightIdle { get; init; }
    public uint FooterRightStat { get; init; }
    public uint ResizeGrip { get; init; }
}

internal sealed class SettingsTheme
{
    public bool IsLight { get; init; }
    public uint CanvasBg { get; init; }
    public uint SidebarBg { get; init; }
    public uint SidebarSep { get; init; }
    public uint OuterBorder { get; init; }
    public uint Accent { get; init; }
    public uint AccentBorder { get; init; }
    public uint AccentText { get; init; }

    public uint TabIdleBg { get; init; }
    public uint TabIdleFg { get; init; }

    public uint TextPrimary { get; init; }
    public uint TextSecondary { get; init; }
    public uint TextMuted { get; init; }
    public uint TextDisabled { get; init; }

    public uint CardBg { get; init; }
    public uint CardDisabledBg { get; init; }
    public uint CardBorder { get; init; }
    public uint CardActiveBg { get; init; }
    public uint CardActiveBorder { get; init; }
    public uint CardActiveSub { get; init; }

    public uint ChipBg { get; init; }
    public uint ChipActiveBg { get; init; }
    public uint ChipActiveBorder { get; init; }

    public uint ToggleOffTrack { get; init; }
    public uint ToggleDisabledTrack { get; init; }
    public uint ToggleOnTrack { get; init; }
    public uint ToggleKnob { get; init; }

    public uint SliderTrack { get; init; }
    public uint SliderFill { get; init; }
    public uint SliderThumb { get; init; }

    public uint CloseBg { get; init; }
    public uint CloseFg { get; init; }

    public uint ModalBackdrop { get; init; }
    public uint ModalBg { get; init; }
    public uint ModalSecondaryBtnBg { get; init; }
}

internal static class ThemeEngine
{
    public static readonly ThemePresetInfo[] Presets =
    [
        new("default", "经典蓝", new RgbColor(49, 122, 238)),
        new("system", "系统色", new RgbColor(0, 120, 212)),
        new("emerald", "翡翠绿", new RgbColor(16, 185, 129)),
        new("amber", "琥珀金", new RgbColor(234, 138, 22)),
        new("sakura", "樱花粉", new RgbColor(236, 72, 153)),
        new("violet", "星云紫", new RgbColor(139, 92, 246)),
    ];

    public static bool ResolveIsLight(ThemeMode mode) => mode switch
    {
        ThemeMode.Light => true,
        ThemeMode.Dark => false,
        _ => Win32.IsSystemLightTheme()
    };

    public static bool TryParseHex(string? hex, out RgbColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        string s = hex.Trim();
        if (s.StartsWith('#')) s = s[1..];
        if (s.Length != 6) return false;
        if (byte.TryParse(s[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) &&
            byte.TryParse(s[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) &&
            byte.TryParse(s[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
        {
            color = new RgbColor(r, g, b);
            return true;
        }
        return false;
    }

    public static RgbColor GetPresetAccent(string? presetId)
    {
        if (string.Equals(presetId, "system", StringComparison.OrdinalIgnoreCase))
        {
            if (Win32.GetSystemAccentColor() is { } sys)
                return new RgbColor(sys.R, sys.G, sys.B);
            return new RgbColor(0, 120, 212);
        }

        foreach (var p in Presets)
        {
            if (string.Equals(p.Id, presetId, StringComparison.OrdinalIgnoreCase))
                return p.Swatch;
        }
        return new RgbColor(49, 122, 238);
    }

    public static CandidateTheme ResolveCandidateTheme(AppConfig cfg)
    {
        bool sysLight = ResolveIsLight(cfg.ThemeMode);
        RgbColor presetAccent = GetPresetAccent(cfg.ThemePreset);

        RgbColor defaultBg = sysLight ? new RgbColor(250, 251, 254) : new RgbColor(22, 26, 38);
        RgbColor bg = TryParseHex(cfg.CandidateBgColor, out var customBg) ? customBg : defaultBg;
        bool isLight = bg.IsLight;

        RgbColor defaultText = isLight ? new RgbColor(24, 32, 48) : new RgbColor(238, 244, 255);
        RgbColor text = TryParseHex(cfg.CandidateTextColor, out var customText) ? customText : defaultText;
        RgbColor accent = TryParseHex(cfg.CandidateAccentColor, out var customAccent) ? customAccent : presetAccent;

        RgbColor hlText = accent.IsLight ? new RgbColor(18, 24, 38) : new RgbColor(255, 255, 255);
        RgbColor hlIdx = accent.IsLight ? new RgbColor(45, 55, 72) : accent.Lighten(0.75f);
        RgbColor hlShape = accent.IsLight ? new RgbColor(120, 53, 15) : new RgbColor(254, 240, 138);

        RgbColor preedit = isLight ? accent.Darken(0.18f) : accent.Lighten(0.45f);
        RgbColor secondary = isLight ? text.Blend(bg, 0.45f) : text.Blend(bg, 0.38f);
        RgbColor pageBtn = isLight ? bg.Darken(0.08f) : bg.Lighten(0.14f);
        RgbColor pageBtnDis = isLight ? bg.Darken(0.03f) : bg.Lighten(0.06f);

        float corner = cfg.CornerStyle switch
        {
            CornerStyle.Compact => 7f,
            CornerStyle.Rounded => 16f,
            _ => 11f
        };
        float itemCorner = cfg.CornerStyle switch
        {
            CornerStyle.Compact => 4.5f,
            CornerStyle.Rounded => 9f,
            _ => 6.5f
        };

        return new CandidateTheme
        {
            IsLight = isLight,
            CornerRadius = corner,
            ItemCornerRadius = itemCorner,
            BaseBg = bg,
            BaseText = text,
            BaseAccent = accent,

            Bg = bg.ToArgb(248),
            Border = isLight ? accent.Blend(new RgbColor(180, 192, 212), 0.45f).ToArgb(190) : accent.Lighten(0.25f).ToArgb(155),
            InnerHighlight = isLight ? Argb(220, 255, 255, 255) : Argb(32, 255, 255, 255),
            Shadow = isLight ? Argb(38, 15, 23, 42) : Argb(95, 0, 0, 0),
            Divider = isLight ? bg.Darken(0.12f).ToArgb(180) : bg.Lighten(0.32f).ToArgb(75),

            Preedit = preedit.ToArgb(255),
            PreeditAssoc = isLight ? Argb(255, 194, 108, 10) : Argb(255, 251, 191, 36),
            ModeBadge = secondary.ToArgb(215),
            PageText = secondary.ToArgb(230),

            PageBtnBg = pageBtn.ToArgb(220),
            PageBtnDisabledBg = pageBtnDis.ToArgb(140),
            PageBtnFg = text.ToArgb(240),
            PageBtnDisabledFg = secondary.ToArgb(115),

            HighlightBg = accent.ToArgb(245),
            HighlightBorder = accent.Lighten(0.35f).ToArgb(210),
            HighlightText = hlText.ToArgb(255),
            HighlightIndex = hlIdx.ToArgb(240),
            HighlightShape = hlShape.ToArgb(240),

            CandText = text.ToArgb(255),
            CandIndex = secondary.ToArgb(210),
            CandShape = isLight ? Argb(225, 180, 95, 12) : Argb(210, 251, 191, 36)
        };
    }

    public static HudTheme ResolveHudTheme(AppConfig cfg)
    {
        bool sysLight = ResolveIsLight(cfg.ThemeMode);
        RgbColor presetAccent = GetPresetAccent(cfg.ThemePreset);

        RgbColor defaultBg = sysLight ? new RgbColor(244, 247, 252) : new RgbColor(20, 24, 34);
        RgbColor bg = TryParseHex(cfg.HudBgColor, out var customBg) ? customBg : defaultBg;
        bool isLight = bg.IsLight;

        RgbColor defaultKey = isLight ? new RgbColor(255, 255, 255) : new RgbColor(33, 38, 52);
        RgbColor keyBg = TryParseHex(cfg.HudKeyColor, out var customKey) ? customKey : defaultKey;
        bool keyIsLight = keyBg.IsLight;

        RgbColor accent = TryParseHex(cfg.HudAccentColor, out var customAccent) ? customAccent : presetAccent;
        RgbColor onAccent = accent.IsLight ? new RgbColor(18, 24, 38) : new RgbColor(255, 255, 255);

        RgbColor specialKeyBg = keyIsLight ? keyBg.Blend(new RgbColor(254, 243, 199), 0.45f) : keyBg.Blend(new RgbColor(66, 52, 34), 0.35f);
        RgbColor keyText = keyIsLight ? new RgbColor(22, 30, 46) : new RgbColor(238, 244, 255);
        RgbColor final1 = keyIsLight ? accent.Darken(0.18f) : accent.Lighten(0.45f);
        RgbColor final2 = keyIsLight ? new RgbColor(13, 138, 102) : new RgbColor(148, 232, 190);
        RgbColor pillIdle = isLight ? bg.Darken(0.07f) : bg.Lighten(0.11f);
        RgbColor pillIdleFg = isLight ? new RgbColor(51, 65, 85) : new RgbColor(195, 208, 230);

        float corner = cfg.CornerStyle switch
        {
            CornerStyle.Compact => 8f,
            CornerStyle.Rounded => 18f,
            _ => 14f
        };
        float keyCorner = cfg.CornerStyle switch
        {
            CornerStyle.Compact => 5f,
            CornerStyle.Rounded => 11f,
            _ => 8f
        };

        return new HudTheme
        {
            IsLight = isLight,
            CornerRadius = corner,
            KeyCornerRadius = keyCorner,
            BaseBg = bg,
            BaseKey = keyBg,
            BaseAccent = accent,

            Bg = bg.ToArgb(244),
            Border = isLight ? bg.Darken(0.18f).ToArgb(215) : accent.Blend(new RgbColor(115, 138, 178), 0.55f).ToArgb(145),
            InnerHighlight = isLight ? Argb(210, 255, 255, 255) : Argb(28, 255, 255, 255),
            Divider = isLight ? bg.Darken(0.14f).ToArgb(170) : bg.Lighten(0.32f).ToArgb(75),

            KeyBg = keyBg.ToArgb(238),
            KeySpecialBg = specialKeyBg.ToArgb(240),
            KeyPressedBg = accent.ToArgb(248),
            KeyBorder = keyIsLight ? keyBg.Darken(0.16f).ToArgb(200) : keyBg.Lighten(0.28f).ToArgb(115),
            KeySpecialBorder = keyIsLight ? Argb(200, 217, 138, 24) : Argb(155, 238, 168, 62),
            KeyPressedBorder = accent.Lighten(0.45f).ToArgb(255),

            KeyLetter = keyText.ToArgb(255),
            KeyLetterPressed = onAccent.ToArgb(255),
            KeyInitial = keyIsLight ? Argb(255, 194, 102, 10) : Argb(255, 255, 188, 72),
            KeyInitialPressed = accent.IsLight ? Argb(255, 120, 53, 15) : Argb(255, 255, 232, 140),
            KeyFinal1 = final1.ToArgb(255),
            KeyFinal2 = final2.ToArgb(255),
            KeyFinalPressed1 = onAccent.ToArgb(255),
            KeyFinalPressed2 = accent.IsLight ? new RgbColor(15, 76, 58).ToArgb(255) : Argb(255, 225, 250, 235),
            KeyShape = keyIsLight ? Argb(225, 180, 95, 12) : Argb(205, 251, 191, 36),
            WubiLine1 = keyIsLight ? Argb(255, 5, 150, 105) : Argb(245, 110, 231, 183),
            WubiLine2 = keyIsLight ? Argb(255, 37, 99, 235) : Argb(225, 147, 197, 253),

            PillActiveBg = accent.ToArgb(245),
            PillActiveBorder = accent.Lighten(0.35f).ToArgb(230),
            PillActiveFg = onAccent.ToArgb(255),
            PillIdleBg = pillIdle.ToArgb(200),
            PillIdleBorder = isLight ? bg.Darken(0.16f).ToArgb(165) : bg.Lighten(0.25f).ToArgb(95),
            PillIdleFg = pillIdleFg.ToArgb(235),

            QuanpinActiveBg = Argb(245, 14, 165, 233),
            QuanpinActiveBorder = Argb(230, 186, 230, 253),
            WubiActiveBg = Argb(245, 16, 185, 129),
            WubiActiveBorder = Argb(230, 167, 243, 208),

            SettingsBtnBg = pillIdle.ToArgb(215),
            SettingsBtnBorder = accent.Blend(pillIdleFg, 0.5f).ToArgb(140),
            SettingsBtnFg = isLight ? new RgbColor(30, 41, 59).ToArgb(245) : Argb(245, 215, 228, 250),

            CloseBtnBg = isLight ? Argb(180, 254, 226, 226) : Argb(150, 68, 42, 48),
            CloseBtnFg = isLight ? Argb(240, 185, 28, 28) : Argb(235, 248, 175, 180),

            ClickThroughActiveBg = Argb(230, 217, 119, 6),
            ClickThroughActiveFg = Argb(255, 255, 248, 235),
            ClickThroughIdleBg = pillIdle.ToArgb(185),
            ClickThroughIdleFg = pillIdleFg.ToArgb(215),

            ImeCnBg = Argb(230, 16, 145, 96),
            ImeCnFg = Argb(255, 240, 255, 248),
            ImeOffBg = pillIdle.ToArgb(200),
            ImeOffFg = pillIdleFg.ToArgb(220),

            FooterLeft = isLight ? Argb(230, 120, 86, 28) : Argb(215, 215, 200, 165),
            FooterRightIdle = isLight ? Argb(190, 100, 116, 139) : Argb(165, 165, 180, 205),
            FooterRightStat = isLight ? Argb(255, 5, 150, 105) : Argb(240, 52, 211, 153),
            ResizeGrip = isLight ? Argb(160, 100, 116, 139) : Argb(135, 148, 163, 184)
        };
    }

    public static SettingsTheme ResolveSettingsTheme(AppConfig cfg)
    {
        bool isLight = ResolveIsLight(cfg.ThemeMode);
        RgbColor accent = GetPresetAccent(cfg.ThemePreset);
        RgbColor onAccent = accent.IsLight ? new RgbColor(18, 24, 38) : new RgbColor(255, 255, 255);

        if (isLight)
        {
            return new SettingsTheme
            {
                IsLight = true,
                CanvasBg = Argb(255, 245, 247, 251),
                SidebarBg = Argb(255, 236, 240, 248),
                SidebarSep = Argb(255, 214, 221, 234),
                OuterBorder = Argb(255, 198, 208, 224),
                Accent = accent.ToArgb(255),
                AccentBorder = accent.Darken(0.1f).ToArgb(230),
                AccentText = onAccent.ToArgb(255),

                TabIdleBg = Argb(120, 215, 223, 238),
                TabIdleFg = Argb(255, 51, 65, 85),

                TextPrimary = Argb(255, 15, 23, 42),
                TextSecondary = Argb(255, 71, 85, 105),
                TextMuted = Argb(255, 100, 116, 139),
                TextDisabled = Argb(255, 160, 174, 192),

                CardBg = Argb(255, 255, 255, 255),
                CardDisabledBg = Argb(255, 241, 245, 249),
                CardBorder = Argb(255, 218, 225, 238),
                CardActiveBg = accent.ToArgb(245),
                CardActiveBorder = accent.Darken(0.15f).ToArgb(255),
                CardActiveSub = onAccent.ToArgb(225),

                ChipBg = Argb(255, 232, 237, 246),
                ChipActiveBg = accent.Blend(new RgbColor(255, 255, 255), 0.82f).ToArgb(255),
                ChipActiveBorder = accent.ToArgb(200),

                ToggleOffTrack = Argb(255, 196, 205, 219),
                ToggleDisabledTrack = Argb(255, 218, 224, 234),
                ToggleOnTrack = Argb(255, 16, 185, 129),
                ToggleKnob = Argb(255, 255, 255, 255),

                SliderTrack = Argb(255, 214, 222, 235),
                SliderFill = accent.ToArgb(255),
                SliderThumb = Argb(255, 255, 255, 255),

                CloseBg = Argb(255, 254, 226, 226),
                CloseFg = Argb(255, 185, 28, 28),

                ModalBackdrop = Argb(120, 15, 23, 42),
                ModalBg = Argb(255, 255, 255, 255),
                ModalSecondaryBtnBg = Argb(255, 226, 232, 240)
            };
        }

        return new SettingsTheme
        {
            IsLight = false,
            CanvasBg = Argb(255, 19, 24, 36),
            SidebarBg = Argb(255, 25, 31, 46),
            SidebarSep = Argb(255, 42, 52, 74),
            OuterBorder = Argb(255, 52, 65, 92),
            Accent = accent.ToArgb(245),
            AccentBorder = accent.Lighten(0.35f).ToArgb(230),
            AccentText = onAccent.ToArgb(255),

            TabIdleBg = Argb(75, 42, 50, 72),
            TabIdleFg = Argb(225, 195, 208, 230),

            TextPrimary = Argb(255, 244, 248, 255),
            TextSecondary = Argb(255, 185, 198, 220),
            TextMuted = Argb(255, 148, 163, 184),
            TextDisabled = Argb(255, 100, 114, 136),

            CardBg = Argb(255, 28, 34, 49),
            CardDisabledBg = Argb(255, 24, 29, 42),
            CardBorder = Argb(255, 50, 62, 88),
            CardActiveBg = accent.ToArgb(235),
            CardActiveBorder = accent.Lighten(0.38f).ToArgb(240),
            CardActiveSub = onAccent.ToArgb(225),

            ChipBg = Argb(255, 34, 41, 58),
            ChipActiveBg = accent.Blend(new RgbColor(24, 32, 48), 0.72f).ToArgb(240),
            ChipActiveBorder = accent.Lighten(0.3f).ToArgb(200),

            ToggleOffTrack = Argb(210, 71, 85, 105),
            ToggleDisabledTrack = Argb(120, 60, 70, 88),
            ToggleOnTrack = Argb(255, 16, 185, 129),
            ToggleKnob = Argb(255, 255, 255, 255),

            SliderTrack = Argb(255, 46, 56, 78),
            SliderFill = accent.ToArgb(255),
            SliderThumb = Argb(255, 248, 250, 252),

            CloseBg = Argb(170, 64, 42, 48),
            CloseFg = Argb(245, 248, 180, 185),

            ModalBackdrop = Argb(175, 8, 11, 18),
            ModalBg = Argb(255, 26, 33, 49),
            ModalSecondaryBtnBg = Argb(255, 42, 51, 72)
        };
    }
}
