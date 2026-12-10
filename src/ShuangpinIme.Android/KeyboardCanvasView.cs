using Android.Content;
using Android.Graphics;
using Android.Views;
using ShuangpinIme.Core.Models;

namespace ShuangpinIme.Android;

internal sealed class KeyboardCanvasView : View
{
    private static readonly string[][] Letters =
    [
        ["q", "w", "e", "r", "t", "y", "u", "i", "o", "p"],
        ["a", "s", "d", "f", "g", "h", "j", "k", "l"],
        ["⇧", "z", "x", "c", "v", "b", "n", "m", "⌫"],
        ["123", "中/英", "空格", ",", "↵"]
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
    private static readonly string[] Tools = ["设置", "剪贴板", "快捷短语", "主题", "语音"];
    private static readonly string[] Settings = ["双拼", "全拼", "混输", "提示"];
    private const int SlotsPerRow = 20;
    private const int ExpandedPageSize = 15;
    private const int NoKey = -1;

    private readonly Action<string> _onKey;
    private readonly Action<int> _onCandidate;
    private readonly Action _onHide;
    private readonly float _density;
    private readonly int _barHeight;
    private readonly int _preferredBodyHeight;
    private readonly int _dragThreshold;
    private readonly Paint _fill = new(PaintFlags.AntiAlias);
    private readonly Paint _keyText = new(PaintFlags.AntiAlias) { TextAlign = Paint.Align.Center };
    private readonly Paint _smallText = new(PaintFlags.AntiAlias) { TextAlign = Paint.Align.Center };
    private readonly Paint _pressedPaint = new();
    private readonly RectF _clip = new();
    private readonly int[,] _keySlots = new int[4, SlotsPerRow];
    private readonly RectF[] _keyBounds = new RectF[33];
    private readonly string[] _keys = new string[33];
    private readonly string[] _upperKeys = new string[33];
    private readonly string?[] _hints = new string?[33];
    private readonly float[] _candidateEdges = new float[101];
    private Bitmap? _barBitmap;
    private Bitmap? _bodyBitmap;
    private Canvas? _barCanvas;
    private Canvas? _bodyCanvas;
    private ImeViewState _state = new();
    private Palette _colors = Palette.Light;
    private string _enterLabel = "换行 ↵";
    private float _rowHeight;
    private float _candidateStart;
    private float _candidateEnd;
    private float _scroll;
    private float _downX;
    private float _downY;
    private float _downScroll;
    private int _pointer = NoKey;
    private int _pressedKey = NoKey;
    private int _expandedPage;
    private bool _composing;
    private bool _isChinese = true;
    private bool _asciiField;
    private bool _showHints;
    private bool _enterHighlighted;
    private bool _symbols;
    private bool _shift;
    private bool _settings;
    private bool _expanded;
    private bool _dragging;

    public KeyboardCanvasView(Context context, ShuangpinScheme scheme, Action<string> onKey,
        Action<int> onCandidate, Action onHide) : base(context)
    {
        _onKey = onKey;
        _onCandidate = onCandidate;
        _onHide = onHide;
        _density = Resources!.DisplayMetrics!.Density;
        _barHeight = (int)MathF.Round(Dp(44));
        _preferredBodyHeight = (int)MathF.Round(Dp(212));
        _dragThreshold = ViewConfiguration.Get(context)!.ScaledTouchSlop;
        _pressedPaint.Color = Color.Argb(45, 45, 110, 237);
        for (int i = 0, index = 0; i < Letters.Length; i++)
        {
            foreach (string key in Letters[i])
            {
                _keyBounds[index] = new RectF();
                _upperKeys[index] = key.ToUpperInvariant();
                KeyMapping? mapping = scheme.GetKey(key);
                if (mapping is not null && mapping.Finals.Length > 0)
                    _hints[index] = string.Join("/", mapping.Finals);
                index++;
            }
        }
    }

    public void ResetLayout(bool symbols)
    {
        _symbols = symbols;
        _shift = _settings = _expanded = false;
        _pressedKey = _pointer = NoKey;
        FillKeys();
        RenderBody();
    }

    public void SetState(ImeViewState state, bool composing, bool chinese, bool asciiField, bool showHints,
        bool dark, string enterLabel, bool enterHighlighted)
    {
        Palette colors = dark ? Palette.Dark : Palette.Light;
        bool languageChanged = _isChinese != chinese || _asciiField != asciiField;
        bool bodyChanged = languageChanged || _showHints != showHints || _colors != colors ||
            _enterLabel != enterLabel || _enterHighlighted != enterHighlighted ||
            showHints && _state.InputMode != state.InputMode;
        if (_state.RawInput != state.RawInput || _state.IsAssociationMode != state.IsAssociationMode)
            _scroll = 0;
        if (composing || languageChanged) _settings = false;
        if (_expanded)
        {
            if (!composing || state.Candidates.Count == 0) _expanded = false;
            _expandedPage = 0;
            bodyChanged = true;
        }

        _state = state;
        _composing = composing;
        _isChinese = chinese;
        _asciiField = asciiField;
        _showHints = showHints;
        _colors = colors;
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

        _barBitmap = Bitmap.CreateBitmap(w, _barHeight, Bitmap.Config.Argb8888!);
        _bodyBitmap = Bitmap.CreateBitmap(w, h - _barHeight, Bitmap.Config.Argb8888!);
        _barCanvas = new Canvas(_barBitmap);
        _bodyCanvas = new Canvas(_bodyBitmap);
        _rowHeight = (h - _barHeight) / 4f;
        float unitWidth = w / (float)SlotsPerRow;
        for (int row = 0, index = 0; row < Units.Length; row++)
        {
            for (int slot = 0; slot < SlotsPerRow; slot++) _keySlots[row, slot] = NoKey;
            int column = row == 1 ? 1 : 0;
            foreach (int units in Units[row])
            {
                _keyBounds[index].Set(column * unitWidth, row * _rowHeight,
                    (column + units) * unitWidth, (row + 1) * _rowHeight);
                for (int slot = column; slot < column + units; slot++) _keySlots[row, slot] = index;
                column += units;
                index++;
            }
        }
        FillKeys();
        RenderBody();
        RenderBar();
    }

    protected override void OnDraw(Canvas canvas)
    {
        if (_barBitmap is not null) canvas.DrawBitmap(_barBitmap, 0, 0, null);
        if (_bodyBitmap is not null) canvas.DrawBitmap(_bodyBitmap, 0, _barHeight, null);
        if (_pressedKey != NoKey)
        {
            RectF key = _keyBounds[_pressedKey];
            canvas.DrawRoundRect(key.Left + Dp(2), key.Top + _barHeight + Dp(3),
                key.Right - Dp(2), key.Bottom + _barHeight - Dp(3), Dp(6), Dp(6), _pressedPaint);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ReleaseLayers();
            _fill.Dispose();
            _keyText.Dispose();
            _smallText.Dispose();
            _pressedPaint.Dispose();
            _clip.Dispose();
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
        int index = 0;
        foreach (string[] row in _symbols ? Symbols : Letters)
        {
            row.CopyTo(_keys, index);
            index += row.Length;
        }
    }

    private void RenderBody()
    {
        if (_bodyCanvas is not { } canvas) return;
        canvas.DrawColor(_colors.Background);
        if (_expanded)
        {
            RenderExpanded(canvas);
            return;
        }

        for (int i = 0; i < _keys.Length; i++)
        {
            string key = _keys[i];
            RectF bounds = _keyBounds[i];
            float left = bounds.Left + Dp(2);
            float right = bounds.Right - Dp(2);
            float top = bounds.Top + Dp(3);
            float bottom = bounds.Bottom - Dp(3);
            bool action = key == "↵" && _enterHighlighted;
            bool hint = !_symbols && _isChinese && _showHints && _state.InputMode != InputMode.QuanpinOnly &&
                _hints[i] is not null;
            bool letter = !_symbols && key.Length == 1 && char.IsAsciiLetterLower(key[0]);
            _fill.Color = action ? _colors.Accent : letter || key == "空格" ? _colors.Key : _colors.Modifier;
            canvas.DrawRoundRect(left, top, right, bottom, Dp(6), Dp(6), _fill);

            string label = key switch
            {
                "↵" => _enterLabel,
                "123" when _symbols => "ABC",
                "中/英" => _isChinese ? "中/英" : "英/中",
                "," when _isChinese && !_symbols => "，",
                "⇧" when _shift => "⬆",
                _ => !_symbols && _shift ? _upperKeys[i] : key
            };
            Color foreground = action ? Color.White : key == "中/英" && _asciiField ? _colors.Muted : _colors.Text;
            DrawLabel(canvas, label, left + Dp(1), top, right - Dp(1), hint ? bottom - Dp(12) : bottom,
                label.Length == 1 ? 20 : 14, foreground);
            if (hint)
                DrawLabel(canvas, _hints[i]!, left, bottom - Dp(15), right, bottom - Dp(2), 9, _colors.Muted);
        }
    }

    private int CandidateCount => _composing ? _state.Candidates.Count :
        _state.IsAssociationMode ? Math.Min(5, _state.Candidates.Count) : 0;

    private void RenderBar()
    {
        if (_barCanvas is not { } canvas) return;
        canvas.DrawColor(_colors.Bar);
        if (_settings)
        {
            float width = Width / (float)Settings.Length;
            for (int i = 0; i < Settings.Length; i++)
            {
                bool active = i switch
                {
                    0 => _state.InputMode == InputMode.ShuangpinOnly,
                    1 => _state.InputMode == InputMode.QuanpinOnly,
                    2 => _state.InputMode == InputMode.HybridShuangpinAndQuanpin,
                    _ => _showHints
                };
                DrawLabel(canvas, Settings[i], i * width, 0, (i + 1) * width, _barHeight,
                    15, active ? _colors.Accent : _colors.Text);
            }
            return;
        }

        int count = CandidateCount;
        if (!_composing && count == 0)
        {
            float width = Width / (float)Tools.Length;
            for (int i = 0; i < Tools.Length; i++)
                DrawLabel(canvas, Tools[i], i * width, 0, (i + 1) * width, _barHeight,
                    14, i is 0 or 3 ? _colors.Text : _colors.Muted);
            return;
        }

        float button = Dp(40);
        _candidateStart = _composing ? Math.Min(Dp(112), Width * 0.30f) : 0;
        _candidateEnd = Width - (_composing ? 2 * button : button);
        if (_composing)
        {
            DrawLabel(canvas, _state.PreeditDisplay, Dp(5), 0, _candidateStart - Dp(4), _barHeight, 13, _colors.Muted,
                alignEnd: true);
            DrawLabel(canvas, _expanded ? "−" : "＋", _candidateEnd, 0, Width - button, _barHeight, 19, _colors.Text);
            DrawLabel(canvas, "⌄", Width - button, 0, Width, _barHeight, 22, _colors.Text);
        }
        else
        {
            DrawLabel(canvas, "语音", Width - button, 0, Width, _barHeight, 13, _colors.Muted);
        }

        _candidateEdges[0] = 0;
        for (int i = 0; i < count; i++)
            _candidateEdges[i + 1] = _candidateEdges[i] + Dp(Math.Max(48, 23 + _state.Candidates[i].Text.Length * 17));
        _scroll = Math.Clamp(_scroll, 0, MaxScroll);

        int clip = canvas.Save();
        canvas.ClipRect(_candidateStart, 0, _candidateEnd, _barHeight);
        for (int i = 0; i < count; i++)
        {
            float left = _candidateStart + _candidateEdges[i] - _scroll;
            float right = _candidateStart + _candidateEdges[i + 1] - _scroll;
            if (right <= _candidateStart) continue;
            if (left >= _candidateEnd) break;
            if (!_composing || i == 0)
            {
                _fill.Color = _composing ? _colors.Selected : _colors.Key;
                canvas.DrawRoundRect(left + Dp(3), Dp(5), right - Dp(3), _barHeight - Dp(5),
                    Dp(10), Dp(10), _fill);
            }
            DrawLabel(canvas, _state.Candidates[i].Text, left, 0, right, _barHeight, 17,
                _composing && i == 0 ? _colors.Accent : _colors.Text);
        }
        canvas.RestoreToCount(clip);
    }

    private float MaxScroll => Math.Max(0, _candidateEdges[CandidateCount] - (_candidateEnd - _candidateStart));

    private void RenderExpanded(Canvas canvas)
    {
        float columnWidth = Width / 5f;
        int offset = _expandedPage * ExpandedPageSize;
        int count = Math.Min(ExpandedPageSize, CandidateCount - offset);
        for (int i = 0; i < count; i++)
        {
            float left = i % 5 * columnWidth;
            float top = i / 5 * _rowHeight;
            DrawLabel(canvas, _state.Candidates[offset + i].Text, left + Dp(3), top, left + columnWidth - Dp(3),
                top + _rowHeight, 16, offset + i == 0 ? _colors.Accent : _colors.Text);
        }
        DrawLabel(canvas, "上一页", 0, 3 * _rowHeight, Width / 2f, 4 * _rowHeight,
            14, _expandedPage > 0 ? _colors.Text : _colors.Muted);
        DrawLabel(canvas, "下一页", Width / 2f, 3 * _rowHeight, Width, 4 * _rowHeight,
            14, offset + count < CandidateCount ? _colors.Text : _colors.Muted);
    }

    private void DrawLabel(Canvas canvas, string value, float left, float top, float right, float bottom,
        float sp, Color color, bool alignEnd = false)
    {
        Paint paint = sp <= 13 ? _smallText : _keyText;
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
                if (!_expanded) SetPressedKey(KeyAt(_downX, _downY));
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
            if (!_settings && CandidateCount > 0 && _downY < _barHeight &&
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
                SetPressedKey(NoKey);
            }
        }
        else if (touch.ActionMasked == MotionEventActions.Up)
        {
            if (!_dragging)
            {
                if (_downY < _barHeight && y is >= 0 && y < _barHeight && x >= 0 && x < Width &&
                    Math.Abs(x - _downX) <= _dragThreshold)
                    TapBar(x);
                else if (_downY >= _barHeight && _expanded && x >= 0 && x < Width &&
                    y >= _barHeight && y < Height)
                    TapExpanded(x, y - _barHeight);
                else if (_pressedKey != NoKey && KeyAt(x, y) == _pressedKey)
                    TapKey(_pressedKey);
            }
            CancelTouch();
        }
        return true;
    }

    private void TapBar(float x)
    {
        if (_settings)
        {
            string choice = Settings[(int)(x * Settings.Length / Width)];
            _settings = false;
            Haptic();
            _onKey(choice);
            return;
        }
        if (!_composing && CandidateCount == 0)
        {
            string tool = Tools[(int)(x * Tools.Length / Width)];
            if (tool == "设置")
            {
                _settings = true;
                Haptic();
                RenderBar();
                Invalidate();
            }
            else if (tool == "主题")
            {
                Haptic();
                _onKey(tool);
            }
            return;
        }
        if (_composing && x >= _candidateEnd)
        {
            Haptic();
            if (x >= Width - Dp(40))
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
        int row = Math.Min(3, (int)(y / _rowHeight));
        if (row == 3)
        {
            int page = _expandedPage + (x < Width / 2f ? -1 : 1);
            if (page < 0 || page * ExpandedPageSize >= CandidateCount) return;
            _expandedPage = page;
            Haptic();
            RenderBody();
            Invalidate();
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
            if (_settings)
            {
                _settings = false;
                RenderBar();
                Invalidate();
            }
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
        if (x < 0 || x >= Width || y < _barHeight || y >= Height) return NoKey;
        int row = Math.Min(3, (int)((y - _barHeight) / _rowHeight));
        int slot = Math.Min(SlotsPerRow - 1, (int)(x * SlotsPerRow / Width));
        return _keySlots[row, slot];
    }

    private void CancelTouch()
    {
        _pointer = NoKey;
        SetPressedKey(NoKey);
    }

    private void SetPressedKey(int key)
    {
        if (_pressedKey == key) return;
        _pressedKey = key;
        Invalidate();
    }

    private void Haptic() => PerformHapticFeedback(FeedbackConstants.KeyboardTap);

    private float Dp(float dp) => dp * _density;

    private sealed record Palette(Color Background, Color Bar, Color Key, Color Modifier,
        Color Text, Color Muted, Color Accent, Color Selected)
    {
        public static readonly Palette Light = new(Color.Rgb(231, 236, 244), Color.Rgb(242, 246, 251),
            Color.White, Color.Rgb(208, 220, 235), Color.Rgb(23, 38, 58), Color.Rgb(84, 101, 122),
            Color.Rgb(30, 85, 174), Color.Rgb(218, 233, 255));
        public static readonly Palette Dark = new(Color.Rgb(18, 25, 36), Color.Rgb(24, 33, 47),
            Color.Rgb(42, 54, 72), Color.Rgb(34, 45, 62), Color.Rgb(237, 242, 251), Color.Rgb(158, 178, 205),
            Color.Rgb(114, 171, 255), Color.Rgb(37, 62, 101));
    }
}
