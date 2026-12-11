using Android.Content;
using Android.Graphics;
using Android.Views;
using ShuangpinIme.Core.Models;
using AndroidPath = Android.Graphics.Path;

namespace ShuangpinIme.Android;

internal sealed class KeyboardCanvasView : View
{
    private static readonly string[][] Letters =
    [
        ["q", "w", "e", "r", "t", "y", "u", "i", "o", "p"],
        ["a", "s", "d", "f", "g", "h", "j", "k", "l"],
        ["⇧", "z", "x", "c", "v", "b", "n", "m", "⌫"],
        ["123", "中/英", "空格", "smart_punct", "↵"]
    ];
    private static readonly string[][] LettersWithSemicolon =
    [
        ["q", "w", "e", "r", "t", "y", "u", "i", "o", "p"],
        ["a", "s", "d", "f", "g", "h", "j", "k", "l", ";"],
        ["⇧", "z", "x", "c", "v", "b", "n", "m", "⌫"],
        ["123", "中/英", "空格", "smart_punct", "↵"]
    ];
    private static readonly string[][] Symbols =
    [
        ["1", "2", "3", "4", "5", "6", "7", "8", "9", "0"],
        ["@", "#", "¥", "%", "&", "-", "+", "(", ")"],
        [".", ",", "?", "!", "'", ":", "/", "*", "⌫"],
        ["123", "中/英", "空格", ",", "↵"]
    ];
    private static readonly int[][] Units =
    [
        [2, 2, 2, 2, 2, 2, 2, 2, 2, 2],
        [2, 2, 2, 2, 2, 2, 2, 2, 2],
        [3, 2, 2, 2, 2, 2, 2, 2, 3],
        [3, 3, 8, 2, 4]
    ];
    private static readonly int[][] UnitsWithSemicolon =
    [
        [2, 2, 2, 2, 2, 2, 2, 2, 2, 2],
        [2, 2, 2, 2, 2, 2, 2, 2, 2, 2],
        [3, 2, 2, 2, 2, 2, 2, 2, 3],
        [3, 3, 8, 2, 4]
    ];

    private const int MaxKeyCount = 34;
    private const int SlotsPerRow = 20;
    private const int ExpandedPageSize = 15;
    private const int NoKey = -1;
    private const int BackspaceRepeatInitialMs = 380;
    private const int BackspaceRepeatIntervalMs = 65;

    private readonly Action<string> _onKey;
    private readonly Action<int> _onCandidate;
    private readonly Action<int> _onEnginePage;
    private readonly Action _onHide;
    private readonly Action _onOpenSettings;
    private readonly float _density;
    private readonly int _barHeight;
    private readonly int _dragThreshold;
    private readonly Paint _fill = new(PaintFlags.AntiAlias);
    private readonly Paint _stroke = new(PaintFlags.AntiAlias)
    {
        StrokeCap = Paint.Cap.Round,
        StrokeJoin = Paint.Join.Round
    };
    private readonly Paint _keyText = new(PaintFlags.AntiAlias) { TextAlign = Paint.Align.Center };
    private readonly Paint _mediumText = new(PaintFlags.AntiAlias) { TextAlign = Paint.Align.Center };
    private readonly Paint _smallText = new(PaintFlags.AntiAlias) { TextAlign = Paint.Align.Center };
    private readonly RectF _clip = new();
    private readonly RectF _modePillRect = new();
    private readonly AndroidPath _iconPath = new();
    private readonly int[,] _keySlots = new int[4, SlotsPerRow];
    private readonly RectF[] _keyBounds = new RectF[MaxKeyCount];
    private readonly string[] _keys = new string[MaxKeyCount];
    private readonly string[] _upperKeys = new string[MaxKeyCount];
    private readonly string?[] _hints = new string?[MaxKeyCount];
    private readonly float[] _candidateEdges = new float[101];
    private readonly Java.Lang.Runnable _backspaceRepeater;

    private Bitmap? _barBitmap;
    private Bitmap? _bodyBitmap;
    private Canvas? _barCanvas;
    private Canvas? _bodyCanvas;
    private ImeViewState _state = new();
    private Palette _colors = Palette.Light;
    private string _enterLabel = "换行";
    private string _modeBadgeText = "小鹤·混输";
    private int _preferredBodyHeight;
    private float _bodyTopPad;
    private float _bodyBottomPad;
    private float _rowHeight;
    private float _candidateStart;
    private float _candidateEnd;
    private float _scroll;
    private float _downX;
    private float _downY;
    private float _downScroll;
    private int _pointer = NoKey;
    private int _pressedKey = NoKey;
    private int _keyCount = 33;
    private int _expandedPage;
    private bool _jumpToLastExpandedPage;
    private bool _showSemicolonKey;
    private ShuangpinScheme _scheme;
    private bool _composing;
    private bool _isChinese = true;
    private bool _asciiField;
    private bool _showHints;
    private bool _keyPopupEnabled = true;
    private bool _hapticEnabled = true;
    private bool _enterHighlighted;
    private bool _symbols;
    private bool _shift;
    private bool _expanded;
    private bool _dragging;
    private bool _backspaceRepeated;
    private bool _isDark;

    private bool HasSemicolonRow => !_symbols && _showSemicolonKey;

