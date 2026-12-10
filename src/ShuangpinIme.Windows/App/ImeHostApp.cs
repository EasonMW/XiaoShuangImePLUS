using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using ShuangpinIme.Core.Ai;
using ShuangpinIme.Core.Engine;
using ShuangpinIme.Core.Lexicon;
using ShuangpinIme.Core.Models;
using ShuangpinIme.Core.Schemes;
using ShuangpinIme.Core.Stats;
using ShuangpinIme.Core.Text;
using ShuangpinIme.Core.Updater;
using ShuangpinIme.Windows.Native;
using ShuangpinIme.Windows.Rendering;
using static ShuangpinIme.Windows.Native.Win32;

namespace ShuangpinIme.Windows.App;

internal sealed unsafe class ImeHostApp : IDisposable
{
    private const string HudClassName = "ShuangpinImeHudClass";
    private const string CandClassName = "ShuangpinImeCandClass";
    private const uint TrayIconId = 1001;

    private const int HotkeyToggleHud = 1;
    private const int HotkeyToggleClickThrough = 2;
    private const int HotkeyToggleImeCn = 3;
    private const int HotkeyTogglePunctuation = 4;
    private const int HotkeyToggleFullWidth = 5;
    private const int HotkeyToggleTraditional = 6;

    private const uint WM_REFRESH_UI = WM_APP + 2;
    private const uint WM_RUN_UI_WORK = WM_APP + 3;
    private const uint WM_SYNC_SYSTEM_IME = WM_APP + 4;
    private const nuint TimerAutoHideHud = 101;
    private const nuint TimerDictUpdate = 102;
    private const nuint TimerAppUpdate = 103;
    private const nuint TimerSystemIme = 104;
    private const nuint TimerSystemImeSwitch = 105;
    private const nuint TimerTrayRetry = 106;
    private const nuint TimerAiIdleUnload = 107;
    private const uint AutoHideDelayMs = 1800;
    private const uint TrayRetryMs = 2000;
    private const uint AiIdleCheckMs = 30_000;
    private const uint HourMs = 60 * 60 * 1000;
    private const uint AppUpdateCheckIntervalMs = 24 * HourMs;

    // Menu command IDs
    private const uint CmdSchemeBase = 2000;
    private const uint CmdModeBase = 2500; // 2500..2503
    private const uint CmdToggleImeEnabled = 3000;
    private const uint CmdImportRule = 3001;
    private const uint CmdExportTemplate = 3002;
    private const uint CmdImportDict = 3003;
    private const uint CmdUpdateDictNow = 3004;
    private const uint CmdToggleAutoUpdateDict = 3005;
    private const uint CmdToggleTopMost = 3010;
    private const uint CmdToggleClickThrough = 3011;
    private const uint CmdToggleLiveHighlight = 3012;
    private const uint CmdToggleHudVisible = 3013;
    private const uint CmdToggleShapeHints = 3014;
    private const uint CmdToggleAutoHideHud = 3015;
    private const uint CmdToggleAutoStart = 3016;
    private const uint CmdOpenSettings = 3020;
    private const uint CmdExit = 3099;
    private const uint CmdOpacityBase = 3100;
    private const uint CmdScaleBase = 3200;

    private static readonly (string Label, byte Alpha)[] OpacityPresets =
    [
        ("100% (不透明)", 255),
        ("90% (推荐)", 232),
        ("80%", 204),
        ("65%", 166),
        ("50%", 128),
    ];

    private static readonly int[] ScalePresets = [80, 90, 100, 115, 130];

    private static readonly (InputMode Mode, string Label)[] InputModes =
    [
        (InputMode.HybridShuangpinAndQuanpin, "双拼 + 全拼混输 (推荐)"),
        (InputMode.QuanpinOnly, "只用全拼模式"),
        (InputMode.XiaoheYinXing, "小鹤音形 (双拼 + 鹤形)"),
        (InputMode.ShuangpinOnly, "纯双拼模式"),
        (InputMode.Wubi86, "五笔 86 模式"),
        (InputMode.WubiAndPinyin, "五笔 + 拼音混输")
    ];

    private static ImeHostApp? _instance;

    private readonly nint _hInstance;
    private readonly uint _taskbarCreatedMessage;
    private readonly string _baseDir;
    private readonly string _schemesDir;
    private readonly string _dictsDir;
    private readonly string _aiDir;
    private readonly string _configPath;
    private readonly string _userDictPath;
    private readonly string _statsPath;

    private readonly AppConfig _config;
    private readonly LexiconStore _lexicon;
    private readonly List<ShuangpinScheme> _schemes;
    private readonly ImeEngine _engine;
    private readonly AiPredictionService _aiService;
    private readonly KeyboardRenderer _hudRenderer;
    private readonly CandidateRenderer _candRenderer;
    private readonly SettingsWindow _settingsWindow;
    private readonly TextTransform _textTransform = new();
    private readonly TypingStatsTracker _stats = new();
    private readonly HashSet<string> _pressedKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<Action> _uiWork = new();
    private readonly CancellationTokenSource _shutdown = new();

    public AppConfig Config => _config;
    public InputMode CurrentInputMode => _engine.InputMode;
    public string ActiveSchemeId => _engine.ActiveScheme.Id;
    public IReadOnlyList<ShuangpinScheme> AllSchemes => _schemes;
    public int PinyinWordCount => _lexicon.TotalEntries;
    public int WubiWordCount => _lexicon.WubiEntries;
    public int UserLearnedCount => _lexicon.UserLearnedCount;
    public int NgramTotalCount => _lexicon.NgramTotalCount;
    public bool HasRimeGrammar => _lexicon.NgramModel.HasRimeGrammar;
    public bool IsUpdatingDict => _isUpdatingDict;
    public bool IsCheckingUpdate => _isCheckingUpdate;
    public bool IsDownloadingAi => _isDownloadingAi;
    public string? AiDownloadStatusText => _aiDownloadStatusText;
    public int AiDownloadPercent => _aiDownloadPercent;
    public string? AvailableAppVersion => _availableAppUpdate?.LatestVersion;
    public AiStatusSnapshot GetAiStatus() => _aiService.GetStatusSnapshot();
    public AiAssetsStatus GetAiAssetsStatus() => AiModelManager.GetStatus(_aiDir, _config.AiModelFileName);
    public nint LargeIconHandle => _hIconLarge;
    public nint SmallIconHandle => _hIconSmall;

    private nint _hudHwnd;
    private nint _candHwnd;
    private nint _hHook;
    private nint _foregroundHook;
    private nint _focusHook;
    private (nint Foreground, nint Focus) _inputTarget;
    private nint _hIconLarge;
    private nint _hIconSmall;
    private nint _hTrayIconCn;
    private nint _hTrayIconCnYx;
    private nint _hTrayIconEn;
    private nint _hTrayIconOff;
    private bool _trayAdded;
    private bool _hudVisible;
    private bool _candVisible;
    private bool _isDragging;
    private bool _isResizingHud;
    private int _dragOffsetX;
    private int _dragOffsetY;
    private int _resizeStartMouseX;
    private int _resizeStartScalePct;
    private int _hudX;
    private int _hudY;
    private int _candX;
    private int _candY;
    private uint _dpi = 96;

    // Track solo Left-Shift tap for CN/EN switching
    private bool _lShiftDownAlone;
    private SystemImeMode? _systemImeMode;
    private bool _isSwitchingSystemIme;
    private bool _isUpdatingDict;
    private bool _isCheckingUpdate;
    private bool _isDownloadingAi;
    private int _aiDownloadPercent;
    private string? _aiDownloadStatusText;
    private bool _showUpdateCheckResult;
    private string? _lastNotifiedVersion;
    private AppUpdateCheckResult? _availableAppUpdate;
    internal static string CurrentAppVersion { get; } = typeof(ImeHostApp).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    public ImeHostApp()
    {
        _instance = this;
        _hInstance = GetModuleHandleW(null);
        _taskbarCreatedMessage = RegisterWindowMessageW("TaskbarCreated");
        _baseDir = AppContext.BaseDirectory;
        _schemesDir = Path.Combine(_baseDir, "schemes");
        _dictsDir = Path.Combine(_baseDir, "dicts");
        _aiDir = Path.Combine(_baseDir, "ai");
        _configPath = Path.Combine(_baseDir, "config.json");
        _userDictPath = Path.Combine(_baseDir, "user_dict.json");
        _statsPath = Path.Combine(_baseDir, "typing_stats.json");
        _stats.Load(_statsPath);

        Directory.CreateDirectory(_schemesDir);
        Directory.CreateDirectory(_dictsDir);
        Directory.CreateDirectory(_aiDir);

        _config = LoadConfig();
        _lexicon = new LexiconStore();
        bool startWithWubi = _config.InputMode is InputMode.Wubi86 or InputMode.WubiAndPinyin;
        _lexicon.LoadDirectory(_dictsDir, loadWubiImmediately: startWithWubi);
        _lexicon.LoadUserDict(_userDictPath);

        _schemes = SchemeCatalog.LoadAll(_schemesDir);
        var activeScheme = _schemes.FirstOrDefault(s => s.Id.Equals(_config.ActiveSchemeId, StringComparison.OrdinalIgnoreCase))
            ?? _schemes[0];

        _engine = new ImeEngine(_lexicon, activeScheme)
        {
            InputMode = _config.InputMode,
            PageSize = Math.Clamp(_config.PageSize, 5, 9),
            IsChineseMode = true,
            TraditionalChinese = _config.TraditionalChinese,
            TraditionalConverter = ToTraditionalChinese
        };

        _aiService = new AiPredictionService(new LlamaCppBackend(_aiDir));
        SyncAiConfig();

        _hudRenderer = new KeyboardRenderer();
        _candRenderer = new CandidateRenderer();
        _settingsWindow = new SettingsWindow(this, _hInstance);
        _hudVisible = _config.ShowHud && !_config.AutoHideHudWhenIdle;

        // Default auto-start ON on first launch
        if (!_config.AutoStartInitialized)
        {
            SetAutoStartEnabled(true);
            _config.AutoStartInitialized = true;
            SaveConfig();
        }
    }

    public int Run()
    {
        LoadAppIcons();
        if (!RegisterWindowClasses())
            return 1;

        var (initW, initH) = _hudRenderer.GetPixelSize(GetEffectiveScale());
        int screenW = GetSystemMetrics(SM_CXSCREEN);
        int screenH = GetSystemMetrics(SM_CYSCREEN);

        _hudX = _config.WindowX >= 0 && _config.WindowX < screenW - 60
            ? _config.WindowX
            : (screenW - initW) / 2;
        _hudY = _config.WindowY >= 0 && _config.WindowY < screenH - 60
            ? _config.WindowY
            : Math.Max(40, screenH - initH - 72);

        uint hudExStyle = (uint)(WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        if (_config.AlwaysOnTop) hudExStyle |= (uint)WS_EX_TOPMOST;
        if (_config.ClickThrough) hudExStyle |= (uint)WS_EX_TRANSPARENT;

        uint hudStyle = WS_POPUP | (_hudVisible ? WS_VISIBLE : 0);
        _hudHwnd = CreateWindowExW(
            hudExStyle, HudClassName, "小双输入法", hudStyle,
            _hudX, _hudY, initW, initH, 0, 0, _hInstance, 0);

        if (_hudHwnd == 0) return 2;

        // Candidate window (initially hidden)
        uint candExStyle = (uint)(WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST);
        _candHwnd = CreateWindowExW(
            candExStyle, CandClassName, "候选窗", WS_POPUP,
            0, 0, 320, 76, 0, 0, _hInstance, 0);

        uint detectedDpi = GetDpiForWindow(_hudHwnd);
        if (detectedDpi > 0) _dpi = detectedDpi;

        if (_config.WindowX < 0 || _config.WindowY < 0)
        {
            var (w, h) = _hudRenderer.GetPixelSize(GetEffectiveScale());
            _hudX = Math.Max(0, (screenW - w) / 2);
            _hudY = Math.Max(40, screenH - h - 72);
        }

        UpdateTrayTip();
        RegisterGlobalHotkeys();
        _inputTarget = GetInputTarget();
        SyncSystemImeMode();
        InstallKeyboardHook();
        _foregroundHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, 0, &OnFocusChanged, 0, 0, WINEVENT_OUTOFCONTEXT);
        _focusHook = SetWinEventHook(EVENT_OBJECT_FOCUS, EVENT_OBJECT_FOCUS, 0, &OnFocusChanged, 0, 0, WINEVENT_OUTOFCONTEXT);
        RedrawHud();
        SetTimer(_hudHwnd, TimerDictUpdate, HourMs, 0);
        SetTimer(_hudHwnd, TimerSystemIme, 250, 0);
        SetTimer(_hudHwnd, TimerAiIdleUnload, AiIdleCheckMs, 0);
        CheckScheduledDictUpdate();
        CheckScheduledAppUpdate();

        while (GetMessageW(out var msg, 0, 0, 0) > 0)
        {
            TranslateMessage(msg);
            DispatchMessageW(msg);
        }

        return 0;
    }

