using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ShuangpinIme.Core.Pinyin;
using ShuangpinIme.Core.Models;
using ShuangpinIme.Windows.Native;
using ShuangpinIme.Windows.Rendering;
using static ShuangpinIme.Windows.Native.GdiPlus;
using static ShuangpinIme.Windows.Native.Win32;

namespace ShuangpinIme.Windows.App;

internal enum SettingsAction
{
    None,
    Close,
    SwitchTab,
    MicCommand,
    EditVoiceKey,
    ResetVoiceKey,
    VoiceOption,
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
    StepScale,
    SetCandidateScale,
    StepCandidateScale,
    SetCandidateOpacity,
    SetThemeMode,
    SetThemePreset,
    SetCornerStyle,
    PickCustomColor,
    ResetCustomColors,
    SliderHudScale,
    SliderHudOpacity,
    SliderCandScale,
    SliderCandOpacity,
    ToggleAutoUpdate,
    UpdateDictNow,
    ImportDict,
    ImportNgram,
    DownloadRimeGrammar,
    ImportRule,
    ExportRule,
    ToggleAutoStart,
    ToggleImeEnabled,
    ToggleChinesePunctuation,
    ToggleFullWidth,
    ToggleTraditional,
    ToggleSymbolCandidates,
    CheckAppUpdate,
    ResetTypingStats,
    ToggleSentenceMemory,
    ToggleAppHabits,
    ToggleAdaptiveFuzzy,
    ToggleFuzzyPair,
    ManageSentences,
    SentencePage,
    DeleteSentence,
    CloseSentences,
    ClearHabits,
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

internal sealed unsafe partial class SettingsWindow : IDisposable
{
    private const string ClassName = "XiaoShuangSettingsWndClass";
    private const int BaseW = 768;
    private const int BaseH = 548;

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

    // Active slider drag state
    private SettingsAction _activeSlider;
    private RectF _activeSliderRect;

    // In-app modal dialog state
    private string? _dialogTitle;
    private string? _dialogBody;
    private string? _dialogPrimaryLabel;
    private string? _dialogSecondaryLabel;
    private Action? _dialogPrimaryAction;
    private bool _dialogIsError;
    private bool _manageSentences;
    private int _sentencePage;
    private IReadOnlyList<LearnedSentence> _visibleSentences = [];

    public bool IsVisible => _hwnd != 0 && _isVisible;

    private static readonly string[] TabNames = ["输入方案", "智能习惯", "主题与美化", "键盘提示窗", "打字评分", "词库与更新", "系统与常规", "语音输入"];
    private static readonly (InputMode Mode, string Title, string Sub)[] ModeCards =
    [
        (InputMode.HybridShuangpinAndQuanpin, "双拼 + 全拼混输", "同时支持双拼与全拼"),
        (InputMode.QuanpinOnly, "只用全拼", "标准全拼与简拼"),
        (InputMode.XiaoheYinXing, "小鹤音形", "双拼 + 鹤形首末字根"),
        (InputMode.ShuangpinOnly, "纯双拼", "严格两键双拼切分"),
        (InputMode.Wubi86, "五笔 86", "经典 86 版五笔字型"),
        (InputMode.WubiAndPinyin, "五笔 + 拼音混输", "五笔全拼无缝切换")
    ];

    private static readonly (ThemeMode Mode, string Label)[] ThemeModeItems =
    [
        (ThemeMode.FollowSystem, "跟随系统"),
        (ThemeMode.Dark, "深色"),
        (ThemeMode.Light, "浅色")
    ];

    private static readonly (CornerStyle Style, string Label)[] CornerItems =
    [
        (CornerStyle.Compact, "紧凑"),
        (CornerStyle.Standard, "标准"),
        (CornerStyle.Rounded, "圆润")
    ];

    private static readonly int[] QuickScaleItems = [75, 90, 100, 115, 130, 150];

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
        if (_activeTab == 7)
        {
            _devices = ImeHostApp.VoiceDevices();
            _host.GetVoiceCorrections(forceReload: true);
            if (_voiceSubTab == 2 && _host.MicInstalled) _host.EnsureMic();
        }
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

            ApplyDwmThemeAttribute();
            int round = DWMWCP_ROUND;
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
            ApplyDwmThemeAttribute();
            _isVisible = true;
            ShowWindow(_hwnd, 5); // SW_SHOW
            SetForegroundWindow(_hwnd);
        }

