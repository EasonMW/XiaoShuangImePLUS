using Android.App;
using Android.Content;
using Android.Content.Res;
using Android.InputMethodServices;
using Android.OS;
using Android.Text;
using Android.Util;
using Android.Views;
using Android.Views.InputMethods;
using Color = Android.Graphics.Color;
using Keycode = Android.Views.Keycode;
using ShuangpinIme.Core.Engine;
using ShuangpinIme.Core.Lexicon;
using ShuangpinIme.Core.Models;

namespace ShuangpinIme.Android;

[Service(Name = ComponentName, Label = "@string/ime_name", Exported = true,
    Permission = "android.permission.BIND_INPUT_METHOD")]
[IntentFilter(["android.view.InputMethod"])]
[MetaData("android.view.im", Resource = "@xml/input_method")]
public sealed class ShuangpinInputMethod : InputMethodService, ISharedPreferencesOnSharedPreferenceChangeListener
{
    private const string ComponentName = "com.xiaoshuang.ime.ShuangpinInputMethod";
    private const string LogTag = "XiaoShuangIme";
    private const string LexiconName = "lexicon.bin";
    private const string GrammarName = "wanxiang-lts-zh-hans.gram";

    private readonly LexiconStore _lexicon = new();
    private ShuangpinScheme _scheme = null!;
    private ImeEngine _engine = null!;
    private ISharedPreferences _preferences = null!;
    private ImeSettingsSnapshot _settings = new();
    private KeyboardCanvasView? _keyboard;
    private string _userDictPath = "";
    private bool _chinese = true;
    private bool _asciiField;
    private bool _numericField;
    private bool _editorAllowsLearning = true;
    private volatile bool _destroyed;
    private int _selectionStart;
    private int _selectionEnd;
    private int _expectedSelection = -1;
    private ImeAction? _enterAction;
    private string _enterLabel = "换行";

    public override void OnCreate()
    {
        base.OnCreate();
        _preferences = ImeSettingsStore.Open(this);
        _preferences.RegisterOnSharedPreferenceChangeListener(this);
        _settings = ImeSettingsStore.Load(_preferences);
        _scheme = ImeSettingsStore.ResolveScheme(_settings.SchemeId);
        _engine = new ImeEngine(_lexicon, _scheme)
        {
            PageSize = 100,
            InputMode = _settings.InputMode,
            LearnFromCommits = _settings.SmartLearning
        };

        _userDictPath = Path.Combine(FilesDir!.AbsolutePath, "learning.json");
        _lexicon.LoadUserDict(_userDictPath);

        string cachePath = Path.Combine(NoBackupFilesDir!.AbsolutePath, LexiconName);
        string grammarPath = Path.Combine(FilesDir.AbsolutePath, GrammarName);
        long packageStamp = File.GetLastWriteTimeUtc(ApplicationInfo!.SourceDir!).Ticks;
        int loaded = _preferences.GetLong("lexiconPackageStamp", -1) == packageStamp
            ? _lexicon.LoadBinaryCache(cachePath, grammarPath)
            : 0;
        if (loaded > 0)
        {
            _preferences.Edit()!.PutInt(ImeSettingsStore.KeyLexiconEntries, loaded)!.Apply();
        }
        else
        {
            _ = Task.Run(() => InstallPackagedLexicon(cachePath, grammarPath, packageStamp));
        }
    }

    public override View OnCreateInputView()
    {
        _keyboard = new KeyboardCanvasView(this, _scheme, OnKey, SelectCandidate, ChangeEnginePage, RequestHide, OpenSettings);
        ApplyNavigationBarStyle();
        UpdateKeyboard();
        return _keyboard;
    }

    public override bool OnEvaluateFullscreenMode() => false;

    public override void OnConfigurationChanged(Configuration? newConfig)
    {
        base.OnConfigurationChanged(newConfig!);
        ApplyNavigationBarStyle();
        UpdateKeyboard();
    }

    public override void OnStartInput(EditorInfo? attribute, bool restarting)
    {
        base.OnStartInput(attribute, restarting);
        _engine.ResetInputContext();
        _selectionStart = attribute?.InitialSelStart ?? -1;
        _selectionEnd = attribute?.InitialSelEnd ?? -1;
        _expectedSelection = -1;
        ConfigureEditor(attribute);
    }