    private float GetEffectiveScale() => (_dpi / 96f) * (Math.Clamp(_config.ScalePercent, 60, 160) / 100f);
    private float GetCandidateEffectiveScale() => (_dpi / 96f) * (Math.Clamp(_config.CandidateScalePercent, 75, 160) / 100f);

    private void LoadAppIcons()
    {
        int lgW = GetSystemMetrics(SM_CXICON);
        int lgH = GetSystemMetrics(SM_CYICON);
        int smW = GetSystemMetrics(SM_CXSMICON);
        int smH = GetSystemMetrics(SM_CYSMICON);

        _hIconLarge = LoadImageW(_hInstance, IDI_APPLICATION, IMAGE_ICON, lgW, lgH, LR_DEFAULTCOLOR);
        _hIconSmall = LoadImageW(_hInstance, IDI_APPLICATION, IMAGE_ICON, smW, smH, LR_DEFAULTCOLOR);
        if (_hIconLarge == 0) _hIconLarge = LoadIconW(0, IDI_APPLICATION);
        if (_hIconSmall == 0) _hIconSmall = _hIconLarge;

        int traySize = Math.Max(32, smW * 2);
        _hTrayIconCn = TrayIconGenerator.CreateStatusIcon("中", GdiPlus.Argb(255, 37, 99, 235), GdiPlus.Argb(255, 147, 197, 253), showAmberDot: false, traySize);
        _hTrayIconCnYx = TrayIconGenerator.CreateStatusIcon("中", GdiPlus.Argb(255, 22, 138, 92), GdiPlus.Argb(255, 110, 231, 183), showAmberDot: true, traySize);
        _hTrayIconEn = TrayIconGenerator.CreateStatusIcon("英", GdiPlus.Argb(255, 71, 85, 105), GdiPlus.Argb(255, 148, 163, 184), showAmberDot: false, traySize);
        _hTrayIconOff = TrayIconGenerator.CreateStatusIcon("双", GdiPlus.Argb(255, 30, 41, 59), GdiPlus.Argb(255, 100, 116, 139), showAmberDot: false, traySize);
    }

    private nint GetCurrentTrayIcon()
    {
        if (!_config.ImeEnabled) return _hTrayIconOff != 0 ? _hTrayIconOff : _hIconSmall;
        if (!_engine.IsChineseMode) return _hTrayIconEn != 0 ? _hTrayIconEn : _hIconSmall;
        if (_engine.InputMode == InputMode.XiaoheYinXing) return _hTrayIconCnYx != 0 ? _hTrayIconCnYx : _hIconSmall;
        return _hTrayIconCn != 0 ? _hTrayIconCn : _hIconSmall;
    }