    public KeyboardCanvasView(Context context, ShuangpinScheme scheme, Action<string> onKey,
        Action<int> onCandidate, Action<int> onEnginePage, Action onHide, Action onOpenSettings) : base(context)
    {
        _scheme = scheme;
        _onKey = onKey;
        _onCandidate = onCandidate;
        _onEnginePage = onEnginePage;
        _onHide = onHide;
        _onOpenSettings = onOpenSettings;
        _density = Resources!.DisplayMetrics!.Density;
        _barHeight = (int)MathF.Round(Dp(46));
        _preferredBodyHeight = (int)MathF.Round(Dp(222));
        _bodyTopPad = Dp(5);
        _bodyBottomPad = Dp(8);
        _dragThreshold = ViewConfiguration.Get(context)!.ScaledTouchSlop;
        _stroke.SetStyle(Paint.Style.Stroke);

        Typeface? regular = Typeface.Create("sans-serif", TypefaceStyle.Normal);
        Typeface? medium = Typeface.Create("sans-serif-medium", TypefaceStyle.Normal);
        _keyText.SetTypeface(regular);
        _smallText.SetTypeface(regular);
        _mediumText.SetTypeface(medium ?? regular);

        for (int i = 0; i < MaxKeyCount; i++)
            _keyBounds[i] = new RectF();

        UpdateSchemeHints(scheme);

        _backspaceRepeater = new Java.Lang.Runnable(() =>
        {
            if (_pressedKey != NoKey && _pressedKey < _keyCount && _keys[_pressedKey] == "⌫")
            {
                _backspaceRepeated = true;
                Haptic();
                _onKey("⌫");
                PostDelayed(_backspaceRepeater!, BackspaceRepeatIntervalMs);
            }
        });
    }

    public void UpdateSchemeHints(ShuangpinScheme scheme)
    {
        _scheme = scheme;
        _showSemicolonKey = scheme.ShowSemicolonKey;
        RebuildKeyGeometry();
        FillKeys();
        RenderBody();
        Invalidate();
    }

    public void ResetLayout(bool symbols)
    {
        _symbols = symbols;
        _shift = _expanded = false;
        CancelTouch();
        RebuildKeyGeometry();
        FillKeys();
        RenderBody();
        RenderBar();
        Invalidate();
    }

    public void SetState(ImeViewState state, bool composing, bool chinese, bool asciiField, bool showHints,
        bool keyPopupEnabled, bool hapticEnabled, bool dark, float bodyHeightDp, string modeBadgeText,
        string enterLabel, bool enterHighlighted)
    {
        int desiredBodyHeight = (int)MathF.Round(Dp(bodyHeightDp));
        bool heightChanged = _preferredBodyHeight != desiredBodyHeight;
        if (heightChanged)
        {
            _preferredBodyHeight = desiredBodyHeight;
            RequestLayout();
        }

        Palette colors = dark ? Palette.Dark : Palette.Light;
        bool languageChanged = _isChinese != chinese || _asciiField != asciiField;
        bool bodyChanged = languageChanged || _showHints != showHints || _colors != colors ||
            _enterLabel != enterLabel || _enterHighlighted != enterHighlighted ||
            showHints && _state.InputMode != state.InputMode;
        if (_state.RawInput != state.RawInput || _state.IsAssociationMode != state.IsAssociationMode ||
            _state.PageIndex != state.PageIndex)
            _scroll = 0;
        if (_expanded)
        {
            if (!composing || state.Candidates.Count == 0)
            {
                _expanded = false;
                _expandedPage = 0;
                _jumpToLastExpandedPage = false;
            }
            else if (_state.RawInput != state.RawInput)
            {
                _expandedPage = 0;
                _jumpToLastExpandedPage = false;
            }
            else if (_state.PageIndex != state.PageIndex)
            {
                int totalSubPages = Math.Max(1, (state.Candidates.Count + ExpandedPageSize - 1) / ExpandedPageSize);
                _expandedPage = _jumpToLastExpandedPage ? totalSubPages - 1 : 0;
                _jumpToLastExpandedPage = false;
            }
            bodyChanged = true;
        }

        _state = state;
        _composing = composing;
        _isChinese = chinese;
        _asciiField = asciiField;
        _showHints = showHints;
        _keyPopupEnabled = keyPopupEnabled;
        _hapticEnabled = hapticEnabled;
        _isDark = dark;
        _colors = colors;
        _modeBadgeText = modeBadgeText;
        _enterLabel = enterLabel;
        _enterHighlighted = enterHighlighted;
        RenderBar();
        if (bodyChanged) RenderBody();
        Invalidate();
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        SetMeasuredDimension(MeasureSpec.GetSize(widthMeasureSpec),
            ResolveSize(_barHeight + _preferredBodyHeight, heightMeasureSpec));
    }

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        ReleaseLayers();
        if (w <= Dp(80) || h <= _barHeight) return;

        int bodyHeight = h - _barHeight;
        _barBitmap = Bitmap.CreateBitmap(w, _barHeight, Bitmap.Config.Argb8888!);
        _bodyBitmap = Bitmap.CreateBitmap(w, bodyHeight, Bitmap.Config.Argb8888!);
        _barCanvas = new Canvas(_barBitmap);
        _bodyCanvas = new Canvas(_bodyBitmap);

