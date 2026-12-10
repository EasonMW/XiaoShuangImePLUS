using ShuangpinIme.Core.Models;
using ShuangpinIme.Windows.Native;
using static ShuangpinIme.Windows.Native.GdiPlus;
using static ShuangpinIme.Windows.Native.Win32;

namespace ShuangpinIme.Windows.Rendering;

internal sealed unsafe class CandidateRenderer : IDisposable
{
    private nint _fontFamilyUi;
    private readonly List<(RectF Bounds, int Index)> _candidateHits = [];
    private RectF _prevPageHit;
    private RectF _nextPageHit;

    public IReadOnlyList<(RectF Bounds, int Index)> CandidateHits => _candidateHits;
    public RectF PrevPageHit => _prevPageHit;
    public RectF NextPageHit => _nextPageHit;

    public CandidateRenderer()
    {
        if (GdipCreateFontFamilyFromName("Microsoft YaHei UI", 0, out _fontFamilyUi) != 0)
            GdipCreateFontFamilyFromName("Segoe UI", 0, out _fontFamilyUi);
    }

    public (int width, int height) Measure(ImeViewState state, float s, bool showShape)
    {
        float itemsW = 28f;
        for (int i = 0; i < state.Candidates.Count; i++)
        {
            var c = state.Candidates[i];
            // Generous width estimate; exact GDI+ measurement is used during drawing
            float textW = EstimateTextWidth(c.Text, 16.0f) + 12f;
            float shapeW = (showShape && !string.IsNullOrEmpty(c.ShapeCode) && c.Text.Length == 1) ? 28f : 0f;
            float badgeW = c.SourceTag == "常用" ? 34f : 0f;
            itemsW += 24f + textW + shapeW + badgeW + 14f;
        }
        float preeditW = 155f + EstimateTextWidth(state.PreeditDisplay, 14.0f) + 16f;
        float logicalW = Math.Clamp(MathF.Max(itemsW, preeditW), 280f, 920f);
        const float logicalH = 76f;
        return ((int)MathF.Round(logicalW * s), (int)MathF.Round(logicalH * s));
    }

    private static float EstimateTextWidth(string text, float em)
    {
        float w = 0;
        foreach (char ch in text)
            w += ch > 127 ? em * 1.15f : em * 0.68f;
        return w;
    }

    public void RenderToLayeredWindow(nint hwnd, int x, int y, float s, byte globalAlpha, ImeViewState state, bool showShape, CandidateTheme theme)
    {
        var (width, height) = Measure(state, s, showShape);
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
                DrawCandidateBar(g, width, height, s, state, showShape, theme);
            }
            finally
            {
                GdipDeleteGraphics(g);
            }

            var ptDst = new POINT { X = x, Y = y };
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