    private bool RegisterWindowClasses()
    {
        fixed (char* hudCls = HudClassName)
        fixed (char* candCls = CandClassName)
        {
            var wcHud = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &StaticHudWndProc,
                hInstance = _hInstance,
                hCursor = LoadCursorW(0, IDC_ARROW),
                hIcon = _hIconLarge,
                hIconSm = _hIconSmall,
                lpszClassName = hudCls
            };
            var wcCand = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &StaticCandWndProc,
                hInstance = _hInstance,
                hCursor = LoadCursorW(0, IDC_ARROW),
                lpszClassName = candCls
            };
            return RegisterClassExW(&wcHud) != 0 && RegisterClassExW(&wcCand) != 0;
        }
    }

    private void UpdateTrayTip()
    {
        if (_hudHwnd == 0 || _shutdown.IsCancellationRequested) return;

        var nid = new NOTIFYICONDATAW
        {
            cbSize = (uint)sizeof(NOTIFYICONDATAW),
            hWnd = _hudHwnd,
            uID = TrayIconId,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_TRAYICON,
            hIcon = GetCurrentTrayIcon()
        };
        WriteTip(&nid, BuildTrayTip());

        if (_trayAdded && Shell_NotifyIconW(NIM_MODIFY, &nid)) return;

        _trayAdded = Shell_NotifyIconW(NIM_ADD, &nid) || Shell_NotifyIconW(NIM_MODIFY, &nid);
        if (_trayAdded)
            KillTimer(_hudHwnd, TimerTrayRetry);
        else
            SetTimer(_hudHwnd, TimerTrayRetry, TrayRetryMs, 0);
    }

    private string BuildTrayTip()
    {
        string mode = !_config.ImeEnabled
            ? "已暂停"
            : (!_engine.IsChineseMode
                ? "英文"
                : _engine.InputMode switch
                {
                    InputMode.QuanpinOnly => "全拼",
                    InputMode.Wubi86 => "五笔86",
                    InputMode.WubiAndPinyin => "五+拼",
                    _ => "中文"
                });
        string flags = (_config.TraditionalChinese ? "·繁" : "·简")
                     + (_config.FullWidthMode ? "·全角" : "")
                     + (_config.ChinesePunctuation ? "" : "·英标");
        return $"小双输入法 [{mode}{flags}] - {_engine.ActiveScheme.Name}";
    }

    private bool ShowAppUpdateNotification(string version)
    {
        if (!_trayAdded) return false;

        var nid = new NOTIFYICONDATAW
        {
            cbSize = (uint)sizeof(NOTIFYICONDATAW),
            hWnd = _hudHwnd,
            uID = TrayIconId,
            uFlags = NIF_INFO,
            dwInfoFlags = NIIF_INFO | NIIF_NOSOUND
        };
        "小双输入法更新".AsSpan().CopyTo(new Span<char>(nid.szInfoTitle, 64));
        string message = $"发现新版本 v{version}，点击查看并安装。";
        message.AsSpan(0, Math.Min(message.Length, 255)).CopyTo(new Span<char>(nid.szInfo, 256));
        return Shell_NotifyIconW(NIM_MODIFY, &nid);
    }

    private static void WriteTip(NOTIFYICONDATAW* nid, string text)
    {
        int len = Math.Min(text.Length, 127);
        for (int i = 0; i < len; i++) nid->szTip[i] = text[i];
        nid->szTip[len] = '\0';
    }

    private void RemoveTrayIcon()
    {
        if (_hudHwnd != 0) KillTimer(_hudHwnd, TimerTrayRetry);
        if (!_trayAdded) return;
        var nid = new NOTIFYICONDATAW { cbSize = (uint)sizeof(NOTIFYICONDATAW), hWnd = _hudHwnd, uID = TrayIconId };
        Shell_NotifyIconW(NIM_DELETE, &nid);
        _trayAdded = false;
    }

    private void RegisterGlobalHotkeys()
    {
        RegisterHotKey(_hudHwnd, HotkeyToggleHud, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 'P');
        RegisterHotKey(_hudHwnd, HotkeyToggleClickThrough, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 'T');
        RegisterHotKey(_hudHwnd, HotkeyToggleImeCn, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_SPACE);
        RegisterHotKey(_hudHwnd, HotkeyTogglePunctuation, MOD_CONTROL | MOD_NOREPEAT, VK_OEM_PERIOD);
        RegisterHotKey(_hudHwnd, HotkeyToggleFullWidth, MOD_SHIFT | MOD_NOREPEAT, VK_SPACE);
        RegisterHotKey(_hudHwnd, HotkeyToggleTraditional, MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, 'F');
    }

    private void UnregisterGlobalHotkeys()
    {
        UnregisterHotKey(_hudHwnd, HotkeyToggleHud);
        UnregisterHotKey(_hudHwnd, HotkeyToggleClickThrough);
        UnregisterHotKey(_hudHwnd, HotkeyToggleImeCn);
        UnregisterHotKey(_hudHwnd, HotkeyTogglePunctuation);
        UnregisterHotKey(_hudHwnd, HotkeyToggleFullWidth);
        UnregisterHotKey(_hudHwnd, HotkeyToggleTraditional);
    }

    private void InstallKeyboardHook()
    {
        if (_hHook == 0)
            _hHook = SetWindowsHookExW(WH_KEYBOARD_LL, &StaticKeyboardHookProc, _hInstance, 0);
    }

    private void UninstallKeyboardHook()
    {
        if (_hHook != 0)
        {
            UnhookWindowsHookEx(_hHook);
            _hHook = 0;
        }
    }

    private void RedrawHud()
    {
        if (_hudHwnd == 0 || !_hudVisible) return;
        var score = _stats.GetSummary();
        string? statChip = score.SessionChars > 0
            ? $"速度 {score.CurrentCpm}字/分 · 准确 {score.AccuracyPercent:F0}% · 评级 {score.Grade}"
            : null;
        var hudTheme = ThemeEngine.ResolveHudTheme(_config);
        _hudRenderer.RenderToLayeredWindow(
            _hudHwnd, _hudX, _hudY, GetEffectiveScale(), Math.Clamp(_config.Opacity, (byte)75, (byte)255),
            _engine.ActiveScheme, _schemes, _pressedKeys,
            _config.ClickThrough, _config.LiveHighlight,
            _config.ImeEnabled, _engine.IsChineseMode, _config.ShowShapeHintsOnHud,
            _engine.InputMode, statChip, hudTheme);
    }

    private void RefreshCandidateWindow()
    {
        if (_candHwnd == 0) return;

        var state = _engine.GetViewState();
        bool shouldShow = _config.ImeEnabled && _engine.IsChineseMode &&
                          (state.RawInput.Length > 0 ||
                           (state.IsAssociationMode && state.Candidates.Count > 0) ||
                           !string.IsNullOrEmpty(state.GhostText));

        if (!shouldShow)
        {
            if (_candVisible)
            {
                ShowWindow(_candHwnd, SW_HIDE);
                _candVisible = false;
            }
            return;
        }

        float scale = GetCandidateEffectiveScale();
        bool showShape = _config.ShowShapeHintsOnHud || _engine.InputMode == InputMode.XiaoheYinXing;
        var (w, h) = _candRenderer.Measure(state, scale, showShape);

        // Lock anchor position while candidate window stays open so clicking ◀/▶ never jumps/chases the mouse!
        if (!_candVisible)
        {
            (_candX, _candY) = GetCandidateAnchorPosition(w, h);
            ShowWindow(_candHwnd, SW_SHOWNOACTIVATE);
            _candVisible = true;
        }
        else
        {
            var work = GetWorkAreaForPoint(_candX, _candY);
            const int margin = 8;
            int minX = work.Left + margin;
            int maxX = Math.Max(minX, work.Right - w - margin);
            int minY = work.Top + margin;
            int maxY = Math.Max(minY, work.Bottom - h - margin);
            _candX = Math.Clamp(_candX, minX, maxX);
            _candY = Math.Clamp(_candY, minY, maxY);
        }

        var candTheme = ThemeEngine.ResolveCandidateTheme(_config);
        byte candAlpha = Math.Clamp(_config.CandidateOpacity, (byte)120, (byte)255);
        _candRenderer.RenderToLayeredWindow(_candHwnd, _candX, _candY, scale, candAlpha, state, showShape, candTheme);
    }

    private (int x, int y) GetCandidateAnchorPosition(int candW, int candH)
    {
        int x = int.MinValue, y = int.MinValue;
        int caretTopY = int.MinValue;
        bool hasCaret = false;

        // Try Win32 caret position from foreground GUI thread
        nint fg = GetForegroundWindow();
        if (fg != 0)
        {
            uint tid = GetWindowThreadProcessId(fg, out _);
            var gti = new GUITHREADINFO { cbSize = (uint)sizeof(GUITHREADINFO) };
            if (GetGUIThreadInfo(tid, ref gti) && gti.hwndCaret != 0)
            {
                var ptBottom = new POINT { X = gti.rcCaret.Left, Y = gti.rcCaret.Bottom + 6 };
                var ptTop = new POINT { X = gti.rcCaret.Left, Y = gti.rcCaret.Top };
                if (ClientToScreen(gti.hwndCaret, ref ptBottom) && ClientToScreen(gti.hwndCaret, ref ptTop) &&
                    (ptBottom.X != 0 || ptBottom.Y != 0))
                {
                    x = ptBottom.X;
                    y = ptBottom.Y;
                    caretTopY = ptTop.Y;
                    hasCaret = true;
                }
            }
        }

        // Fallback: above Keyboard HUD if visible, otherwise near cursor
        if (!hasCaret)
        {
            if (_hudVisible)
            {
                x = _hudX + 16;
                y = _hudY - candH - 10;
            }
            else if (GetCursorPos(out var cur))
            {
                x = cur.X + 14;
                y = cur.Y + 22;
                caretTopY = cur.Y;
            }
            else
            {
                var defWork = GetWorkAreaForWindow(fg);
                x = defWork.Left + (defWork.Right - defWork.Left - candW) / 2;
                y = defWork.Bottom - candH - 24;
            }
        }

        // Resolve the monitor work area (automatically excludes taskbar at any edge/DPI & supports multi-monitor!)
        var work = GetWorkAreaForPoint(x, y);
        const int margin = 8;

        if (y + candH > work.Bottom - margin)
        {
            // Flip cleanly above the caret/cursor instead of overlapping the taskbar
            y = caretTopY != int.MinValue
                ? caretTopY - candH - 8
                : work.Bottom - candH - margin;
        }

        int minX = work.Left + margin;
        int maxX = Math.Max(minX, work.Right - candW - margin);
        int minY = work.Top + margin;
        int maxY = Math.Max(minY, work.Bottom - candH - margin);
        x = Math.Clamp(x, minX, maxX);
        y = Math.Clamp(y, minY, maxY);
        return (x, y);
    }

    private void SelectScheme(string schemeId)
    {
        var found = _schemes.FirstOrDefault(s => s.Id.Equals(schemeId, StringComparison.OrdinalIgnoreCase));
        if (found is null) return;
        _engine.ActiveScheme = found;
        if (found.Id.Equals("xiaohe_yx", StringComparison.OrdinalIgnoreCase))
        {
            _engine.InputMode = InputMode.XiaoheYinXing;
            _config.InputMode = InputMode.XiaoheYinXing;
        }
        else if (_engine.InputMode is InputMode.XiaoheYinXing or InputMode.QuanpinOnly or InputMode.Wubi86 or InputMode.WubiAndPinyin)
        {
            _engine.InputMode = InputMode.HybridShuangpinAndQuanpin;
            _config.InputMode = InputMode.HybridShuangpinAndQuanpin;
        }

        _engine.Clear();
        UpdateTrayTip();
        SaveConfig();
        RedrawHud();
        RefreshCandidateWindow();
    }

    private void ToggleImeChinese()
    {
        if (_isSwitchingSystemIme) return;

        RefreshInputTarget();
        nint window = GetExternalInputWindow();
        var system = SystemImeMode.Read(window != 0 ? window : _systemImeMode?.InputWindow ?? 0);
        bool chinese = !_config.ImeEnabled || !(system?.IsChinese ?? _engine.IsChineseMode);
        _config.ImeEnabled = true;
        if (system is { } current)
        {
            ApplyChineseMode(current.IsChinese);
            _isSwitchingSystemIme = true;
            var ct = _shutdown.Token;
            _ = Task.Run(() =>
            {
                if (ct.IsCancellationRequested) return;
                current.RequestChinese(chinese);
                PostToUi(() =>
                {
                    _isSwitchingSystemIme = false;
                    SyncSystemImeMode();
                    SetTimer(_hudHwnd, TimerSystemImeSwitch, 40, 0);
                });
            });
        }
        else
        {
            ApplyChineseMode(chinese);
        }

        UpdateTrayTip();
        SaveConfig();
        PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
    }

    private void ApplyChineseMode(bool chinese)
    {
        if (_engine.IsChineseMode == chinese) return;
        _engine.IsChineseMode = chinese;
        _engine.ResetInputContext();
        _aiService.ResetContext();
        _textTransform.ResetQuotes();
        UpdateTrayTip();
        PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
    }

    private void SyncSystemImeMode()
    {
        RefreshInputTarget();
        nint window = GetExternalInputWindow();
        if (window == 0) window = _systemImeMode?.InputWindow ?? 0;
        if (window == 0) return;

        _systemImeMode = SystemImeMode.Read(window);
        if (_config.ImeEnabled && _systemImeMode is { } mode)
            ApplyChineseMode(mode.IsChinese);
    }

    private void SyncHudVisibilityForTyping()
    {
        if (_hudHwnd == 0) return;

        // Master switch OFF -> always stay hidden
        if (!_config.ShowHud)
        {
            KillTimer(_hudHwnd, TimerAutoHideHud);
            if (_hudVisible)
            {
                _hudVisible = false;
                ShowWindow(_hudHwnd, SW_HIDE);
            }
            return;
        }

        // Always-show mode -> always stay visible
        if (!_config.AutoHideHudWhenIdle)
        {
            KillTimer(_hudHwnd, TimerAutoHideHud);
            if (!_hudVisible)
            {
                _hudVisible = true;
                ShowWindow(_hudHwnd, SW_SHOWNOACTIVATE);
                RedrawHud();
            }
            return;
        }

        // Auto-hide-when-idle mode
        if (_engine.HasActiveComposition)
        {
            KillTimer(_hudHwnd, TimerAutoHideHud);
            if (!_hudVisible)
            {
                _hudVisible = true;
                ShowWindow(_hudHwnd, SW_SHOWNOACTIVATE);
                RedrawHud();
            }
        }
        else if (_hudVisible && !_isDragging)
        {
            SetTimer(_hudHwnd, TimerAutoHideHud, AutoHideDelayMs, 0);
        }
    }

    private void ToggleAutoHideHud()
    {
        _config.AutoHideHudWhenIdle = !_config.AutoHideHudWhenIdle;
        KillTimer(_hudHwnd, TimerAutoHideHud);
        if (_config.ShowHud)
        {
            if (_config.AutoHideHudWhenIdle)
            {
                if (!_engine.HasActiveComposition && _hudVisible)
                {
                    _hudVisible = false;
                    ShowWindow(_hudHwnd, SW_HIDE);
                }
            }
            else if (!_hudVisible)
            {
                _hudVisible = true;
                ShowWindow(_hudHwnd, SW_SHOWNOACTIVATE);
                RedrawHud();
            }
        }
        SaveConfig();
    }

    private void ToggleHudVisible()
    {
        KillTimer(_hudHwnd, TimerAutoHideHud);
        _config.ShowHud = !_config.ShowHud;
        if (_config.ShowHud)
        {
            _hudVisible = true;
            ShowWindow(_hudHwnd, SW_SHOWNOACTIVATE);
            RedrawHud();
            if (_config.AutoHideHudWhenIdle && !_engine.HasActiveComposition)
                SetTimer(_hudHwnd, TimerAutoHideHud, AutoHideDelayMs * 2, 0);
        }
        else
        {
            _hudVisible = false;
            ShowWindow(_hudHwnd, SW_HIDE);
        }
        SaveConfig();
        _settingsWindow.RedrawIfVisible();
    }

    private void ToggleClickThrough()
    {
        _config.ClickThrough = !_config.ClickThrough;
        nint ex = GetWindowLongPtrW(_hudHwnd, GWL_EXSTYLE);
        ex = _config.ClickThrough ? (ex | WS_EX_TRANSPARENT) : (ex & ~WS_EX_TRANSPARENT);
        SetWindowLongPtrW(_hudHwnd, GWL_EXSTYLE, ex);
        SetWindowPos(_hudHwnd, 0, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        SaveConfig();
        RedrawHud();
    }

    private void ToggleAlwaysOnTop()
    {
        _config.AlwaysOnTop = !_config.AlwaysOnTop;
        SetWindowPos(_hudHwnd, _config.AlwaysOnTop ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        SaveConfig();
    }

    private void ShowImportRuleDialog()
    {
        string? filePath = ShowOpenDialog("选择双拼规则文件 (.json)", "JSON 规则文件 (*.json)\0*.json\0所有文件 (*.*)\0*.*\0\0", _schemesDir);
        if (string.IsNullOrWhiteSpace(filePath)) return;

        try
        {
            var imported = SchemeCatalog.ImportFile(filePath, _schemesDir);
            int idx = _schemes.FindIndex(s => s.Id.Equals(imported.Id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0 && !_schemes[idx].IsBuiltIn) _schemes[idx] = imported;
            else _schemes.Add(imported);
            SelectScheme(imported.Id);
            MessageBoxW(_hudHwnd, $"已成功导入并切换到方案：{imported.Name}", "导入成功", MB_OK | MB_ICONINFORMATION);
        }
        catch (Exception ex)
        {
            MessageBoxW(_hudHwnd, $"导入规则失败：\n{ex.Message}", "导入失败", MB_OK | MB_ICONERROR);
        }
    }

    private void CheckScheduledDictUpdate()
    {
        if (!_config.AutoUpdateDicts || _isUpdatingDict) return;
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        long intervalSec = Math.Max(1, _config.AutoUpdateIntervalDays) * 86400L;
        if (_config.LastDictUpdateUtc > 0 && (now - _config.LastDictUpdateUtc) < intervalSec)
            return;

        // If dicts already exist and this is the first launch, stamp today so we update after 7 days
        if (_config.LastDictUpdateUtc == 0 && _lexicon.LoadedExternalFiles > 0)
        {
            _config.LastDictUpdateUtc = now;
            SaveConfig();
            return;
        }

        TriggerDictUpdate(silent: true);
    }

    private void TriggerDictUpdate(bool silent)
    {
        RunDictionaryWork(ct =>
        {
            var result = LexiconUpdater.UpdateRimeIceAsync(_dictsDir, ct).GetAwaiter().GetResult();
            if (result.UpdatedFiles == 0) return result;

            ct.ThrowIfCancellationRequested();
            _lexicon.LoadDirectory(_dictsDir);
            return result with { Message = $"{result.Message}\n当前拼音词条：{_lexicon.TotalEntries:N0}" };
        }, onlineUpdate: true, silent);
    }

    private void RunDictionaryWork(Func<CancellationToken, DictUpdateResult> operation, bool onlineUpdate, bool silent)
    {
        if (_isUpdatingDict)
        {
            if (!silent)
                ShowAppNotice("词库处理中", "请等当前的词库操作完成再试。", "知道了");
            return;
        }

        _isUpdatingDict = true;
        _settingsWindow.RedrawIfVisible();
        var ct = _shutdown.Token;
        _ = Task.Run(() =>
        {
            DictUpdateResult result;
            try
            {
                result = operation(ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                result = new DictUpdateResult(false, 0, ex.Message);
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                return;
            }

            PostToUi(() =>
            {
                _isUpdatingDict = false;
                if (onlineUpdate && result.Success)
                {
                    _config.LastDictUpdateUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    SaveConfig();
                }

                UpdateTrayTip();
                _settingsWindow.RedrawIfVisible();
                if (!silent)
                {
                    string action = onlineUpdate ? "词库更新" : "词库导入";
                    ShowAppNotice(action + (result.Success ? "完成" : "未完成"), result.Message, "知道了", isError: !result.Success);
                }
            });
        });
    }

    private void AutoSaveUserDictIfNeeded()
    {
        if (_lexicon.UnsavedLearningOps >= 4)
        {
            _lexicon.SaveUserDict(_userDictPath);
        }
    }

    private void ShowImportDictDialog()
    {
        string filter = "词库文件 (*.scel;*.yaml;*.txt)\0*.scel;*.yaml;*.yml;*.txt;*.tsv\0搜狗细胞词库 (*.scel)\0*.scel\0Rime/雾凇词库 (*.yaml)\0*.yaml;*.yml\0所有文件 (*.*)\0*.*\0\0";
        string? filePath = ShowOpenDialog("导入外部词库（支持搜狗 .scel / 雾凇 .dict.yaml / .txt）", filter, _dictsDir);
        if (string.IsNullOrWhiteSpace(filePath)) return;

        RunDictionaryWork(ct =>
        {
            string name = Path.GetFileName(filePath);
            string dest = Path.Combine(_dictsDir, name);
            bool alreadyInDirectory = Path.GetFullPath(filePath).Equals(Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase);
            string? stagingDir = alreadyInDirectory ? null : Path.Combine(_dictsDir, $".import-{Guid.NewGuid():N}");
            string importPath = stagingDir is null ? dest : Path.Combine(stagingDir, name);
            try
            {
                if (stagingDir is not null)
                {
                    Directory.CreateDirectory(stagingDir);
                    File.Copy(filePath, importPath);
                }

                int entries = _lexicon.CountDictionaryEntries(importPath);
                if (entries == 0)
                    return new DictUpdateResult(false, 0, "文件内没有可导入的词条，请检查词库格式。");

                ct.ThrowIfCancellationRequested();
                if (stagingDir is not null) File.Move(importPath, dest, overwrite: true);
                _lexicon.LoadDirectory(_dictsDir);
                return new DictUpdateResult(true, 1, $"已读取 {entries:N0} 条词条。\n当前拼音词条：{_lexicon.TotalEntries:N0}");
            }
            finally
            {
                if (stagingDir is not null && Directory.Exists(stagingDir))
                {
                    File.Delete(importPath);
                    Directory.Delete(stagingDir);
                }
            }
        }, onlineUpdate: false, silent: false);
    }

    private void ShowImportNgramDialog()
    {
        string filter = "N-gram 语法模型 (*.arpa;*.txt;*.tsv;*.bin)\0*.arpa;*.txt;*.tsv;*.bin\0KenLM ARPA 模型 (*.arpa)\0*.arpa\0二进制语法缓存 (*.bin)\0*.bin\0所有文件 (*.*)\0*.*\0\0";
        string? filePath = ShowOpenDialog("导入离线中文 N-gram 语法模型", filter, _dictsDir);
        if (string.IsNullOrWhiteSpace(filePath)) return;

        RunDictionaryWork(ct =>
        {
            string targetBin = Path.Combine(_dictsDir, "ngram.bin");
            if (filePath.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
            {
                if (!Path.GetFullPath(filePath).Equals(Path.GetFullPath(targetBin), StringComparison.OrdinalIgnoreCase))
                    File.Copy(filePath, targetBin, overwrite: true);

                if (!_lexicon.NgramModel.LoadExternalBinary(targetBin))
                    return new DictUpdateResult(false, 0, "无效的 XSNG 二进制语法模型文件。");

                return new DictUpdateResult(true, 1,
                    $"已加载离线 N-gram 语法模型。\n2-gram：{_lexicon.NgramModel.ExternalBigramCount:N0} 条 · 3-gram：{_lexicon.NgramModel.ExternalTrigramCount:N0} 条");
            }

            var (bi, tri) = _lexicon.NgramModel.ImportAndCompile(filePath, targetBin);
            if (bi == 0 && tri == 0)
                return new DictUpdateResult(false, 0, "未解析到有效的 2-gram 或 3-gram 语法条目，请检查 ARPA / TSV 格式。");

            return new DictUpdateResult(true, 1,
                $"已编译并启用离线 N-gram 语法模型（mmap 零堆内存加载）。\n2-gram：{bi:N0} 条 · 3-gram：{tri:N0} 条");
        }, onlineUpdate: false, silent: false);
    }

    private void ShowExportTemplateDialog()
    {
        string defaultName = $"{_engine.ActiveScheme.Id}_custom.json";
        string? filePath = ShowSaveJsonDialog("导出双拼规则模板 (.json)", defaultName);
        if (string.IsNullOrWhiteSpace(filePath)) return;

        try
        {
            SchemeCatalog.ExportTemplate(filePath, _engine.ActiveScheme);
            MessageBoxW(_hudHwnd, $"已导出规则模板到：\n{filePath}", "导出成功", MB_OK | MB_ICONINFORMATION);
        }
        catch (Exception ex)
        {
            MessageBoxW(_hudHwnd, $"导出失败：\n{ex.Message}", "导出失败", MB_OK | MB_ICONERROR);
        }
    }

    private string? ShowOpenDialog(string title, string filter, string initDir)
    {
        char[] fileBuf = new char[1024];
        fixed (char* pFile = fileBuf)
        fixed (char* pFilter = filter)
        fixed (char* pTitle = title)
        fixed (char* pInitDir = initDir)
        {
            var ofn = new OPENFILENAMEW
            {
                lStructSize = (uint)sizeof(OPENFILENAMEW),
                hwndOwner = _hudHwnd,
                lpstrFilter = pFilter,
                nFilterIndex = 1,
                lpstrFile = pFile,
                nMaxFile = (uint)fileBuf.Length,
                lpstrInitialDir = pInitDir,
                lpstrTitle = pTitle,
                Flags = OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST | OFN_NOCHANGEDIR
            };
            return GetOpenFileNameW(&ofn) ? new string(pFile) : null;
        }
    }

    private string? ShowSaveJsonDialog(string title, string defaultFileName)
    {
        char[] fileBuf = new char[1024];
        defaultFileName.CopyTo(0, fileBuf, 0, Math.Min(defaultFileName.Length, fileBuf.Length - 1));
        string filter = "JSON 规则文件 (*.json)\0*.json\0\0";
        string defExt = "json";
        fixed (char* pFile = fileBuf)
        fixed (char* pFilter = filter)
        fixed (char* pTitle = title)
        fixed (char* pDefExt = defExt)
        fixed (char* pInitDir = _schemesDir)
        {
            var ofn = new OPENFILENAMEW
            {
                lStructSize = (uint)sizeof(OPENFILENAMEW),
                hwndOwner = _hudHwnd,
                lpstrFilter = pFilter,
                nFilterIndex = 1,
                lpstrFile = pFile,
                nMaxFile = (uint)fileBuf.Length,
                lpstrInitialDir = pInitDir,
                lpstrTitle = pTitle,
                lpstrDefExt = pDefExt,
                Flags = OFN_OVERWRITEPROMPT | OFN_PATHMUSTEXIST | OFN_NOCHANGEDIR
            };
            return GetSaveFileNameW(&ofn) ? new string(pFile) : null;
        }
    }

    private void ShowContextMenu(int screenX, int screenY)
    {
        nint menu = CreatePopupMenu();
        try
        {
            string cnLabel = !_config.ImeEnabled
                ? "启用中文输入 (当前已暂停)"
                : (_engine.IsChineseMode ? "切换为英文输入 (左Shift)" : "切换为中文输入 (左Shift)");

            AppendMenuW(menu, MF_STRING, CmdToggleImeEnabled, cnLabel);
            AppendMenuW(menu, MF_STRING | (_config.ShowHud ? MF_CHECKED : MF_UNCHECKED), CmdToggleHudVisible, "开启键盘提示 (Ctrl+Alt+P)");
            AppendMenuW(menu, MF_SEPARATOR, 0, null);
            AppendMenuW(menu, MF_STRING, CmdOpenSettings, "打开设置中心...");
            AppendMenuW(menu, MF_SEPARATOR, 0, null);
            AppendMenuW(menu, MF_STRING, CmdExit, "退出小双输入法");

            SetForegroundWindow(_hudHwnd);
            uint cmd = TrackPopupMenuEx(menu, TPM_RIGHTBUTTON | TPM_RETURNCMD, screenX, screenY, _hudHwnd, 0);
            PostMessageW(_hudHwnd, 0, 0, 0);
            if (cmd != 0) HandleCommand(cmd);
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    private void HandleCommand(uint cmd)
    {
        if (cmd >= CmdSchemeBase && cmd < CmdSchemeBase + (uint)_schemes.Count)
        {
            SelectScheme(_schemes[(int)(cmd - CmdSchemeBase)].Id);
            return;
        }
        if (cmd >= CmdModeBase && cmd < CmdModeBase + (uint)InputModes.Length)
        {
            _engine.InputMode = InputModes[cmd - CmdModeBase].Mode;
            _config.InputMode = _engine.InputMode;
            _engine.Clear();
            UpdateTrayTip();
            SaveConfig();
            RefreshCandidateWindow();
            return;
        }
        if (cmd >= CmdOpacityBase && cmd < CmdOpacityBase + (uint)OpacityPresets.Length)
        {
            _config.Opacity = OpacityPresets[cmd - CmdOpacityBase].Alpha;
            SaveConfig();
            RedrawHud();
            return;
        }
        if (cmd >= CmdScaleBase && cmd < CmdScaleBase + (uint)ScalePresets.Length)
        {
            _config.ScalePercent = ScalePresets[cmd - CmdScaleBase];
            SaveConfig();
            RedrawHud();
            return;
        }

        switch (cmd)
        {
            case CmdOpenSettings:
                _settingsWindow.Show();
                break;
            case CmdToggleImeEnabled:
                ToggleImeChinese();
                break;
            case CmdImportDict: ShowImportDictDialog(); break;
            case CmdUpdateDictNow: TriggerDictUpdate(silent: false); break;
            case CmdToggleAutoUpdateDict: ToggleAutoUpdateFromSettings(); break;
            case CmdImportRule: ShowImportRuleDialog(); break;
            case CmdExportTemplate: ShowExportTemplateDialog(); break;
            case CmdToggleAutoStart:
                SetAutoStartEnabled(!IsAutoStartEnabled());
                break;
            case CmdToggleAutoHideHud: ToggleAutoHideHud(); break;
            case CmdToggleShapeHints:
                _config.ShowShapeHintsOnHud = !_config.ShowShapeHintsOnHud;
                SaveConfig();
                RedrawHud();
                break;
            case CmdToggleTopMost: ToggleAlwaysOnTop(); break;
            case CmdToggleClickThrough: ToggleClickThrough(); break;
            case CmdToggleLiveHighlight:
                _config.LiveHighlight = !_config.LiveHighlight;
                if (!_config.LiveHighlight) _pressedKeys.Clear();
                SaveConfig();
                RedrawHud();
                break;
            case CmdToggleHudVisible: ToggleHudVisible(); break;
            case CmdExit: DestroyWindow(_hudHwnd); break;
        }
    }

    private nint HandleHudWndProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        // Explorer discards the notification area registrations when it recreates the taskbar.
        if (_taskbarCreatedMessage != 0 && msg == _taskbarCreatedMessage)
        {
            _trayAdded = false;
            UpdateTrayTip();
            return 0;
        }

        switch (msg)
        {
            case WM_MOUSEACTIVATE:
                return MA_NOACTIVATE;

            case WM_LBUTTONDOWN:
            {
                int cx = GET_X_LPARAM(lParam);
                int cy = GET_Y_LPARAM(lParam);
                foreach (var hit in _hudRenderer.HitRegions)
                {
                    if (!hit.Contains(cx, cy)) continue;
                    switch (hit.Kind)
                    {
                        case HudHitKind.SelectScheme when hit.Payload is not null:
                            SelectScheme(hit.Payload); return 0;
                        case HudHitKind.SelectQuanpinOnly:
                            SetInputModeFromSettings(InputMode.QuanpinOnly);
                            return 0;
                        case HudHitKind.SelectWubi86:
                            SetInputModeFromSettings(InputMode.Wubi86);
                            return 0;
                        case HudHitKind.OpenSettings:
                            _settingsWindow.Show();
                            return 0;
                        case HudHitKind.ImportRule:
                            ShowImportRuleDialog(); return 0;
                        case HudHitKind.ToggleImeChinese:
                            ToggleImeChinese(); return 0;
                        case HudHitKind.ToggleClickThrough:
                            ToggleClickThrough(); return 0;
                        case HudHitKind.HideWindow:
                            ToggleHudVisible(); return 0;
                        case HudHitKind.ResizeGrip:
                            if (GetCursorPos(out var ptResize))
                            {
                                _isResizingHud = true;
                                _resizeStartMouseX = ptResize.X;
                                _resizeStartScalePct = Math.Clamp(_config.ScalePercent, 60, 160);
                                SetCapture(hwnd);
                            }
                            return 0;
                    }
                }
                if (GetCursorPos(out var pt))
                {
                    _isDragging = true;
                    _dragOffsetX = pt.X - _hudX;
                    _dragOffsetY = pt.Y - _hudY;
                    SetCapture(hwnd);
                }
                return 0;
            }

            case WM_MOUSEMOVE:
                if (_isResizingHud && GetCursorPos(out var ptRMove))
                {
                    float baseWidthAt100 = KeyboardRenderer.BaseLogicalWidth * (_dpi / 96f);
                    int dx = ptRMove.X - _resizeStartMouseX;
                    int newPct = Math.Clamp(_resizeStartScalePct + (int)MathF.Round(dx / baseWidthAt100 * 100f), 60, 160);
                    if (newPct != _config.ScalePercent)
                    {
                        _config.ScalePercent = newPct;
                        RedrawHud();
                        _settingsWindow.RedrawIfVisible();
                    }
                }
                else if (_isDragging && GetCursorPos(out var ptMove))
                {
                    _hudX = ptMove.X - _dragOffsetX;
                    _hudY = ptMove.Y - _dragOffsetY;
                    SetWindowPos(hwnd, 0, _hudX, _hudY, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                }
                return 0;

            case WM_LBUTTONUP:
                if (_isResizingHud)
                {
                    _isResizingHud = false;
                    ReleaseCapture();
                    SaveConfig();
                    _settingsWindow.RedrawIfVisible();
                }
                else if (_isDragging)
                {
                    _isDragging = false;
                    ReleaseCapture();
                    SaveConfig();
                }
                return 0;

            case WM_RBUTTONUP:
                if (GetCursorPos(out var ptR)) ShowContextMenu(ptR.X, ptR.Y);
                return 0;

            case WM_MOUSEWHEEL:
            {
                short delta = GET_WHEEL_DELTA_WPARAM(wParam);
                if (IsKeyDown(VK_CONTROL))
                {
                    _config.ScalePercent = Math.Clamp(_config.ScalePercent + (delta > 0 ? 5 : -5), 60, 160);
                }
                else
                {
                    _config.Opacity = (byte)Math.Clamp(_config.Opacity + (delta > 0 ? 15 : -15), 75, 255);
                }
                SaveConfig();
                RedrawHud();
                _settingsWindow.RedrawIfVisible();
                return 0;
            }

            case WM_SETCURSOR:
                if (GetCursorPos(out var ptCur) && ScreenToClient(hwnd, ref ptCur))
                {
                    var hit = _hudRenderer.HitRegions.FirstOrDefault(r => r.Contains(ptCur.X, ptCur.Y));
                    int cursorId = hit.Kind == HudHitKind.ResizeGrip
                        ? IDC_SIZENWSE
                        : (hit.Kind != HudHitKind.None ? IDC_HAND : IDC_ARROW);
                    SetCursor(LoadCursorW(0, cursorId));
                    return 1;
                }
                break;

            case WM_SETTINGCHANGE:
                if (_config.ThemeMode == ThemeMode.FollowSystem ||
                    string.Equals(_config.ThemePreset, "system", StringComparison.OrdinalIgnoreCase))
                {
                    RedrawHud();
                    RefreshCandidateWindow();
                    _settingsWindow.SyncSystemThemeAndRedraw();
                }
                return 0;

            case WM_DPICHANGED:
                _dpi = (uint)(wParam & 0xFFFF);
                RedrawHud();
                RefreshCandidateWindow();
                return 0;

            case WM_HOTKEY:
            {
                int id = (int)wParam;
                if (id == HotkeyToggleHud) ToggleHudVisible();
                else if (id == HotkeyToggleClickThrough) ToggleClickThrough();
                else if (id == HotkeyToggleImeCn) ToggleImeChinese();
                else if (id == HotkeyTogglePunctuation) ToggleChinesePunctuationFromSettings();
                else if (id == HotkeyToggleFullWidth) ToggleFullWidthFromSettings();
                else if (id == HotkeyToggleTraditional) ToggleTraditionalFromSettings();
                return 0;
            }

            case WM_TRAYICON:
            {
                uint trayMsg = (uint)(lParam & 0xFFFF);
                if (trayMsg == WM_LBUTTONUP) ToggleImeChinese();
                else if (trayMsg == WM_RBUTTONUP && GetCursorPos(out var ptTray)) ShowContextMenu(ptTray.X, ptTray.Y);
                else if (trayMsg == NIN_BALLOONUSERCLICK && _availableAppUpdate is not null)
                {
                    _settingsWindow.Show();
                    CheckAppUpdateFromSettings();
                }
                return 0;
            }

            case WM_TIMER:
                if (wParam == TimerAutoHideHud)
                {
                    KillTimer(hwnd, TimerAutoHideHud);
                    if (_config.AutoHideHudWhenIdle && !_engine.HasActiveComposition && !_isDragging && !_isResizingHud && _hudVisible)
                    {
                        _hudVisible = false;
                        ShowWindow(_hudHwnd, SW_HIDE);
                    }
                }
                else if (wParam == TimerDictUpdate)
                {
                    CheckScheduledDictUpdate();
                }
                else if (wParam == TimerAppUpdate)
                {
                    CheckScheduledAppUpdate();
                }
                else if (wParam == TimerSystemIme)
                {
                    SyncSystemImeMode();
                }
                else if (wParam == TimerSystemImeSwitch)
                {
                    KillTimer(hwnd, TimerSystemImeSwitch);
                    SyncSystemImeMode();
                }
                else if (wParam == TimerTrayRetry)
                {
                    UpdateTrayTip();
                }
                else if (wParam == TimerAiIdleUnload)
                {
                    if (_aiService.CheckIdleUnload())
                        _settingsWindow.RedrawIfVisible();
                }
                return 0;

            case WM_SYNC_SYSTEM_IME:
                SyncSystemImeMode();
                return 0;

            case WM_RUN_UI_WORK:
                while (!_shutdown.IsCancellationRequested && _uiWork.TryDequeue(out var work))
                    work();
                return 0;

            case WM_REFRESH_UI:
                AutoSaveUserDictIfNeeded();
                SyncHudVisibilityForTyping();
                RedrawHud();
                RefreshCandidateWindow();
                _settingsWindow.RedrawIfVisible();
                return 0;

            case WM_DESTROY:
                _shutdown.Cancel();
                KillTimer(hwnd, TimerDictUpdate);
                KillTimer(hwnd, TimerAppUpdate);
                KillTimer(hwnd, TimerSystemIme);
                KillTimer(hwnd, TimerSystemImeSwitch);
                KillTimer(hwnd, TimerAiIdleUnload);
                _aiService.UnloadNow();
                RemoveInputFocusHooks();
                SaveConfig();
                _lexicon.SaveUserDict(_userDictPath);
                _stats.SaveIfDirty(_statsPath, force: true);
                UninstallKeyboardHook();
                UnregisterGlobalHotkeys();
                RemoveTrayIcon();
                if (_candHwnd != 0) DestroyWindow(_candHwnd);
                PostQuitMessage(0);
                return 0;
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private nint HandleCandWndProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_MOUSEACTIVATE:
                return MA_NOACTIVATE;

            case WM_LBUTTONDOWN:
            {
                if (RefreshInputTarget() || _inputTarget.Foreground == 0) return 0;
                int cx = GET_X_LPARAM(lParam);
                int cy = GET_Y_LPARAM(lParam);

                var prevHit = _candRenderer.PrevPageHit;
                if (prevHit.Width > 0 && cx >= prevHit.X && cx <= prevHit.X + prevHit.Width &&
                    cy >= prevHit.Y && cy <= prevHit.Y + prevHit.Height)
                {
                    _engine.PrevPage();
                    RefreshCandidateWindow();
                    return 0;
                }

                var nextHit = _candRenderer.NextPageHit;
                if (nextHit.Width > 0 && cx >= nextHit.X && cx <= nextHit.X + nextHit.Width &&
                    cy >= nextHit.Y && cy <= nextHit.Y + nextHit.Height)
                {
                    _engine.NextPage();
                    RefreshCandidateWindow();
                    return 0;
                }

                var ghostHit = _candRenderer.GhostHit;
                if (ghostHit.Width > 0 && cx >= ghostHit.X && cx <= ghostHit.X + ghostHit.Width &&
                    cy >= ghostHit.Y && cy <= ghostHit.Y + ghostHit.Height)
                {
                    AcceptGhostCompletion();
                    RedrawHud();
                    RefreshCandidateWindow();
                    _settingsWindow.RedrawIfVisible();
                    return 0;
                }

                foreach (var (bounds, idx) in _candRenderer.CandidateHits)
                {
                    if (cx >= bounds.X && cx <= bounds.X + bounds.Width &&
                        cy >= bounds.Y && cy <= bounds.Y + bounds.Height)
                    {
                        var state = _engine.GetViewState();
                        CommitCandidate(idx, state.PageIndex);
                        RedrawHud();
                        RefreshCandidateWindow();
                        _settingsWindow.RedrawIfVisible();
                        return 0;
                    }
                }
                return 0;
            }

            case WM_SETCURSOR:
            {
                if (GetCursorPos(out var ptC) && ScreenToClient(hwnd, ref ptC))
                {
                    bool over = _candRenderer.CandidateHits.Any(h =>
                        ptC.X >= h.Bounds.X && ptC.X <= h.Bounds.X + h.Bounds.Width &&
                        ptC.Y >= h.Bounds.Y && ptC.Y <= h.Bounds.Y + h.Bounds.Height);
                    var pH = _candRenderer.PrevPageHit;
                    var nH = _candRenderer.NextPageHit;
                    var gH = _candRenderer.GhostHit;
                    if (!over && pH.Width > 0 && ptC.X >= pH.X && ptC.X <= pH.X + pH.Width && ptC.Y >= pH.Y && ptC.Y <= pH.Y + pH.Height) over = true;
                    if (!over && nH.Width > 0 && ptC.X >= nH.X && ptC.X <= nH.X + nH.Width && ptC.Y >= nH.Y && ptC.Y <= nH.Y + nH.Height) over = true;
                    if (!over && gH.Width > 0 && ptC.X >= gH.X && ptC.X <= gH.X + gH.Width && ptC.Y >= gH.Y && ptC.Y <= gH.Y + gH.Height) over = true;
                    SetCursor(LoadCursorW(0, over ? IDC_HAND : IDC_ARROW));
                    return 1;
                }
                break;
            }
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private nint HandleKeyboardHook(int nCode, nuint wParam, nint lParam)
    {
        if (nCode < 0) return CallNextHookEx(_hHook, nCode, wParam, lParam);

        var kb = *(KBDLLHOOKSTRUCT*)lParam;
        if ((kb.flags & LLKHF_INJECTED) != 0)
            return CallNextHookEx(_hHook, nCode, wParam, lParam);

        bool isDown = wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN;
        bool isUp = wParam == WM_KEYUP || wParam == WM_SYSKEYUP;
        if (isDown || (isUp && kb.vkCode == VK_LSHIFT))
            RefreshInputTarget();

        // 1. Live keyboard HUD highlight
        string? keyLabel = VkToHudKeyLabel(kb.vkCode);
        if (keyLabel is not null && _config.LiveHighlight && (_hudVisible || _config.AutoHideHudWhenIdle))
        {
            bool changed = isDown ? _pressedKeys.Add(keyLabel) : (isUp && _pressedKeys.Remove(keyLabel));
            if (changed && _hudHwnd != 0 && _hudVisible)
                PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
        }

        // 2. Solo Left-Shift tap toggles CN/EN mode
        if (_config.ImeEnabled)
        {
            if (kb.vkCode == VK_LSHIFT)
            {
                if (isDown)
                    _lShiftDownAlone = !IsKeyDown(VK_CONTROL) && !IsKeyDown(VK_MENU) &&
                        !IsKeyDown(VK_LWIN) && !IsKeyDown(VK_RWIN);
                else if (isUp && _lShiftDownAlone)
                {
                    _lShiftDownAlone = false;
                    if (_engine.HasActiveComposition)
                    {
                        string? raw = _engine.CommitRawEnglish();
                        if (!string.IsNullOrEmpty(raw)) SendTextToInputTarget(raw);
                    }
                    if (_systemImeMode is { } mode && mode.Matches(FocusedInputWindow))
                    {
                        SetTimer(_hudHwnd, TimerSystemImeSwitch, 40, 0);
                        PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
                    }
                    else
                    {
                        ApplyChineseMode(!_engine.IsChineseMode);
                    }
                }
                return CallNextHookEx(_hHook, nCode, wParam, lParam);
            }
            else if (isDown)
            {
                _lShiftDownAlone = false;
            }
        }

        // 3. Global IME key interception
        if (!_config.ImeEnabled || !_engine.IsChineseMode || !isDown || _inputTarget.Foreground == 0)
            return CallNextHookEx(_hHook, nCode, wParam, lParam);

        // Never intercept when Ctrl, Alt, Win, Shift, or CapsLock is active
        if (IsKeyDown(VK_CONTROL) || IsKeyDown(VK_MENU) || IsKeyDown(VK_LWIN) || IsKeyDown(VK_RWIN))
            return CallNextHookEx(_hHook, nCode, wParam, lParam);

        bool shiftDown = IsKeyDown(VK_SHIFT);
        bool capsOn = IsCapsLockOn();

        // Letter keys a-z
        if (kb.vkCode >= 'A' && kb.vkCode <= 'Z' && !shiftDown && !capsOn)
        {
            _stats.RecordKeystroke();
            _engine.ProcessChar((char)('a' + (kb.vkCode - 'A')));
            TriggerAiForComposition();
            PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
            return 1; // swallow key
        }

        // Semicolon key for Microsoft Shuangpin (ing) while composing
        if (kb.vkCode == VK_OEM_1 && !shiftDown && _engine.ActiveScheme.ShowSemicolonKey && _engine.HasActiveComposition)
        {
            _stats.RecordKeystroke();
            _engine.ProcessChar(';');
            TriggerAiForComposition();
            PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
            return 1;
        }

        if (kb.vkCode == VK_OEM_7 && !shiftDown && _engine.HasActiveComposition &&
            _engine.InputMode is InputMode.HybridShuangpinAndQuanpin or InputMode.QuanpinOnly or InputMode.WubiAndPinyin)
        {
            _stats.RecordKeystroke();
            _engine.ProcessChar('\'');
            TriggerAiForComposition();
            PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
            return 1;
        }

        // Tab accepts active AI ghost text completion
        if (kb.vkCode == VK_TAB && !shiftDown && _engine.HasGhostText)
        {
            if (AcceptGhostCompletion())
            {
                PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
                return 1;
            }
        }

        // Pressing Enter when NOT composing immediately ends the current sentence & cancels any pending AI ghost completion
        if (kb.vkCode == VK_RETURN && !_engine.HasActiveComposition)
        {
            _engine.DismissGhostText();
            _engine.DismissAssociation();
            _aiService.ResetContext();
            PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
            return CallNextHookEx(_hHook, nCode, wParam, lParam);
        }

        var viewState = _engine.GetViewState();

        // Dismiss standalone ghost text on Esc or any non-Tab key
        if (!_engine.HasActiveComposition && !(viewState.IsAssociationMode && viewState.Candidates.Count > 0) && _engine.HasGhostText)
        {
            _engine.DismissGhostText();
            _aiService.CancelPendingRequests();
            PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
            if (kb.vkCode == VK_ESCAPE)
                return 1;
        }

        // Association mode quick digit selection (1-5)
        if (viewState.IsAssociationMode && viewState.Candidates.Count > 0)
        {
            if (kb.vkCode >= '1' && kb.vkCode <= '9' && !shiftDown)
            {
                int idx = (int)(kb.vkCode - '1');
                if (idx < viewState.Candidates.Count)
                {
                    CommitCandidate(idx, viewState.PageIndex);
                    PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
                    return 1;
                }
            }
            // Any other key dismisses association and passes through
            _engine.DismissAssociation();
            PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
            return CallNextHookEx(_hHook, nCode, wParam, lParam);
        }

        // Active composition controls
        if (_engine.HasActiveComposition)
        {
            if (kb.vkCode >= '1' && kb.vkCode <= '9' && !shiftDown)
            {
                int idx = (int)(kb.vkCode - '1');
                if (CommitCandidate(idx, viewState.PageIndex))
                    PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
                return 1;
            }

            switch ((int)kb.vkCode)
            {
                case VK_SPACE:
                {
                    if (viewState.Candidates.Count > 0)
                        CommitCandidate(viewState.HighlightIndex, viewState.PageIndex);
                    else if (_engine.CommitRawEnglish() is { Length: > 0 } raw)
                        SendTextToInputTarget(raw);
                    PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
                    return 1;
                }
                case VK_RETURN:
                {
                    string? raw = _engine.CommitRawEnglish();
                    if (!string.IsNullOrEmpty(raw)) SendTextToInputTarget(raw);
                    _engine.DismissGhostText();
                    _aiService.ResetContext();
                    PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
                    return 1;
                }
                case VK_BACK:
                    _stats.RecordBackspace();
                    _engine.Backspace();
                    TriggerAiForComposition();
                    PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
                    return 1;
                case VK_ESCAPE:
                    _engine.Clear();
                    _aiService.CancelPendingRequests();
                    PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
                    return 1;
                case VK_OEM_MINUS or VK_OEM_COMMA or VK_OEM_4 or VK_PRIOR:
                    _engine.PrevPage();
                    PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
                    return 1;
                case VK_OEM_PLUS or VK_OEM_PERIOD or VK_OEM_6 or VK_NEXT:
                    _engine.NextPage();
                    PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
                    return 1;
                case VK_LEFT or VK_UP:
                    _engine.MoveHighlight(-1);
                    PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
                    return 1;
                case VK_RIGHT or VK_DOWN:
                    _engine.MoveHighlight(1);
                    PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
                    return 1;
            }
        }

        // When NOT composing: handle Chinese punctuation & Full-Width mode
        if (!_engine.HasActiveComposition && !viewState.IsAssociationMode)
        {
            if (kb.vkCode == VK_BACK)
            {
                _engine.NotifyPostCommitBackspace();
                _aiService.RecordBackspace();
                return CallNextHookEx(_hHook, nCode, wParam, lParam);
            }
            if (kb.vkCode == VK_RETURN)
            {
                _aiService.ResetContext();
                return CallNextHookEx(_hHook, nCode, wParam, lParam);
            }

            char? ascii = TryMapVkToAscii(kb.vkCode, shiftDown);
            if (ascii.HasValue)
            {
                if (_config.ChinesePunctuation)
                {
                    string? cnPunct = _textTransform.MapChinesePunctuation(ascii.Value);
                    if (cnPunct is not null)
                    {
                        SendTextToInputTarget(cnPunct);
                        if (cnPunct is "。" or "！" or "？" or "；")
                        {
                            _engine.DismissGhostText();
                            _aiService.ResetContext();
                            PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
                        }
                        else
                        {
                            _aiService.RecordCommittedText(cnPunct);
                        }
                        return 1;
                    }
                }
                else if (ascii.Value is '.' or '!' or '?' or ';')
                {
                    _engine.DismissGhostText();
                    _aiService.ResetContext();
                    PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
                }

                if (_config.FullWidthMode && (ascii.Value == ' ' || (ascii.Value >= 0x21 && ascii.Value <= 0x7E)))
                {
                    SendTextToInputTarget(TextTransform.ToFullWidth(ascii.Value.ToString()));
                    return 1;
                }
            }
        }

        return CallNextHookEx(_hHook, nCode, wParam, lParam);
    }

    private static (nint Foreground, nint Focus) GetInputTarget()
    {
        nint foreground = GetForegroundWindow();
        if (foreground == 0) return default;

        uint thread = GetWindowThreadProcessId(foreground, out _);
        var info = new GUITHREADINFO { cbSize = (uint)sizeof(GUITHREADINFO) };
        nint focus = thread != 0 && GetGUIThreadInfo(thread, ref info) ? info.hwndFocus : 0;
        return (foreground, focus);
    }

    private bool RefreshInputTarget()
    {
        var target = GetInputTarget();
        if (target == _inputTarget) return false;

        _inputTarget = target;
        _lShiftDownAlone = false;
        _engine.ResetInputContext();
        _aiService.ResetContext();
        _textTransform.ResetQuotes();
        PostMessageW(_hudHwnd, WM_SYNC_SYSTEM_IME, 0, 0);
        PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
        return true;
    }

    private nint FocusedInputWindow => _inputTarget.Focus != 0 ? _inputTarget.Focus : _inputTarget.Foreground;

    private nint GetExternalInputWindow()
    {
        nint window = FocusedInputWindow;
        if (window == 0 || GetWindowThreadProcessId(window, out uint processId) == 0 ||
            processId == Environment.ProcessId)
            return 0;

        char* buffer = stackalloc char[64];
        int length = GetClassNameW(_inputTarget.Foreground, buffer, 64);
        var windowClass = new ReadOnlySpan<char>(buffer, length);
        return windowClass is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "NotifyIconOverflowWindow" ? 0 : window;
    }

    private bool SendTextToInputTarget(string text) =>
        !RefreshInputTarget() && _inputTarget.Foreground != 0 && SendUnicodeText(text);

    private bool CommitCandidate(int index, int pageIndex)
    {
        if (_engine.SelectCandidate(index) is not { Length: > 0 } text) return false;
        if (SendTextToInputTarget(text))
        {
            _stats.RecordCommit(text.Length, isFirstChoice: pageIndex == 0 && index == 0);
            _stats.SaveIfDirty(_statsPath);
            _aiService.RecordCommittedText(text);
            if (!_engine.HasActiveComposition)
            {
                _aiService.CancelPendingRequests();
                TriggerAiAssociationAfterCommit(text);
                TriggerAiGhostAfterCommit();
            }
            else
            {
                TriggerAiForComposition();
            }
        }
        return true;
    }

    private bool AcceptGhostCompletion()
    {
        string? text = _engine.AcceptGhostText();
        if (string.IsNullOrEmpty(text)) return false;
        if (!SendTextToInputTarget(text)) return false;

        _stats.RecordCommit(text.Length, isFirstChoice: true);
        _stats.SaveIfDirty(_statsPath);
        _aiService.RecordGhostAccepted(text);
        TriggerAiGhostAfterCommit();
        return true;
    }

    private void TriggerAiForComposition()
    {
        _aiService.CancelPendingRequests();
        if (!_config.AiEnabled || !_engine.HasActiveComposition) return;

        // Never pop ghost text mid-composition (prevents distracting candidate bar resizing)
        _engine.DismissGhostText();

        string raw = _engine.RawInput;
        var topCands = _engine.GetTopCandidatesSnapshot(6);

        if (_config.AiContextRerankEnabled && topCands.Count >= 2)
        {
            _aiService.RequestContextRerank(raw, topCands, (expectedRaw, reranked) =>
            {
                PostToUi(() =>
                {
                    if (_engine.TryApplyAiRerank(expectedRaw, reranked))
                    {
                        RefreshCandidateWindow();
                        _settingsWindow.RedrawIfVisible();
                    }
                });
            });
        }
    }

    private void TriggerAiAssociationAfterCommit(string lastCommitted)
    {
        _aiService.RequestSmartAssociation(Math.Clamp(_config.PageSize, 5, 9), (ctxSnap, words) =>
        {
            PostToUi(() =>
            {
                if (!_engine.HasActiveComposition &&
                    string.Equals(_aiService.CurrentContext, ctxSnap, StringComparison.Ordinal) &&
                    _engine.TryApplyAiAssociations(lastCommitted, words))
                {
                    RefreshCandidateWindow();
                    _settingsWindow.RedrawIfVisible();
                }
            });
        });
    }

    private void TriggerAiGhostAfterCommit()
    {
        if (!_config.AiEnabled || !_config.AiGhostCompletionEnabled) return;
        string expectedCtx = _aiService.CurrentContext;
        if (expectedCtx.Length < 4) return;
        char lastCh = expectedCtx[^1];
        if (lastCh is '。' or '！' or '？' or '!' or '?' or ';' or '；') return;

        _aiService.RequestGhostCompletion((ctxSnap, ghost) =>
        {
            PostToUi(() =>
            {
                if (!_engine.HasActiveComposition &&
                    !string.IsNullOrEmpty(_aiService.CurrentContext) &&
                    string.Equals(_aiService.CurrentContext, expectedCtx, StringComparison.Ordinal))
                {
                    _engine.SetGhostText(ghost);
                    RefreshCandidateWindow();
                    _settingsWindow.RedrawIfVisible();
                }
            });
        });
    }

    private void SyncAiConfig()
    {
        var assets = AiModelManager.GetStatus(_aiDir, _config.AiModelFileName);
        _aiService.Enabled = _config.AiEnabled;
        _aiService.SmartAssociationEnabled = _config.AiSmartAssociationEnabled;
        _aiService.ContextRerankEnabled = _config.AiContextRerankEnabled;
        _aiService.GhostCompletionEnabled = _config.AiGhostCompletionEnabled;
        _aiService.IdleUnloadMinutes = _config.AiIdleUnloadMinutes;
        _aiService.TriggerDelayMs = Math.Clamp(_config.AiTriggerDelayMs, 100, 1200);
        _aiService.Threads = _config.AiThreads;
        _aiService.ModelPath = assets.HasModel ? assets.ModelPath : null;
        if (!_config.AiEnabled)
            _aiService.UnloadNow();
    }

    private void RemoveInputFocusHooks()
    {
        if (_foregroundHook != 0) UnhookWinEvent(_foregroundHook);
        if (_focusHook != 0) UnhookWinEvent(_focusHook);
        _foregroundHook = 0;
        _focusHook = 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void OnFocusChanged(nint hook, uint eventType, nint hwnd, int objectId, int childId, uint eventThread, uint eventTime) =>
        _instance?.RefreshInputTarget();

    private static char? TryMapVkToAscii(uint vkCode, bool shift)
    {
        if (vkCode >= '0' && vkCode <= '9')
        {
            if (!shift) return (char)vkCode;
            return (vkCode - '0') switch
            {
                1 => '!', 2 => '@', 3 => '#', 4 => '$', 5 => '%',
                6 => '^', 7 => '&', 8 => '*', 9 => '(', 0 => ')',
                _ => null
            };
        }
        if (vkCode >= 'A' && vkCode <= 'Z' && shift)
            return (char)vkCode;

        return (int)vkCode switch
        {
            VK_SPACE when !shift => ' ',
            VK_OEM_1 => shift ? ':' : ';',
            VK_OEM_PLUS => shift ? '+' : '=',
            VK_OEM_COMMA => shift ? '<' : ',',
            VK_OEM_MINUS => shift ? '_' : '-',
            VK_OEM_PERIOD => shift ? '>' : '.',
            VK_OEM_2 => shift ? '?' : '/',
            VK_OEM_3 => shift ? '~' : '`',
            VK_OEM_4 => shift ? '{' : '[',
            VK_OEM_5 => shift ? '|' : '\\',
            VK_OEM_6 => shift ? '}' : ']',
            VK_OEM_7 => shift ? '"' : '\'',
            _ => null
        };
    }

    private static string? VkToHudKeyLabel(uint vkCode)
    {
        if (vkCode >= 'A' && vkCode <= 'Z') return ((char)vkCode).ToString();
        if (vkCode == VK_OEM_1) return ";";
        return null;
    }

    private AppConfig LoadConfig()
    {
        if (!File.Exists(_configPath)) return new AppConfig();
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(_configPath), CoreJsonContext.Default.AppConfig) ?? new AppConfig();
        }
        catch { return new AppConfig(); }
    }

    private void SaveConfig()
    {
        try
        {
            _config.ActiveSchemeId = _engine.ActiveScheme.Id;
            _config.InputMode = _engine.InputMode;
            _config.WindowX = _hudX;
            _config.WindowY = _hudY;
            File.WriteAllText(_configPath, JsonSerializer.Serialize(_config, CoreJsonContext.Default.AppConfig));
        }
        catch { }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint StaticHudWndProc(nint hwnd, uint msg, nuint wParam, nint lParam) =>
        _instance is not null ? _instance.HandleHudWndProc(hwnd, msg, wParam, lParam) : DefWindowProcW(hwnd, msg, wParam, lParam);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint StaticCandWndProc(nint hwnd, uint msg, nuint wParam, nint lParam) =>
        _instance is not null ? _instance.HandleCandWndProc(hwnd, msg, wParam, lParam) : DefWindowProcW(hwnd, msg, wParam, lParam);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint StaticKeyboardHookProc(int nCode, nuint wParam, nint lParam) =>
        _instance is not null ? _instance.HandleKeyboardHook(nCode, wParam, lParam) : CallNextHookEx(0, nCode, wParam, lParam);

    public void SetInputModeFromSettings(InputMode mode)
    {
        bool needsWubi = mode is InputMode.Wubi86 or InputMode.WubiAndPinyin;
        if (needsWubi) _lexicon.EnsureWubiLoaded();
        else _lexicon.UnloadWubi();

        _engine.InputMode = mode;
        _config.InputMode = mode;
        _engine.Clear();
        UpdateTrayTip();
        SaveConfig();
        RedrawHud();
        RefreshCandidateWindow();
    }

    public void SelectSchemeFromSettings(string id) => SelectScheme(id);
    public void ToggleShowHudFromSettings() => ToggleHudVisible();
    public void ToggleAutoHideHudFromSettings() => ToggleAutoHideHud();
    public void ToggleShapeHintsFromSettings() { _config.ShowShapeHintsOnHud = !_config.ShowShapeHintsOnHud; SaveConfig(); RedrawHud(); }
    public void ToggleTopMostFromSettings() => ToggleAlwaysOnTop();
    public void ToggleClickThroughFromSettings() => ToggleClickThrough();
    public void ToggleLiveHighlightFromSettings() { _config.LiveHighlight = !_config.LiveHighlight; if (!_config.LiveHighlight) _pressedKeys.Clear(); SaveConfig(); RedrawHud(); }
    public void SetOpacityFromSettings(byte alpha, bool save = true)
    {
        _config.Opacity = Math.Clamp(alpha, (byte)75, (byte)255);
        if (save) SaveConfig();
        RedrawHud();
    }

    public void SetScaleFromSettings(int pct, bool save = true)
    {
        _config.ScalePercent = Math.Clamp(pct, 60, 160);
        if (save) SaveConfig();
        RedrawHud();
    }

    public void SetCandidateScaleFromSettings(int pct, bool save = true)
    {
        _config.CandidateScalePercent = Math.Clamp(pct, 75, 160);
        if (save) SaveConfig();
        RefreshCandidateWindow();
    }

    public void SetCandidateOpacityFromSettings(byte alpha, bool save = true)
    {
        _config.CandidateOpacity = Math.Clamp(alpha, (byte)120, (byte)255);
        if (save) SaveConfig();
        RefreshCandidateWindow();
    }

    public void SetThemeModeFromSettings(ThemeMode mode)
    {
        _config.ThemeMode = mode;
        SaveConfig();
        RedrawHud();
        RefreshCandidateWindow();
        _settingsWindow.SyncSystemThemeAndRedraw();
    }

    public void SetThemePresetFromSettings(string presetId)
    {
        _config.ThemePreset = presetId;
        SaveConfig();
        RedrawHud();
        RefreshCandidateWindow();
        _settingsWindow.SyncSystemThemeAndRedraw();
    }

    public void SetCornerStyleFromSettings(CornerStyle style)
    {
        _config.CornerStyle = style;
        SaveConfig();
        RedrawHud();
        RefreshCandidateWindow();
    }

    public void SetCustomColorFromSettings(string targetKey, string? hex)
    {
        switch (targetKey)
        {
            case "candBg": _config.CandidateBgColor = hex; break;
            case "candText": _config.CandidateTextColor = hex; break;
            case "candAccent": _config.CandidateAccentColor = hex; break;
            case "hudBg": _config.HudBgColor = hex; break;
            case "hudKey": _config.HudKeyColor = hex; break;
            case "hudAccent": _config.HudAccentColor = hex; break;
        }
        SaveConfig();
        RedrawHud();
        RefreshCandidateWindow();
    }

    public void ResetCustomColorsFromSettings()
    {
        _config.CandidateBgColor = null;
        _config.CandidateTextColor = null;
        _config.CandidateAccentColor = null;
        _config.HudBgColor = null;
        _config.HudKeyColor = null;
        _config.HudAccentColor = null;
        SaveConfig();
        RedrawHud();
        RefreshCandidateWindow();
    }

    public void SaveConfigFromSettings() => SaveConfig();
    public void ToggleAutoUpdateFromSettings()
    {
        _config.AutoUpdateDicts = !_config.AutoUpdateDicts;
        SaveConfig();
        CheckScheduledDictUpdate();
    }
    public void TriggerDictUpdateFromSettings() => TriggerDictUpdate(silent: false);
    public void ShowImportDictFromSettings() => ShowImportDictDialog();
    public void ShowImportNgramFromSettings() => ShowImportNgramDialog();

    public void DownloadRimeGrammarFromSettings() => RunDictionaryWork(
        ct => LexiconUpdater.DownloadRimeGrammarAsync(_dictsDir, _lexicon.NgramModel, ct).GetAwaiter().GetResult(),
        onlineUpdate: false, silent: false);
    public void ShowImportRuleFromSettings() => ShowImportRuleDialog();
    public void ShowExportRuleFromSettings() => ShowExportTemplateDialog();
    public TypingScoreSummary GetTypingScore() => _stats.GetSummary();

    public void ResetTypingStatsFromSettings()
    {
        _stats.ResetSession();
        RedrawHud();
    }

    public void ToggleImeEnabledFromSettings() { _config.ImeEnabled = !_config.ImeEnabled; _engine.Clear(); UpdateTrayTip(); SaveConfig(); RedrawHud(); RefreshCandidateWindow(); }

    public void ToggleChinesePunctuationFromSettings()
    {
        _config.ChinesePunctuation = !_config.ChinesePunctuation;
        _textTransform.ResetQuotes();
        UpdateTrayTip();
        SaveConfig();
        _settingsWindow.RedrawIfVisible();
    }

    public void ToggleFullWidthFromSettings()
    {
        _config.FullWidthMode = !_config.FullWidthMode;
        UpdateTrayTip();
        SaveConfig();
        _settingsWindow.RedrawIfVisible();
    }

    public void ToggleTraditionalFromSettings()
    {
        _config.TraditionalChinese = !_config.TraditionalChinese;
        _engine.TraditionalChinese = _config.TraditionalChinese;
        UpdateTrayTip();
        SaveConfig();
        RefreshCandidateWindow();
        _settingsWindow.RedrawIfVisible();
    }

    private void ShowAppNotice(string title, string body, string primaryLabel = "确定", Action? onPrimary = null, string? secondaryLabel = null, bool isError = false)
    {
        if (_settingsWindow.IsVisible)
        {
            _settingsWindow.ShowModalDialog(title, body, primaryLabel, onPrimary, secondaryLabel, isError);
            return;
        }
        uint flags = (secondaryLabel is not null ? 0x00000001u : MB_OK) | (isError ? MB_ICONERROR : MB_ICONINFORMATION);
        int ans = MessageBoxW(_hudHwnd, body, title, flags);
        if (ans == 1) onPrimary?.Invoke();
    }

    private void PostToUi(Action work)
    {
        if (_shutdown.IsCancellationRequested) return;
        _uiWork.Enqueue(work);
        PostMessageW(_hudHwnd, WM_RUN_UI_WORK, 0, 0);
    }

    public void CheckAppUpdateFromSettings()
    {
        if (_isCheckingUpdate)
        {
            _showUpdateCheckResult = true;
            return;
        }
        if (_availableAppUpdate is { CanInstall: true } pending)
        {
            ShowAppUpdateResult(pending);
            return;
        }

        StartAppUpdateCheck(showResult: true);
    }

    private void CheckScheduledAppUpdate()
    {
        if (_isCheckingUpdate)
            SetTimer(_hudHwnd, TimerAppUpdate, HourMs, 0);
        else
            StartAppUpdateCheck(showResult: false);
    }

    private void StartAppUpdateCheck(bool showResult)
    {
        _showUpdateCheckResult = showResult;
        _isCheckingUpdate = true;
        _settingsWindow.RedrawIfVisible();

        var ct = _shutdown.Token;
        _ = Task.Run(() =>
        {
            AppUpdateCheckResult result;
            try
            {
                result = AppUpdater.CheckForUpdateAsync(CurrentAppVersion, ct).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                result = new AppUpdateCheckResult(false, false, CurrentAppVersion, CurrentAppVersion,
                    "", AppUpdater.ReleasesUrl, "", ex.Message);
            }

            PostToUi(() => CompleteAppUpdateCheck(result));
        });
    }

    private void CompleteAppUpdateCheck(AppUpdateCheckResult result)
    {
        _isCheckingUpdate = false;
        bool shouldRetrySoon = !result.Success || (result.HasUpdate && !result.CanInstall);
        SetTimer(_hudHwnd, TimerAppUpdate, shouldRetrySoon ? HourMs : AppUpdateCheckIntervalMs, 0);
        if (result.Success) _availableAppUpdate = result.HasUpdate ? result : null;
        _settingsWindow.RedrawIfVisible();

        if (_showUpdateCheckResult)
        {
            ShowAppUpdateResult(result);
            if (result.HasUpdate) _lastNotifiedVersion = result.LatestVersion;
        }
        else if (result.HasUpdate && _lastNotifiedVersion != result.LatestVersion &&
            ShowAppUpdateNotification(result.LatestVersion))
        {
            _lastNotifiedVersion = result.LatestVersion;
        }
    }

    private void ShowAppUpdateResult(AppUpdateCheckResult result)
    {
        if (!result.Success)
        {
            ShowAppNotice("检查更新失败", $"无法连接到更新服务器：\n{result.ErrorMessage}", "知道了", isError: true);
        }
        else if (result.HasUpdate)
        {
            string details = $"当前版本：v{result.CurrentVersion}  →  最新版本：v{result.LatestVersion}\n\n{result.Notes}";
            if (!result.CanInstall)
                details += "\n\n暂时无法获取安装包校验信息，请前往 GitHub 发布页下载。";

            ShowAppNotice($"发现新版本 v{result.LatestVersion}", details,
                result.CanInstall ? "立即更新" : "打开发布页",
                result.CanInstall ? () => StartDirectSelfUpdate(result) : () => OpenReleasePage(result.ReleasePageUrl),
                "暂不更新");
        }
        else
        {
            ShowAppNotice("已是最新版本", $"当前小双输入法 v{result.CurrentVersion} 已是最新版本。", "知道了");
        }
    }

    private void OpenReleasePage(string releasePage)
    {
        try
        {
            using var browser = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = releasePage,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            ShowAppNotice("无法打开发布页", ex.Message, "知道了", isError: true);
        }
    }

    private void StartDirectSelfUpdate(AppUpdateCheckResult res)
    {
        if (_isCheckingUpdate) return;
        _isCheckingUpdate = true;
        _settingsWindow.ShowModalDialog($"正在更新到 v{res.LatestVersion}", "正在连接下载服务器，请稍候...", primaryLabel: "");

        var ct = _shutdown.Token;
        _ = Task.Run(() =>
        {
            try
            {
                var (ok, installerPath, err) = AppUpdater.DownloadInstallerAsync(
                    res, pct => PostToUi(() =>
                    {
                        if (_settingsWindow.IsVisible)
                            _settingsWindow.ShowModalDialog($"正在下载新版本 v{res.LatestVersion}",
                                $"下载进度：{pct}%\n\n校验通过后将启动安装程序。", primaryLabel: "");
                    }), ct).GetAwaiter().GetResult();

                PostToUi(() =>
                {
                    if (ok && installerPath is not null)
                    {
                        LaunchInstaller(installerPath);
                        return;
                    }

                    _isCheckingUpdate = false;
                    ShowAppNotice("自动下载失败", $"自动下载安装包失败：{err}",
                        "打开发布页", () => OpenReleasePage(res.ReleasePageUrl), "关闭", isError: true);
                });
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception ex)
            {
                PostToUi(() =>
                {
                    _isCheckingUpdate = false;
                    ShowAppNotice("更新异常", ex.Message, "知道了", isError: true);
                });
            }
        });
    }

    private void LaunchInstaller(string installerPath)
    {
        try
        {
            using var installer = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = installerPath,
                Arguments = "/SILENT /CLOSEAPPLICATIONS /NORESTART",
                UseShellExecute = true
            }) ?? throw new InvalidOperationException("无法启动安装程序。");
            PostMessageW(_hudHwnd, WM_CLOSE, 0, 0);
        }
        catch (Exception ex)
        {
            _isCheckingUpdate = false;
            ShowAppNotice("更新异常", ex.Message, "知道了", isError: true);
        }
    }

    public void ToggleAiEnabledFromSettings()
    {
        if (!_config.AiEnabled)
        {
            var assets = GetAiAssetsStatus();
            if (!assets.HasRuntime || !assets.HasModel)
            {
                ShowAppNotice("需要下载本地 AI 组件",
                    "尚未检测到完整的推理引擎 (llama.dll) 或中文小模型 (.gguf)。\n\n是否立即一键下载并自动启用？",
                    "立即下载", DownloadAiAssetsFromSettings, "取消");
                return;
            }
        }
        _config.AiEnabled = !_config.AiEnabled;
        SyncAiConfig();
        if (!_config.AiEnabled) _engine.DismissGhostText();
        SaveConfig();
        RefreshCandidateWindow();
        _settingsWindow.RedrawIfVisible();
    }

    public void ToggleAiSmartAssocFromSettings()
    {
        _config.AiSmartAssociationEnabled = !_config.AiSmartAssociationEnabled;
        SyncAiConfig();
        SaveConfig();
        _settingsWindow.RedrawIfVisible();
    }

    public void ToggleAiRerankFromSettings()
    {
        _config.AiContextRerankEnabled = !_config.AiContextRerankEnabled;
        SyncAiConfig();
        SaveConfig();
        _settingsWindow.RedrawIfVisible();
    }

    public void ToggleAiGhostFromSettings()
    {
        _config.AiGhostCompletionEnabled = !_config.AiGhostCompletionEnabled;
        SyncAiConfig();
        if (!_config.AiGhostCompletionEnabled) _engine.DismissGhostText();
        SaveConfig();
        RefreshCandidateWindow();
        _settingsWindow.RedrawIfVisible();
    }

    public void SetAiIdleUnloadMinutesFromSettings(int minutes)
    {
        _config.AiIdleUnloadMinutes = minutes;
        SyncAiConfig();
        SaveConfig();
        _settingsWindow.RedrawIfVisible();
    }

    public void UnloadAiModelNowFromSettings()
    {
        _aiService.UnloadNow();
        _engine.DismissGhostText();
        RefreshCandidateWindow();
        _settingsWindow.RedrawIfVisible();
    }

    public void ImportLocalAiModelFromSettings()
    {
        string? filePath = ShowOpenDialog("选择本地 GGUF 模型文件", "GGUF 量化模型 (*.gguf)\0*.gguf\0所有文件 (*.*)\0*.*\0\0", _aiDir);
        if (string.IsNullOrWhiteSpace(filePath)) return;

        var (ok, destName, err) = AiModelManager.ImportLocalModel(filePath, _aiDir);
        if (!ok || destName is null)
        {
            ShowAppNotice("导入模型失败", err ?? "未知错误", "知道了", isError: true);
            return;
        }

        _config.AiModelFileName = destName;
        var assets = GetAiAssetsStatus();
        if (assets.HasRuntime)
            _config.AiEnabled = true;
        SyncAiConfig();
        SaveConfig();
        _settingsWindow.RedrawIfVisible();

        string msg = assets.HasRuntime
            ? $"已成功导入模型：{destName}\n本地 AI 预测已自动开启！"
            : $"已导入模型：{destName}\n请再点击“一键下载”补齐轻量推理引擎 (llama.dll，~5 MB)。";
        ShowAppNotice("模型导入成功", msg, "知道了");
    }

    public void DownloadAiAssetsFromSettings()
    {
        if (_isDownloadingAi) return;
        _isDownloadingAi = true;
        _aiDownloadPercent = 0;
        _aiDownloadStatusText = "正在连接镜像服务器...";
        _settingsWindow.RedrawIfVisible();

        var ct = _shutdown.Token;
        _ = Task.Run(() =>
        {
            var (ok, err) = AiModelManager.DownloadRuntimeAndModelAsync(
                _aiDir, _config.AiModelFileName,
                (pct, msg) => PostToUi(() =>
                {
                    _aiDownloadPercent = pct;
                    _aiDownloadStatusText = msg;
                    _settingsWindow.RedrawIfVisible();
                }), ct).GetAwaiter().GetResult();

            PostToUi(() =>
            {
                _isDownloadingAi = false;
                _aiDownloadStatusText = null;
                if (ok)
                {
                    _config.AiEnabled = true;
                    SyncAiConfig();
                    SaveConfig();
                    _settingsWindow.RedrawIfVisible();
                    ShowAppNotice("AI 预测已就绪",
                        "llama.cpp 推理引擎与 Qwen2.5-0.5B 中文小模型已下载并自动启用！\n\n打字时将自动体验语境重排，停顿片刻按 Tab 可一键整句续写。",
                        "太好了");
                }
                else
                {
                    _settingsWindow.RedrawIfVisible();
                    ShowAppNotice("AI 组件下载失败", err ?? "下载未完成，请检查网络连接后重试。", "知道了", isError: true);
                }
            });
        });
    }

    public void Dispose()
    {
        _shutdown.Cancel();
        UninstallKeyboardHook();
        RemoveInputFocusHooks();
        RemoveTrayIcon();
        if (_hTrayIconCn != 0) DestroyIcon(_hTrayIconCn);
        if (_hTrayIconCnYx != 0) DestroyIcon(_hTrayIconCnYx);
        if (_hTrayIconEn != 0) DestroyIcon(_hTrayIconEn);
        if (_hTrayIconOff != 0) DestroyIcon(_hTrayIconOff);
        _aiService.Dispose();
        _settingsWindow.Dispose();
        _hudRenderer.Dispose();
        _candRenderer.Dispose();
        _lexicon.Dispose();
        _shutdown.Dispose();
    }
}