    public override void OnStartInputView(EditorInfo? attribute, bool restarting)
    {
        base.OnStartInputView(attribute, restarting);
        ReloadSettings();
        ConfigureEditor(attribute);
        ApplyNavigationBarStyle();
        _keyboard?.ResetLayout(_numericField);
        UpdateKeyboard();
    }

    public override void OnFinishInputView(bool finishingInput)
    {
        EndSession();
        _keyboard?.ResetLayout(false);
        UpdateKeyboard();
        base.OnFinishInputView(finishingInput);
    }

    public override void OnFinishInput()
    {
        EndSession();
        UpdateKeyboard();
        base.OnFinishInput();
    }

    public override void OnUpdateSelection(int oldSelStart, int oldSelEnd, int newSelStart, int newSelEnd,
        int candidatesStart, int candidatesEnd)
    {
        base.OnUpdateSelection(oldSelStart, oldSelEnd, newSelStart, newSelEnd, candidatesStart, candidatesEnd);
        _selectionStart = newSelStart;
        _selectionEnd = newSelEnd;
        if (newSelStart == _expectedSelection && newSelEnd == _expectedSelection)
        {
            _expectedSelection = -1;
        }
        else if (newSelStart != oldSelStart || newSelEnd != oldSelEnd)
        {
            _expectedSelection = -1;
            _engine.ResetInputContext();
            UpdateKeyboard();
        }
    }

    public override void OnDestroy()
    {
        _destroyed = true;
        _preferences.UnregisterOnSharedPreferenceChangeListener(this);
        EndSession();
        _keyboard = null;
        _lexicon.Dispose();
        base.OnDestroy();
    }

    public void OnSharedPreferenceChanged(ISharedPreferences? sharedPreferences, string? key)
    {
        if (_destroyed || key is null or ImeSettingsStore.KeyLexiconEntries or "lexiconPackageStamp")
            return;

        if (key == "user_dict_cleared_at")
        {
            _lexicon.LoadUserDict(_userDictPath);
            _engine.ResetInputContext();
            UpdateKeyboard();
            return;
        }

        ReloadSettings();
        ApplyNavigationBarStyle();
        UpdateKeyboard();
    }

    private void ReloadSettings()
    {
        ImeSettingsSnapshot updated = ImeSettingsStore.Load(_preferences);
        bool schemeChanged = !updated.SchemeId.Equals(_settings.SchemeId, StringComparison.OrdinalIgnoreCase);
        _settings = updated;

        if (schemeChanged)
        {
            _scheme = ImeSettingsStore.ResolveScheme(_settings.SchemeId);
            _engine.ActiveScheme = _scheme;
            _engine.ResetInputContext();
            _keyboard?.UpdateSchemeHints(_scheme);
        }

        if (_engine.InputMode != _settings.InputMode)
        {
            _engine.InputMode = _settings.InputMode;
            _engine.ResetInputContext();
        }

        _engine.LearnFromCommits = _editorAllowsLearning && _settings.SmartLearning;
    }

