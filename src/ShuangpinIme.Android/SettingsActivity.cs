using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Provider;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using IoPath = System.IO.Path;
using Orientation = Android.Widget.Orientation;
using ShuangpinIme.Core.Models;

namespace ShuangpinIme.Android;

[Activity(
    Name = ActivityName,
    Label = "@string/ime_name",
    Exported = true,
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTask,
    WindowSoftInputMode = SoftInput.AdjustResize | SoftInput.StateHidden,
    Theme = "@android:style/Theme.DeviceDefault.NoActionBar")]
public sealed class SettingsActivity : Activity
{
    public const string ActivityName = "com.xiaoshuang.ime.SettingsActivity";

    private ISharedPreferences _prefs = null!;
    private ImeSettingsSnapshot _settings = null!;
    private float _density;
    private bool _dark;

    private TextView? _statusBadge;
    private TextView? _modeValue;
    private TextView? _schemeValue;
    private TextView? _themeValue;
    private TextView? _heightValue;
    private TextView? _lexiconValue;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _density = Resources!.DisplayMetrics!.Density;
        _prefs = ImeSettingsStore.Open(this);
        _settings = ImeSettingsStore.Load(_prefs);
        _dark = _settings.ResolveDark(Resources);

        ApplySystemBarColors();
        BuildUi();
    }

    protected override void OnResume()
    {
        base.OnResume();
        _settings = ImeSettingsStore.Load(_prefs);
        bool nowDark = _settings.ResolveDark(Resources);
        if (nowDark != _dark)
        {
            _dark = nowDark;
            ApplySystemBarColors();
            BuildUi();
            return;
        }
        RefreshDynamicLabels();
    }

    private void ApplySystemBarColors()
    {
        Color bg = _dark ? Color.Black : Color.Rgb(242, 242, 247);
#pragma warning disable CA1422, CS0618
        Window?.AddFlags(WindowManagerFlags.DrawsSystemBarBackgrounds);
        Window?.SetStatusBarColor(bg);
        Window?.SetNavigationBarColor(bg);

        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            var controller = Window?.InsetsController;
            if (controller is not null)
            {
                int mask = (int)(WindowInsetsControllerAppearance.LightStatusBars |
                                 WindowInsetsControllerAppearance.LightNavigationBars);
                controller.SetSystemBarsAppearance(_dark ? 0 : mask, mask);
            }
        }
        else if (OperatingSystem.IsAndroidVersionAtLeast(23) && Window?.DecorView is { } decor)
        {
            int flags = (int)decor.SystemUiVisibility;
            if (_dark)
                flags &= ~(int)SystemUiFlags.LightStatusBar;
            else
                flags |= (int)SystemUiFlags.LightStatusBar;
            decor.SystemUiVisibility = (StatusBarVisibility)flags;
        }
