using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ShuangpinIme.Core.Ai;
using ShuangpinIme.Core.Models;
using ShuangpinIme.Windows.Native;
using static ShuangpinIme.Windows.Native.GdiPlus;
using static ShuangpinIme.Windows.Native.Win32;

namespace ShuangpinIme.Windows.App;

internal enum SettingsAction
{
    None,
    Close,
    SwitchTab,
    SelectInputMode,
    SelectScheme,
    ToggleAutoHideHud,
    ToggleShowHud,
    ToggleShapeHints,
    ToggleTopMost,
    ToggleClickThrough,
    ToggleLiveHighlight,
    SetOpacity,
    SetScale,
    ToggleAutoUpdate,
    UpdateDictNow,
    ImportDict,
    ImportRule,
    ExportRule,
    ToggleAutoStart,
    ToggleImeEnabled,
    ToggleChinesePunctuation,
    ToggleFullWidth,
    ToggleTraditional,
    CheckAppUpdate,
    ResetTypingStats,
    ToggleAiEnabled,
    ToggleAiRerank,
    ToggleAiGhost,
    SetAiIdleUnload,
    DownloadAiAssets,
    ImportLocalAiModel,
    UnloadAiModelNow,
    DialogPrimary,
    DialogDismiss
}

internal readonly struct SettingsHit
{
    public readonly RectF Bounds;
    public readonly SettingsAction Action;
    public readonly int IntVal;
    public readonly string? StrVal;

    public SettingsHit(RectF bounds, SettingsAction action, int intVal = 0, string? strVal = null)
    {
        Bounds = bounds; Action = action; IntVal = intVal; StrVal = strVal;
    }

    public bool Contains(float x, float y) =>
        x >= Bounds.X && x <= Bounds.X + Bounds.Width &&
        y >= Bounds.Y && y <= Bounds.Y + Bounds.Height;
}

internal sealed unsafe class SettingsWindow : IDisposable
{
    private const string ClassName = "XiaoShuangSettingsWndClass";
    private const int BaseW = 740;
    private const int BaseH = 510;

    private static SettingsWindow? _instance;

    private readonly ImeHostApp _host;
    private readonly nint _hInstance;
    private readonly List<SettingsHit> _hits = [];
    private nint _hwnd;
    private nint _fontFamily;
    private bool _classRegistered;
    private bool _isVisible;
    private int _activeTab;
    private int _winX;
    private int _winY;
    private uint _dpi = 96;
    private bool _dragging;
    private int _dragOffX;
    private int _dragOffY;

    // In-app dark-Fluent modal dialog state (renders on top of Settings window, zero ugly Win32 MessageBox!)
    private string? _dialogTitle;
    private string? _dialogBody;
    private string? _dialogPrimaryLabel;
    private string? _dialogSecondaryLabel;
    private Action? _dialogPrimaryAction;
    private bool _dialogIsError;

    public bool IsVisible => _hwnd != 0 && _isVisible;

    private static readonly string[] TabNames = ["输入方案", "AI 预测", "键盘与外观", "打字评分", "词库与更新", "系统与常规"];
    private static readonly (string Label, int Minutes)[] IdleUnloadItems = [("3 分钟", 3), ("5 分钟", 5), ("10 分钟", 10), ("常驻", 0)];
    private static readonly (InputMode Mode, string Title, string Sub)[] ModeCards =
    [
        (InputMode.HybridShuangpinAndQuanpin, "双拼 + 全拼混输", "同时支持双拼与全拼"),
        (InputMode.QuanpinOnly, "只用全拼", "标准全拼与简拼"),
        (InputMode.XiaoheYinXing, "小鹤音形", "双拼 + 鹤形首末字根"),
        (InputMode.ShuangpinOnly, "纯双拼", "严格两键双拼切分"),
        (InputMode.Wubi86, "五笔 86", "经典 86 版五笔字型"),
        (InputMode.WubiAndPinyin, "五笔 + 拼音混输", "五笔全拼无缝切换")
    ];

    private static readonly (string Label, byte Val)[] OpacityItems = [("100%", 255), ("90%", 232), ("80%", 204), ("65%", 166), ("50%", 128)];
    private static readonly int[] ScaleItems = [80, 90, 100, 115, 130];

    public SettingsWindow(ImeHostApp host, nint hInstance)
    {
        _instance = this;
        _host = host;
        _hInstance = hInstance;
        if (GdipCreateFontFamilyFromName("Microsoft YaHei UI", 0, out _fontFamily) != 0)
            GdipCreateFontFamilyFromName("Segoe UI", 0, out _fontFamily);
    }

    public void Show()
    {
        if (_hwnd == 0)
        {
            if (!_classRegistered)
            {
                fixed (char* cls = ClassName)
                {
                    var wc = new WNDCLASSEXW
                    {
                        cbSize = (uint)sizeof(WNDCLASSEXW),
                        lpfnWndProc = &StaticWndProc,
                        hInstance = _hInstance,
                        hCursor = LoadCursorW(0, IDC_ARROW),
                        hIcon = _host.LargeIconHandle,
                        hIconSm = _host.SmallIconHandle,
                        lpszClassName = cls
                    };
                    _classRegistered = RegisterClassExW(&wc) != 0;
                }
            }

            int sw = GetSystemMetrics(SM_CXSCREEN);
            int sh = GetSystemMetrics(SM_CYSCREEN);
            _winX = Math.Max(40, (sw - BaseW) / 2);
            _winY = Math.Max(40, (sh - BaseH) / 2);

            _hwnd = CreateWindowExW(
                (uint)WS_EX_TOPMOST,
                ClassName, "小双输入法 - 设置中心", WS_POPUP | WS_VISIBLE,
                _winX, _winY, BaseW, BaseH, 0, 0, _hInstance, 0);

            int dark = 1;
            int round = DWMWCP_ROUND;
            DwmSetWindowAttribute(_hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, in dark, sizeof(int));
            DwmSetWindowAttribute(_hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, in round, sizeof(int));

            uint d = GetDpiForWindow(_hwnd);
            if (d > 0) _dpi = d;
            float sc = _dpi / 96f;
            int pw = (int)MathF.Round(BaseW * sc);
            int ph = (int)MathF.Round(BaseH * sc);
            _winX = Math.Max(20, (sw - pw) / 2);
            _winY = Math.Max(20, (sh - ph) / 2);
            SetWindowPos(_hwnd, HWND_TOPMOST, _winX, _winY, pw, ph, SWP_FRAMECHANGED);
            _isVisible = true;
            SetForegroundWindow(_hwnd);
        }
        else
        {
            _isVisible = true;
            ShowWindow(_hwnd, 5); // SW_SHOW
            SetForegroundWindow(_hwnd);
        }

        Redraw();
    }