    private void ApplyNavigationBarStyle()
    {
        Window? win = Window?.Window;
        if (win is null) return;
        bool dark = _settings.ResolveDark(Resources);
        Color navColor = dark ? Color.Rgb(28, 28, 30) : Color.Rgb(209, 211, 217);
#pragma warning disable CA1422
        win.SetNavigationBarColor(navColor);
#pragma warning restore CA1422

        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            var controller = win.InsetsController;
            if (controller is not null)
            {
                int mask = (int)WindowInsetsControllerAppearance.LightNavigationBars;
                controller.SetSystemBarsAppearance(dark ? 0 : mask, mask);
            }
        }
    }

    private void ConfigureEditor(EditorInfo? info)
    {
        InputTypes type = info?.InputType ?? 0;
        var inputClass = type & InputTypes.MaskClass;
        var variation = type & InputTypes.MaskVariation;
        var flags = info?.ImeOptions ?? 0;
        _numericField = inputClass is InputTypes.ClassNumber or InputTypes.ClassPhone or InputTypes.ClassDatetime;
        bool privateField = inputClass == InputTypes.ClassText &&
            variation is InputTypes.TextVariationPassword or InputTypes.TextVariationVisiblePassword
                or InputTypes.TextVariationWebPassword;
        _asciiField = inputClass != InputTypes.ClassText || privateField || flags.HasFlag(ImeFlags.ForceAscii);
        _editorAllowsLearning = !privateField &&
            !(OperatingSystem.IsAndroidVersionAtLeast(26) && flags.HasFlag(ImeFlags.NoPersonalizedLearning));
        _engine.LearnFromCommits = _editorAllowsLearning && _settings.SmartLearning;

        _enterAction = null;
        _enterLabel = "换行";
        if (info is null || flags.HasFlag(ImeFlags.NoEnterAction) ||
            (inputClass == InputTypes.ClassText && type.HasFlag(InputTypes.TextFlagMultiLine))) return;

        if (info.ActionId != 0 && info.ActionLabel?.ToString() is { Length: > 0 } customLabel)
        {
            _enterAction = (ImeAction)info.ActionId;
            _enterLabel = customLabel;
            return;
        }

        var action = (ImeAction)((int)flags & (int)ImeAction.ImeMaskAction);
        string? label = action switch
        {
            ImeAction.Send => "发送",
            ImeAction.Search => "搜索",
            ImeAction.Go => "前往",
            ImeAction.Next => "下一项",
            ImeAction.Done => "完成",
            ImeAction.Previous => "上一项",
            _ => null
        };
        if (label is not null)
        {
            _enterAction = action;
            _enterLabel = label;
        }
    }

    private void OnKey(string key)
    {
        var connection = CurrentInputConnection;
        if (connection is null) return;

        switch (key)
        {
            case "中/英":
                if (_asciiField) return;
                FlushComposition(connection);
                _engine.ResetInputContext();
                _chinese = !_chinese;
                break;
            case "⌫":
                if (!_engine.Backspace())
                {
                    _expectedSelection = -1;
                    SendDownUpKeyEvents(Keycode.Del);
                }
                break;
            case "空格":
                if (_engine.HasActiveComposition)
                    FlushComposition(connection);
                else
                {
                    _engine.DismissAssociation();
                    CommitText(connection, " ");
                }
                break;
            case "↵":
                if (_engine.CommitRawEnglish() is { } raw)
                    CommitText(connection, raw);
                else if (_enterAction is { } action)
                {
                    if (!connection.PerformEditorAction(action)) SendDownUpKeyEvents(Keycode.Enter);
                }
                else if (CurrentInputEditorInfo?.InputType == 0)
                    SendDownUpKeyEvents(Keycode.Enter);
                else
                    CommitText(connection, "\n");
                _engine.ResetInputContext();
                break;
            case "切换模式":
                FlushComposition(connection);
                _engine.ResetInputContext();
                InputMode nextMode = _engine.InputMode switch
                {
                    InputMode.HybridShuangpinAndQuanpin => InputMode.ShuangpinOnly,
                    InputMode.ShuangpinOnly => InputMode.QuanpinOnly,
                    _ => InputMode.HybridShuangpinAndQuanpin
                };
                _engine.InputMode = nextMode;
                _chinese = true;
                ImeSettingsStore.SaveInputMode(_preferences, nextMode);
                _settings = ImeSettingsStore.Load(_preferences);
                break;
            case "提示":
                bool nextHints = !_settings.ShowHints;
                ImeSettingsStore.SaveShowHints(_preferences, nextHints);
                _settings = ImeSettingsStore.Load(_preferences);
                break;
            case "主题":
                bool currentlyDark = _settings.ResolveDark(Resources);
                ThemeMode nextTheme = currentlyDark ? ThemeMode.Light : ThemeMode.Dark;
                ImeSettingsStore.SaveThemeMode(_preferences, nextTheme);
                _settings = ImeSettingsStore.Load(_preferences);
                ApplyNavigationBarStyle();
                break;
            default:
                if (IsChinese && key.Length == 1 &&
                    (char.IsAsciiLetterLower(key[0]) ||
                     (key == "'" && _engine.HasActiveComposition) ||
                     (key == ";" && _scheme.ShowSemicolonKey && _engine.InputMode != InputMode.QuanpinOnly &&
                      _engine.HasActiveComposition)))
                {
                    _engine.ProcessChar(key[0]);
                }
                else
                {
                    connection.BeginBatchEdit();
                    try
                    {
                        FlushComposition(connection);
                        _engine.ResetInputContext();
                        string toCommit = key == "smart_punct"
                            ? (IsChinese ? "，" : ".")
                            : key;
                        CommitText(connection, toCommit);
                    }
                    finally
                    {
                        connection.EndBatchEdit();
                    }
                }
                break;
        }
        UpdateKeyboard();
    }

    private void OpenSettings()
    {
        try
        {
            var intent = new Intent(this, typeof(SettingsActivity));
            intent.AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop);
            StartActivity(intent);
        }
        catch (Exception ex)
        {
            Log.Warn(LogTag, $"Failed to open settings: {ex.Message}");
        }
    }

    private bool IsChinese => _chinese && !_asciiField;

    private void ChangeEnginePage(int delta)
    {
        if (delta > 0) _engine.NextPage();
        else if (delta < 0) _engine.PrevPage();
        UpdateKeyboard();
    }

    private void SelectCandidate(int index)
    {
        if (CurrentInputConnection is { } connection && _engine.SelectCandidate(index) is { } text)
        {
            if (!CommitText(connection, text))
            {
                _engine.NotifyPostCommitBackspace();
                _engine.ResetInputContext();
            }
            UpdateKeyboard();
        }
    }

    private void FlushComposition(IInputConnection connection)
    {
        while (_engine.HasActiveComposition)
        {
            string? text = _engine.CommitHighlighted() ?? _engine.CommitRawEnglish();
            if (text is null || !CommitText(connection, text))
            {
                _engine.NotifyPostCommitBackspace();
                _engine.ResetInputContext();
                return;
            }
        }
    }

    private bool CommitText(IInputConnection connection, string text)
    {
        int start = _expectedSelection >= 0 ? _expectedSelection : Math.Min(_selectionStart, _selectionEnd);
        if (!connection.CommitText(text, 1)) return false;
        if (start >= 0) _expectedSelection = start + text.Length;
        return true;
    }

    private void EndSession()
    {
        _engine.ResetInputContext();
        _expectedSelection = -1;
        if (_lexicon.UnsavedLearningOps > 0) _lexicon.SaveUserDict(_userDictPath);
    }

    private void RequestHide() => RequestHideSelf(0);

    private void UpdateKeyboard()
    {
        if (_keyboard is null) return;
        bool dark = _settings.ResolveDark(Resources);
        string modeBadge = ImeSettingsStore.GetInputModeShortLabel(_engine.InputMode, _scheme);
        _keyboard.SetState(
            _engine.GetViewState(),
            _engine.HasActiveComposition,
            IsChinese,
            _asciiField,
            _settings.ShowHints,
            _settings.KeyPopupPreview,
            _settings.HapticFeedback,
            dark,
            _settings.BodyHeightDp,
            modeBadge,
            _enterLabel,
            _enterAction.HasValue);
    }

    private void InstallPackagedLexicon(string cachePath, string grammarPath, long packageStamp)
    {
        try
        {
            ExtractAsset(LexiconName, cachePath);
            if (!File.Exists(grammarPath) && Assets!.List("")!.Contains(GrammarName, StringComparer.Ordinal))
                ExtractAsset(GrammarName, grammarPath);

            if (_destroyed) return;
            int entries = _lexicon.LoadBinaryCache(cachePath, grammarPath);
            if (entries > 0)
            {
                _preferences.Edit()!
                    .PutLong("lexiconPackageStamp", packageStamp)!
                    .PutInt(ImeSettingsStore.KeyLexiconEntries, entries)!
                    .Apply();
                Log.Info(LogTag, $"Loaded {entries} mapped entries");
            }
            else
                Log.Warn(LogTag, "Precompiled dictionary could not be mapped");
        }
        catch (ObjectDisposedException) when (_destroyed) { }
        catch (Exception ex) when (ex is IOException or Java.IO.IOException or UnauthorizedAccessException)
        {
            Log.Warn(LogTag, $"Precompiled dictionary extraction failed: {ex.GetType().Name}");
        }
    }

    private void ExtractAsset(string name, string destination)
    {
        string staged = $"{destination}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (Stream asset = Assets!.Open(name))
            using (FileStream output = File.Create(staged))
                asset.CopyTo(output);
            File.Move(staged, destination, overwrite: true);
        }
        finally
        {
            File.Delete(staged);
        }
    }
}
