using ShuangpinIme.Core.Models;
using ShuangpinIme.Windows.Native;
using static ShuangpinIme.Windows.Native.GdiPlus;
using static ShuangpinIme.Windows.Native.Win32;

namespace ShuangpinIme.Windows.Rendering;

internal enum HudHitKind
{
    None,
    SelectScheme,
    SelectQuanpinOnly,
    SelectWubi86,
    OpenSettings,
    ImportRule,
    ToggleImeChinese,
    ToggleClickThrough,
    HideWindow,
    ResizeGrip
}

internal readonly struct HudHitRegion
{
    public readonly RectF Bounds;
    public readonly HudHitKind Kind;
    public readonly string? Payload;

    public HudHitRegion(RectF bounds, HudHitKind kind, string? payload = null)
    {
        Bounds = bounds; Kind = kind; Payload = payload;
    }

    public bool Contains(float x, float y) =>
        x >= Bounds.X && x <= Bounds.X + Bounds.Width &&
        y >= Bounds.Y && y <= Bounds.Y + Bounds.Height;
}

internal sealed unsafe class KeyboardRenderer : IDisposable
{
    public const int BaseLogicalWidth = 756;
    public const int BaseLogicalHeight = 282;

    private static readonly string[] Row0 = ["Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P"];
    private static readonly string[] Row1NoSemi = ["A", "S", "D", "F", "G", "H", "J", "K", "L"];
    private static readonly string[] Row1WithSemi = ["A", "S", "D", "F", "G", "H", "J", "K", "L", ";"];
    private static readonly string[] Row2 = ["Z", "X", "C", "V", "B", "N", "M"];

    private nint _fontFamilyUi;
    private nint _fontFamilyMono;
    private readonly List<HudHitRegion> _hitRegions = [];

    public IReadOnlyList<HudHitRegion> HitRegions => _hitRegions;

    public KeyboardRenderer()
    {
        if (GdipCreateFontFamilyFromName("Microsoft YaHei UI", 0, out _fontFamilyUi) != 0)
            GdipCreateFontFamilyFromName("Segoe UI", 0, out _fontFamilyUi);
        if (GdipCreateFontFamilyFromName("Segoe UI", 0, out _fontFamilyMono) != 0)
            _fontFamilyMono = _fontFamilyUi;
    }

    public (int width, int height) GetPixelSize(float scale) =>
        ((int)MathF.Round(BaseLogicalWidth * scale), (int)MathF.Round(BaseLogicalHeight * scale));