        RebuildKeyGeometry();
        FillKeys();
        RenderBody();
        RenderBar();
    }

    private void RebuildKeyGeometry()
    {
        if (Width <= Dp(80) || Height <= _barHeight) return;

        int bodyHeight = Height - _barHeight;
        float usableWidth = Width - Dp(6);
        float startX = Dp(3);
        _rowHeight = (bodyHeight - _bodyTopPad - _bodyBottomPad) / 4f;
        float unitWidth = usableWidth / SlotsPerRow;
        int[][] activeUnits = HasSemicolonRow ? UnitsWithSemicolon : Units;

        for (int row = 0, index = 0; row < activeUnits.Length; row++)
        {
            for (int slot = 0; slot < SlotsPerRow; slot++) _keySlots[row, slot] = NoKey;
            int column = row == 1 && !HasSemicolonRow ? 1 : 0;
            foreach (int units in activeUnits[row])
            {
                _keyBounds[index].Set(
                    startX + column * unitWidth,
                    _bodyTopPad + row * _rowHeight,
                    startX + (column + units) * unitWidth,
                    _bodyTopPad + (row + 1) * _rowHeight);
                for (int slot = column; slot < column + units; slot++) _keySlots[row, slot] = index;
                column += units;
                index++;
            }
        }
    }

    protected override void OnDraw(Canvas canvas)
    {
        if (_barBitmap is not null) canvas.DrawBitmap(_barBitmap, 0, 0, null);
        if (_bodyBitmap is not null) canvas.DrawBitmap(_bodyBitmap, 0, _barHeight, null);

        if (_pressedKey != NoKey && !_expanded)
        {
            DrawPressedFeedback(canvas, _pressedKey);
        }
    }

    private void DrawPressedFeedback(Canvas canvas, int index)
    {
        string key = _keys[index];
        GetKeyVisualRect(index, out float left, out float top, out float right, out float bottom);
        top += _barHeight;
        bottom += _barHeight;
        float radius = Dp(5.5f);

        bool isModifier = IsModifierKey(key);
        bool isSpace = key == "空格";

        if (isModifier || isSpace || !_keyPopupEnabled)
        {
            _fill.Color = isModifier
                ? (key == "↵" && _enterHighlighted ? _colors.AccentPressed : _colors.ModifierPressed)
                : _colors.KeyPressed;
            canvas.DrawRoundRect(left, top, right, bottom, radius, radius, _fill);
            DrawKeyContent(canvas, index, left, top, right, bottom, pressed: true);
            return;
        }

        // Authentic iOS Key Pop-up Preview Bubble
        float keyW = right - left;
        float keyH = bottom - top;
        float popW = Math.Max(keyW + Dp(14), Dp(46));
        float popH = keyH + Dp(10);
        float centerX = (left + right) / 2f;
        float popLeft = Math.Clamp(centerX - popW / 2f, Dp(3), Width - popW - Dp(3));
        float popRight = popLeft + popW;
        float popBottom = top - Dp(5);
        float popTop = Math.Max(Dp(2), popBottom - popH);
        float popRadius = Dp(9);

        // Subtle darkened key base
        _fill.Color = _colors.KeyPressed;
        canvas.DrawRoundRect(left, top, right, bottom, radius, radius, _fill);

        // Soft shadow behind pop-up
        _fill.Color = _isDark ? Color.Argb(110, 0, 0, 0) : Color.Argb(42, 0, 0, 0);
        canvas.DrawRoundRect(popLeft - Dp(1), popTop + Dp(2), popRight + Dp(1), popBottom + Dp(3.5f),
            popRadius, popRadius, _fill);

        // Pop-up bubble body
        _fill.Color = _colors.PopupFill;
        canvas.DrawRoundRect(popLeft, popTop, popRight, popBottom, popRadius, popRadius, _fill);

        // Hairline outline on light mode
        if (!_isDark)
        {
            _stroke.Color = Color.Argb(45, 0, 0, 0);
            _stroke.StrokeWidth = Dp(0.6f);
            canvas.DrawRoundRect(popLeft, popTop, popRight, popBottom, popRadius, popRadius, _stroke);
        }

        string label = ResolveKeyLabel(index, key);
        DrawLabel(canvas, label, popLeft, popTop, popRight, popBottom, 28, _colors.Text, medium: false);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            RemoveCallbacks(_backspaceRepeater);
            ReleaseLayers();
            _fill.Dispose();
            _stroke.Dispose();
            _keyText.Dispose();
            _mediumText.Dispose();
            _smallText.Dispose();
            _clip.Dispose();
            _modePillRect.Dispose();
            _iconPath.Dispose();
            _backspaceRepeater.Dispose();
            foreach (RectF key in _keyBounds) key.Dispose();
        }
        base.Dispose(disposing);
    }

    private void ReleaseLayers()
    {
        _barCanvas?.Dispose();
        _bodyCanvas?.Dispose();
        _barBitmap?.Dispose();
        _bodyBitmap?.Dispose();
        _barCanvas = _bodyCanvas = null;
        _barBitmap = _bodyBitmap = null;
    }

    private void FillKeys()
    {
        string[][] layout = _symbols ? Symbols : (HasSemicolonRow ? LettersWithSemicolon : Letters);
        int index = 0;
        foreach (string[] row in layout)
        {
            foreach (string key in row)
            {
                _keys[index] = key;
                _upperKeys[index] = key.Length == 1 && char.IsAsciiLetterLower(key[0])
                    ? key.ToUpperInvariant()
                    : key;
                KeyMapping? mapping = !_symbols ? _scheme.GetKey(key) : null;
                _hints[index] = mapping is not null && mapping.Finals.Length > 0
                    ? string.Join("/", mapping.Finals)
                    : null;
                index++;
            }
        }
        _keyCount = index;
    }

    private bool IsModifierKey(string key) =>
        key is "⇧" or "⌫" or "123" or "中/英" or "↵";

    private void GetKeyVisualRect(int index, out float left, out float top, out float right, out float bottom)
    {
        RectF bounds = _keyBounds[index];
        float padX = Dp(3f);
        float padY = Dp(5f);
        left = bounds.Left + padX;
        right = bounds.Right - padX;
        top = bounds.Top + padY;
        bottom = bounds.Bottom - padY;

        // Extra iOS breathing gap beside Shift and Backspace
        int shiftIndex = HasSemicolonRow ? 20 : 19;
        int backspaceIndex = HasSemicolonRow ? 28 : 27;
        if (index == shiftIndex) right -= Dp(2.5f);
        else if (index == backspaceIndex) left += Dp(2.5f);
    }

    private string ResolveKeyLabel(int index, string key) => key switch
    {
        "↵" => _enterLabel,
        "123" when _symbols => "ABC",
        "空格" => _isChinese ? "空格" : "space",
        "smart_punct" => _isChinese ? "，" : ".",
        _ => !_symbols && _shift ? _upperKeys[index] : key
    };

    private void RenderBody()
    {
        if (_bodyCanvas is not { } canvas) return;
        canvas.DrawColor(_colors.Background);
        if (_expanded)
        {
            RenderExpanded(canvas);
            return;
        }

        float radius = Dp(5.5f);
        float shadowOffset = Dp(1.1f);

        for (int i = 0; i < _keyCount; i++)
        {
            string key = _keys[i];
            GetKeyVisualRect(i, out float left, out float top, out float right, out float bottom);

            bool action = key == "↵" && _enterHighlighted;
            bool isModifier = IsModifierKey(key);
            bool shiftActive = key == "⇧" && _shift && !_symbols;

            // 1dp iOS physical bottom drop shadow
            _fill.Color = action ? _colors.AccentShadow
                : isModifier && !shiftActive ? _colors.ModifierShadow
                : _colors.KeyShadow;
            canvas.DrawRoundRect(left, top + shadowOffset, right, bottom + shadowOffset, radius, radius, _fill);

            // Key face
            _fill.Color = action ? _colors.Accent
                : shiftActive ? _colors.Key
                : isModifier ? _colors.Modifier
                : _colors.Key;
            canvas.DrawRoundRect(left, top, right, bottom, radius, radius, _fill);

            DrawKeyContent(canvas, i, left, top, right, bottom, pressed: false);
        }
    }

    private void DrawKeyContent(Canvas canvas, int index, float left, float top, float right, float bottom, bool pressed)
    {
        string key = _keys[index];
        bool action = key == "↵" && _enterHighlighted;
        Color fg = action ? Color.White
            : key == "中/英" && _asciiField ? _colors.Muted
            : _colors.Text;

        if (key == "⇧" && !_symbols)
        {
            DrawShiftIcon(canvas, (left + right) / 2f, (top + bottom) / 2f, fg, filled: _shift);
            return;
        }

        if (key == "⌫")
        {
            DrawBackspaceIcon(canvas, (left + right) / 2f, (top + bottom) / 2f, fg);
            return;
        }

        if (key == "中/英")
        {
            DrawLangToggleLabel(canvas, left, top, right, bottom);
            return;
        }

        bool showHint = !_symbols && _isChinese && _showHints && _state.InputMode != InputMode.QuanpinOnly &&
            _hints[index] is not null;
        string label = ResolveKeyLabel(index, key);
        bool singleChar = label.Length == 1;
        float fontSize = singleChar ? (_shift && !_symbols ? 20f : 22f) : (key == "123" ? 15f : 15f);
        bool useMedium = action || key is "123" or "↵";

        DrawLabel(canvas, label, left + Dp(1), top, right - Dp(1),
            showHint ? bottom - Dp(11) : bottom, fontSize, fg, medium: useMedium);

        if (showHint)
        {
            DrawLabel(canvas, _hints[index]!, left + Dp(1), bottom - Dp(14), right - Dp(1), bottom - Dp(1.5f),
                8.5f, _colors.Muted, medium: false);
        }
    }

    private void DrawLangToggleLabel(Canvas canvas, float left, float top, float right, float bottom)
    {
        float cx = (left + right) / 2f;
        float cy = (top + bottom) / 2f;
        Color primary = _asciiField ? _colors.Muted : _colors.Text;
        Color secondary = _colors.Muted;

        if (_isChinese)
        {
            DrawCenteredTextAt(canvas, "中", cx - Dp(7.5f), cy, 15.5f, primary, medium: true);
            DrawCenteredTextAt(canvas, "/英", cx + Dp(8f), cy + Dp(0.5f), 11.5f, secondary, medium: false);
        }
        else
        {
            DrawCenteredTextAt(canvas, "En", cx - Dp(6.5f), cy, 14.5f, primary, medium: true);
            DrawCenteredTextAt(canvas, "/中", cx + Dp(9f), cy + Dp(0.5f), 11f, secondary, medium: false);
        }
    }

    private int CandidateCount => _composing ? _state.Candidates.Count :
        _state.IsAssociationMode ? Math.Min(8, _state.Candidates.Count) : 0;

    private void RenderBar()
    {
        if (_barCanvas is not { } canvas) return;
        canvas.DrawColor(_colors.Bar);

        // Top subtle hairline border separating keyboard from host app
        _fill.Color = _colors.TopHairline;
        canvas.DrawRect(0, 0, Width, Math.Max(1f, Dp(0.5f)), _fill);

        int count = CandidateCount;
        if (!_composing && count == 0)
        {
            RenderIdleToolbar(canvas);
            return;
        }

        // Bottom hairline when showing candidates
        _fill.Color = _colors.Divider;
        canvas.DrawRect(0, _barHeight - Math.Max(1f, Dp(0.5f)), Width, _barHeight, _fill);

        float btnW = Dp(42);
        _candidateStart = _composing ? Math.Min(Dp(108), Width * 0.28f) : Dp(6);
        _candidateEnd = Width - (_composing ? 2 * btnW : btnW);

        if (_composing)
        {
            // Pinyin preedit on left with clean pill highlight
            DrawLabel(canvas, _state.PreeditDisplay, Dp(8), 0, _candidateStart - Dp(6), _barHeight,
                13.5f, _colors.Accent, medium: true, alignEnd: true);

            // Vertical divider after preedit
            _fill.Color = _colors.Divider;
            canvas.DrawRect(_candidateStart - Dp(1), Dp(11), _candidateStart, _barHeight - Dp(11), _fill);

            // Expand / collapse chevron
            DrawChevronIcon(canvas, _candidateEnd + btnW / 2f, _barHeight / 2f, _colors.ToolIcon, up: _expanded);

            // Vertical divider between expand and hide
            canvas.DrawRect(Width - btnW, Dp(12), Width - btnW + Dp(0.6f), _barHeight - Dp(12), _fill);

            // Dismiss keyboard chevron
            DrawHideKeyboardIcon(canvas, Width - btnW / 2f, _barHeight / 2f, _colors.ToolIcon);
        }
        else
        {
            DrawHideKeyboardIcon(canvas, Width - btnW / 2f, _barHeight / 2f, _colors.ToolIcon);
        }

        _candidateEdges[0] = 0;
        for (int i = 0; i < count; i++)
        {
            string txt = _state.Candidates[i].Text;
            _keyText.TextSize = Dp(17.5f);
            float measured = _keyText.MeasureText(txt);
            _candidateEdges[i + 1] = _candidateEdges[i] + Math.Max(Dp(48), measured + Dp(26));
        }
        _scroll = Math.Clamp(_scroll, 0, MaxScroll);

        int clip = canvas.Save();
        canvas.ClipRect(_candidateStart, 0, _candidateEnd, _barHeight);
        for (int i = 0; i < count; i++)
        {
            float left = _candidateStart + _candidateEdges[i] - _scroll;
            float right = _candidateStart + _candidateEdges[i + 1] - _scroll;
            if (right <= _candidateStart) continue;
            if (left >= _candidateEnd) break;

            bool isFirstComposing = _composing && i == 0;
            if (isFirstComposing)
            {
                _fill.Color = _colors.SelectedChip;
                canvas.DrawRoundRect(left + Dp(3), Dp(7), right - Dp(3), _barHeight - Dp(7),
                    Dp(7), Dp(7), _fill);
            }

            DrawLabel(canvas, _state.Candidates[i].Text, left, 0, right, _barHeight,
                isFirstComposing ? 17.5f : 17f,
                isFirstComposing ? _colors.Accent : _colors.Text,
                medium: isFirstComposing);

            // iOS-style subtle vertical hairline between candidates
            if (i + 1 < count)
            {
                _fill.Color = _colors.Divider;
                canvas.DrawRect(right - Dp(0.5f), Dp(12), right, _barHeight - Dp(12), _fill);
            }
        }
        canvas.RestoreToCount(clip);
    }

    private void RenderIdleToolbar(Canvas canvas)
    {
        float cy = _barHeight / 2f;
        float btnW = Dp(44);

        // Left: Settings Gear Icon (opens standalone SettingsActivity)
        DrawGearIcon(canvas, btnW / 2f + Dp(4), cy, _colors.ToolIcon);

        // Next to gear: Subtle iOS mode pill (tapping cycles 混输/双拼/全拼)
        _mediumText.TextSize = Dp(12.5f);
        float pillTextW = _mediumText.MeasureText(_modeBadgeText);
        float pillLeft = btnW + Dp(8);
        float pillRight = pillLeft + pillTextW + Dp(20);
        float pillTop = Dp(9);
        float pillBottom = _barHeight - Dp(9);
        _modePillRect.Set(pillLeft, pillTop, pillRight, pillBottom);

        _fill.Color = _colors.SelectedChip;
        canvas.DrawRoundRect(_modePillRect, Dp(14), Dp(14), _fill);
        DrawLabel(canvas, _modeBadgeText, pillLeft, pillTop, pillRight, pillBottom, 12.5f, _colors.Text, medium: true);

        // Right 3 icons: Hints toggle, Theme toggle, Hide keyboard
        float hideCx = Width - btnW / 2f - Dp(2);
        float themeCx = hideCx - btnW;
        float hintCx = themeCx - btnW;

        DrawHintIcon(canvas, hintCx, cy, _showHints ? _colors.Accent : _colors.ToolIcon, active: _showHints);
        DrawThemeIcon(canvas, themeCx, cy, _colors.ToolIcon, dark: _isDark);
        DrawHideKeyboardIcon(canvas, hideCx, cy, _colors.ToolIcon);
    }

    private float MaxScroll => Math.Max(0, _candidateEdges[CandidateCount] - (_candidateEnd - _candidateStart));

    private void RenderExpanded(Canvas canvas)
    {
        float columnWidth = Width / 5f;
        float gridHeight = _bodyCanvas!.Height;
        float rowH = gridHeight / 4f;
        int offset = _expandedPage * ExpandedPageSize;
        int count = Math.Min(ExpandedPageSize, CandidateCount - offset);

        // Subtle iOS hairline grid
        _fill.Color = _colors.Divider;
        for (int r = 1; r <= 3; r++)
            canvas.DrawRect(0, r * rowH, Width, r * rowH + Dp(0.5f), _fill);
        for (int c = 1; c < 5; c++)
            canvas.DrawRect(c * columnWidth, 0, c * columnWidth + Dp(0.5f), 3 * rowH, _fill);

        for (int i = 0; i < count; i++)
        {
            float left = i % 5 * columnWidth;
            float top = i / 5 * rowH;
            bool isFirst = offset + i == 0;
            DrawLabel(canvas, _state.Candidates[offset + i].Text, left + Dp(4), top,
                left + columnWidth - Dp(4), top + rowH, 16.5f,
                isFirst ? _colors.Accent : _colors.Text, medium: isFirst);
        }

        // Bottom paging bar
        float bottomTop = 3 * rowH;
        float third = Width / 3f;
        bool hasPrev = _expandedPage > 0 || _state.PageIndex > 0;
        DrawLabel(canvas, "上一页", 0, bottomTop, third, gridHeight,
            14.5f, hasPrev ? _colors.Accent : _colors.Muted, medium: hasPrev);
        int totalPages = Math.Max(1, (CandidateCount + ExpandedPageSize - 1) / ExpandedPageSize);
        bool hasNextEnginePage = _state.PageIndex + 1 < _state.TotalPages;
        string pageText = _state.TotalPages > 1
            ? $"第{_state.PageIndex + 1}页 · {_expandedPage + 1}/{totalPages}"
            : $"{_expandedPage + 1} / {totalPages}";
        DrawLabel(canvas, pageText, third, bottomTop, 2 * third, gridHeight,
            13f, _colors.Muted, medium: false);
        bool hasNext = offset + count < CandidateCount || hasNextEnginePage;
        DrawLabel(canvas, "下一页", 2 * third, bottomTop, Width, gridHeight,
            14.5f, hasNext ? _colors.Accent : _colors.Muted, medium: hasNext);
    }

    // --- SF Symbols style Vector Icons ---

    private void DrawShiftIcon(Canvas canvas, float cx, float cy, Color color, bool filled)
    {
        float s = Dp(8.5f);
        _iconPath.Reset();
        _iconPath.MoveTo(cx, cy - s * 1.05f);
        _iconPath.LineTo(cx + s * 1.05f, cy + s * 0.1f);
        _iconPath.LineTo(cx + s * 0.48f, cy + s * 0.1f);
        _iconPath.LineTo(cx + s * 0.48f, cy + s * 0.9f);
        _iconPath.LineTo(cx - s * 0.48f, cy + s * 0.9f);
        _iconPath.LineTo(cx - s * 0.48f, cy + s * 0.1f);
        _iconPath.LineTo(cx - s * 1.05f, cy + s * 0.1f);
        _iconPath.Close();

        if (filled)
        {
            _fill.Color = color;
            canvas.DrawPath(_iconPath, _fill);
        }
        else
        {
            _stroke.Color = color;
            _stroke.StrokeWidth = Dp(1.65f);
            canvas.DrawPath(_iconPath, _stroke);
        }
    }

    private void DrawBackspaceIcon(Canvas canvas, float cx, float cy, Color color)
    {
        float w = Dp(11.5f);
        float h = Dp(7.5f);
        _iconPath.Reset();
        _iconPath.MoveTo(cx - w, cy);
        _iconPath.LineTo(cx - w * 0.42f, cy - h);
        _iconPath.LineTo(cx + w * 0.92f, cy - h);
        _iconPath.LineTo(cx + w * 0.92f, cy + h);
        _iconPath.LineTo(cx - w * 0.42f, cy + h);
        _iconPath.Close();

        _stroke.Color = color;
        _stroke.StrokeWidth = Dp(1.6f);
        canvas.DrawPath(_iconPath, _stroke);

        float xOff = Dp(2.2f);
        float r = Dp(3.2f);
        canvas.DrawLine(cx + xOff - r, cy - r, cx + xOff + r, cy + r, _stroke);
        canvas.DrawLine(cx + xOff + r, cy - r, cx + xOff - r, cy + r, _stroke);
    }

    private void DrawGearIcon(Canvas canvas, float cx, float cy, Color color)
    {
        _stroke.Color = color;
        _stroke.StrokeWidth = Dp(1.7f);
        float innerR = Dp(3.2f);
        float outerR = Dp(7.2f);
        canvas.DrawCircle(cx, cy, innerR, _stroke);
        canvas.DrawCircle(cx, cy, outerR * 0.86f, _stroke);

        for (int i = 0; i < 8; i++)
        {
            double angle = i * Math.PI / 4.0;
            float cos = (float)Math.Cos(angle);
            float sin = (float)Math.Sin(angle);
            canvas.DrawLine(
                cx + cos * (outerR * 0.85f),
                cy + sin * (outerR * 0.85f),
                cx + cos * (outerR * 1.18f),
                cy + sin * (outerR * 1.18f),
                _stroke);
        }
    }

    private void DrawHintIcon(Canvas canvas, float cx, float cy, Color color, bool active)
    {
        float r = Dp(9.5f);
        float radius = Dp(4.5f);
        if (active)
        {
            _fill.Color = Color.Argb(30, color.R, color.G, color.B);
            canvas.DrawRoundRect(cx - r, cy - r, cx + r, cy + r, radius, radius, _fill);
        }
        _stroke.Color = color;
        _stroke.StrokeWidth = Dp(1.4f);
        canvas.DrawRoundRect(cx - r, cy - r, cx + r, cy + r, radius, radius, _stroke);
        DrawCenteredTextAt(canvas, "拼", cx, cy, 10.5f, color, medium: active);
    }

    private void DrawThemeIcon(Canvas canvas, float cx, float cy, Color color, bool dark)
    {
        _stroke.Color = color;
        _stroke.StrokeWidth = Dp(1.6f);
        if (dark)
        {
            // Sun icon (tap to switch to light)
            float r = Dp(4.2f);
            canvas.DrawCircle(cx, cy, r, _stroke);
            for (int i = 0; i < 8; i++)
            {
                double a = i * Math.PI / 4.0;
                float cos = (float)Math.Cos(a);
                float sin = (float)Math.Sin(a);
                canvas.DrawLine(cx + cos * Dp(6.8f), cy + sin * Dp(6.8f),
                    cx + cos * Dp(8.8f), cy + sin * Dp(8.8f), _stroke);
            }
        }
        else
        {
            // Crescent moon icon (tap to switch to dark)
            float r = Dp(7.2f);
            _fill.Color = color;
            canvas.DrawCircle(cx, cy, r, _fill);
            _fill.Color = _colors.Bar;
            canvas.DrawCircle(cx + Dp(3.8f), cy - Dp(2.4f), r * 0.86f, _fill);
        }
    }

    private void DrawChevronIcon(Canvas canvas, float cx, float cy, Color color, bool up)
    {
        float w = Dp(6f);
        float h = Dp(3.2f);
        _stroke.Color = color;
        _stroke.StrokeWidth = Dp(1.8f);
        if (up)
        {
            canvas.DrawLine(cx - w, cy + h, cx, cy - h, _stroke);
            canvas.DrawLine(cx, cy - h, cx + w, cy + h, _stroke);
        }
        else
        {
            canvas.DrawLine(cx - w, cy - h, cx, cy + h, _stroke);
            canvas.DrawLine(cx, cy + h, cx + w, cy - h, _stroke);
        }
    }

    private void DrawHideKeyboardIcon(Canvas canvas, float cx, float cy, Color color)
    {
        // Mini keyboard outline + downward chevron
        float kw = Dp(9f);
        float kh = Dp(5.5f);
        float top = cy - Dp(6.5f);
        _stroke.Color = color;
        _stroke.StrokeWidth = Dp(1.45f);
        canvas.DrawRoundRect(cx - kw, top, cx + kw, top + kh * 1.85f, Dp(2.2f), Dp(2.2f), _stroke);

        // Mini dots inside keyboard icon
        _fill.Color = color;
        float dotY = top + kh * 0.7f;
        canvas.DrawCircle(cx - Dp(4.2f), dotY, Dp(0.95f), _fill);
        canvas.DrawCircle(cx, dotY, Dp(0.95f), _fill);
        canvas.DrawCircle(cx + Dp(4.2f), dotY, Dp(0.95f), _fill);
        canvas.DrawRect(cx - Dp(4.2f), top + kh * 1.25f, cx + Dp(4.2f), top + kh * 1.48f, _fill);

        // Down arrow underneath
        float ay = top + kh * 1.85f + Dp(3.6f);
        _stroke.StrokeWidth = Dp(1.5f);
        canvas.DrawLine(cx - Dp(3.5f), ay - Dp(1.4f), cx, ay + Dp(1.8f), _stroke);
        canvas.DrawLine(cx, ay + Dp(1.8f), cx + Dp(3.5f), ay - Dp(1.4f), _stroke);
    }

    private void DrawCenteredTextAt(Canvas canvas, string value, float cx, float cy, float sp, Color color, bool medium)
    {
        Paint paint = medium ? _mediumText : (sp <= 12f ? _smallText : _keyText);
        paint.Color = color;
        paint.TextSize = Dp(sp);
        float baseline = cy - (paint.Ascent() + paint.Descent()) / 2f;
        canvas.DrawText(value, cx, baseline, paint);
    }

    private void DrawLabel(Canvas canvas, string value, float left, float top, float right, float bottom,
        float sp, Color color, bool medium = false, bool alignEnd = false)
    {
        Paint paint = medium ? _mediumText : (sp <= 13 ? _smallText : _keyText);
        paint.Color = color;
        paint.TextSize = Dp(sp);
        float baseline = (top + bottom - paint.Ascent() - paint.Descent()) / 2;
        float center = (left + right) / 2;
        if (alignEnd)
        {
            float width = paint.MeasureText(value);
            center = Math.Min(center, right - width / 2);
        }
        int save = canvas.Save();
        _clip.Set(left, top, right, bottom);
        canvas.ClipRect(_clip);
        canvas.DrawText(value, center, baseline, paint);
        canvas.RestoreToCount(save);
    }

    public override bool OnTouchEvent(MotionEvent? touch)
    {
        if (touch is null || _bodyCanvas is null) return false;

        switch (touch.ActionMasked)
        {
            case MotionEventActions.Down:
                _pointer = touch.GetPointerId(0);
                _downX = touch.GetX();
                _downY = touch.GetY();
                _downScroll = _scroll;
                _dragging = false;
                _backspaceRepeated = false;
                if (!_expanded)
                {
                    int key = KeyAt(_downX, _downY);
                    SetPressedKey(key);
                    if (key != NoKey && _keys[key] == "⌫")
                    {
                        RemoveCallbacks(_backspaceRepeater);
                        PostDelayed(_backspaceRepeater, BackspaceRepeatInitialMs);
                    }
                }
                return true;
            case MotionEventActions.PointerUp:
                if (touch.GetPointerId(touch.ActionIndex) == _pointer) CancelTouch();
                return true;
            case MotionEventActions.Cancel:
                CancelTouch();
                return true;
        }

        int pointerIndex = touch.FindPointerIndex(_pointer);
        if (pointerIndex < 0) return true;
        float x = touch.GetX(pointerIndex);
        float y = touch.GetY(pointerIndex);
        if (touch.ActionMasked == MotionEventActions.Move)
        {
            if (CandidateCount > 0 && _downY < _barHeight &&
                _downX >= _candidateStart && _downX < _candidateEnd)
            {
                float delta = _downX - x;
                _dragging |= Math.Abs(delta) > _dragThreshold;
                if (_dragging)
                {
                    float scroll = Math.Clamp(_downScroll + delta, 0, MaxScroll);
                    if (scroll != _scroll)
                    {
                        _scroll = scroll;
                        RenderBar();
                        Invalidate();
                    }
                }
            }
            else if (_pressedKey != NoKey && KeyAt(x, y) != _pressedKey)
            {
                RemoveCallbacks(_backspaceRepeater);
                SetPressedKey(NoKey);
            }
        }
        else if (touch.ActionMasked == MotionEventActions.Up)
        {
            RemoveCallbacks(_backspaceRepeater);
            if (!_dragging)
            {
                if (_downY < _barHeight && y is >= 0 && y < _barHeight && x >= 0 && x < Width &&
                    Math.Abs(x - _downX) <= _dragThreshold)
                    TapBar(x);
                else if (_downY >= _barHeight && _expanded && x >= 0 && x < Width &&
                    y >= _barHeight && y < Height)
                    TapExpanded(x, y - _barHeight);
                else if (_pressedKey != NoKey && KeyAt(x, y) == _pressedKey)
                {
                    if (!(_keys[_pressedKey] == "⌫" && _backspaceRepeated))
                        TapKey(_pressedKey);
                }
            }
            CancelTouch();
        }
        return true;
    }

    private void TapBar(float x)
    {
        if (!_composing && CandidateCount == 0)
        {
            float btnW = Dp(44);
            if (x < btnW + Dp(6))
            {
                Haptic();
                _onOpenSettings();
                return;
            }
            if (x >= _modePillRect.Left - Dp(4) && x <= _modePillRect.Right + Dp(4))
            {
                Haptic();
                _onKey("切换模式");
                return;
            }
            float hideLeft = Width - btnW - Dp(2);
            float themeLeft = hideLeft - btnW;
            float hintLeft = themeLeft - btnW;
            if (x >= hideLeft)
            {
                Haptic();
                _onHide();
            }
            else if (x >= themeLeft)
            {
                Haptic();
                _onKey("主题");
            }
            else if (x >= hintLeft)
            {
                Haptic();
                _onKey("提示");
            }
            return;
        }

        float actionBtn = Dp(42);
        if (_composing && x >= _candidateEnd)
        {
            Haptic();
            if (x >= Width - actionBtn)
                _onHide();
            else if (CandidateCount > 0)
            {
                _expanded = !_expanded;
                _expandedPage = 0;
                RenderBody();
                RenderBar();
                Invalidate();
            }
            return;
        }
        if (!_composing && x >= Width - actionBtn)
        {
            Haptic();
            _onHide();
            return;
        }

        if (x < _candidateStart || x >= _candidateEnd) return;
        float position = x - _candidateStart + _scroll;
        for (int i = 0; i < CandidateCount; i++)
        {
            if (position >= _candidateEdges[i + 1]) continue;
            Haptic();
            _onCandidate(i);
            return;
        }
    }

    private void TapExpanded(float x, float y)
    {
        float gridHeight = _bodyCanvas!.Height;
        float rowH = gridHeight / 4f;
        int row = Math.Min(3, (int)(y / rowH));
        if (row == 3)
        {
            if (x < Width / 3f)
            {
                if (_expandedPage > 0)
                {
                    _expandedPage--;
                    Haptic();
                    RenderBody();
                    Invalidate();
                }
                else if (_state.PageIndex > 0)
                {
                    _jumpToLastExpandedPage = true;
                    Haptic();
                    _onEnginePage(-1);
                }
            }
            else if (x > Width * 2f / 3f)
            {
                if ((_expandedPage + 1) * ExpandedPageSize < CandidateCount)
                {
                    _expandedPage++;
                    Haptic();
                    RenderBody();
                    Invalidate();
                }
                else if (_state.PageIndex + 1 < _state.TotalPages)
                {
                    _jumpToLastExpandedPage = false;
                    Haptic();
                    _onEnginePage(1);
                }
            }
            return;
        }
        int column = Math.Min(4, (int)(x * 5 / Width));
        int index = _expandedPage * ExpandedPageSize + row * 5 + column;
        if (index >= CandidateCount) return;
        Haptic();
        _onCandidate(index);
    }

    private void TapKey(int index)
    {
        Haptic();
        string key = _keys[index];
        if (key == "123")
        {
            _symbols = !_symbols;
            _shift = false;
            RebuildKeyGeometry();
            FillKeys();
            RenderBody();
            Invalidate();
        }
        else if (key == "⇧")
        {
            _shift = !_shift;
            RenderBody();
            Invalidate();
        }
        else
        {
            _onKey(_shift && char.IsAsciiLetterLower(key[0]) ? _upperKeys[index] : key);
            if (_shift)
            {
                _shift = false;
                RenderBody();
                Invalidate();
            }
        }
    }

    private int KeyAt(float x, float y)
    {
        if (x < 0 || x >= Width || y < _barHeight + _bodyTopPad || y >= Height - _bodyBottomPad) return NoKey;
        float usableWidth = Width - Dp(6);
        float relX = Math.Clamp(x - Dp(3), 0, usableWidth - 1);
        int row = Math.Clamp((int)((y - _barHeight - _bodyTopPad) / _rowHeight), 0, 3);
        int slot = Math.Clamp((int)(relX * SlotsPerRow / usableWidth), 0, SlotsPerRow - 1);
        return _keySlots[row, slot];
    }

    private void CancelTouch()
    {
        RemoveCallbacks(_backspaceRepeater);
        _pointer = NoKey;
        _backspaceRepeated = false;
        SetPressedKey(NoKey);
    }

    private void SetPressedKey(int key)
    {
        if (_pressedKey == key) return;
        _pressedKey = key;
        Invalidate();
    }

    private void Haptic()
    {
        if (_hapticEnabled)
            PerformHapticFeedback(FeedbackConstants.KeyboardTap);
    }

    private float Dp(float dp) => dp * _density;

    private sealed record Palette(
        Color Background,
        Color Bar,
        Color TopHairline,
        Color Divider,
        Color Key,
        Color KeyShadow,
        Color KeyPressed,
        Color Modifier,
        Color ModifierShadow,
        Color ModifierPressed,
        Color PopupFill,
        Color Text,
        Color Muted,
        Color ToolIcon,
        Color Accent,
        Color AccentShadow,
        Color AccentPressed,
        Color SelectedChip)
    {
        // Apple iOS Light Keyboard Palette
        public static readonly Palette Light = new(
            Background: Color.Rgb(209, 211, 217),
            Bar: Color.Rgb(209, 211, 217),
            TopHairline: Color.Rgb(190, 193, 200),
            Divider: Color.Rgb(182, 186, 194),
            Key: Color.White,
            KeyShadow: Color.Rgb(137, 138, 141),
            KeyPressed: Color.Rgb(229, 231, 235),
            Modifier: Color.Rgb(172, 179, 191),
            ModifierShadow: Color.Rgb(137, 138, 141),
            ModifierPressed: Color.White,
            PopupFill: Color.White,
            Text: Color.Black,
            Muted: Color.Rgb(110, 115, 125),
            ToolIcon: Color.Rgb(60, 64, 72),
            Accent: Color.Rgb(0, 122, 255),
            AccentShadow: Color.Rgb(0, 86, 179),
            AccentPressed: Color.Rgb(0, 98, 204),
            SelectedChip: Color.Rgb(245, 246, 248));

        // Apple iOS Dark Keyboard Palette
        public static readonly Palette Dark = new(
            Background: Color.Rgb(28, 28, 30),
            Bar: Color.Rgb(28, 28, 30),
            TopHairline: Color.Rgb(56, 56, 58),
            Divider: Color.Rgb(62, 62, 66),
            Key: Color.Rgb(83, 83, 86),
            KeyShadow: Color.Rgb(16, 16, 18),
            KeyPressed: Color.Rgb(110, 110, 115),
            Modifier: Color.Rgb(56, 56, 58),
            ModifierShadow: Color.Rgb(16, 16, 18),
            ModifierPressed: Color.Rgb(99, 99, 102),
            PopupFill: Color.Rgb(108, 108, 112),
            Text: Color.White,
            Muted: Color.Rgb(174, 174, 178),
            ToolIcon: Color.Rgb(209, 209, 214),
            Accent: Color.Rgb(10, 132, 255),
            AccentShadow: Color.Rgb(0, 76, 153),
            AccentPressed: Color.Rgb(0, 106, 214),
            SelectedChip: Color.Rgb(44, 44, 46));
    }
}