    public void ShowModalDialog(string title, string body, string primaryLabel = "确定", Action? onPrimary = null, string? secondaryLabel = null, bool isError = false)
    {
        _dialogTitle = title;
        _dialogBody = body;
        _dialogPrimaryLabel = primaryLabel;
        _dialogSecondaryLabel = secondaryLabel;
        _dialogPrimaryAction = onPrimary;
        _dialogIsError = isError;
        if (!_isVisible) Show();
        else Redraw();
    }

    public void DismissDialog()
    {
        _dialogTitle = null;
        _dialogBody = null;
        _dialogPrimaryAction = null;
        Redraw();
    }

    public void RedrawIfVisible()
    {
        if (_hwnd != 0 && _isVisible) Redraw();
    }

    public void Hide()
    {
        if (_hwnd != 0)
        {
            _isVisible = false;
            ShowWindow(_hwnd, SW_HIDE);
        }
    }

    private void Redraw()
    {
        if (_hwnd == 0 || !_isVisible) return;
        InvalidateRect(_hwnd, 0, false);
    }

    private void PaintWindow(nint hwnd)
    {
        nint hdc = BeginPaint(hwnd, out var ps);
        try
        {
            float s = _dpi / 96f;
            int w = (int)MathF.Round(BaseW * s);
            int h = (int)MathF.Round(BaseH * s);

            nint memDc = CreateCompatibleDC(hdc);
            var bmi = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)sizeof(BITMAPINFOHEADER),
                    biWidth = w,
                    biHeight = -h,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = BI_RGB
                }
            };

            nint hBmp = CreateDIBSection(hdc, bmi, DIB_RGB_COLORS, out _, 0, 0);
            nint oldBmp = SelectObject(memDc, hBmp);
            try
            {
                GdipCreateFromHDC(memDc, out nint g);
                try
                {
                    GdipSetSmoothingMode(g, SmoothingModeAntiAlias);
                    // Native Windows ClearType subpixel rendering for razor-sharp text!
                    GdipSetTextRenderingHint(g, TextRenderingHintClearTypeGridFit);
                    GdipGraphicsClear(g, Argb(255, 19, 24, 36));
                    DrawUi(g, w, h, s);
                }
                finally { GdipDeleteGraphics(g); }

                BitBlt(hdc, 0, 0, w, h, memDc, 0, 0, SRCCOPY);
            }
            finally
            {
                SelectObject(memDc, oldBmp);
                DeleteObject(hBmp);
                DeleteDC(memDc);
            }
        }
        finally
        {
            EndPaint(hwnd, ps);
        }
    }

    private void DrawUi(nint g, int w, int h, float s)
    {
        _hits.Clear();

        GdipCreateFont(_fontFamily, 17f * s, FontStyleBold, UnitPixel, out nint fBrand);
        GdipCreateFont(_fontFamily, 14f * s, FontStyleBold, UnitPixel, out nint fSection);
        GdipCreateFont(_fontFamily, 13f * s, FontStyleBold, UnitPixel, out nint fItemBold);
        GdipCreateFont(_fontFamily, 12.5f * s, FontStyleRegular, UnitPixel, out nint fItem);
        GdipCreateFont(_fontFamily, 10.5f * s, FontStyleRegular, UnitPixel, out nint fSub);
        GdipCreateFont(_fontFamily, 20f * s, FontStyleBold, UnitPixel, out nint fStat);

        try
        {
            // 100% opaque rich dark-Fluent canvas (zero bleed-through)
            FillRoundedRect(g, Argb(255, 19, 24, 36), 0, 0, w, h, 0);

            // Left sidebar background with crisp vertical separator
            float sideW = 182f * s;
            FillRoundedRect(g, Argb(255, 25, 31, 46), 0, 0, sideW, h, 0);
            GdipCreatePen1(Argb(255, 42, 52, 74), 1f * s, UnitPixel, out nint sepPen);
            GdipDrawLine(g, sepPen, sideW, 0, sideW, h);
            GdipDeletePen(sepPen);

            // Outer 1px crisp border
            DrawRoundedRect(g, Argb(255, 52, 65, 92), 1f * s, 0.5f, 0.5f, w - 1f, h - 1f, 0);

            // Brand badge ("双") + title in sidebar
            FillRoundedRect(g, Argb(255, 37, 99, 235), 14f * s, 20f * s, 30f * s, 30f * s, 8f * s);
            DrawText(g, "双", fBrand, Argb(255, 255, 255, 255), new RectF(14f * s, 20f * s, 30f * s, 30f * s), StringAlignmentCenter, StringAlignmentCenter);
            DrawText(g, "小双输入法 PLUS", fItemBold, Argb(255, 248, 250, 252), new RectF(50f * s, 18f * s, sideW - 54f * s, 20f * s), StringAlignmentNear, StringAlignmentCenter);
            DrawText(g, $"v{ImeHostApp.CurrentAppVersion} · 设置中心", fSub, Argb(255, 148, 163, 184), new RectF(50f * s, 38f * s, sideW - 54f * s, 16f * s), StringAlignmentNear, StringAlignmentCenter);

            // Sidebar tabs
            float tabY = 84f * s;
            for (int i = 0; i < TabNames.Length; i++)
            {
                bool active = i == _activeTab;
                var tr = new RectF(12f * s, tabY + i * 44f * s, sideW - 24f * s, 36f * s);
                if (active)
                {
                    FillRoundedRect(g, Argb(235, 37, 99, 235), tr.X, tr.Y, tr.Width, tr.Height, 9f * s);
                }
                else
                {
                    FillRoundedRect(g, Argb(70, 42, 50, 72), tr.X, tr.Y, tr.Width, tr.Height, 9f * s);
                }
                DrawText(g, TabNames[i], active ? fItemBold : fItem, active ? Argb(255, 255, 255, 255) : Argb(215, 195, 208, 230),
                    new RectF(tr.X + 14f * s, tr.Y, tr.Width - 20f * s, tr.Height), StringAlignmentNear, StringAlignmentCenter);
                _hits.Add(new SettingsHit(tr, SettingsAction.SwitchTab, i));
            }

            // Close button (top right)
            var closeRect = new RectF(w - 40f * s, 14f * s, 26f * s, 26f * s);
            FillRoundedRect(g, Argb(160, 62, 42, 48), closeRect.X, closeRect.Y, closeRect.Width, closeRect.Height, 7f * s);
            DrawText(g, "×", fSection, Argb(240, 248, 180, 185), closeRect, StringAlignmentCenter, StringAlignmentCenter);
            _hits.Add(new SettingsHit(closeRect, SettingsAction.Close));

            // Right content area
            float cx = sideW + 22f * s;
            float cw = w - cx - 22f * s;
            float cy = 22f * s;

            if (_activeTab == 0) DrawSchemesTab(g, cx, cy, cw, s, fSection, fItemBold, fItem, fSub);
            else if (_activeTab == 1) DrawAiTab(g, cx, cy, cw, s, fSection, fItemBold, fItem, fSub);
            else if (_activeTab == 2) DrawAppearanceTab(g, cx, cy, cw, s, fSection, fItemBold, fItem, fSub);
            else if (_activeTab == 3) DrawStatsTab(g, cx, cy, cw, s, fBrand, fSection, fItemBold, fItem, fSub, fStat);
            else if (_activeTab == 4) DrawLexiconTab(g, cx, cy, cw, s, fSection, fItemBold, fItem, fSub, fStat);
            else DrawSystemTab(g, cx, cy, cw, s, fSection, fItemBold, fItem, fSub);

            // Render in-app dark-Fluent modal overlay on top if active
            if (_dialogTitle is not null)
                DrawModalOverlay(g, w, h, s, fSection, fItemBold, fItem);
        }
        finally
        {
            GdipDeleteFont(fBrand);
            GdipDeleteFont(fSection);
            GdipDeleteFont(fItemBold);
            GdipDeleteFont(fItem);
            GdipDeleteFont(fSub);
            GdipDeleteFont(fStat);
        }
    }

    private void DrawSchemesTab(nint g, float x, float y, float w, float s, nint fSec, nint fBold, nint fNorm, nint fSub)
    {
        DrawText(g, "输入模式", fSec, Argb(255, 240, 246, 255), new RectF(x, y, w, 24f * s), StringAlignmentNear, StringAlignmentCenter);
        y += 32f * s;

        int cols = 3;
        float gap = 10f * s;
        float cardW = (w - gap * (cols - 1)) / cols;
        float cardH = 54f * s;

        for (int i = 0; i < ModeCards.Length; i++)
        {
            int r = i / cols, c = i % cols;
            var rect = new RectF(x + c * (cardW + gap), y + r * (cardH + gap), cardW, cardH);
            bool active = _host.CurrentInputMode == ModeCards[i].Mode;
            FillRoundedRect(g, active ? Argb(235, 37, 99, 235) : Argb(220, 30, 36, 52), rect.X, rect.Y, rect.Width, rect.Height, 10f * s);
            DrawRoundedRect(g, active ? Argb(240, 147, 197, 253) : Argb(80, 100, 120, 155), 1.1f * s, rect.X, rect.Y, rect.Width, rect.Height, 10f * s);

            DrawText(g, ModeCards[i].Title, fBold, Argb(255, 255, 255, 255), new RectF(rect.X + 10f * s, rect.Y + 8f * s, rect.Width - 16f * s, 20f * s), StringAlignmentNear, StringAlignmentCenter);
            DrawText(g, ModeCards[i].Sub, fSub, active ? Argb(230, 219, 234, 254) : Argb(180, 155, 170, 195), new RectF(rect.X + 10f * s, rect.Y + 29f * s, rect.Width - 16f * s, 18f * s), StringAlignmentNear, StringAlignmentCenter);
            _hits.Add(new SettingsHit(rect, SettingsAction.SelectInputMode, (int)ModeCards[i].Mode));
        }

        y += 2 * (cardH + gap) + 18f * s;
        DrawText(g, "主流双拼方案（点击即刻切换）", fSec, Argb(255, 240, 246, 255), new RectF(x, y, w, 24f * s), StringAlignmentNear, StringAlignmentCenter);
        y += 32f * s;

        int sCols = 4;
        float sCardW = (w - gap * (sCols - 1)) / sCols;
        float sCardH = 44f * s;
        var schemes = _host.AllSchemes;
        int showCount = Math.Min(schemes.Count, 12);
        for (int i = 0; i < showCount; i++)
        {
            var sc = schemes[i];
            int r = i / sCols, c = i % sCols;
            var rect = new RectF(x + c * (sCardW + gap), y + r * (sCardH + gap), sCardW, sCardH);
            bool active = _host.ActiveSchemeId.Equals(sc.Id, StringComparison.OrdinalIgnoreCase);

            FillRoundedRect(g, active ? Argb(235, 14, 165, 233) : Argb(220, 30, 36, 52), rect.X, rect.Y, rect.Width, rect.Height, 9f * s);
            DrawRoundedRect(g, active ? Argb(240, 186, 230, 253) : Argb(75, 100, 120, 155), 1f * s, rect.X, rect.Y, rect.Width, rect.Height, 9f * s);
            DrawText(g, sc.Name, active ? fBold : fNorm, Argb(255, 245, 250, 255), rect, StringAlignmentCenter, StringAlignmentCenter);
            _hits.Add(new SettingsHit(rect, SettingsAction.SelectScheme, 0, sc.Id));
        }
    }

    private void DrawAppearanceTab(nint g, float x, float y, float w, float s, nint fSec, nint fBold, nint fNorm, nint fSub)
    {
        DrawText(g, "键盘提示悬浮窗", fSec, Argb(255, 240, 246, 255), new RectF(x, y, w, 24f * s), StringAlignmentNear, StringAlignmentCenter);
        y += 30f * s;

        var cfg = _host.Config;
        // Master switch
        y = DrawToggleRow(g, x, y, w, s, "开启键盘提示悬浮窗", "总开关：关闭后打字也不会弹出键盘提示 (Ctrl+Alt+P)", cfg.ShowHud, SettingsAction.ToggleShowHud, fBold, fSub, enabled: true);

        // Sub-options (visually indented & dimmed when master switch is OFF)
        float subX = x + 14f * s;
        float subW = w - 14f * s;
        bool subEnabled = cfg.ShowHud;
        y = DrawToggleRow(g, subX, y, subW, s, "仅打字时自动弹出", "空闲 1.8 秒后自动隐藏，关闭则常驻桌面", cfg.AutoHideHudWhenIdle, SettingsAction.ToggleAutoHideHud, fBold, fSub, enabled: subEnabled);
        y = DrawToggleRow(g, subX, y, subW, s, "显示鹤形 / 五笔字根口诀", "在键帽上同步展示辅助码与字根提示", cfg.ShowShapeHintsOnHud, SettingsAction.ToggleShapeHints, fBold, fSub, enabled: subEnabled);
        y = DrawToggleRow(g, subX, y, subW, s, "实时按键高亮", "敲击键盘时同步点亮悬浮键帽", cfg.LiveHighlight, SettingsAction.ToggleLiveHighlight, fBold, fSub, enabled: subEnabled);

        // Compact behavior chips row: AlwaysOnTop + ClickThrough
        float chipW = (subW - 10f * s) / 2f;
        float chipH = 38f * s;
        DrawMiniSwitchChip(g, subX, y, chipW, chipH, s, "悬浮窗置顶", cfg.AlwaysOnTop, SettingsAction.ToggleTopMost, fNorm, subEnabled);
        DrawMiniSwitchChip(g, subX + chipW + 10f * s, y, chipW, chipH, s, "鼠标穿透 (Ctrl+Alt+T)", cfg.ClickThrough, SettingsAction.ToggleClickThrough, fNorm, subEnabled);
        y += chipH + 14f * s;

        DrawText(g, "透明度", fBold, subEnabled ? Argb(235, 226, 232, 240) : Argb(110, 148, 163, 184), new RectF(subX, y, 64f * s, 28f * s), StringAlignmentNear, StringAlignmentCenter);
        float px = subX + 70f * s;
        for (int i = 0; i < OpacityItems.Length; i++)
        {
            bool cur = Math.Abs(cfg.Opacity - OpacityItems[i].Val) <= 10;
            var r = new RectF(px + i * 72f * s, y, 64f * s, 28f * s);
            uint bg = !subEnabled ? Argb(110, 30, 36, 50) : (cur ? Argb(235, 37, 99, 235) : Argb(210, 34, 41, 58));
            FillRoundedRect(g, bg, r.X, r.Y, r.Width, r.Height, 7f * s);
            DrawText(g, OpacityItems[i].Label, fNorm, subEnabled ? Argb(255, 245, 250, 255) : Argb(110, 148, 163, 184), r, StringAlignmentCenter, StringAlignmentCenter);
            if (subEnabled) _hits.Add(new SettingsHit(r, SettingsAction.SetOpacity, OpacityItems[i].Val));
        }

        y += 36f * s;
        DrawText(g, "缩放比例", fBold, subEnabled ? Argb(235, 226, 232, 240) : Argb(110, 148, 163, 184), new RectF(subX, y, 64f * s, 28f * s), StringAlignmentNear, StringAlignmentCenter);
        for (int i = 0; i < ScaleItems.Length; i++)
        {
            bool cur = cfg.ScalePercent == ScaleItems[i];
            var r = new RectF(px + i * 72f * s, y, 64f * s, 28f * s);
            uint bg = !subEnabled ? Argb(110, 30, 36, 50) : (cur ? Argb(235, 37, 99, 235) : Argb(210, 34, 41, 58));
            FillRoundedRect(g, bg, r.X, r.Y, r.Width, r.Height, 7f * s);
            DrawText(g, $"{ScaleItems[i]}%", fNorm, subEnabled ? Argb(255, 245, 250, 255) : Argb(110, 148, 163, 184), r, StringAlignmentCenter, StringAlignmentCenter);
            if (subEnabled) _hits.Add(new SettingsHit(r, SettingsAction.SetScale, ScaleItems[i]));
        }
    }

    private void DrawMiniSwitchChip(nint g, float x, float y, float w, float h, float s, string label, bool isOn, SettingsAction action, nint font, bool enabled)
    {
        var r = new RectF(x, y, w, h);
        uint bg = !enabled ? Argb(115, 26, 31, 44) : (isOn ? Argb(225, 26, 72, 118) : Argb(215, 28, 34, 49));
        uint border = !enabled ? Argb(40, 80, 95, 120) : (isOn ? Argb(180, 56, 189, 248) : Argb(70, 100, 120, 155));
        FillRoundedRect(g, bg, r.X, r.Y, r.Width, r.Height, 9f * s);
        DrawRoundedRect(g, border, 1f * s, r.X, r.Y, r.Width, r.Height, 9f * s);
        DrawText(g, label, font, enabled ? Argb(245, 235, 244, 255) : Argb(115, 148, 163, 184),
            new RectF(x + 12f * s, y, w - 54f * s, h), StringAlignmentNear, StringAlignmentCenter);
        string st = isOn ? "开" : "关";
        DrawText(g, st, font, !enabled ? Argb(110, 148, 163, 184) : (isOn ? Argb(255, 52, 211, 153) : Argb(180, 148, 163, 184)),
            new RectF(x + w - 38f * s, y, 28f * s, h), StringAlignmentFar, StringAlignmentCenter);
        if (enabled) _hits.Add(new SettingsHit(r, action));
    }

    private void DrawStatsTab(nint g, float x, float y, float w, float s, nint fBrand, nint fSec, nint fBold, nint fNorm, nint fSub, nint fStat)
    {
        var st = _host.GetTypingScore();
        bool hasSample = st.SessionChars > 0;
        string speed = hasSample ? $"{st.CurrentCpm} 字/分" : "—";
        string accuracy = hasSample ? $"{st.AccuracyPercent:F1}%" : "—";
        string firstChoice = hasSample ? $"{st.FirstChoicePercent:F1}%" : "—";
        DrawText(g, "打字速度与准确率评分", fSec, Argb(255, 240, 246, 255), new RectF(x, y, w, 24f * s), StringAlignmentNear, StringAlignmentCenter);
        y += 32f * s;

        // Hero rating banner card
        float heroH = 92f * s;
        FillRoundedRect(g, Argb(255, 27, 36, 56), x, y, w, heroH, 12f * s);
        DrawRoundedRect(g, Argb(255, 59, 130, 246), 1.2f * s, x, y, w, heroH, 12f * s);

        uint gradeBg = st.Grade switch
        {
            "S+" or "S" => Argb(255, 245, 158, 11),
            "A" => Argb(255, 16, 185, 129),
            "B" => Argb(255, 59, 130, 246),
            _ => Argb(255, 71, 85, 105)
        };
        float badgeS = 62f * s;
        FillRoundedRect(g, gradeBg, x + 16f * s, y + 15f * s, badgeS, badgeS, 14f * s);
        DrawText(g, st.Grade, fStat, Argb(255, 255, 255, 255), new RectF(x + 16f * s, y + 15f * s, badgeS, badgeS), StringAlignmentCenter, StringAlignmentCenter);

        string rating = hasSample ? $"综合评级：{st.GradeTitle}   ({st.OverallScore} / 100 分)" : "等待提交候选";
        DrawText(g, rating, fBrand, Argb(255, 248, 250, 252),
            new RectF(x + 94f * s, y + 18f * s, w - 110f * s, 26f * s), StringAlignmentNear, StringAlignmentCenter);
        DrawText(g, $"近期速度 {speed}  ·  准确率 {accuracy}  ·  首选命中 {firstChoice}", fNorm, Argb(255, 148, 163, 184),
            new RectF(x + 94f * s, y + 50f * s, w - 110f * s, 22f * s), StringAlignmentNear, StringAlignmentCenter);

        y += heroH + 16f * s;

        // 2x2 Metric Cards
        float gap = 12f * s;
        float cw = (w - gap) / 2f;
        float ch = 88f * s;

        DrawDetailStatCard(g, x, y, cw, ch, s, speed, "近期打字速度", $"历史最高：{st.PeakCpm} 字/分", Argb(255, 56, 189, 248), fStat, fBold, fSub);
        DrawDetailStatCard(g, x + cw + gap, y, cw, ch, s, accuracy, "输入准确率", $"累计退格修正：{st.TotalBackspaces:N0} 次", Argb(255, 52, 211, 153), fStat, fBold, fSub);
        y += ch + gap;

        DrawDetailStatCard(g, x, y, cw, ch, s, firstChoice, "首选直接命中率", hasSample ? $"平均码长：{st.KeysPerChar:F2} 键/字" : "平均码长：—", Argb(255, 251, 191, 36), fStat, fBold, fSub);
        DrawDetailStatCard(g, x + cw + gap, y, cw, ch, s, $"{st.TotalChars:N0} 字", "累计输入总字数", $"本次会话：{st.SessionChars:N0} 字", Argb(255, 167, 139, 250), fStat, fBold, fSub);
        y += ch + 18f * s;

        DrawActionButton(g, x, y, 160f * s, 36f * s, s, "重置本次会话统计", false, SettingsAction.ResetTypingStats, fNorm);
        DrawText(g, "评分规则：速度占 45% + 准确率占 35% + 首选命中率占 20%", fSub, Argb(255, 148, 163, 184),
            new RectF(x + 172f * s, y, w - 172f * s, 36f * s), StringAlignmentNear, StringAlignmentCenter);
    }

    private static void DrawDetailStatCard(nint g, float x, float y, float w, float h, float s, string value, string title, string sub, uint accent, nint fStat, nint fBold, nint fSub)
    {
        FillRoundedRect(g, Argb(255, 28, 34, 49), x, y, w, h, 11f * s);
        DrawRoundedRect(g, Argb(255, 48, 60, 86), 1f * s, x, y, w, h, 11f * s);
        DrawText(g, value, fStat, accent, new RectF(x + 16f * s, y + 10f * s, w - 32f * s, 30f * s), StringAlignmentNear, StringAlignmentCenter);
        DrawText(g, title, fBold, Argb(255, 235, 242, 255), new RectF(x + 16f * s, y + 42f * s, w - 32f * s, 18f * s), StringAlignmentNear, StringAlignmentCenter);
        DrawText(g, sub, fSub, Argb(255, 148, 163, 184), new RectF(x + 16f * s, y + 62f * s, w - 32f * s, 16f * s), StringAlignmentNear, StringAlignmentCenter);
    }

    private void DrawLexiconTab(nint g, float x, float y, float w, float s, nint fSec, nint fBold, nint fNorm, nint fSub, nint fStat)
    {
        DrawText(g, "词库状态概览", fSec, Argb(255, 240, 246, 255), new RectF(x, y, w, 24f * s), StringAlignmentNear, StringAlignmentCenter);
        y += 34f * s;

        float gap = 12f * s;
        float mw = (w - gap * 2) / 3f;
        float mh = 76f * s;
        string wubiStat = _host.WubiWordCount > 0 ? _host.WubiWordCount.ToString("N0") : "按需加载";
        DrawStatCard(g, x, y, mw, mh, s, _host.PinyinWordCount.ToString("N0"), "高频拼音词条", Argb(255, 56, 189, 248), fStat, fSub);
        DrawStatCard(g, x + mw + gap, y, mw, mh, s, wubiStat, "五笔 86 词库", Argb(255, 16, 185, 129), fStat, fSub);
        DrawStatCard(g, x + (mw + gap) * 2, y, mw, mh, s, _host.UserLearnedCount.ToString("N0"), "个人习惯自学", Argb(255, 251, 191, 36), fStat, fSub);

        y += mh + 20f * s;
        y = DrawToggleRow(g, x, y, w, s, $"自动定期更新雾凇词库 (每{_host.Config.AutoUpdateIntervalDays}天)", "后台静默同步最新开源词库，不打扰打字", _host.Config.AutoUpdateDicts, SettingsAction.ToggleAutoUpdate, fBold, fSub);

        y += 14f * s;
        DrawText(g, "词库与规则管理", fSec, Argb(255, 240, 246, 255), new RectF(x, y, w, 24f * s), StringAlignmentNear, StringAlignmentCenter);
        y += 34f * s;

        float bw = (w - gap) / 2f;
        float bh = 42f * s;
        DrawActionButton(g, x, y, bw, bh, s, _host.IsUpdatingDict ? "正在更新中..." : "立即在线更新雾凇词库", true, SettingsAction.UpdateDictNow, fBold);
        DrawActionButton(g, x + bw + gap, y, bw, bh, s, "导入词库 (.scel / .dict.yaml / .txt)", false, SettingsAction.ImportDict, fNorm);
        y += bh + gap;
        DrawActionButton(g, x, y, bw, bh, s, "导入自定义双拼规则 (.json)", false, SettingsAction.ImportRule, fNorm);
        DrawActionButton(g, x + bw + gap, y, bw, bh, s, "导出当前双拼规则模板 (.json)", false, SettingsAction.ExportRule, fNorm);
    }

    private void DrawSystemTab(nint g, float x, float y, float w, float s, nint fSec, nint fBold, nint fNorm, nint fSub)
    {
        DrawText(g, "系统与启动", fSec, Argb(255, 240, 246, 255), new RectF(x, y, w, 24f * s), StringAlignmentNear, StringAlignmentCenter);
        y += 32f * s;

        y = DrawToggleRow(g, x, y, w, s, "开机自动启动小双输入法", "登录 Windows 时自动在通知栏静默启动", IsAutoStartEnabled(), SettingsAction.ToggleAutoStart, fBold, fSub);
        y = DrawToggleRow(g, x, y, w, s, "启用全局中文输入法", "关闭后仅作为双拼键盘提示工具使用", _host.Config.ImeEnabled, SettingsAction.ToggleImeEnabled, fBold, fSub);

        // 3 compact chips: 中文标点 / 全角字符 / 繁体输出
        float cGap = 8f * s;
        float cW = (w - cGap * 2) / 3f;
        float cH = 38f * s;
        DrawMiniSwitchChip(g, x, y, cW, cH, s, "中文标点", _host.Config.ChinesePunctuation, SettingsAction.ToggleChinesePunctuation, fNorm, true);
        DrawMiniSwitchChip(g, x + cW + cGap, y, cW, cH, s, "全角字符", _host.Config.FullWidthMode, SettingsAction.ToggleFullWidth, fNorm, true);
        DrawMiniSwitchChip(g, x + (cW + cGap) * 2, y, cW, cH, s, "繁体输出", _host.Config.TraditionalChinese, SettingsAction.ToggleTraditional, fNorm, true);
        y += cH + 10f * s;

        string updateLabel = _host.IsCheckingUpdate
            ? "正在处理软件更新..."
            : _host.AvailableAppVersion is { } version ? $"查看新版 v{version}" : "检查软件更新 (GitHub)";
        DrawActionButton(g, x, y, 220f * s, 34f * s, s, updateLabel, true, SettingsAction.CheckAppUpdate, fBold);
        y += 44f * s;

        DrawText(g, "快捷键速查", fSec, Argb(255, 240, 246, 255), new RectF(x, y, w, 22f * s), StringAlignmentNear, StringAlignmentCenter);
        y += 26f * s;

        var card = new RectF(x, y, w, 152f * s);
        FillRoundedRect(g, Argb(220, 28, 34, 49), card.X, card.Y, card.Width, card.Height, 12f * s);
        DrawRoundedRect(g, Argb(70, 100, 120, 155), 1f * s, card.X, card.Y, card.Width, card.Height, 12f * s);

        string[] shortcuts =
        [
            "左 Shift 单击 / Ctrl+Alt+Space  →  切换 中 / 英",
            "Tab  →  一键接受 AI 幽灵字整句续写",
            "Ctrl + .  →  中/英标点   |   Shift + Space  →  半/全角",
            "Ctrl + Shift + F  →  简/繁切换   |   [ / ]  →  候选翻页",
            "Ctrl + Alt + P  →  键盘提示   |   Ctrl + Alt + T  →  鼠标穿透"
        ];
        for (int i = 0; i < shortcuts.Length; i++)
        {
            DrawText(g, shortcuts[i], fNorm, Argb(230, 210, 222, 240),
                new RectF(card.X + 14f * s, card.Y + 10f * s + i * 27f * s, card.Width - 28f * s, 24f * s),
                StringAlignmentNear, StringAlignmentCenter);
        }
    }

    private void DrawAiTab(nint g, float x, float y, float w, float s, nint fSec, nint fBold, nint fNorm, nint fSub)
    {
        var cfg = _host.Config;
        var st = _host.GetAiStatus();
        var assets = _host.GetAiAssetsStatus();

        DrawText(g, "本地 AI 小模型预测（完全离线 · 零隐私外传）", fSec, Argb(255, 240, 246, 255), new RectF(x, y, w, 24f * s), StringAlignmentNear, StringAlignmentCenter);
        y += 30f * s;

        // Status banner card
        float cardH = 74f * s;
        uint borderCol = st.Status switch
        {
            AiRuntimeStatus.Ready => Argb(255, 16, 185, 129),
            AiRuntimeStatus.Standby => Argb(255, 139, 92, 246),
            AiRuntimeStatus.Error => Argb(255, 239, 68, 68),
            _ => Argb(255, 59, 130, 246)
        };
        FillRoundedRect(g, Argb(255, 27, 34, 52), x, y, w, cardH, 11f * s);
        DrawRoundedRect(g, borderCol, 1.2f * s, x, y, w, cardH, 11f * s);

        string badgeTxt = st.IsModelLoaded ? "已加载" : (assets.HasRuntime && assets.HasModel ? "已就绪" : "未安装");
        uint badgeBg = st.IsModelLoaded
            ? Argb(255, 16, 185, 129)
            : (assets.HasRuntime && assets.HasModel ? Argb(255, 124, 58, 237) : Argb(255, 71, 85, 105));
        FillRoundedRect(g, badgeBg, x + 14f * s, y + 14f * s, 56f * s, 24f * s, 6f * s);
        DrawText(g, badgeTxt, fSub, Argb(255, 255, 255, 255), new RectF(x + 14f * s, y + 14f * s, 56f * s, 24f * s), StringAlignmentCenter, StringAlignmentCenter);

        string headline = _host.IsDownloadingAi
            ? (_host.AiDownloadStatusText ?? $"正在下载 ({_host.AiDownloadPercent}%)...")
            : (st.Status == AiRuntimeStatus.Error && !string.IsNullOrEmpty(st.LastError) ? st.LastError : st.StatusText);
        DrawText(g, headline, fBold, Argb(255, 245, 248, 255), new RectF(x + 80f * s, y + 13f * s, w - 94f * s, 24f * s), StringAlignmentNear, StringAlignmentCenter);

        string rtInfo = assets.HasRuntime ? "llama.dll ✓" : "llama.dll 未装";
        string modelInfo = assets.HasModel
            ? $"{Path.GetFileName(assets.ModelPath)} ({assets.ModelSizeBytes / (1024.0 * 1024.0):F0} MB)"
            : "模型未下载 (推荐 Qwen2.5-0.5B Q4_K_M)";
        string statLine = $"{rtInfo}  ·  {modelInfo}  ·  重排 {st.RerankCount} 次 / 续写 {st.GhostAcceptedCount} 次";
        DrawText(g, statLine, fSub, Argb(255, 148, 163, 184), new RectF(x + 14f * s, y + 44f * s, w - 28f * s, 20f * s), StringAlignmentNear, StringAlignmentCenter);

        if (_host.IsDownloadingAi)
        {
            float barY = y + cardH - 6f * s;
            float barW = (w - 28f * s) * Math.Clamp(_host.AiDownloadPercent, 0, 100) / 100f;
            FillRoundedRect(g, Argb(255, 42, 52, 74), x + 14f * s, barY, w - 28f * s, 4f * s, 2f * s);
            if (barW > 2f)
                FillRoundedRect(g, Argb(255, 139, 92, 246), x + 14f * s, barY, barW, 4f * s, 2f * s);
        }

        y += cardH + 12f * s;

        // Feature switches
        y = DrawToggleRow(g, x, y, w, s, "启用本地 AI 预测引擎", "传统引擎保持 1ms 极速出字，小模型后台异步增强", cfg.AiEnabled, SettingsAction.ToggleAiEnabled, fBold, fSub);
        float subX = x + 12f * s;
        float subW = w - 12f * s;
        y = DrawToggleRow(g, subX, y, subW, s, "语境语义重排 (Context Rerank)", "结合最近 60 字上下文，异步纠正同音词与专业术语排序", cfg.AiContextRerankEnabled, SettingsAction.ToggleAiRerank, fBold, fSub, enabled: cfg.AiEnabled);
        y = DrawToggleRow(g, subX, y, subW, s, "Tab 幽灵字整句续写 (Ghost Text)", "打字停顿 ~280ms 后预测后续 5-15 字，按 Tab 一键上屏", cfg.AiGhostCompletionEnabled, SettingsAction.ToggleAiGhost, fBold, fSub, enabled: cfg.AiEnabled);

        y += 4f * s;
        DrawText(g, "空闲自动卸载", fBold, Argb(235, 226, 232, 240), new RectF(x, y, 92f * s, 28f * s), StringAlignmentNear, StringAlignmentCenter);
        float px = x + 98f * s;
        for (int i = 0; i < IdleUnloadItems.Length; i++)
        {
            bool cur = cfg.AiIdleUnloadMinutes == IdleUnloadItems[i].Minutes;
            var r = new RectF(px + i * 74f * s, y, 66f * s, 28f * s);
            FillRoundedRect(g, cur ? Argb(235, 124, 58, 237) : Argb(210, 34, 41, 58), r.X, r.Y, r.Width, r.Height, 7f * s);
            DrawText(g, IdleUnloadItems[i].Label, fNorm, Argb(255, 245, 250, 255), r, StringAlignmentCenter, StringAlignmentCenter);
            _hits.Add(new SettingsHit(r, SettingsAction.SetAiIdleUnload, IdleUnloadItems[i].Minutes));
        }

        if (st.IsModelLoaded)
        {
            var ulRect = new RectF(x + w - 96f * s, y, 96f * s, 28f * s);
            FillRoundedRect(g, Argb(220, 52, 42, 68), ulRect.X, ulRect.Y, ulRect.Width, ulRect.Height, 7f * s);
            DrawText(g, "立即释放内存", fSub, Argb(255, 216, 180, 254), ulRect, StringAlignmentCenter, StringAlignmentCenter);
            _hits.Add(new SettingsHit(ulRect, SettingsAction.UnloadAiModelNow));
        }

        y += 40f * s;
        float gap = 10f * s;
        float bw = (w - gap) / 2f;
        float bh = 40f * s;
        string dlLabel = _host.IsDownloadingAi
            ? $"下载中 ({_host.AiDownloadPercent}%)..."
            : (assets.HasRuntime && assets.HasModel ? "重新检查 / 补齐 AI 组件" : "一键下载引擎 + Qwen2.5-0.5B");
        DrawActionButton(g, x, y, bw, bh, s, dlLabel, true, SettingsAction.DownloadAiAssets, fBold);
        DrawActionButton(g, x + bw + gap, y, bw, bh, s, "导入本地 .gguf 模型文件", false, SettingsAction.ImportLocalAiModel, fNorm);
    }

    private float DrawToggleRow(nint g, float x, float y, float w, float s, string title, string sub, bool isOn, SettingsAction action, nint fBold, nint fSub, bool enabled = true)
    {
        float h = 50f * s;
        var row = new RectF(x, y, w, h);
        FillRoundedRect(g, enabled ? Argb(215, 28, 34, 49) : Argb(120, 24, 29, 42), row.X, row.Y, row.Width, row.Height, 10f * s);

        DrawText(g, title, fBold, enabled ? Argb(250, 240, 245, 255) : Argb(120, 148, 163, 184), new RectF(x + 14f * s, y + 6f * s, w - 84f * s, 20f * s), StringAlignmentNear, StringAlignmentCenter);
        DrawText(g, sub, fSub, enabled ? Argb(175, 148, 163, 184) : Argb(95, 120, 135, 155), new RectF(x + 14f * s, y + 26f * s, w - 84f * s, 18f * s), StringAlignmentNear, StringAlignmentCenter);

        float sw = 44f * s, sh = 24f * s;
        float sx = x + w - sw - 14f * s;
        float sy = y + (h - sh) / 2f;
        uint trackColor = !enabled ? Argb(100, 60, 70, 88) : (isOn ? Argb(255, 16, 185, 129) : Argb(200, 71, 85, 105));
        FillRoundedRect(g, trackColor, sx, sy, sw, sh, sh / 2f);
        float knob = 18f * s;
        float kx = isOn ? sx + sw - knob - 3f * s : sx + 3f * s;
        FillRoundedRect(g, enabled ? Argb(255, 255, 255, 255) : Argb(140, 200, 210, 225), kx, sy + 3f * s, knob, knob, knob / 2f);

        if (enabled) _hits.Add(new SettingsHit(row, action));
        return y + h + 8f * s;
    }

    private static void DrawStatCard(nint g, float x, float y, float w, float h, float s, string value, string label, uint accent, nint fStat, nint fSub)
    {
        FillRoundedRect(g, Argb(225, 28, 34, 49), x, y, w, h, 11f * s);
        DrawRoundedRect(g, Argb(75, 100, 120, 155), 1f * s, x, y, w, h, 11f * s);
        DrawText(g, value, fStat, accent, new RectF(x, y + 12f * s, w, 30f * s), StringAlignmentCenter, StringAlignmentCenter);
        DrawText(g, label, fSub, Argb(190, 180, 195, 215), new RectF(x, y + 46f * s, w, 20f * s), StringAlignmentCenter, StringAlignmentCenter);
    }

    private void DrawModalOverlay(nint g, int w, int h, float s, nint fSec, nint fBold, nint fNorm)
    {
        // Intercept all clicks while modal is open
        _hits.Clear();

        // Dimmed backdrop
        FillRoundedRect(g, Argb(175, 8, 11, 18), 0, 0, w, h, 0);

        float mw = 420f * s;
        float mh = 220f * s;
        float mx = (w - mw) / 2f;
        float my = (h - mh) / 2f;

        FillRoundedRect(g, Argb(255, 26, 33, 49), mx, my, mw, mh, 14f * s);
        uint borderCol = _dialogIsError ? Argb(255, 239, 68, 68) : Argb(255, 59, 130, 246);
        DrawRoundedRect(g, borderCol, 1.4f * s, mx, my, mw, mh, 14f * s);

        // Title bar
        DrawText(g, _dialogTitle ?? "", fSec, Argb(255, 248, 250, 252),
            new RectF(mx + 22f * s, my + 18f * s, mw - 44f * s, 26f * s), StringAlignmentNear, StringAlignmentCenter);

        // Body text (multi-line wrapped)
        if (!string.IsNullOrEmpty(_dialogBody))
        {
            GdipCreateSolidFill(Argb(255, 203, 213, 225), out nint brush);
            GdipCreateStringFormat(0, 0, out nint fmt); // allow wrap
            GdipSetStringFormatAlign(fmt, StringAlignmentNear);
            GdipSetStringFormatLineAlign(fmt, StringAlignmentNear);
            var bodyRect = new RectF(mx + 22f * s, my + 54f * s, mw - 44f * s, mh - 114f * s);
            GdipDrawString(g, _dialogBody, _dialogBody.Length, fNorm, bodyRect, fmt, brush);
            GdipDeleteStringFormat(fmt);
            GdipDeleteBrush(brush);
        }

        // Bottom buttons
        float btnH = 34f * s;
        float btnY = my + mh - btnH - 18f * s;
        if (!string.IsNullOrEmpty(_dialogPrimaryLabel))
        {
            float pW = 128f * s;
            var pRect = new RectF(mx + mw - pW - 22f * s, btnY, pW, btnH);
            FillRoundedRect(g, _dialogIsError ? Argb(255, 220, 38, 38) : Argb(255, 37, 99, 235), pRect.X, pRect.Y, pRect.Width, pRect.Height, 8f * s);
            DrawText(g, _dialogPrimaryLabel, fBold, Argb(255, 255, 255, 255), pRect, StringAlignmentCenter, StringAlignmentCenter);
            _hits.Add(new SettingsHit(pRect, SettingsAction.DialogPrimary));

            if (!string.IsNullOrEmpty(_dialogSecondaryLabel))
            {
                float sW = 92f * s;
                var sRect = new RectF(pRect.X - sW - 10f * s, btnY, sW, btnH);
                FillRoundedRect(g, Argb(255, 42, 51, 72), sRect.X, sRect.Y, sRect.Width, sRect.Height, 8f * s);
                DrawText(g, _dialogSecondaryLabel, fNorm, Argb(255, 215, 226, 244), sRect, StringAlignmentCenter, StringAlignmentCenter);
                _hits.Add(new SettingsHit(sRect, SettingsAction.DialogDismiss));
            }
        }
    }

    private void DrawActionButton(nint g, float x, float y, float w, float h, float s, string text, bool primary, SettingsAction action, nint font)
    {
        var r = new RectF(x, y, w, h);
        FillRoundedRect(g, primary ? Argb(245, 37, 99, 235) : Argb(220, 36, 44, 64), r.X, r.Y, r.Width, r.Height, 9f * s);
        DrawRoundedRect(g, primary ? Argb(230, 147, 197, 253) : Argb(90, 115, 138, 175), 1f * s, r.X, r.Y, r.Width, r.Height, 9f * s);
        DrawText(g, text, font, Argb(255, 245, 250, 255), r, StringAlignmentCenter, StringAlignmentCenter);
        _hits.Add(new SettingsHit(r, action));
    }

    private nint HandleWndProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_ERASEBKGND:
                return 1;
            case WM_PAINT:
                PaintWindow(hwnd);
                return 0;
            case WM_LBUTTONDOWN:
            {
                int cx = GET_X_LPARAM(lParam);
                int cy = GET_Y_LPARAM(lParam);
                foreach (var hit in _hits)
                {
                    if (!hit.Contains(cx, cy)) continue;
                    ExecuteHit(hit);
                    return 0;
                }
                if (GetCursorPos(out var pt))
                {
                    _dragging = true;
                    _dragOffX = pt.X - _winX;
                    _dragOffY = pt.Y - _winY;
                    SetCapture(hwnd);
                }
                return 0;
            }
            case WM_MOUSEMOVE:
                if (_dragging && GetCursorPos(out var ptM))
                {
                    _winX = ptM.X - _dragOffX;
                    _winY = ptM.Y - _dragOffY;
                    SetWindowPos(hwnd, 0, _winX, _winY, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                }
                return 0;
            case WM_LBUTTONUP:
                if (_dragging) { _dragging = false; ReleaseCapture(); }
                return 0;
            case WM_SETCURSOR:
                if (GetCursorPos(out var ptC) && ScreenToClient(hwnd, ref ptC))
                {
                    bool over = _hits.Any(h => h.Contains(ptC.X, ptC.Y));
                    SetCursor(LoadCursorW(0, over ? IDC_HAND : IDC_ARROW));
                    return 1;
                }
                break;
            case WM_KEYDOWN:
                if ((int)wParam == VK_ESCAPE)
                {
                    if (_dialogTitle is not null) DismissDialog();
                    else Hide();
                    return 0;
                }
                break;
            case 0x0010: // WM_CLOSE -> hide instead of destroy so re-opening is instant
                Hide();
                return 0;
            case WM_DPICHANGED:
                _dpi = (uint)(wParam & 0xFFFF);
                Redraw();
                return 0;
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private void ExecuteHit(SettingsHit hit)
    {
        switch (hit.Action)
        {
            case SettingsAction.Close: Hide(); return;
            case SettingsAction.SwitchTab: _activeTab = hit.IntVal; break;
            case SettingsAction.SelectInputMode: _host.SetInputModeFromSettings((InputMode)hit.IntVal); break;
            case SettingsAction.SelectScheme when hit.StrVal is not null: _host.SelectSchemeFromSettings(hit.StrVal); break;
            case SettingsAction.ToggleShowHud: _host.ToggleShowHudFromSettings(); break;
            case SettingsAction.ToggleAutoHideHud: _host.ToggleAutoHideHudFromSettings(); break;
            case SettingsAction.ToggleShapeHints: _host.ToggleShapeHintsFromSettings(); break;
            case SettingsAction.ToggleTopMost: _host.ToggleTopMostFromSettings(); break;
            case SettingsAction.ToggleClickThrough: _host.ToggleClickThroughFromSettings(); break;
            case SettingsAction.ToggleLiveHighlight: _host.ToggleLiveHighlightFromSettings(); break;
            case SettingsAction.SetOpacity: _host.SetOpacityFromSettings((byte)hit.IntVal); break;
            case SettingsAction.SetScale: _host.SetScaleFromSettings(hit.IntVal); break;
            case SettingsAction.ToggleAutoUpdate: _host.ToggleAutoUpdateFromSettings(); break;
            case SettingsAction.UpdateDictNow: _host.TriggerDictUpdateFromSettings(); break;
            case SettingsAction.ImportDict: _host.ShowImportDictFromSettings(); break;
            case SettingsAction.ImportRule: _host.ShowImportRuleFromSettings(); break;
            case SettingsAction.ExportRule: _host.ShowExportRuleFromSettings(); break;
            case SettingsAction.ToggleAutoStart: SetAutoStartEnabled(!IsAutoStartEnabled()); break;
            case SettingsAction.ToggleImeEnabled: _host.ToggleImeEnabledFromSettings(); break;
            case SettingsAction.ToggleChinesePunctuation: _host.ToggleChinesePunctuationFromSettings(); break;
            case SettingsAction.ToggleFullWidth: _host.ToggleFullWidthFromSettings(); break;
            case SettingsAction.ToggleTraditional: _host.ToggleTraditionalFromSettings(); break;
            case SettingsAction.CheckAppUpdate: _host.CheckAppUpdateFromSettings(); break;
            case SettingsAction.ResetTypingStats: _host.ResetTypingStatsFromSettings(); break;
            case SettingsAction.ToggleAiEnabled: _host.ToggleAiEnabledFromSettings(); break;
            case SettingsAction.ToggleAiRerank: _host.ToggleAiRerankFromSettings(); break;
            case SettingsAction.ToggleAiGhost: _host.ToggleAiGhostFromSettings(); break;
            case SettingsAction.SetAiIdleUnload: _host.SetAiIdleUnloadMinutesFromSettings(hit.IntVal); break;
            case SettingsAction.DownloadAiAssets: _host.DownloadAiAssetsFromSettings(); break;
            case SettingsAction.ImportLocalAiModel: _host.ImportLocalAiModelFromSettings(); break;
            case SettingsAction.UnloadAiModelNow: _host.UnloadAiModelNowFromSettings(); break;
            case SettingsAction.DialogPrimary:
            {
                var act = _dialogPrimaryAction;
                DismissDialog();
                act?.Invoke();
                return;
            }
            case SettingsAction.DialogDismiss:
                DismissDialog();
                return;
        }
        Redraw();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint StaticWndProc(nint hwnd, uint msg, nuint wParam, nint lParam) =>
        _instance is not null ? _instance.HandleWndProc(hwnd, msg, wParam, lParam) : DefWindowProcW(hwnd, msg, wParam, lParam);

    public void Dispose()
    {
        if (_hwnd != 0) DestroyWindow(_hwnd);
        if (_fontFamily != 0) GdipDeleteFontFamily(_fontFamily);
        _hwnd = 0;
        _fontFamily = 0;
    }
}