    public void RenderToLayeredWindow(
        nint hwnd,
        int windowX,
        int windowY,
        float scale,
        byte globalAlpha,
        ShuangpinScheme activeScheme,
        IReadOnlyList<ShuangpinScheme> allSchemes,
        IReadOnlySet<string> pressedKeys,
        bool clickThrough,
        bool liveHighlight,
        bool imeEnabled,
        bool isChineseMode,
        bool showShapeHints,
        InputMode inputMode,
        string? liveStatChip,
        HudTheme theme)
    {
        var (width, height) = GetPixelSize(scale);
        if (width <= 0 || height <= 0) return;

        nint screenDc = GetDC(0);
        nint memDc = CreateCompatibleDC(screenDc);
        var bmi = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)sizeof(BITMAPINFOHEADER),
                biWidth = width,
                biHeight = -height,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = BI_RGB
            }
        };

        nint hBitmap = CreateDIBSection(screenDc, bmi, DIB_RGB_COLORS, out _, 0, 0);
        nint oldBitmap = SelectObject(memDc, hBitmap);

        try
        {
            GdipCreateFromHDC(memDc, out nint g);
            try
            {
                GdipSetSmoothingMode(g, SmoothingModeAntiAlias);
                GdipSetTextRenderingHint(g, TextRenderingHintAntiAliasGridFit);
                GdipGraphicsClear(g, 0x00000000);
                DrawScene(g, width, height, scale, activeScheme, allSchemes, pressedKeys, clickThrough, liveHighlight, imeEnabled, isChineseMode, showShapeHints, inputMode, liveStatChip, theme);
            }
            finally
            {
                GdipDeleteGraphics(g);
            }

            var ptDst = new POINT { X = windowX, Y = windowY };
            var size = new SIZE { CX = width, CY = height };
            var ptSrc = new POINT { X = 0, Y = 0 };
            var blend = new BLENDFUNCTION
            {
                BlendOp = AC_SRC_OVER,
                SourceConstantAlpha = globalAlpha,
                AlphaFormat = AC_SRC_ALPHA
            };
            UpdateLayeredWindow(hwnd, screenDc, &ptDst, &size, memDc, &ptSrc, 0, &blend, ULW_ALPHA);
        }
        finally
        {
            SelectObject(memDc, oldBitmap);
            DeleteObject(hBitmap);
            DeleteDC(memDc);
            ReleaseDC(0, screenDc);
        }
    }

    private void DrawScene(
        nint g, int width, int height, float s,
        ShuangpinScheme activeScheme,
        IReadOnlyList<ShuangpinScheme> allSchemes,
        IReadOnlySet<string> pressedKeys,
        bool clickThrough, bool liveHighlight,
        bool imeEnabled, bool isChineseMode, bool showShapeHints, InputMode inputMode, string? liveStatChip,
        HudTheme theme)
    {
        bool isQuanpinOnly = inputMode == InputMode.QuanpinOnly;
        bool isWubiMode = inputMode is InputMode.Wubi86 or InputMode.WubiAndPinyin;
        _hitRegions.Clear();

        GdipCreateFont(_fontFamilyUi, 12.5f * s, FontStyleBold, UnitPixel, out nint fontTitle);
        GdipCreateFont(_fontFamilyUi, 11.0f * s, FontStyleRegular, UnitPixel, out nint fontPill);
        GdipCreateFont(_fontFamilyUi, 11.0f * s, FontStyleBold, UnitPixel, out nint fontPillBold);
        GdipCreateFont(_fontFamilyMono, 14.0f * s, FontStyleBold, UnitPixel, out nint fontKey);
        GdipCreateFont(_fontFamilyMono, 11.0f * s, FontStyleBold, UnitPixel, out nint fontInitial);
        GdipCreateFont(_fontFamilyMono, 11.8f * s, FontStyleBold, UnitPixel, out nint fontFinal);
        GdipCreateFont(_fontFamilyMono, 10.2f * s, FontStyleBold, UnitPixel, out nint fontFinalSmall);
        GdipCreateFont(_fontFamilyUi, 9.5f * s, FontStyleRegular, UnitPixel, out nint fontShape);
        GdipCreateFont(_fontFamilyUi, 10.3f * s, FontStyleRegular, UnitPixel, out nint fontFooter);

        try
        {
            float margin = 2f * s;
            float panelR = theme.CornerRadius * s;
            FillRoundedRect(g, theme.Bg, margin, margin, width - margin * 2, height - margin * 2, panelR);
            DrawRoundedRect(g, theme.InnerHighlight, 1f * s, margin + 1f * s, margin + 1f * s, width - margin * 2 - 2f * s, height - margin * 2 - 2f * s, MathF.Max(2f, panelR - 1f * s));
            DrawRoundedRect(g, theme.Border, 1.25f * s, margin, margin, width - margin * 2, height - margin * 2, panelR);

            float padX = 14f * s;
            float headerY = 10f * s;
            float pillH = 24f * s;

            // Left: Scheme pills + "全拼" + "五笔" pills
            float curX = padX;
            int maxPills = Math.Min(allSchemes.Count, 4);
            for (int i = 0; i < maxPills; i++)
            {
                var scheme = allSchemes[i];
                bool isActive = !isQuanpinOnly && !isWubiMode && scheme.Id.Equals(activeScheme.Id, StringComparison.OrdinalIgnoreCase);
                string label = string.IsNullOrWhiteSpace(scheme.ShortName) ? scheme.Name : scheme.ShortName;
                float pillW = MathF.Max(42f, label.Length * 13f + 12f) * s;

                var rect = new RectF(curX, headerY, pillW, pillH);
                uint bg = isActive ? theme.PillActiveBg : theme.PillIdleBg;
                uint border = isActive ? theme.PillActiveBorder : theme.PillIdleBorder;
                uint fg = isActive ? theme.PillActiveFg : theme.PillIdleFg;

                FillRoundedRect(g, bg, rect.X, rect.Y, rect.Width, rect.Height, 6f * s);
                DrawRoundedRect(g, border, 1f * s, rect.X, rect.Y, rect.Width, rect.Height, 6f * s);
                DrawText(g, label, isActive ? fontPillBold : fontPill, fg, rect, StringAlignmentCenter, StringAlignmentCenter);

                _hitRegions.Add(new HudHitRegion(rect, HudHitKind.SelectScheme, scheme.Id));
                curX += pillW + 4f * s;
            }

            // "全拼" pill
            var qpRect = new RectF(curX, headerY, 42f * s, pillH);
            FillRoundedRect(g, isQuanpinOnly ? theme.QuanpinActiveBg : theme.PillIdleBg, qpRect.X, qpRect.Y, qpRect.Width, qpRect.Height, 6f * s);
            DrawRoundedRect(g, isQuanpinOnly ? theme.QuanpinActiveBorder : theme.PillIdleBorder, 1f * s, qpRect.X, qpRect.Y, qpRect.Width, qpRect.Height, 6f * s);
            DrawText(g, "全拼", isQuanpinOnly ? fontPillBold : fontPill, isQuanpinOnly ? Argb(255, 255, 255, 255) : theme.PillIdleFg, qpRect, StringAlignmentCenter, StringAlignmentCenter);
            _hitRegions.Add(new HudHitRegion(qpRect, HudHitKind.SelectQuanpinOnly));
            curX += 46f * s;

            // "五笔" pill
            var wbRect = new RectF(curX, headerY, 42f * s, pillH);
            FillRoundedRect(g, isWubiMode ? theme.WubiActiveBg : theme.PillIdleBg, wbRect.X, wbRect.Y, wbRect.Width, wbRect.Height, 6f * s);
            DrawRoundedRect(g, isWubiMode ? theme.WubiActiveBorder : theme.PillIdleBorder, 1f * s, wbRect.X, wbRect.Y, wbRect.Width, wbRect.Height, 6f * s);
            DrawText(g, "五笔", isWubiMode ? fontPillBold : fontPill, isWubiMode ? Argb(255, 255, 255, 255) : theme.PillIdleFg, wbRect, StringAlignmentCenter, StringAlignmentCenter);
            _hitRegions.Add(new HudHitRegion(wbRect, HudHitKind.SelectWubi86));
            curX += 46f * s;

            // "设置" pill
            var setRect = new RectF(curX, headerY, 46f * s, pillH);
            FillRoundedRect(g, theme.SettingsBtnBg, setRect.X, setRect.Y, setRect.Width, setRect.Height, 6f * s);
            DrawRoundedRect(g, theme.SettingsBtnBorder, 1f * s, setRect.X, setRect.Y, setRect.Width, setRect.Height, 6f * s);
            DrawText(g, "设置", fontPill, theme.SettingsBtnFg, setRect, StringAlignmentCenter, StringAlignmentCenter);
            _hitRegions.Add(new HudHitRegion(setRect, HudHitKind.OpenSettings));

            // Right buttons: Close, Click-through, IME CN/EN pill
            float closeW = 24f * s;
            var closeRect = new RectF(width - padX - closeW, headerY, closeW, pillH);
            FillRoundedRect(g, theme.CloseBtnBg, closeRect.X, closeRect.Y, closeRect.Width, closeRect.Height, 6f * s);
            DrawText(g, "×", fontTitle, theme.CloseBtnFg, closeRect, StringAlignmentCenter, StringAlignmentCenter);
            _hitRegions.Add(new HudHitRegion(closeRect, HudHitKind.HideWindow));

            float ctW = 54f * s;
            var ctRect = new RectF(closeRect.X - ctW - 5f * s, headerY, ctW, pillH);
            uint ctBg = clickThrough ? theme.ClickThroughActiveBg : theme.ClickThroughIdleBg;
            uint ctFg = clickThrough ? theme.ClickThroughActiveFg : theme.ClickThroughIdleFg;
            FillRoundedRect(g, ctBg, ctRect.X, ctRect.Y, ctRect.Width, ctRect.Height, 6f * s);
            DrawText(g, clickThrough ? "穿透中" : "可拖动", fontPill, ctFg, ctRect, StringAlignmentCenter, StringAlignmentCenter);
            _hitRegions.Add(new HudHitRegion(ctRect, HudHitKind.ToggleClickThrough));

            float imeW = 72f * s;
            var imeRect = new RectF(ctRect.X - imeW - 5f * s, headerY, imeW, pillH);
            bool cnActive = imeEnabled && isChineseMode;
            uint imeBg = cnActive ? theme.ImeCnBg : theme.ImeOffBg;
            uint imeFg = cnActive ? theme.ImeCnFg : theme.ImeOffFg;
            FillRoundedRect(g, imeBg, imeRect.X, imeRect.Y, imeRect.Width, imeRect.Height, 6f * s);
            string imeLabel = !imeEnabled ? "输入:关" : (isChineseMode ? "输入:中" : "输入:英");
            DrawText(g, imeLabel, fontPillBold, imeFg, imeRect, StringAlignmentCenter, StringAlignmentCenter);
            _hitRegions.Add(new HudHitRegion(imeRect, HudHitKind.ToggleImeChinese));

            // Divider
            GdipCreatePen1(theme.Divider, 1f * s, UnitPixel, out nint divPen);
            float divY = headerY + pillH + 7f * s;
            GdipDrawLine(g, divPen, padX, divY, width - padX, divY);
            GdipDeletePen(divPen);

            // Keyboard rows
            float keyW = 65f * s;
            float keyH = 60f * s;
            float gapX = 6f * s;
            float gapY = 6f * s;
            float startY = divY + 8f * s;

            var row1 = activeScheme.ShowSemicolonKey ? Row1WithSemi : Row1NoSemi;
            float row0X = padX;
            float row1X = activeScheme.ShowSemicolonKey ? padX + 18f * s : padX + 26f * s;
            float row2X = padX + 60f * s;

            bool renderShape = showShapeHints || activeScheme.Id.Equals("xiaohe_yx", StringComparison.OrdinalIgnoreCase);
            DrawRow(g, Row0, row0X, startY, keyW, keyH, gapX, s, activeScheme, pressedKeys, liveHighlight, renderShape, isWubiMode, theme, fontKey, fontInitial, fontFinal, fontFinalSmall, fontShape);
            DrawRow(g, row1, row1X, startY + (keyH + gapY), keyW, keyH, gapX, s, activeScheme, pressedKeys, liveHighlight, renderShape, isWubiMode, theme, fontKey, fontInitial, fontFinal, fontFinalSmall, fontShape);
            DrawRow(g, Row2, row2X, startY + (keyH + gapY) * 2, keyW, keyH, gapX, s, activeScheme, pressedKeys, liveHighlight, renderShape, isWubiMode, theme, fontKey, fontInitial, fontFinal, fontFinalSmall, fontShape);

            // Footer bar
            float footerY = startY + (keyH + gapY) * 3 + 3f * s;
            float footerH = 22f * s;
            string zeroHint = isWubiMode
                ? "当前：五笔 86 字型模式（最多 4 码，Z 为万能学习键，可在「设置」切换五笔+拼音混输）"
                : (isQuanpinOnly
                    ? "当前：只用全拼模式（支持标准全拼整句与简拼，不触发双拼切分）"
                    : (string.IsNullOrWhiteSpace(activeScheme.ZeroInitialHint)
                        ? $"当前方案：{activeScheme.Name}"
                        : activeScheme.ZeroInitialHint));

            string rightFooter = string.IsNullOrEmpty(liveStatChip)
                ? "Shift 中英 · Ctrl+滚轮/拖右下角调大小"
                : liveStatChip;
            float rightReserve = clickThrough ? 240f * s : 256f * s;
            var footerLeft = new RectF(padX, footerY, width - padX * 2 - rightReserve, footerH);
            DrawText(g, zeroHint, fontFooter, theme.FooterLeft, footerLeft, StringAlignmentNear, StringAlignmentCenter);

            var footerRight = new RectF(width - padX - rightReserve + (clickThrough ? 0f : 4f * s), footerY, 236f * s, footerH);
            uint rightColor = string.IsNullOrEmpty(liveStatChip) ? theme.FooterRightIdle : theme.FooterRightStat;
            DrawText(g, rightFooter, fontFooter, rightColor, footerRight, StringAlignmentFar, StringAlignmentCenter);

            // Bottom-right drag-to-resize grip when interactive
            if (!clickThrough)
            {
                float gripSize = 18f * s;
                var gripRect = new RectF(width - gripSize - 3f * s, height - gripSize - 3f * s, gripSize, gripSize);
                GdipCreatePen1(theme.ResizeGrip, 1.4f * s, UnitPixel, out nint gripPen);
                float gx2 = width - 7f * s;
                float gy2 = height - 7f * s;
                GdipDrawLine(g, gripPen, gx2 - 9f * s, gy2, gx2, gy2 - 9f * s);
                GdipDrawLine(g, gripPen, gx2 - 5f * s, gy2, gx2, gy2 - 5f * s);
                GdipDeletePen(gripPen);
                _hitRegions.Add(new HudHitRegion(gripRect, HudHitKind.ResizeGrip));
            }
        }
        finally
        {
            GdipDeleteFont(fontTitle);
            GdipDeleteFont(fontPill);
            GdipDeleteFont(fontPillBold);
            GdipDeleteFont(fontKey);
            GdipDeleteFont(fontInitial);
            GdipDeleteFont(fontFinal);
            GdipDeleteFont(fontFinalSmall);
            GdipDeleteFont(fontShape);
            GdipDeleteFont(fontFooter);
        }
    }

    private static void DrawRow(
        nint g, string[] keys, float startX, float y, float keyW, float keyH, float gapX, float s,
        ShuangpinScheme scheme, IReadOnlySet<string> pressedKeys, bool liveHighlight, bool renderShape, bool isWubiMode,
        HudTheme theme,
        nint fontKey, nint fontInitial, nint fontFinal, nint fontFinalSmall, nint fontShape)
    {
        float keyR = theme.KeyCornerRadius * s;
        for (int i = 0; i < keys.Length; i++)
        {
            string keyLabel = keys[i];
            float x = startX + i * (keyW + gapX);
            var mapping = scheme.GetKey(keyLabel);
            bool isPressed = liveHighlight && pressedKeys.Contains(keyLabel);
            bool hasSpecialInitial = !isWubiMode && !string.IsNullOrWhiteSpace(mapping?.Initial);

            uint bgColor = isPressed ? theme.KeyPressedBg : (hasSpecialInitial ? theme.KeySpecialBg : theme.KeyBg);
            uint borderColor = isPressed ? theme.KeyPressedBorder : (hasSpecialInitial ? theme.KeySpecialBorder : theme.KeyBorder);
            float borderWidth = isPressed ? 1.8f * s : 1f * s;

            FillRoundedRect(g, bgColor, x, y, keyW, keyH, keyR);
            DrawRoundedRect(g, borderColor, borderWidth, x, y, keyW, keyH, keyR);

            // Top-left: Key letter
            var letterRect = new RectF(x + 6f * s, y + 3f * s, 24f * s, 19f * s);
            DrawText(g, keyLabel, fontKey, isPressed ? theme.KeyLetterPressed : theme.KeyLetter, letterRect, StringAlignmentNear, StringAlignmentNear);

            if (isWubiMode)
            {
                if (ShuangpinIme.Core.Schemes.SchemeCatalog.Wubi86KeyHints.TryGetValue(keyLabel, out var wbHint))
                {
                    int split = wbHint.Length > 4 ? 4 : wbHint.Length;
                    string line1 = wbHint[..split];
                    string line2 = wbHint.Length > split ? wbHint[split..] : "";
                    DrawText(g, line1, fontShape, theme.WubiLine1, new RectF(x + 3f * s, y + 23f * s, keyW - 6f * s, 15f * s), StringAlignmentCenter, StringAlignmentCenter);
                    if (!string.IsNullOrEmpty(line2))
                        DrawText(g, line2, fontShape, theme.WubiLine2, new RectF(x + 3f * s, y + 39f * s, keyW - 6f * s, 15f * s), StringAlignmentCenter, StringAlignmentCenter);
                }
                continue;
            }

            // Top-right: Special initial OR Xiaohe shape hint
            if (hasSpecialInitial)
            {
                var initRect = new RectF(x + keyW - 30f * s, y + 4f * s, 25f * s, 18f * s);
                DrawText(g, mapping!.Initial!, fontInitial, isPressed ? theme.KeyInitialPressed : theme.KeyInitial, initRect, StringAlignmentFar, StringAlignmentNear);
            }
            else if (renderShape && !string.IsNullOrWhiteSpace(mapping?.ShapeHint))
            {
                var shRect = new RectF(x + keyW - 36f * s, y + 4f * s, 31f * s, 16f * s);
                DrawText(g, mapping!.ShapeHint!, fontShape, theme.KeyShape, shRect, StringAlignmentFar, StringAlignmentNear);
            }

            // Finals
            if (mapping is { Finals.Length: > 0 })
            {
                var finals = mapping.Finals;
                if (finals.Length == 1)
                {
                    var fRect = new RectF(x + 3f * s, y + 24f * s, keyW - 6f * s, 28f * s);
                    DrawText(g, finals[0], fontFinal, isPressed ? theme.KeyFinalPressed1 : theme.KeyFinal1, fRect, StringAlignmentCenter, StringAlignmentCenter);
                }
                else
                {
                    var f1Rect = new RectF(x + 3f * s, y + 22f * s, keyW - 6f * s, 16f * s);
                    var f2Rect = new RectF(x + 3f * s, y + 38f * s, keyW - 6f * s, 16f * s);
                    nint useFont = (finals[0].Length > 3 || finals[1].Length > 3) ? fontFinalSmall : fontFinal;
                    DrawText(g, finals[0], useFont, isPressed ? theme.KeyFinalPressed1 : theme.KeyFinal1, f1Rect, StringAlignmentCenter, StringAlignmentCenter);
                    DrawText(g, finals[1], useFont, isPressed ? theme.KeyFinalPressed2 : theme.KeyFinal2, f2Rect, StringAlignmentCenter, StringAlignmentCenter);
                }
            }
        }
    }

    public void Dispose()
    {
        if (_fontFamilyMono != 0 && _fontFamilyMono != _fontFamilyUi)
            GdipDeleteFontFamily(_fontFamilyMono);
        if (_fontFamilyUi != 0)
            GdipDeleteFontFamily(_fontFamilyUi);
        _fontFamilyMono = 0;
        _fontFamilyUi = 0;
    }
}