    private void DrawCandidateBar(nint g, int width, int height, float s, ImeViewState state, bool showShapeSetting, CandidateTheme theme)
    {
        _candidateHits.Clear();
        _prevPageHit = default;
        _nextPageHit = default;

        GdipCreateFont(_fontFamilyUi, 13.5f * s, FontStyleBold, UnitPixel, out nint fontPreedit);
        GdipCreateFont(_fontFamilyUi, 10.5f * s, FontStyleRegular, UnitPixel, out nint fontBadge);
        GdipCreateFont(_fontFamilyUi, 15.0f * s, FontStyleRegular, UnitPixel, out nint fontCand);
        GdipCreateFont(_fontFamilyUi, 15.0f * s, FontStyleBold, UnitPixel, out nint fontCandBold);
        GdipCreateFont(_fontFamilyUi, 11.5f * s, FontStyleBold, UnitPixel, out nint fontIdx);
        GdipCreateFont(_fontFamilyUi, 10.0f * s, FontStyleRegular, UnitPixel, out nint fontShape);

        try
        {
            float m = 3f * s;
            float r = theme.CornerRadius * s;
            // Subtle soft shadow underneath for floating depth
            FillRoundedRect(g, theme.Shadow, m, m + 1.5f * s, width - m * 2, height - m * 2, r);
            // Main surface
            FillRoundedRect(g, theme.Bg, m, m, width - m * 2, height - m * 2 - 1f * s, r);
            // Crisp inner highlight & accent border
            DrawRoundedRect(g, theme.InnerHighlight, 1f * s, m + 1f * s, m + 1f * s, width - m * 2 - 2f * s, height - m * 2 - 3f * s, MathF.Max(2f, r - 1f * s));
            DrawRoundedRect(g, theme.Border, 1.25f * s, m, m, width - m * 2, height - m * 2 - 1f * s, r);

            // Top row: preedit + mode + clickable ◀ 1/N ▶ page controls
            float padX = 12f * s;
            float rightControlsW = 148f * s;
            var preeditRect = new RectF(padX, 6f * s, width - padX * 2 - rightControlsW, 22f * s);
            uint preeditColor = state.IsAssociationMode ? theme.PreeditAssoc : theme.Preedit;
            DrawText(g, state.PreeditDisplay, fontPreedit, preeditColor, preeditRect, StringAlignmentNear, StringAlignmentCenter);

            int totalPages = Math.Max(1, (state.TotalCandidates + state.PageSize - 1) / state.PageSize);
            bool hasPrev = state.PageIndex > 0;
            bool hasNext = state.PageIndex + 1 < totalPages;
            string modeLabel = state.InputMode switch
            {
                InputMode.HybridShuangpinAndQuanpin => "双+全",
                InputMode.XiaoheYinXing => "音形",
                InputMode.ShuangpinOnly => "双拼",
                InputMode.QuanpinOnly => "全拼",
                InputMode.Wubi86 => "五笔",
                InputMode.WubiAndPinyin => "五+拼",
                _ => ""
            };

            float btnW = 20f * s;
            float btnH = 20f * s;
            float btnY = 7f * s;
            var nextRect = new RectF(width - padX - btnW, btnY, btnW, btnH);
            var pageRect = new RectF(nextRect.X - 36f * s, btnY, 34f * s, btnH);
            var prevRect = new RectF(pageRect.X - btnW - 2f * s, btnY, btnW, btnH);
            var modeRect = new RectF(prevRect.X - 48f * s, btnY, 44f * s, btnH);

            DrawText(g, modeLabel, fontBadge, theme.ModeBadge, modeRect, StringAlignmentFar, StringAlignmentCenter);

            FillRoundedRect(g, hasPrev ? theme.PageBtnBg : theme.PageBtnDisabledBg, prevRect.X, prevRect.Y, prevRect.Width, prevRect.Height, 5f * s);
            DrawText(g, "◀", fontBadge, hasPrev ? theme.PageBtnFg : theme.PageBtnDisabledFg, prevRect, StringAlignmentCenter, StringAlignmentCenter);
            if (hasPrev) _prevPageHit = prevRect;

            DrawText(g, $"{state.PageIndex + 1}/{totalPages}", fontBadge, theme.PageText, pageRect, StringAlignmentCenter, StringAlignmentCenter);

            FillRoundedRect(g, hasNext ? theme.PageBtnBg : theme.PageBtnDisabledBg, nextRect.X, nextRect.Y, nextRect.Width, nextRect.Height, 5f * s);
            DrawText(g, "▶", fontBadge, hasNext ? theme.PageBtnFg : theme.PageBtnDisabledFg, nextRect, StringAlignmentCenter, StringAlignmentCenter);
            if (hasNext) _nextPageHit = nextRect;

            // Divider
            GdipCreatePen1(theme.Divider, 1f * s, UnitPixel, out nint pen);
            GdipDrawLine(g, pen, padX, 31f * s, width - padX, 31f * s);
            GdipDeletePen(pen);

            // Bottom row: candidates (measured accurately with GDI+)
            float curX = padX;
            float rowY = 36f * s;
            float rowH = 31f * s;
            float itemR = theme.ItemCornerRadius * s;

            for (int i = 0; i < state.Candidates.Count; i++)
            {
                var c = state.Candidates[i];
                bool isHl = i == state.HighlightIndex && !state.IsAssociationMode;
                bool showShape = showShapeSetting && !string.IsNullOrEmpty(c.ShapeCode) && c.Text.Length == 1;
                bool showHabitBadge = c.SourceTag == "常用";

                nint useFont = isHl ? fontCandBold : fontCand;
                float measuredTextW = MeasureTextWidth(g, c.Text, useFont) + 4f * s;
                float idxW = 20f * s;
                float shapeW = showShape ? (MeasureTextWidth(g, c.ShapeCode!, fontShape) + 4f * s) : 0f;
                float badgeW = showHabitBadge ? 34f * s : 0f;
                float itemW = 6f * s + idxW + measuredTextW + shapeW + badgeW + 6f * s;

                if (curX + itemW > width - padX + 4f * s && i > 0) break;

                var itemRect = new RectF(curX, rowY, itemW, rowH);
                if (isHl)
                {
                    FillRoundedRect(g, theme.HighlightBg, itemRect.X, itemRect.Y, itemRect.Width, itemRect.Height, itemR);
                    DrawRoundedRect(g, theme.HighlightBorder, 1f * s, itemRect.X, itemRect.Y, itemRect.Width, itemRect.Height, itemR);
                }

                var idxRect = new RectF(curX + 5f * s, rowY, idxW, rowH);
                uint idxColor = isHl ? theme.HighlightIndex : theme.CandIndex;
                DrawText(g, $"{i + 1}.", fontIdx, idxColor, idxRect, StringAlignmentNear, StringAlignmentCenter);

                var txtRect = new RectF(curX + 5f * s + idxW - 2f * s, rowY, measuredTextW + 6f * s, rowH);
                uint txtColor = isHl ? theme.HighlightText : theme.CandText;
                DrawText(g, c.Text, useFont, txtColor, txtRect, StringAlignmentNear, StringAlignmentCenter);

                if (showShape)
                {
                    var shRect = new RectF(curX + 5f * s + idxW + measuredTextW - 1f * s, rowY + 2f * s, shapeW + 4f * s, rowH - 2f * s);
                    uint shColor = isHl ? theme.HighlightShape : theme.CandShape;
                    DrawText(g, c.ShapeCode!, fontShape, shColor, shRect, StringAlignmentNear, StringAlignmentCenter);
                }

                if (showHabitBadge)
                {
                    var badgeRect = new RectF(curX + 5f * s + idxW + measuredTextW + shapeW, rowY + 7f * s, 32f * s, 16f * s);
                    FillRoundedRect(g, theme.PageBtnBg, badgeRect.X, badgeRect.Y, badgeRect.Width, badgeRect.Height, 4f * s);
                    DrawText(g, "常用", fontShape, theme.PageBtnFg, badgeRect, StringAlignmentCenter, StringAlignmentCenter);
                }

                _candidateHits.Add((itemRect, i));
                curX += itemW + 6f * s;
            }
        }
        finally
        {
            GdipDeleteFont(fontPreedit);
            GdipDeleteFont(fontBadge);
            GdipDeleteFont(fontCand);
            GdipDeleteFont(fontCandBold);
            GdipDeleteFont(fontIdx);
            GdipDeleteFont(fontShape);
        }
    }

    public void Dispose()
    {
        if (_fontFamilyUi != 0) GdipDeleteFontFamily(_fontFamilyUi);
        _fontFamilyUi = 0;
    }
}