#pragma warning restore CA1422, CS0618
    }

    private void BuildUi()
    {
        Color pageBg = _dark ? Color.Black : Color.Rgb(242, 242, 247);
        Color cardBg = _dark ? Color.Rgb(28, 28, 30) : Color.White;
        Color primaryText = _dark ? Color.White : Color.Rgb(28, 28, 30);
        Color secondaryText = _dark ? Color.Rgb(142, 142, 147) : Color.Rgb(108, 108, 112);
        Color dividerColor = _dark ? Color.Rgb(56, 56, 58) : Color.Rgb(229, 229, 234);
        Color accent = _dark ? Color.Rgb(10, 132, 255) : Color.Rgb(0, 122, 255);
        Color destructive = _dark ? Color.Rgb(255, 69, 58) : Color.Rgb(255, 59, 48);

        var scroll = new ScrollView(this)
        {
            FillViewport = true,
            VerticalScrollBarEnabled = false
        };
        scroll.SetBackgroundColor(pageBg);

        var root = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical
        };
        root.SetPadding(Dp(16), Dp(20), Dp(16), Dp(36));

        // Large iOS Title Header
        var title = new TextView(this)
        {
            Text = "小双输入法 PLUS",
            TextSize = 28
        };
        title.SetTextColor(primaryText);
        title.SetTypeface(Typeface.Create("sans-serif-medium", TypefaceStyle.Bold), TypefaceStyle.Bold);
        root.AddView(title);

        var subtitle = new TextView(this)
        {
            Text = "双拼与全拼混输 · 离线全量词库",
            TextSize = 13.5f
        };
        subtitle.SetTextColor(secondaryText);
        subtitle.SetPadding(0, Dp(4), 0, Dp(18));
        root.AddView(subtitle);

        // Section 1: Setup & Live Test
        root.AddView(CreateSectionHeader("启用与体验", secondaryText));
        var setupCard = CreateCard(cardBg);

        var statusRow = CreateInfoRow("当前状态", "", primaryText, secondaryText, out _statusBadge);
        setupCard.AddView(statusRow);
        setupCard.AddView(CreateDivider(dividerColor));

        setupCard.AddView(CreateActionRow("前往系统设置启用输入法", accent, () =>
        {
            try
            {
                StartActivity(new Intent(Settings.ActionInputMethodSettings));
            }
            catch
            {
                Toast.MakeText(this, "请在系统设置 → 语言与输入法中启用小双输入法 PLUS", ToastLength.Short)?.Show();
            }
        }));
        setupCard.AddView(CreateDivider(dividerColor));

        setupCard.AddView(CreateActionRow("切换为当前输入法", accent, () =>
        {
            if (GetSystemService(InputMethodService) is InputMethodManager imm)
                imm.ShowInputMethodPicker();
        }));
        setupCard.AddView(CreateDivider(dividerColor));

        // Embedded live test input box
        var testContainer = new LinearLayout(this) { Orientation = Orientation.Vertical };
        testContainer.SetPadding(Dp(16), Dp(12), Dp(16), Dp(14));
        var testInput = new EditText(this)
        {
            Hint = "点击这里试打体验键盘效果…",
            TextSize = 15.5f,
            InputType = InputTypes.ClassText | InputTypes.TextFlagMultiLine
        };
        testInput.SetMaxLines(3);
        testInput.SetTextColor(primaryText);
        testInput.SetHintTextColor(secondaryText);
        testInput.SetPadding(Dp(12), Dp(10), Dp(12), Dp(10));
        var inputBg = new GradientDrawable();
        inputBg.SetColor(_dark ? Color.Rgb(44, 44, 46) : Color.Rgb(242, 242, 247));
        inputBg.SetCornerRadius(Dp(10));
        testInput.Background = inputBg;
        testContainer.AddView(testInput, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        setupCard.AddView(testContainer);

        root.AddView(setupCard);

        // Section 2: Input Scheme & Mode
        root.AddView(CreateSectionHeader("输入方案", secondaryText));
        var inputCard = CreateCard(cardBg);

        inputCard.AddView(CreateSelectRow("输入模式", ImeSettingsStore.GetInputModeLabel(_settings.InputMode),
            primaryText, secondaryText, out _modeValue, ShowInputModeDialog));
        inputCard.AddView(CreateDivider(dividerColor));

        ShuangpinScheme activeScheme = ImeSettingsStore.ResolveScheme(_settings.SchemeId);
        inputCard.AddView(CreateSelectRow("双拼方案", activeScheme.Name,
            primaryText, secondaryText, out _schemeValue, ShowSchemeDialog));
        root.AddView(inputCard);

        // Section 3: Appearance & Feel
        root.AddView(CreateSectionHeader("键盘外观与手感", secondaryText));
        var lookCard = CreateCard(cardBg);

        lookCard.AddView(CreateSelectRow("外观主题", ImeSettingsStore.GetThemeLabel(_settings.ThemeMode),
            primaryText, secondaryText, out _themeValue, ShowThemeDialog));
        lookCard.AddView(CreateDivider(dividerColor));

        lookCard.AddView(CreateSelectRow("键盘高度", ImeSettingsStore.GetHeightLabel(_settings.HeightPreset),
            primaryText, secondaryText, out _heightValue, ShowHeightDialog));
        lookCard.AddView(CreateDivider(dividerColor));

        lookCard.AddView(CreateSwitchRow("双拼韵母键位提示", "在字母键底部显示对应韵母",
            _settings.ShowHints, primaryText, secondaryText, isChecked =>
            {
                ImeSettingsStore.SaveShowHints(_prefs, isChecked);
                _settings = ImeSettingsStore.Load(_prefs);
            }));
        lookCard.AddView(CreateDivider(dividerColor));

        lookCard.AddView(CreateSwitchRow("按键弹出气泡预览", "按下字母键时显示放大浮窗",
            _settings.KeyPopupPreview, primaryText, secondaryText, isChecked =>
            {
                ImeSettingsStore.SaveKeyPopupPreview(_prefs, isChecked);
                _settings = ImeSettingsStore.Load(_prefs);
            }));
        lookCard.AddView(CreateDivider(dividerColor));

        lookCard.AddView(CreateSwitchRow("按键触感反馈", "输入时提供轻触震动反馈",
            _settings.HapticFeedback, primaryText, secondaryText, isChecked =>
            {
                ImeSettingsStore.SaveHapticFeedback(_prefs, isChecked);
                _settings = ImeSettingsStore.Load(_prefs);
            }));
        root.AddView(lookCard);

        // Section 4: Smart & Lexicon
        root.AddView(CreateSectionHeader("词库与智能", secondaryText));
        var dictCard = CreateCard(cardBg);

        dictCard.AddView(CreateSwitchRow("智能自学习与联想", "根据个人输入习惯优化候选排序",
            _settings.SmartLearning, primaryText, secondaryText, isChecked =>
            {
                ImeSettingsStore.SaveSmartLearning(_prefs, isChecked);
                _settings = ImeSettingsStore.Load(_prefs);
            }));
        dictCard.AddView(CreateDivider(dividerColor));

        dictCard.AddView(CreateActionRow("清空个人自学习词库", destructive, ConfirmClearUserDict));
        root.AddView(dictCard);

        // Section 5: About
        root.AddView(CreateSectionHeader("关于", secondaryText));
        var aboutCard = CreateCard(cardBg);
        aboutCard.AddView(CreateInfoRow("内置词库", "", primaryText, secondaryText, out _lexiconValue));
        aboutCard.AddView(CreateDivider(dividerColor));
        aboutCard.AddView(CreateInfoRow("版本", "PLUS · Android", primaryText, secondaryText, out _));
        root.AddView(aboutCard);

        scroll.AddView(root, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        SetContentView(scroll);

        RefreshDynamicLabels();
    }

    private void RefreshDynamicLabels()
    {
        if (_statusBadge is not null)
        {
            (bool enabled, bool selected) = CheckImeStatus();
            if (selected)
            {
                _statusBadge.Text = "● 已设为默认";
                _statusBadge.SetTextColor(Color.Rgb(52, 199, 89));
            }
            else if (enabled)
            {
                _statusBadge.Text = "● 已启用（未切换）";
                _statusBadge.SetTextColor(_dark ? Color.Rgb(10, 132, 255) : Color.Rgb(0, 122, 255));
            }
            else
            {
                _statusBadge.Text = "● 尚未在系统启用";
                _statusBadge.SetTextColor(Color.Rgb(255, 149, 0));
            }
        }

        if (_modeValue is not null)
            _modeValue.Text = ImeSettingsStore.GetInputModeLabel(_settings.InputMode);
        if (_schemeValue is not null)
            _schemeValue.Text = ImeSettingsStore.ResolveScheme(_settings.SchemeId).Name;
        if (_themeValue is not null)
            _themeValue.Text = ImeSettingsStore.GetThemeLabel(_settings.ThemeMode);
        if (_heightValue is not null)
            _heightValue.Text = ImeSettingsStore.GetHeightLabel(_settings.HeightPreset);
        if (_lexiconValue is not null)
        {
            int entries = _prefs.GetInt(ImeSettingsStore.KeyLexiconEntries, 0);
            _lexiconValue.Text = entries > 0 ? $"{entries:N0} 词条" : "预编译全量离线词库";
        }
    }

    private (bool Enabled, bool Selected) CheckImeStatus()
    {
        bool enabled = false;
        if (GetSystemService(InputMethodService) is InputMethodManager imm)
        {
            foreach (InputMethodInfo info in imm.EnabledInputMethodList)
            {
                if (info.PackageName == PackageName)
                {
                    enabled = true;
                    break;
                }
            }
        }
        string? current = Settings.Secure.GetString(ContentResolver, Settings.Secure.DefaultInputMethod);
        bool selected = current is not null && current.StartsWith(PackageName + "/", StringComparison.Ordinal);
        return (enabled, selected);
    }

    private void ShowInputModeDialog()
    {
        InputMode[] modes =
        [
            InputMode.HybridShuangpinAndQuanpin,
            InputMode.ShuangpinOnly,
            InputMode.QuanpinOnly
        ];
        string[] labels = modes.Select(ImeSettingsStore.GetInputModeLabel).ToArray();
        int current = Array.IndexOf(modes, _settings.InputMode);
        if (current < 0) current = 0;

        new AlertDialog.Builder(this)!
            .SetTitle("选择输入模式")!
            .SetSingleChoiceItems(labels, current, (s, e) =>
            {
                ImeSettingsStore.SaveInputMode(_prefs, modes[e.Which]);
                _settings = ImeSettingsStore.Load(_prefs);
                RefreshDynamicLabels();
                (s as Dialog)?.Dismiss();
            })!
            .SetNegativeButton("取消", (_, _) => { })!
            .Show();
    }

    private void ShowSchemeDialog()
    {
        List<ShuangpinScheme> schemes = ImeSettingsStore.GetSelectableSchemes();
        string[] labels = schemes.Select(s => s.Name).ToArray();
        int current = schemes.FindIndex(s => s.Id.Equals(_settings.SchemeId, StringComparison.OrdinalIgnoreCase));
        if (current < 0) current = 0;

        new AlertDialog.Builder(this)!
            .SetTitle("选择双拼方案")!
            .SetSingleChoiceItems(labels, current, (s, e) =>
            {
                ImeSettingsStore.SaveSchemeId(_prefs, schemes[e.Which].Id);
                _settings = ImeSettingsStore.Load(_prefs);
                RefreshDynamicLabels();
                (s as Dialog)?.Dismiss();
            })!
            .SetNegativeButton("取消", (_, _) => { })!
            .Show();
    }

    private void ShowThemeDialog()
    {
        ThemeMode[] themes = [ThemeMode.FollowSystem, ThemeMode.Light, ThemeMode.Dark];
        string[] labels = themes.Select(ImeSettingsStore.GetThemeLabel).ToArray();
        int current = Array.IndexOf(themes, _settings.ThemeMode);
        if (current < 0) current = 0;

        new AlertDialog.Builder(this)!
            .SetTitle("选择外观主题")!
            .SetSingleChoiceItems(labels, current, (s, e) =>
            {
                ImeSettingsStore.SaveThemeMode(_prefs, themes[e.Which]);
                _settings = ImeSettingsStore.Load(_prefs);
                bool newDark = _settings.ResolveDark(Resources);
                (s as Dialog)?.Dismiss();
                if (newDark != _dark)
                {
                    _dark = newDark;
                    ApplySystemBarColors();
                    BuildUi();
                }
                else
                {
                    RefreshDynamicLabels();
                }
            })!
            .SetNegativeButton("取消", (_, _) => { })!
            .Show();
    }

    private void ShowHeightDialog()
    {
        KeyboardHeightPreset[] presets =
        [
            KeyboardHeightPreset.Compact,
            KeyboardHeightPreset.Standard,
            KeyboardHeightPreset.Comfortable
        ];
        string[] labels = presets.Select(ImeSettingsStore.GetHeightLabel).ToArray();
        int current = Array.IndexOf(presets, _settings.HeightPreset);
        if (current < 0) current = 1;

        new AlertDialog.Builder(this)!
            .SetTitle("选择键盘高度")!
            .SetSingleChoiceItems(labels, current, (s, e) =>
            {
                ImeSettingsStore.SaveHeightPreset(_prefs, presets[e.Which]);
                _settings = ImeSettingsStore.Load(_prefs);
                RefreshDynamicLabels();
                (s as Dialog)?.Dismiss();
            })!
            .SetNegativeButton("取消", (_, _) => { })!
            .Show();
    }

    private void ConfirmClearUserDict()
    {
        new AlertDialog.Builder(this)!
            .SetTitle("清空个人自学习词库")!
            .SetMessage("确定要清除已记住的个人词频和造词记录吗？此操作无法撤销。")!
            .SetPositiveButton("清空", (_, _) =>
            {
                try
                {
                    string userDictPath = IoPath.Combine(FilesDir!.AbsolutePath, "learning.json");
                    if (File.Exists(userDictPath))
                        File.Delete(userDictPath);
                    // Bump a preference token so active IME service clears in-memory learning
                    _prefs.Edit()!.PutLong("user_dict_cleared_at", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())!.Apply();
                    Toast.MakeText(this, "已清空个人自学习词库", ToastLength.Short)?.Show();
                }
                catch
                {
                    Toast.MakeText(this, "清空失败，请稍后重试", ToastLength.Short)?.Show();
                }
            })!
            .SetNegativeButton("取消", (_, _) => { })!
            .Show();
    }

    // --- iOS Settings UI Builders ---

    private TextView CreateSectionHeader(string text, Color color)
    {
        var tv = new TextView(this)
        {
            Text = text,
            TextSize = 13f
        };
        tv.SetTextColor(color);
        tv.SetPadding(Dp(14), Dp(16), Dp(14), Dp(6));
        return tv;
    }

    private LinearLayout CreateCard(Color cardBg)
    {
        var card = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical
        };
        var drawable = new GradientDrawable();
        drawable.SetColor(cardBg);
        drawable.SetCornerRadius(Dp(12));
        card.Background = drawable;
        card.ClipToOutline = true;
        return card;
    }

    private View CreateDivider(Color color)
    {
        var line = new View(this);
        line.SetBackgroundColor(color);
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Math.Max(1, Dp(0.5f)));
        lp.SetMargins(Dp(16), 0, 0, 0);
        line.LayoutParameters = lp;
        return line;
    }

    private View CreateSelectRow(string label, string value, Color primary, Color secondary,
        out TextView valueView, Action onClick)
    {
        var row = new LinearLayout(this)
        {
            Orientation = Orientation.Horizontal,
            Clickable = true,
            Focusable = true
        };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(Dp(16), Dp(14), Dp(14), Dp(14));
        row.SetMinimumHeight(Dp(48));

        var titleTv = new TextView(this)
        {
            Text = label,
            TextSize = 16f
        };
        titleTv.SetTextColor(primary);
        row.AddView(titleTv, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        valueView = new TextView(this)
        {
            Text = value,
            TextSize = 15f
        };
        valueView.SetTextColor(secondary);
        valueView.SetPadding(Dp(8), 0, Dp(6), 0);
        row.AddView(valueView);

        var chevron = new TextView(this)
        {
            Text = "›",
            TextSize = 20f
        };
        chevron.SetTextColor(Color.Argb(130, secondary.R, secondary.G, secondary.B));
        row.AddView(chevron);

        row.Click += (_, _) => onClick();
        return row;
    }

    private View CreateInfoRow(string label, string value, Color primary, Color secondary, out TextView valueView)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(Dp(16), Dp(14), Dp(16), Dp(14));
        row.SetMinimumHeight(Dp(48));

        var titleTv = new TextView(this)
        {
            Text = label,
            TextSize = 16f
        };
        titleTv.SetTextColor(primary);
        row.AddView(titleTv, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        valueView = new TextView(this)
        {
            Text = value,
            TextSize = 14.5f
        };
        valueView.SetTextColor(secondary);
        row.AddView(valueView);
        return row;
    }

    private View CreateActionRow(string label, Color textColor, Action onClick)
    {
        var row = new LinearLayout(this)
        {
            Orientation = Orientation.Horizontal,
            Clickable = true,
            Focusable = true
        };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(Dp(16), Dp(14), Dp(16), Dp(14));
        row.SetMinimumHeight(Dp(48));

        var titleTv = new TextView(this)
        {
            Text = label,
            TextSize = 16f
        };
        titleTv.SetTextColor(textColor);
        row.AddView(titleTv, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        row.Click += (_, _) => onClick();
        return row;
    }

    private View CreateSwitchRow(string label, string subtitle, bool initial, Color primary, Color secondary,
        Action<bool> onChanged)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(Dp(16), Dp(11), Dp(16), Dp(11));
        row.SetMinimumHeight(Dp(52));

        var textCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var titleTv = new TextView(this)
        {
            Text = label,
            TextSize = 16f
        };
        titleTv.SetTextColor(primary);
        textCol.AddView(titleTv);

        var subTv = new TextView(this)
        {
            Text = subtitle,
            TextSize = 12.5f
        };
        subTv.SetTextColor(secondary);
        subTv.SetPadding(0, Dp(2), 0, 0);
        textCol.AddView(subTv);

        row.AddView(textCol, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var toggle = new Switch(this)
        {
            Checked = initial
        };
        StyleIosSwitch(toggle);
        toggle.CheckedChange += (_, e) => onChanged(e.IsChecked);
        row.AddView(toggle);
        return row;
    }

    private void StyleIosSwitch(Switch toggle)
    {
        int[][] states =
        [
            [global::Android.Resource.Attribute.StateChecked],
            [-global::Android.Resource.Attribute.StateChecked]
        ];
        Color trackOn = Color.Rgb(52, 199, 89); // iOS Green
        Color trackOff = _dark ? Color.Rgb(57, 57, 61) : Color.Rgb(233, 233, 234);
        toggle.TrackTintList = new ColorStateList(states, [trackOn.ToArgb(), trackOff.ToArgb()]);
        toggle.ThumbTintList = ColorStateList.ValueOf(Color.White);
    }

    private int Dp(float dp) => (int)MathF.Round(dp * _density);
}