        Redraw();
    }

    private void ApplyDwmThemeAttribute()
    {
        if (_hwnd == 0) return;
        int dark = ThemeEngine.ResolveIsLight(_host.Config.ThemeMode) ? 0 : 1;
        DwmSetWindowAttribute(_hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, in dark, sizeof(int));
    }

    public void SyncSystemThemeAndRedraw()
    {
        ApplyDwmThemeAttribute();
        RedrawIfVisible();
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
            EndVoiceEdit();
            if (_activeTab == 7) _host.PauseMicDiscovery();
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
            var th = ThemeEngine.ResolveSettingsTheme(_host.Config);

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
                    GdipSetTextRenderingHint(g, TextRenderingHintClearTypeGridFit);
                    GdipGraphicsClear(g, th.CanvasBg);
                    DrawUi(g, w, h, s, th);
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

    private void DrawUi(nint g, int w, int h, float s, SettingsTheme th)
    {
        _hits.Clear();

        GdipCreateFont(_fontFamily, 17f * s, FontStyleBold, UnitPixel, out nint fBrand);
        GdipCreateFont(_fontFamily, 14f * s, FontStyleBold, UnitPixel, out nint fSection);
        GdipCreateFont(_fontFamily, 12.8f * s, FontStyleBold, UnitPixel, out nint fItemBold);
        GdipCreateFont(_fontFamily, 12.2f * s, FontStyleRegular, UnitPixel, out nint fItem);
        GdipCreateFont(_fontFamily, 10.5f * s, FontStyleRegular, UnitPixel, out nint fSub);
        GdipCreateFont(_fontFamily, 20f * s, FontStyleBold, UnitPixel, out nint fStat);

        try
        {
            FillRoundedRect(g, th.CanvasBg, 0, 0, w, h, 0);

            // Left sidebar
            float sideW = 180f * s;
            FillRoundedRect(g, th.SidebarBg, 0, 0, sideW, h, 0);
            GdipCreatePen1(th.SidebarSep, 1f * s, UnitPixel, out nint sepPen);
            GdipDrawLine(g, sepPen, sideW, 0, sideW, h);
            GdipDeletePen(sepPen);

            // Outer 1px crisp border
            DrawRoundedRect(g, th.OuterBorder, 1f * s, 0.5f, 0.5f, w - 1f, h - 1f, 0);

            // Brand badge
            FillRoundedRect(g, th.Accent, 14f * s, 20f * s, 30f * s, 30f * s, 8f * s);
            DrawText(g, "双", fBrand, th.AccentText, new RectF(14f * s, 20f * s, 30f * s, 30f * s), StringAlignmentCenter, StringAlignmentCenter);
            DrawText(g, "小双输入法 PLUS", fItemBold, th.TextPrimary, new RectF(50f * s, 18f * s, sideW - 54f * s, 20f * s), StringAlignmentNear, StringAlignmentCenter);
            DrawText(g, $"v{ImeHostApp.CurrentAppVersion} · 设置中心", fSub, th.TextMuted, new RectF(50f * s, 38f * s, sideW - 54f * s, 16f * s), StringAlignmentNear, StringAlignmentCenter);

            // Sidebar tabs
            float tabY = 76f * s;
            int tabCount = TabNames.Length - (_host.VoiceInstalled || _host.MicInstalled ? 0 : 1);
            for (int i = 0; i < tabCount; i++)
            {
                bool active = i == _activeTab;
                var tr = new RectF(12f * s, tabY + i * 38f * s, sideW - 24f * s, 33f * s);
                FillRoundedRect(g, active ? th.Accent : th.TabIdleBg, tr.X, tr.Y, tr.Width, tr.Height, 9f * s);
                DrawText(g, TabNames[i], active ? fItemBold : fItem, active ? th.AccentText : th.TabIdleFg,
                    new RectF(tr.X + 14f * s, tr.Y, tr.Width - 20f * s, tr.Height), StringAlignmentNear, StringAlignmentCenter);
                _hits.Add(new SettingsHit(tr, SettingsAction.SwitchTab, i));
            }

            // Close button (top right)
            var closeRect = new RectF(w - 40f * s, 14f * s, 26f * s, 26f * s);
            FillRoundedRect(g, th.CloseBg, closeRect.X, closeRect.Y, closeRect.Width, closeRect.Height, 7f * s);
            DrawText(g, "×", fSection, th.CloseFg, closeRect, StringAlignmentCenter, StringAlignmentCenter);
            _hits.Add(new SettingsHit(closeRect, SettingsAction.Close));

            // Right content area
            float cx = sideW + 22f * s;
            float cw = w - cx - 22f * s;
            float cy = 20f * s;

            switch (_activeTab)
            {
                case 0: DrawSchemesTab(g, cx, cy, cw, s, th, fSection, fItemBold, fItem, fSub); break;
                case 1: DrawHabitsTab(g, cx, cy, cw, s, th, fSection, fItemBold, fItem, fSub); break;
                case 2: DrawBeautifyTab(g, cx, cy, cw, s, th, fSection, fItemBold, fItem, fSub); break;
                case 3: DrawHudTab(g, cx, cy, cw, s, th, fSection, fItemBold, fItem, fSub); break;
                case 4: DrawStatsTab(g, cx, cy, cw, s, th, fBrand, fSection, fItemBold, fItem, fSub, fStat); break;
                case 5: DrawLexiconTab(g, cx, cy, cw, s, th, fSection, fItemBold, fItem, fSub, fStat); break;
                case 7: DrawMicTab(g, cx, cy, cw, s, th, fSection, fItemBold, fItem, fSub); break;
                default: DrawSystemTab(g, cx, cy, cw, s, th, fSection, fItemBold, fItem, fSub); break;
            }

            if (_dialogTitle is not null)
                DrawModalOverlay(g, w, h, s, th, fSection, fItemBold, fItem);
            else if (_manageSentences)
                DrawSentencesOverlay(g, w, h, s, th, fSection, fItem, fSub);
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

    private void DrawSchemesTab(nint g, float x, float y, float w, float s, SettingsTheme th, nint fSec, nint fBold, nint fNorm, nint fSub)
    {
        DrawText(g, "输入模式", fSec, th.TextPrimary, new RectF(x, y, w, 24f * s), StringAlignmentNear, StringAlignmentCenter);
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
            FillRoundedRect(g, active ? th.CardActiveBg : th.CardBg, rect.X, rect.Y, rect.Width, rect.Height, 10f * s);
            DrawRoundedRect(g, active ? th.CardActiveBorder : th.CardBorder, 1.1f * s, rect.X, rect.Y, rect.Width, rect.Height, 10f * s);

            DrawText(g, ModeCards[i].Title, fBold, active ? th.AccentText : th.TextPrimary, new RectF(rect.X + 10f * s, rect.Y + 8f * s, rect.Width - 16f * s, 20f * s), StringAlignmentNear, StringAlignmentCenter);
            DrawText(g, ModeCards[i].Sub, fSub, active ? th.CardActiveSub : th.TextMuted, new RectF(rect.X + 10f * s, rect.Y + 29f * s, rect.Width - 16f * s, 18f * s), StringAlignmentNear, StringAlignmentCenter);
            _hits.Add(new SettingsHit(rect, SettingsAction.SelectInputMode, (int)ModeCards[i].Mode));
        }

        y += 2 * (cardH + gap) + 18f * s;
        DrawText(g, "主流双拼方案（点击即刻切换）", fSec, th.TextPrimary, new RectF(x, y, w, 24f * s), StringAlignmentNear, StringAlignmentCenter);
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

            FillRoundedRect(g, active ? th.CardActiveBg : th.CardBg, rect.X, rect.Y, rect.Width, rect.Height, 9f * s);
            DrawRoundedRect(g, active ? th.CardActiveBorder : th.CardBorder, 1f * s, rect.X, rect.Y, rect.Width, rect.Height, 9f * s);
            DrawText(g, sc.Name, active ? fBold : fNorm, active ? th.AccentText : th.TextPrimary, rect, StringAlignmentCenter, StringAlignmentCenter);
            _hits.Add(new SettingsHit(rect, SettingsAction.SelectScheme, 0, sc.Id));
        }
    }

    private void DrawBeautifyTab(nint g, float x, float y, float w, float s, SettingsTheme th, nint fSec, nint fBold, nint fNorm, nint fSub)
    {
        var cfg = _host.Config;
        var candTheme = ThemeEngine.ResolveCandidateTheme(cfg);
        var hudTheme = ThemeEngine.ResolveHudTheme(cfg);

        // Header + Theme Mode segmented control + Corner Style
        DrawText(g, "主题与美化", fSec, th.TextPrimary, new RectF(x, y, 160f * s, 24f * s), StringAlignmentNear, StringAlignmentCenter);
        string resolvedTag = cfg.ThemeMode == ThemeMode.FollowSystem
            ? $"系统当前：{(ThemeEngine.ResolveIsLight(cfg.ThemeMode) ? "浅色" : "深色")}"
            : "";
        if (!string.IsNullOrEmpty(resolvedTag))
            DrawText(g, resolvedTag, fSub, th.TextMuted, new RectF(x + 96f * s, y + 2f * s, 160f * s, 22f * s), StringAlignmentNear, StringAlignmentCenter);
        y += 30f * s;

        // Row 1: Theme Mode (left) + Corner Style (right)
        float modeBtnW = 72f * s;
        float btnH = 28f * s;
        float mx = x;
        for (int i = 0; i < ThemeModeItems.Length; i++)
        {
            bool cur = cfg.ThemeMode == ThemeModeItems[i].Mode;
            var r = new RectF(mx, y, modeBtnW, btnH);
            FillRoundedRect(g, cur ? th.Accent : th.CardBg, r.X, r.Y, r.Width, r.Height, 7f * s);
            DrawRoundedRect(g, cur ? th.AccentBorder : th.CardBorder, 1f * s, r.X, r.Y, r.Width, r.Height, 7f * s);
            DrawText(g, ThemeModeItems[i].Label, cur ? fBold : fNorm, cur ? th.AccentText : th.TextPrimary, r, StringAlignmentCenter, StringAlignmentCenter);
            _hits.Add(new SettingsHit(r, SettingsAction.SetThemeMode, (int)ThemeModeItems[i].Mode));
            mx += modeBtnW + 6f * s;
        }

        // Right: Corner Style chips
        float cornerW = 54f * s;
        float cornerTotalW = cornerW * 3 + 12f * s;
        float cxRight = x + w - cornerTotalW;
        DrawText(g, "圆角", fSub, th.TextMuted, new RectF(cxRight - 36f * s, y, 32f * s, btnH), StringAlignmentFar, StringAlignmentCenter);
        for (int i = 0; i < CornerItems.Length; i++)
        {
            bool cur = cfg.CornerStyle == CornerItems[i].Style;
            var r = new RectF(cxRight + i * (cornerW + 6f * s), y, cornerW, btnH);
            FillRoundedRect(g, cur ? th.Accent : th.CardBg, r.X, r.Y, r.Width, r.Height, 7f * s);
            DrawRoundedRect(g, cur ? th.AccentBorder : th.CardBorder, 1f * s, r.X, r.Y, r.Width, r.Height, 7f * s);
            DrawText(g, CornerItems[i].Label, cur ? fBold : fNorm, cur ? th.AccentText : th.TextPrimary, r, StringAlignmentCenter, StringAlignmentCenter);
            _hits.Add(new SettingsHit(r, SettingsAction.SetCornerStyle, (int)CornerItems[i].Style));
        }

        y += 36f * s;

        // Row 2: Theme Color Presets
        float pGap = 6f * s;
        float pW = (w - pGap * (ThemeEngine.Presets.Length - 1)) / ThemeEngine.Presets.Length;
        float pH = 30f * s;
        for (int i = 0; i < ThemeEngine.Presets.Length; i++)
        {
            var preset = ThemeEngine.Presets[i];
            bool cur = string.Equals(cfg.ThemePreset, preset.Id, StringComparison.OrdinalIgnoreCase);
            var r = new RectF(x + i * (pW + pGap), y, pW, pH);
            FillRoundedRect(g, cur ? th.ChipActiveBg : th.CardBg, r.X, r.Y, r.Width, r.Height, 8f * s);
            DrawRoundedRect(g, cur ? th.ChipActiveBorder : th.CardBorder, cur ? 1.4f * s : 1f * s, r.X, r.Y, r.Width, r.Height, 8f * s);

            RgbColor dotRgb = ThemeEngine.GetPresetAccent(preset.Id);
            float dotS = 11f * s;
            FillRoundedRect(g, dotRgb.ToArgb(255), r.X + 8f * s, r.Y + (pH - dotS) / 2f, dotS, dotS, dotS / 2f);
            DrawText(g, preset.Name, cur ? fBold : fNorm, th.TextPrimary,
                new RectF(r.X + 22f * s, r.Y, r.Width - 26f * s, r.Height), StringAlignmentNear, StringAlignmentCenter);
            _hits.Add(new SettingsHit(r, SettingsAction.SetThemePreset, 0, preset.Id));
        }

        y += 40f * s;

        // Live Preview Card (Candidate Bar + Mini Keyboard HUD side by side)
        float prevH = 88f * s;
        FillRoundedRect(g, th.CardBg, x, y, w, prevH, 11f * s);
        DrawRoundedRect(g, th.CardBorder, 1f * s, x, y, w, prevH, 11f * s);
        DrawLiveThemePreview(g, x + 12f * s, y + 10f * s, w - 24f * s, prevH - 20f * s, s, candTheme, hudTheme, fBold, fNorm, fSub);
        y += prevH + 14f * s;

        // Custom Colors Section Header + Reset button
        DrawText(g, "自定义颜色（点击色块调色）", fBold, th.TextPrimary, new RectF(x, y, 240f * s, 24f * s), StringAlignmentNear, StringAlignmentCenter);
        bool hasCustom = !string.IsNullOrEmpty(cfg.CandidateBgColor) || !string.IsNullOrEmpty(cfg.CandidateTextColor) ||
                         !string.IsNullOrEmpty(cfg.CandidateAccentColor) || !string.IsNullOrEmpty(cfg.HudBgColor) ||
                         !string.IsNullOrEmpty(cfg.HudKeyColor) || !string.IsNullOrEmpty(cfg.HudAccentColor);
        var resetRect = new RectF(x + w - 92f * s, y - 1f * s, 92f * s, 24f * s);
        FillRoundedRect(g, hasCustom ? th.ChipActiveBg : th.ChipBg, resetRect.X, resetRect.Y, resetRect.Width, resetRect.Height, 6f * s);
        DrawRoundedRect(g, hasCustom ? th.ChipActiveBorder : th.CardBorder, 1f * s, resetRect.X, resetRect.Y, resetRect.Width, resetRect.Height, 6f * s);
        DrawText(g, "恢复默认", fSub, hasCustom ? th.TextPrimary : th.TextMuted, resetRect, StringAlignmentCenter, StringAlignmentCenter);
        if (hasCustom) _hits.Add(new SettingsHit(resetRect, SettingsAction.ResetCustomColors));
        y += 30f * s;

        // Two side-by-side color groups: 输入框颜色 | 提示框颜色
        float colGap = 10f * s;
        float colW = (w - colGap) / 2f;
        float grpH = 114f * s;

        DrawColorGroupCard(g, x, y, colW, grpH, s, th, "输入框（候选窗）",
            [
                ("背景色", "candBg", candTheme.BaseBg, cfg.CandidateBgColor is not null),
                ("文字色", "candText", candTheme.BaseText, cfg.CandidateTextColor is not null),
                ("强调色", "candAccent", candTheme.BaseAccent, cfg.CandidateAccentColor is not null)
            ], fBold, fSub);

        DrawColorGroupCard(g, x + colW + colGap, y, colW, grpH, s, th, "提示框（键盘窗）",
            [
                ("背景色", "hudBg", hudTheme.BaseBg, cfg.HudBgColor is not null),
                ("键帽色", "hudKey", hudTheme.BaseKey, cfg.HudKeyColor is not null),
                ("高亮色", "hudAccent", hudTheme.BaseAccent, cfg.HudAccentColor is not null)
            ], fBold, fSub);

        y += grpH + 14f * s;

        // Candidate bar size & opacity sliders
        int candPct = Math.Clamp(cfg.CandidateScalePercent, 75, 160);
        y = DrawSliderRow(g, x, y, w, s, th, "输入框大小", $"{candPct}%",
            (candPct - 75f) / (160f - 75f), SettingsAction.SliderCandScale,
            SettingsAction.StepCandidateScale, true, fBold, fNorm, fSub);

        byte candAlpha = Math.Clamp(cfg.CandidateOpacity, (byte)120, (byte)255);
        int candAlphaPct = (int)MathF.Round(candAlpha / 255f * 100f);
        DrawSliderRow(g, x, y, w, s, th, "输入框不透明度", $"{candAlphaPct}%",
            (candAlpha - 120f) / (255f - 120f), SettingsAction.SliderCandOpacity,
            SettingsAction.None, true, fBold, fNorm, fSub);
    }

    private void DrawLiveThemePreview(nint g, float x, float y, float w, float h, float s, CandidateTheme ct, HudTheme ht, nint fBold, nint fNorm, nint fSub)
    {
        float gap = 14f * s;
        float leftW = w * 0.52f;
        float rightW = w - leftW - gap;

        // Left: Mini Candidate Bar Preview
        float cr = MathF.Min(ct.CornerRadius * 0.85f * s, 12f * s);
        FillRoundedRect(g, ct.Shadow, x, y + 1.5f * s, leftW, h, cr);
        FillRoundedRect(g, ct.Bg, x, y, leftW, h - 1f * s, cr);
        DrawRoundedRect(g, ct.Border, 1.2f * s, x, y, leftW, h - 1f * s, cr);

        DrawText(g, "shuang'pin", fBold, ct.Preedit, new RectF(x + 10f * s, y + 5f * s, leftW - 60f * s, 18f * s), StringAlignmentNear, StringAlignmentCenter);
        DrawText(g, "1/4", fSub, ct.PageText, new RectF(x + leftW - 44f * s, y + 5f * s, 34f * s, 18f * s), StringAlignmentFar, StringAlignmentCenter);

        GdipCreatePen1(ct.Divider, 1f * s, UnitPixel, out nint pen);
        GdipDrawLine(g, pen, x + 10f * s, y + 26f * s, x + leftW - 10f * s, y + 26f * s);
        GdipDeletePen(pen);

        float hlY = y + 32f * s;
        float hlH = 27f * s;
        float itemR = MathF.Min(ct.ItemCornerRadius * 0.85f * s, 8f * s);
        FillRoundedRect(g, ct.HighlightBg, x + 10f * s, hlY, 68f * s, hlH, itemR);
        DrawText(g, "1.双拼", fBold, ct.HighlightText, new RectF(x + 14f * s, hlY, 60f * s, hlH), StringAlignmentCenter, StringAlignmentCenter);
        DrawText(g, "2.爽", fNorm, ct.CandText, new RectF(x + 86f * s, hlY, 44f * s, hlH), StringAlignmentNear, StringAlignmentCenter);
        DrawText(g, "3.霜", fNorm, ct.CandText, new RectF(x + 132f * s, hlY, 44f * s, hlH), StringAlignmentNear, StringAlignmentCenter);

        // Right: Mini Keyboard HUD Preview
        float rx = x + leftW + gap;
        float hr = MathF.Min(ht.CornerRadius * 0.8f * s, 13f * s);
        FillRoundedRect(g, ht.Bg, rx, y, rightW, h - 1f * s, hr);
        DrawRoundedRect(g, ht.Border, 1.2f * s, rx, y, rightW, h - 1f * s, hr);

        string[] keys = ["Q", "W", "E"];
        string[] finals = ["iu", "ei", "e"];
        float kw = (rightW - 28f * s) / 3f;
        float kh = h - 18f * s;
        float ky = y + 9f * s;
        float kr = MathF.Min(ht.KeyCornerRadius * 0.85f * s, 9f * s);
        for (int i = 0; i < 3; i++)
        {
            float kx = rx + 8f * s + i * (kw + 6f * s);
            bool pressed = i == 1;
            FillRoundedRect(g, pressed ? ht.KeyPressedBg : ht.KeyBg, kx, ky, kw, kh, kr);
            DrawRoundedRect(g, pressed ? ht.KeyPressedBorder : ht.KeyBorder, pressed ? 1.4f * s : 1f * s, kx, ky, kw, kh, kr);
            DrawText(g, keys[i], fBold, pressed ? ht.KeyLetterPressed : ht.KeyLetter, new RectF(kx + 5f * s, ky + 3f * s, 20f * s, 16f * s), StringAlignmentNear, StringAlignmentNear);
            DrawText(g, finals[i], fSub, pressed ? ht.KeyFinalPressed1 : ht.KeyFinal1, new RectF(kx, ky + 22f * s, kw, 20f * s), StringAlignmentCenter, StringAlignmentCenter);
        }
    }

    private void DrawColorGroupCard(
        nint g, float x, float y, float w, float h, float s, SettingsTheme th,
        string title, (string Label, string Key, RgbColor Current, bool IsCustom)[] items,
        nint fBold, nint fSub)
    {
        FillRoundedRect(g, th.CardBg, x, y, w, h, 10f * s);
        DrawRoundedRect(g, th.CardBorder, 1f * s, x, y, w, h, 10f * s);
        DrawText(g, title, fBold, th.TextPrimary, new RectF(x + 12f * s, y + 8f * s, w - 24f * s, 20f * s), StringAlignmentNear, StringAlignmentCenter);

        float itemGap = 7f * s;
        float itemW = (w - 24f * s - itemGap * (items.Length - 1)) / items.Length;
        float itemY = y + 34f * s;
        float itemH = h - 44f * s;

        for (int i = 0; i < items.Length; i++)
        {
            var it = items[i];
            var r = new RectF(x + 12f * s + i * (itemW + itemGap), itemY, itemW, itemH);
            FillRoundedRect(g, th.ChipBg, r.X, r.Y, r.Width, r.Height, 8f * s);
            DrawRoundedRect(g, it.IsCustom ? th.ChipActiveBorder : th.CardBorder, it.IsCustom ? 1.3f * s : 1f * s, r.X, r.Y, r.Width, r.Height, 8f * s);

            // Color swatch rectangle
            float swW = r.Width - 14f * s;
            float swH = 22f * s;
            FillRoundedRect(g, it.Current.ToArgb(255), r.X + 7f * s, r.Y + 7f * s, swW, swH, 5f * s);
            DrawRoundedRect(g, th.CardBorder, 1f * s, r.X + 7f * s, r.Y + 7f * s, swW, swH, 5f * s);

            DrawText(g, it.Label, fSub, th.TextPrimary, new RectF(r.X, r.Y + 32f * s, r.Width, 16f * s), StringAlignmentCenter, StringAlignmentCenter);
            DrawText(g, it.IsCustom ? it.Current.ToHex() : "跟随主题", fSub, th.TextMuted, new RectF(r.X, r.Y + 48f * s, r.Width, 15f * s), StringAlignmentCenter, StringAlignmentCenter);

            _hits.Add(new SettingsHit(r, SettingsAction.PickCustomColor, 0, it.Key));
        }
    }

    private void DrawHudTab(nint g, float x, float y, float w, float s, SettingsTheme th, nint fSec, nint fBold, nint fNorm, nint fSub)
    {
        DrawText(g, "键盘提示悬浮窗", fSec, th.TextPrimary, new RectF(x, y, w, 24f * s), StringAlignmentNear, StringAlignmentCenter);
        y += 28f * s;

        var cfg = _host.Config;
        y = DrawToggleRow(g, x, y, w, s, th, "开启键盘提示悬浮窗", "总开关：关闭后打字也不会弹出键盘提示 (Ctrl+Alt+P)", cfg.ShowHud, SettingsAction.ToggleShowHud, fBold, fSub, enabled: true);

        float subX = x + 12f * s;
        float subW = w - 12f * s;
        bool subEnabled = cfg.ShowHud;
        y = DrawToggleRow(g, subX, y, subW, s, th, "仅打字时自动弹出", "空闲 1.8 秒后自动隐藏，关闭则常驻桌面", cfg.AutoHideHudWhenIdle, SettingsAction.ToggleAutoHideHud, fBold, fSub, enabled: subEnabled);
        y = DrawToggleRow(g, subX, y, subW, s, th, "显示鹤形 / 五笔字根口诀", "在键帽上同步展示辅助码与字根提示", cfg.ShowShapeHintsOnHud, SettingsAction.ToggleShapeHints, fBold, fSub, enabled: subEnabled);
        y = DrawToggleRow(g, subX, y, subW, s, th, "实时按键高亮", "敲击键盘时同步点亮悬浮键帽", cfg.LiveHighlight, SettingsAction.ToggleLiveHighlight, fBold, fSub, enabled: subEnabled);

        float chipW = (subW - 10f * s) / 2f;
        float chipH = 36f * s;
        DrawMiniSwitchChip(g, subX, y, chipW, chipH, s, th, "悬浮窗置顶", cfg.AlwaysOnTop, SettingsAction.ToggleTopMost, fNorm, subEnabled);
        DrawMiniSwitchChip(g, subX + chipW + 10f * s, y, chipW, chipH, s, th, "鼠标穿透 (Ctrl+Alt+T)", cfg.ClickThrough, SettingsAction.ToggleClickThrough, fNorm, subEnabled);
        y += chipH + 14f * s;

        // Smooth HUD Size Slider (60% ~ 160%) + Quick scale buttons
        int scalePct = Math.Clamp(cfg.ScalePercent, 60, 160);
        y = DrawSliderRow(g, subX, y, subW, s, th, "提示框大小", $"{scalePct}%",
            (scalePct - 60f) / (160f - 60f), SettingsAction.SliderHudScale,
            SettingsAction.StepScale, subEnabled, fBold, fNorm, fSub);

        // Quick preset scale chips
        float qGap = 6f * s;
        float qW = (subW - qGap * (QuickScaleItems.Length - 1)) / QuickScaleItems.Length;
        for (int i = 0; i < QuickScaleItems.Length; i++)
        {
            bool cur = scalePct == QuickScaleItems[i];
            var r = new RectF(subX + i * (qW + qGap), y - 2f * s, qW, 24f * s);
            uint bg = !subEnabled ? th.CardDisabledBg : (cur ? th.Accent : th.ChipBg);
            FillRoundedRect(g, bg, r.X, r.Y, r.Width, r.Height, 6f * s);
            DrawText(g, $"{QuickScaleItems[i]}%", fSub, !subEnabled ? th.TextDisabled : (cur ? th.AccentText : th.TextPrimary), r, StringAlignmentCenter, StringAlignmentCenter);
            if (subEnabled) _hits.Add(new SettingsHit(r, SettingsAction.SetScale, QuickScaleItems[i]));
        }
        y += 30f * s;

        // Smooth HUD Opacity Slider (30% ~ 100%)
        byte alpha = Math.Clamp(cfg.Opacity, (byte)75, (byte)255);
        int alphaPct = (int)MathF.Round(alpha / 255f * 100f);
        y = DrawSliderRow(g, subX, y, subW, s, th, "提示框不透明度", $"{alphaPct}%",
            (alpha - 75f) / (255f - 75f), SettingsAction.SliderHudOpacity,
            SettingsAction.None, subEnabled, fBold, fNorm, fSub);

        DrawText(g, "小技巧：在悬浮提示框上按住 Ctrl + 滚轮，或拖动右下角缩放柄，可直接调节大小；滚轮调节透明度。",
            fSub, th.TextMuted, new RectF(subX, y + 2f * s, subW, 20f * s), StringAlignmentNear, StringAlignmentCenter);
    }

    private float DrawSliderRow(
        nint g, float x, float y, float w, float s, SettingsTheme th,
        string label, string valueLabel, float ratio,
        SettingsAction sliderAction, SettingsAction stepAction, bool enabled,
        nint fBold, nint fNorm, nint fSub)
    {
        float h = 34f * s;
        float labelW = 96f * s;
        float valW = 48f * s;
        float stepBtnW = stepAction != SettingsAction.None ? 24f * s : 0f;
        float stepGap = stepAction != SettingsAction.None ? 6f * s : 0f;

        DrawText(g, label, fBold, enabled ? th.TextPrimary : th.TextDisabled,
            new RectF(x, y, labelW, h), StringAlignmentNear, StringAlignmentCenter);

        float trackLeft = x + labelW + (stepAction != SettingsAction.None ? stepBtnW + stepGap : 0f);
        float trackRight = x + w - valW - (stepAction != SettingsAction.None ? stepBtnW + stepGap : 0f);
        float trackW = MathF.Max(60f * s, trackRight - trackLeft);
        float trackH = 6f * s;
        float trackY = y + (h - trackH) / 2f;

        if (stepAction != SettingsAction.None)
        {
            var minusR = new RectF(x + labelW, y + 5f * s, stepBtnW, 24f * s);
            FillRoundedRect(g, enabled ? th.ChipBg : th.CardDisabledBg, minusR.X, minusR.Y, minusR.Width, minusR.Height, 6f * s);
            DrawRoundedRect(g, th.CardBorder, 1f * s, minusR.X, minusR.Y, minusR.Width, minusR.Height, 6f * s);
            DrawText(g, "−", fNorm, enabled ? th.TextPrimary : th.TextDisabled, minusR, StringAlignmentCenter, StringAlignmentCenter);
            if (enabled) _hits.Add(new SettingsHit(minusR, stepAction, -5));

            var plusR = new RectF(trackRight + stepGap, y + 5f * s, stepBtnW, 24f * s);
            FillRoundedRect(g, enabled ? th.ChipBg : th.CardDisabledBg, plusR.X, plusR.Y, plusR.Width, plusR.Height, 6f * s);
            DrawRoundedRect(g, th.CardBorder, 1f * s, plusR.X, plusR.Y, plusR.Width, plusR.Height, 6f * s);
            DrawText(g, "+", fNorm, enabled ? th.TextPrimary : th.TextDisabled, plusR, StringAlignmentCenter, StringAlignmentCenter);
            if (enabled) _hits.Add(new SettingsHit(plusR, stepAction, 5));
        }

        // Slider track
        float clamped = Math.Clamp(ratio, 0f, 1f);
        FillRoundedRect(g, th.SliderTrack, trackLeft, trackY, trackW, trackH, trackH / 2f);
        float fillW = MathF.Max(trackH, trackW * clamped);
        FillRoundedRect(g, enabled ? th.SliderFill : th.ToggleDisabledTrack, trackLeft, trackY, fillW, trackH, trackH / 2f);

        // Thumb
        float thumbD = 16f * s;
        float thumbX = trackLeft + trackW * clamped - thumbD / 2f;
        float thumbY = y + (h - thumbD) / 2f;
        FillRoundedRect(g, enabled ? th.SliderThumb : th.CardDisabledBg, thumbX, thumbY, thumbD, thumbD, thumbD / 2f);
        DrawRoundedRect(g, enabled ? th.AccentBorder : th.CardBorder, 1.5f * s, thumbX, thumbY, thumbD, thumbD, thumbD / 2f);

        if (enabled)
            _hits.Add(new SettingsHit(new RectF(trackLeft - 6f * s, y, trackW + 12f * s, h), sliderAction));

        DrawText(g, valueLabel, fSub, enabled ? th.TextSecondary : th.TextDisabled,
            new RectF(x + w - valW + 4f * s, y, valW - 4f * s, h), StringAlignmentFar, StringAlignmentCenter);

        return y + h + 4f * s;
    }

    private void DrawMiniSwitchChip(nint g, float x, float y, float w, float h, float s, SettingsTheme th, string label, bool isOn, SettingsAction action, nint font, bool enabled)
    {
        var r = new RectF(x, y, w, h);
        uint bg = !enabled ? th.CardDisabledBg : (isOn ? th.ChipActiveBg : th.CardBg);
        uint border = !enabled ? th.CardBorder : (isOn ? th.ChipActiveBorder : th.CardBorder);
        FillRoundedRect(g, bg, r.X, r.Y, r.Width, r.Height, 9f * s);
        DrawRoundedRect(g, border, 1f * s, r.X, r.Y, r.Width, r.Height, 9f * s);
        DrawText(g, label, font, enabled ? th.TextPrimary : th.TextDisabled,
            new RectF(x + 12f * s, y, w - 54f * s, h), StringAlignmentNear, StringAlignmentCenter);
        string st = isOn ? "开" : "关";
        DrawText(g, st, font, !enabled ? th.TextDisabled : (isOn ? Argb(255, 16, 185, 129) : th.TextMuted),
            new RectF(x + w - 38f * s, y, 28f * s, h), StringAlignmentFar, StringAlignmentCenter);
        if (enabled) _hits.Add(new SettingsHit(r, action));
    }

    private void DrawStatsTab(nint g, float x, float y, float w, float s, SettingsTheme th, nint fBrand, nint fSec, nint fBold, nint fNorm, nint fSub, nint fStat)
    {
        var st = _host.GetTypingScore();
        bool hasSample = st.SessionChars > 0;
        string speed = hasSample ? $"{st.CurrentCpm} 字/分" : "—";
        string accuracy = hasSample ? $"{st.AccuracyPercent:F1}%" : "—";
        string firstChoice = hasSample ? $"{st.FirstChoicePercent:F1}%" : "—";
        DrawText(g, "打字速度与准确率评分", fSec, th.TextPrimary, new RectF(x, y, w, 24f * s), StringAlignmentNear, StringAlignmentCenter);
        y += 32f * s;

        float heroH = 92f * s;
        FillRoundedRect(g, th.CardBg, x, y, w, heroH, 12f * s);
        DrawRoundedRect(g, th.AccentBorder, 1.2f * s, x, y, w, heroH, 12f * s);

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
        DrawText(g, rating, fBrand, th.TextPrimary,
            new RectF(x + 94f * s, y + 18f * s, w - 110f * s, 26f * s), StringAlignmentNear, StringAlignmentCenter);
        DrawText(g, $"近期速度 {speed}  ·  准确率 {accuracy}  ·  首选命中 {firstChoice}", fNorm, th.TextMuted,
            new RectF(x + 94f * s, y + 50f * s, w - 110f * s, 22f * s), StringAlignmentNear, StringAlignmentCenter);

        y += heroH + 16f * s;

        float gap = 12f * s;
        float cw = (w - gap) / 2f;
        float ch = 88f * s;

        DrawDetailStatCard(g, x, y, cw, ch, s, th, speed, "近期打字速度", $"历史最高：{st.PeakCpm} 字/分", Argb(255, 14, 165, 233), fStat, fBold, fSub);
        DrawDetailStatCard(g, x + cw + gap, y, cw, ch, s, th, accuracy, "输入准确率", $"累计退格修正：{st.TotalBackspaces:N0} 次", Argb(255, 16, 185, 129), fStat, fBold, fSub);
        y += ch + gap;

        DrawDetailStatCard(g, x, y, cw, ch, s, th, firstChoice, "首选直接命中率", hasSample ? $"平均码长：{st.KeysPerChar:F2} 键/字" : "平均码长：—", Argb(255, 234, 150, 16), fStat, fBold, fSub);
        DrawDetailStatCard(g, x + cw + gap, y, cw, ch, s, th, $"{st.TotalChars:N0} 字", "累计输入总字数", $"本次会话：{st.SessionChars:N0} 字", Argb(255, 139, 92, 246), fStat, fBold, fSub);
        y += ch + 18f * s;

        DrawActionButton(g, x, y, 160f * s, 36f * s, s, th, "重置本次会话统计", false, SettingsAction.ResetTypingStats, fNorm);
        DrawText(g, "评分规则：速度占 45% + 准确率占 35% + 首选命中率占 20%", fSub, th.TextMuted,
            new RectF(x + 172f * s, y, w - 172f * s, 36f * s), StringAlignmentNear, StringAlignmentCenter);
    }

    private static void DrawDetailStatCard(nint g, float x, float y, float w, float h, float s, SettingsTheme th, string value, string title, string sub, uint accent, nint fStat, nint fBold, nint fSub)
    {
        FillRoundedRect(g, th.CardBg, x, y, w, h, 11f * s);
        DrawRoundedRect(g, th.CardBorder, 1f * s, x, y, w, h, 11f * s);
        DrawText(g, value, fStat, accent, new RectF(x + 16f * s, y + 10f * s, w - 32f * s, 30f * s), StringAlignmentNear, StringAlignmentCenter);
        DrawText(g, title, fBold, th.TextPrimary, new RectF(x + 16f * s, y + 42f * s, w - 32f * s, 18f * s), StringAlignmentNear, StringAlignmentCenter);
        DrawText(g, sub, fSub, th.TextMuted, new RectF(x + 16f * s, y + 62f * s, w - 32f * s, 16f * s), StringAlignmentNear, StringAlignmentCenter);
    }

    private void DrawLexiconTab(nint g, float x, float y, float w, float s, SettingsTheme th, nint fSec, nint fBold, nint fNorm, nint fSub, nint fStat)
    {
        DrawText(g, "词库状态概览", fSec, th.TextPrimary, new RectF(x, y, w, 24f * s), StringAlignmentNear, StringAlignmentCenter);
        y += 34f * s;

        float gap = 10f * s;
        float mw = (w - gap * 3) / 4f;
        float mh = 72f * s;
        string wubiStat = _host.WubiWordCount > 0 ? _host.WubiWordCount.ToString("N0") : "按需加载";
        DrawStatCard(g, x, y, mw, mh, s, th, _host.PinyinWordCount.ToString("N0"), "高频拼音词条", Argb(255, 14, 165, 233), fBold, fSub);
        DrawStatCard(g, x + (mw + gap), y, mw, mh, s, th, wubiStat, "五笔 86 词库", Argb(255, 16, 185, 129), fBold, fSub);
        DrawStatCard(g, x + (mw + gap) * 2, y, mw, mh, s, th, _host.NgramTotalCount.ToString("N0"), "N-gram 语法", Argb(255, 139, 92, 246), fBold, fSub);
        DrawStatCard(g, x + (mw + gap) * 3, y, mw, mh, s, th, _host.UserLearnedCount.ToString("N0"), "个人习惯自学", Argb(255, 234, 150, 16), fBold, fSub);

        y += mh + 16f * s;
        y = DrawToggleRow(g, x, y, w, s, th, $"自动定期更新雾凇词库 (每{_host.Config.AutoUpdateIntervalDays}天)", "后台静默同步最新开源词库，不打扰打字", _host.Config.AutoUpdateDicts, SettingsAction.ToggleAutoUpdate, fBold, fSub);

        y += 10f * s;
        DrawText(g, "词库、语法模型与规则管理", fSec, th.TextPrimary, new RectF(x, y, w, 24f * s), StringAlignmentNear, StringAlignmentCenter);
        y += 30f * s;

        float bw = (w - gap) / 2f;
        float bh = 38f * s;
        DrawActionButton(g, x, y, bw, bh, s, th, _host.IsUpdatingDict ? "正在更新中..." : "立即在线更新雾凇词库", true, SettingsAction.UpdateDictNow, fBold);
        DrawActionButton(g, x + bw + gap, y, bw, bh, s, th, "导入词库 (.scel / .dict.yaml / .txt)", false, SettingsAction.ImportDict, fNorm);
        y += bh + gap;
        DrawActionButton(g, x, y, bw, bh, s, th, "导入 N-gram 模型", false, SettingsAction.ImportNgram, fNorm);
        string grammarLabel = _host.HasRimeGrammar ? "更新万象语法模型" : "下载万象模型（约 384 MB）";
        DrawActionButton(g, x + bw + gap, y, bw, bh, s, th, grammarLabel, false, SettingsAction.DownloadRimeGrammar, fNorm);
        y += bh + gap;
        DrawActionButton(g, x, y, bw, bh, s, th, "导入自定义双拼规则 (.json)", false, SettingsAction.ImportRule, fNorm);
        DrawActionButton(g, x + bw + gap, y, bw, bh, s, th, "导出当前双拼规则模板 (.json)", false, SettingsAction.ExportRule, fNorm);
    }

    private void DrawSystemTab(nint g, float x, float y, float w, float s, SettingsTheme th, nint fSec, nint fBold, nint fNorm, nint fSub)
    {
        DrawText(g, "系统与启动", fSec, th.TextPrimary, new RectF(x, y, w, 24f * s), StringAlignmentNear, StringAlignmentCenter);
        y += 32f * s;

        y = DrawToggleRow(g, x, y, w, s, th, "开机自动启动小双输入法", "登录 Windows 时自动在通知栏静默启动", IsAutoStartEnabled(), SettingsAction.ToggleAutoStart, fBold, fSub);
        y = DrawToggleRow(g, x, y, w, s, th, "启用全局中文输入法", "关闭后仅作为双拼键盘提示工具使用", _host.Config.ImeEnabled, SettingsAction.ToggleImeEnabled, fBold, fSub);

        float cGap = 8f * s;
        float cW = (w - cGap * 3) / 4f;
        float cH = 38f * s;
        DrawMiniSwitchChip(g, x, y, cW, cH, s, th, "中文标点", _host.Config.ChinesePunctuation, SettingsAction.ToggleChinesePunctuation, fNorm, true);
        DrawMiniSwitchChip(g, x + (cW + cGap), y, cW, cH, s, th, "全角字符", _host.Config.FullWidthMode, SettingsAction.ToggleFullWidth, fNorm, true);
        DrawMiniSwitchChip(g, x + (cW + cGap) * 2, y, cW, cH, s, th, "繁体输出", _host.Config.TraditionalChinese, SettingsAction.ToggleTraditional, fNorm, true);
        DrawMiniSwitchChip(g, x + (cW + cGap) * 3, y, cW, cH, s, th, "拼音符号", _host.Config.SymbolCandidatesEnabled, SettingsAction.ToggleSymbolCandidates, fNorm, true);
        y += cH + 10f * s;

        string updateLabel = _host.IsCheckingUpdate
            ? "正在处理软件更新..."
            : _host.AvailableAppVersion is { } version ? $"查看新版 v{version}" : "检查软件更新 (GitHub)";
        DrawActionButton(g, x, y, 220f * s, 34f * s, s, th, updateLabel, true, SettingsAction.CheckAppUpdate, fBold);
        y += 44f * s;

        DrawText(g, "快捷键速查", fSec, th.TextPrimary, new RectF(x, y, w, 22f * s), StringAlignmentNear, StringAlignmentCenter);
        y += 26f * s;

        var card = new RectF(x, y, w, 152f * s);
        FillRoundedRect(g, th.CardBg, card.X, card.Y, card.Width, card.Height, 12f * s);
        DrawRoundedRect(g, th.CardBorder, 1f * s, card.X, card.Y, card.Width, card.Height, 12f * s);

        string[] shortcuts =
        [
            "左 Shift 单击 / Ctrl+Alt+Space  →  切换 中 / 英",
            "Ctrl + .  →  中/英标点   |   Shift + Space  →  半/全角",
            "Ctrl + Shift + F  →  简/繁切换   |   [ / ]  →  候选翻页",
            "Ctrl + Alt + P  →  键盘提示   |   Ctrl + 滚轮 / 拖右下角  →  调大小"
        ];
        for (int i = 0; i < shortcuts.Length; i++)
        {
            DrawText(g, shortcuts[i], fNorm, th.TextSecondary,
                new RectF(card.X + 14f * s, card.Y + 10f * s + i * 27f * s, card.Width - 28f * s, 24f * s),
                StringAlignmentNear, StringAlignmentCenter);
        }
    }

    private void DrawHabitsTab(nint g, float x, float y, float w, float s, SettingsTheme th, nint fSec, nint fBold, nint fNorm, nint fSub)
    {
        var cfg = _host.Config;
        DrawText(g, "智能习惯", fSec, th.TextPrimary, new RectF(x, y, w, 24f * s), StringAlignmentNear, StringAlignmentCenter);
        y += 34f * s;

        float gap = 8f * s;
        float cardWidth = (w - 2 * gap) / 3;
        float cardHeight = 74f * s;
        int activeCount = FuzzyPinyin.PairNames.Count(_host.IsFuzzyPairActive);
        DrawStatCard(g, x, y, cardWidth, cardHeight, s, th, _host.LearnedSentenceCount.ToString("N0"), "常用整句", th.TextPrimary, fSec, fSub);
        DrawStatCard(g, x + cardWidth + gap, y, cardWidth, cardHeight, s, th, _host.AppSceneLabel, "应用场景", th.TextPrimary, fSec, fSub);
        DrawStatCard(g, x + 2 * (cardWidth + gap), y, cardWidth, cardHeight, s, th, activeCount.ToString(), "已启用模糊音", th.TextPrimary, fSec, fSub);

        y += cardHeight + 12f * s;
        y = DrawToggleRow(g, x, y, w, s, th, "个人整句与口癖自动沉淀", "4–12 字短句重复上屏两次后可用简拼召回", cfg.SentenceMemoryEnabled, SettingsAction.ToggleSentenceMemory, fBold, fSub);
        y = DrawToggleRow(g, x, y, w, s, th, "分应用独立习惯感知", "聊天、编程和办公使用各自的选词频率", cfg.AppHabitsEnabled, SettingsAction.ToggleAppHabits, fBold, fSub);
        y = DrawToggleRow(g, x, y, w, s, th, "隐式手误与模糊音自适配", "同一组拼音退格改拼并上屏三次后自动开启", cfg.AdaptiveFuzzyEnabled, SettingsAction.ToggleAdaptiveFuzzy, fBold, fSub);

        DrawText(g, "模糊音", fBold, th.TextPrimary, new RectF(x, y, w, 23f * s), StringAlignmentNear, StringAlignmentCenter);
        y += 25f * s;
        var pairs = FuzzyPinyin.PairNames;
        float chipGap = 5f * s;
        float chipWidth = (w - chipGap * (pairs.Count - 1)) / pairs.Count;
        for (int i = 0; i < pairs.Count; i++)
        {
            string pair = pairs[i];
            bool active = _host.IsFuzzyPairActive(pair);
            bool manual = cfg.FuzzyOverrides.ContainsKey(pair);
            string status = manual ? (cfg.FuzzyOverrides[pair] ? "手动开启" : "手动关闭")
                : _host.GetFuzzyCount(pair) >= 3 ? "自动开启" : "自动学习";
            var chip = new RectF(x + i * (chipWidth + chipGap), y, chipWidth, 42f * s);
            FillRoundedRect(g, active ? th.Accent : th.CardBg, chip.X, chip.Y, chip.Width, chip.Height, 9f * s);
            DrawRoundedRect(g, active ? th.AccentBorder : th.CardBorder, 1f * s, chip.X, chip.Y, chip.Width, chip.Height, 9f * s);
            uint heading = !cfg.AdaptiveFuzzyEnabled ? th.TextDisabled : active ? th.AccentText : th.TextPrimary;
            uint caption = !cfg.AdaptiveFuzzyEnabled ? th.TextDisabled : active ? th.AccentText : th.TextMuted;
            DrawText(g, pair, fNorm, heading, new RectF(chip.X, chip.Y + 3f * s, chip.Width, 18f * s), StringAlignmentCenter, StringAlignmentCenter);
            DrawText(g, status, fSub, caption, new RectF(chip.X, chip.Y + 20f * s, chip.Width, 17f * s), StringAlignmentCenter, StringAlignmentCenter);
            if (cfg.AdaptiveFuzzyEnabled)
                _hits.Add(new SettingsHit(chip, SettingsAction.ToggleFuzzyPair, i));
        }

        y += 56f * s;
        DrawActionButton(g, x, y, 170f * s, 34f * s, s, th, "管理常用整句", true, SettingsAction.ManageSentences, fBold);
        DrawActionButton(g, x + 180f * s, y, 150f * s, 34f * s, s, th, "一键清空误记", false, SettingsAction.ClearHabits, fNorm);
    }

    private void DrawSentencesOverlay(nint g, int w, int h, float s, SettingsTheme th, nint fSec, nint fNorm, nint fSub)
    {
        const int pageSize = 6;
        _hits.Clear();
        FillRoundedRect(g, th.ModalBackdrop, 0, 0, w, h, 0);
        float width = 460f * s, height = 374f * s;
        float x = (w - width) / 2f, y = (h - height) / 2f;
        FillRoundedRect(g, th.ModalBg, x, y, width, height, 14f * s);
        DrawRoundedRect(g, th.AccentBorder, 1.4f * s, x, y, width, height, 14f * s);
        DrawText(g, "常用整句", fSec, th.TextPrimary, new RectF(x + 18f * s, y + 14f * s, width - 36f * s, 28f * s), StringAlignmentNear, StringAlignmentCenter);

        var sentences = _host.GetLearnedSentences();
        int pages = Math.Max(1, (sentences.Count + pageSize - 1) / pageSize);
        _sentencePage = Math.Clamp(_sentencePage, 0, pages - 1);
        _visibleSentences = sentences.Skip(_sentencePage * pageSize).Take(pageSize).ToArray();
        if (_visibleSentences.Count == 0)
            DrawText(g, "还没有记住的整句", fNorm, th.TextMuted, new RectF(x, y + 85f * s, width, 32f * s), StringAlignmentCenter, StringAlignmentCenter);

        for (int i = 0; i < _visibleSentences.Count; i++)
        {
            var entry = _visibleSentences[i];
            float rowY = y + (48f + i * 44f) * s;
            DrawText(g, entry.Text, fNorm, th.TextPrimary, new RectF(x + 18f * s, rowY, width - 110f * s, 20f * s), StringAlignmentNear, StringAlignmentCenter);
            DrawText(g, entry.Pinyin, fSub, th.TextMuted, new RectF(x + 18f * s, rowY + 19f * s, width - 110f * s, 17f * s), StringAlignmentNear, StringAlignmentCenter);
            DrawActionButton(g, x + width - 74f * s, rowY + 3f * s, 56f * s, 29f * s, s, th, "删除", false, SettingsAction.DeleteSentence, fSub, i);
        }

        float footer = y + height - 48f * s;
        if (_sentencePage > 0)
            DrawActionButton(g, x + 18f * s, footer, 62f * s, 32f * s, s, th, "上一页", false, SettingsAction.SentencePage, fSub, -1);
        if (_sentencePage + 1 < pages)
            DrawActionButton(g, x + 152f * s, footer, 62f * s, 32f * s, s, th, "下一页", false, SettingsAction.SentencePage, fSub, 1);
        if (pages > 1)
            DrawText(g, $"{_sentencePage + 1}/{pages}", fSub, th.TextMuted, new RectF(x + 80f * s, footer, 72f * s, 32f * s), StringAlignmentCenter, StringAlignmentCenter);
        DrawActionButton(g, x + width - 91f * s, footer, 73f * s, 32f * s, s, th, "完成", true, SettingsAction.CloseSentences, fNorm);
    }

    private float DrawToggleRow(nint g, float x, float y, float w, float s, SettingsTheme th, string title, string sub, bool isOn, SettingsAction action, nint fBold, nint fSub, bool enabled = true)
    {
        float h = 48f * s;
        var row = new RectF(x, y, w, h);
        FillRoundedRect(g, enabled ? th.CardBg : th.CardDisabledBg, row.X, row.Y, row.Width, row.Height, 10f * s);
        DrawRoundedRect(g, th.CardBorder, 1f * s, row.X, row.Y, row.Width, row.Height, 10f * s);

        DrawText(g, title, fBold, enabled ? th.TextPrimary : th.TextDisabled, new RectF(x + 14f * s, y + 6f * s, w - 84f * s, 19f * s), StringAlignmentNear, StringAlignmentCenter);
        DrawText(g, sub, fSub, enabled ? th.TextMuted : th.TextDisabled, new RectF(x + 14f * s, y + 25f * s, w - 84f * s, 17f * s), StringAlignmentNear, StringAlignmentCenter);

        float sw = 44f * s, sh = 24f * s;
        float sx = x + w - sw - 14f * s;
        float sy = y + (h - sh) / 2f;
        uint trackColor = !enabled ? th.ToggleDisabledTrack : (isOn ? th.ToggleOnTrack : th.ToggleOffTrack);
        FillRoundedRect(g, trackColor, sx, sy, sw, sh, sh / 2f);
        float knob = 18f * s;
        float kx = isOn ? sx + sw - knob - 3f * s : sx + 3f * s;
        FillRoundedRect(g, th.ToggleKnob, kx, sy + 3f * s, knob, knob, knob / 2f);

        if (enabled) _hits.Add(new SettingsHit(row, action));
        return y + h + 7f * s;
    }

    private static void DrawStatCard(nint g, float x, float y, float w, float h, float s, SettingsTheme th, string value, string label, uint accent, nint fStat, nint fSub)
    {
        FillRoundedRect(g, th.CardBg, x, y, w, h, 11f * s);
        DrawRoundedRect(g, th.CardBorder, 1f * s, x, y, w, h, 11f * s);
        DrawText(g, value, fStat, accent, new RectF(x, y + 12f * s, w, 30f * s), StringAlignmentCenter, StringAlignmentCenter);
        DrawText(g, label, fSub, th.TextMuted, new RectF(x, y + 46f * s, w, 20f * s), StringAlignmentCenter, StringAlignmentCenter);
    }

    private void DrawModalOverlay(nint g, int w, int h, float s, SettingsTheme th, nint fSec, nint fBold, nint fNorm)
    {
        _hits.Clear();
        FillRoundedRect(g, th.ModalBackdrop, 0, 0, w, h, 0);

        float mw = 420f * s;
        float mh = 220f * s;
        float mx = (w - mw) / 2f;
        float my = (h - mh) / 2f;

        FillRoundedRect(g, th.ModalBg, mx, my, mw, mh, 14f * s);
        uint borderCol = _dialogIsError ? Argb(255, 239, 68, 68) : th.AccentBorder;
        DrawRoundedRect(g, borderCol, 1.4f * s, mx, my, mw, mh, 14f * s);

        DrawText(g, _dialogTitle ?? "", fSec, th.TextPrimary,
            new RectF(mx + 22f * s, my + 18f * s, mw - 44f * s, 26f * s), StringAlignmentNear, StringAlignmentCenter);

        if (!string.IsNullOrEmpty(_dialogBody))
        {
            GdipCreateSolidFill(th.TextSecondary, out nint brush);
            GdipCreateStringFormat(0, 0, out nint fmt);
            GdipSetStringFormatAlign(fmt, StringAlignmentNear);
            GdipSetStringFormatLineAlign(fmt, StringAlignmentNear);
            var bodyRect = new RectF(mx + 22f * s, my + 54f * s, mw - 44f * s, mh - 114f * s);
            GdipDrawString(g, _dialogBody, _dialogBody.Length, fNorm, bodyRect, fmt, brush);
            GdipDeleteStringFormat(fmt);
            GdipDeleteBrush(brush);
        }

        float btnH = 34f * s;
        float btnY = my + mh - btnH - 18f * s;
        if (!string.IsNullOrEmpty(_dialogPrimaryLabel))
        {
            float pW = 128f * s;
            var pRect = new RectF(mx + mw - pW - 22f * s, btnY, pW, btnH);
            FillRoundedRect(g, _dialogIsError ? Argb(255, 220, 38, 38) : th.Accent, pRect.X, pRect.Y, pRect.Width, pRect.Height, 8f * s);
            DrawText(g, _dialogPrimaryLabel, fBold, _dialogIsError ? Argb(255, 255, 255, 255) : th.AccentText, pRect, StringAlignmentCenter, StringAlignmentCenter);
            _hits.Add(new SettingsHit(pRect, SettingsAction.DialogPrimary));

            if (!string.IsNullOrEmpty(_dialogSecondaryLabel))
            {
                float sW = 92f * s;
                var sRect = new RectF(pRect.X - sW - 10f * s, btnY, sW, btnH);
                FillRoundedRect(g, th.ModalSecondaryBtnBg, sRect.X, sRect.Y, sRect.Width, sRect.Height, 8f * s);
                DrawText(g, _dialogSecondaryLabel, fNorm, th.TextPrimary, sRect, StringAlignmentCenter, StringAlignmentCenter);
                _hits.Add(new SettingsHit(sRect, SettingsAction.DialogDismiss));
            }
        }
    }

    private void DrawActionButton(nint g, float x, float y, float w, float h, float s, SettingsTheme th, string text, bool primary, SettingsAction action, nint font, int value = 0)
    {
        var r = new RectF(x, y, w, h);
        FillRoundedRect(g, primary ? th.Accent : th.CardBg, r.X, r.Y, r.Width, r.Height, 9f * s);
        DrawRoundedRect(g, primary ? th.AccentBorder : th.CardBorder, 1f * s, r.X, r.Y, r.Width, r.Height, 9f * s);
        DrawText(g, text, font, primary ? th.AccentText : th.TextPrimary, r, StringAlignmentCenter, StringAlignmentCenter);
        _hits.Add(new SettingsHit(r, action, value));
    }

    private void ApplySliderAtClientX(SettingsAction slider, RectF rect, float clientX, bool save)
    {
        float pad = 6f * (_dpi / 96f);
        float trackLeft = rect.X + pad;
        float trackW = MathF.Max(1f, rect.Width - pad * 2f);
        float t = Math.Clamp((clientX - trackLeft) / trackW, 0f, 1f);

        switch (slider)
        {
            case SettingsAction.SliderHudScale:
            {
                int pct = Math.Clamp(60 + (int)MathF.Round(t * 100f), 60, 160);
                _host.SetScaleFromSettings(pct, save);
                break;
            }
            case SettingsAction.SliderHudOpacity:
            {
                byte alpha = (byte)Math.Clamp(75 + (int)MathF.Round(t * 180f), 75, 255);
                _host.SetOpacityFromSettings(alpha, save);
                break;
            }
            case SettingsAction.SliderCandScale:
            {
                int pct = Math.Clamp(75 + (int)MathF.Round(t * 85f), 75, 160);
                _host.SetCandidateScaleFromSettings(pct, save);
                break;
            }
            case SettingsAction.SliderCandOpacity:
            {
                byte alpha = (byte)Math.Clamp(120 + (int)MathF.Round(t * 135f), 120, 255);
                _host.SetCandidateOpacityFromSettings(alpha, save);
                break;
            }
        }
        Redraw();
    }

    private void OpenCustomColorPicker(string targetKey)
    {
        var cfg = _host.Config;
        var candTheme = ThemeEngine.ResolveCandidateTheme(cfg);
        var hudTheme = ThemeEngine.ResolveHudTheme(cfg);

        RgbColor init = targetKey switch
        {
            "candBg" => candTheme.BaseBg,
            "candText" => candTheme.BaseText,
            "candAccent" => candTheme.BaseAccent,
            "hudBg" => hudTheme.BaseBg,
            "hudKey" => hudTheme.BaseKey,
            "hudAccent" => hudTheme.BaseAccent,
            _ => new RgbColor(49, 122, 238)
        };

        if (PickColorDialog(_hwnd, init.R, init.G, init.B, out byte r, out byte g, out byte b))
        {
            string hex = new RgbColor(r, g, b).ToHex();
            _host.SetCustomColorFromSettings(targetKey, hex);
            Redraw();
        }
    }

    private nint HandleWndProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_APP + 91:
                if (_recordKey && GetForegroundWindow() == hwnd)
                {
                    _recordKey = false;
                    if ((int)wParam != VK_ESCAPE) BindVoiceKey((uint)lParam, (uint)wParam);
                    Redraw();
                }
                return 0;
            case 0x0008: // WM_KILLFOCUS
                _recordKey = false; _pendingModifier = 0;
                Redraw();
                break;
            case WM_ERASEBKGND:
                return 1;
            case WM_PAINT:
                PaintWindow(hwnd);
                return 0;
            case WM_SETTINGCHANGE:
                SyncSystemThemeAndRedraw();
                return 0;
            case WM_LBUTTONDOWN:
            {
                int cx = GET_X_LPARAM(lParam);
                int cy = GET_Y_LPARAM(lParam);
                foreach (var hit in _hits)
                {
                    if (!hit.Contains(cx, cy)) continue;
                    if (hit.Action is SettingsAction.SliderHudScale or SettingsAction.SliderHudOpacity
                        or SettingsAction.SliderCandScale or SettingsAction.SliderCandOpacity)
                    {
                        _activeSlider = hit.Action;
                        _activeSliderRect = hit.Bounds;
                        SetCapture(hwnd);
                        ApplySliderAtClientX(_activeSlider, _activeSliderRect, cx, save: false);
                        return 0;
                    }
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
                if (_activeSlider != SettingsAction.None)
                {
                    int cx = GET_X_LPARAM(lParam);
                    ApplySliderAtClientX(_activeSlider, _activeSliderRect, cx, save: false);
                }
                else if (_dragging && GetCursorPos(out var ptM))
                {
                    _winX = ptM.X - _dragOffX;
                    _winY = ptM.Y - _dragOffY;
                    SetWindowPos(hwnd, 0, _winX, _winY, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                }
                return 0;
            case WM_LBUTTONUP:
                if (_activeSlider != SettingsAction.None)
                {
                    int cx = GET_X_LPARAM(lParam);
                    ApplySliderAtClientX(_activeSlider, _activeSliderRect, cx, save: true);
                    _activeSlider = SettingsAction.None;
                    ReleaseCapture();
                }
                else if (_dragging)
                {
                    _dragging = false;
                    ReleaseCapture();
                }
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
                    else if (_manageSentences)
                    {
                        _manageSentences = false;
                        Redraw();
                    }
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
        _pendingModifier = 0;
        if (hit.Action != SettingsAction.EditVoiceKey) _recordKey = false;
        _keyFeedback = null;
        switch (hit.Action)
        {
            case SettingsAction.Close: Hide(); return;
            case SettingsAction.SwitchTab:
                if (_activeTab == 7 && hit.IntVal != 7) { EndVoiceEdit(); _host.PauseMicDiscovery(); }
                if (hit.IntVal == 7) _voiceSubTab = 0;
                _activeTab = hit.IntVal;
                if (_activeTab == 7)
                {
                    _devices = ImeHostApp.VoiceDevices();
                    _host.GetVoiceCorrections(forceReload: true);
                    if (_voiceSubTab == 2 && _host.MicInstalled) _host.EnsureMic();
                }
                break;
            case SettingsAction.EditVoiceKey: _recordKey = !_recordKey; break;
            case SettingsAction.ResetVoiceKey: BindVoiceKey(MOD_CONTROL | MOD_ALT, 'V'); break;
            case SettingsAction.VoiceOption: ChangeVoiceOption(hit.IntVal); break;
            case SettingsAction.MicCommand:
                _host.SendMicCommand(MicCommands[hit.IntVal]);
                break;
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
            case SettingsAction.StepScale: _host.SetScaleFromSettings(_host.Config.ScalePercent + hit.IntVal); break;
            case SettingsAction.SetCandidateScale: _host.SetCandidateScaleFromSettings(hit.IntVal); break;
            case SettingsAction.StepCandidateScale: _host.SetCandidateScaleFromSettings(_host.Config.CandidateScalePercent + hit.IntVal); break;
            case SettingsAction.SetCandidateOpacity: _host.SetCandidateOpacityFromSettings((byte)hit.IntVal); break;
            case SettingsAction.SetThemeMode: _host.SetThemeModeFromSettings((ThemeMode)hit.IntVal); return;
            case SettingsAction.SetThemePreset when hit.StrVal is not null: _host.SetThemePresetFromSettings(hit.StrVal); return;
            case SettingsAction.SetCornerStyle: _host.SetCornerStyleFromSettings((CornerStyle)hit.IntVal); break;
            case SettingsAction.PickCustomColor when hit.StrVal is not null: OpenCustomColorPicker(hit.StrVal); return;
            case SettingsAction.ResetCustomColors: _host.ResetCustomColorsFromSettings(); break;
            case SettingsAction.ToggleAutoUpdate: _host.ToggleAutoUpdateFromSettings(); break;
            case SettingsAction.UpdateDictNow: _host.TriggerDictUpdateFromSettings(); break;
            case SettingsAction.ImportDict: _host.ShowImportDictFromSettings(); break;
            case SettingsAction.ImportNgram: _host.ShowImportNgramFromSettings(); break;
            case SettingsAction.DownloadRimeGrammar: _host.DownloadRimeGrammarFromSettings(); break;
            case SettingsAction.ImportRule: _host.ShowImportRuleFromSettings(); break;
            case SettingsAction.ExportRule: _host.ShowExportRuleFromSettings(); break;
            case SettingsAction.ToggleAutoStart: SetAutoStartEnabled(!IsAutoStartEnabled()); break;
            case SettingsAction.ToggleImeEnabled: _host.ToggleImeEnabledFromSettings(); break;
            case SettingsAction.ToggleChinesePunctuation: _host.ToggleChinesePunctuationFromSettings(); break;
            case SettingsAction.ToggleFullWidth: _host.ToggleFullWidthFromSettings(); break;
            case SettingsAction.ToggleTraditional: _host.ToggleTraditionalFromSettings(); break;
            case SettingsAction.ToggleSymbolCandidates: _host.ToggleSymbolCandidates(); break;
            case SettingsAction.CheckAppUpdate: _host.CheckAppUpdateFromSettings(); break;
            case SettingsAction.ResetTypingStats: _host.ResetTypingStatsFromSettings(); break;
            case SettingsAction.ToggleSentenceMemory: _host.ToggleSentenceMemory(); break;
            case SettingsAction.ToggleAppHabits: _host.ToggleAppHabits(); break;
            case SettingsAction.ToggleAdaptiveFuzzy: _host.ToggleAdaptiveFuzzy(); break;
            case SettingsAction.ToggleFuzzyPair: _host.ToggleFuzzyPair(hit.IntVal); break;
            case SettingsAction.ManageSentences:
                _sentencePage = 0;
                _manageSentences = true;
                break;
            case SettingsAction.SentencePage: _sentencePage += hit.IntVal; break;
            case SettingsAction.DeleteSentence: _host.ForgetLearnedSentence(_visibleSentences[hit.IntVal]); break;
            case SettingsAction.CloseSentences: _manageSentences = false; break;
            case SettingsAction.ClearHabits:
                ShowModalDialog("清空智能习惯记录",
                    "将清空常用整句、分应用词频和模糊音学习记录及手动设置。原有个人词库会保留。",
                    "清空", _host.ClearHabitLearning, "取消");
                return;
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
