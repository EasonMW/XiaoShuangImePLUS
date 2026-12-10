using Android.App;
using Android.Content;
using Android.InputMethodServices;
using Android.Text;
using Android.Util;
using Android.Views;
using Android.Views.InputMethods;
using Keycode = Android.Views.Keycode;
using ShuangpinIme.Core.Engine;
using ShuangpinIme.Core.Lexicon;
using ShuangpinIme.Core.Models;
using ShuangpinIme.Core.Schemes;

namespace ShuangpinIme.Android;

[Service(Name = ComponentName, Label = "@string/ime_name", Exported = true,
    Permission = "android.permission.BIND_INPUT_METHOD")]
[IntentFilter(["android.view.InputMethod"])]
[MetaData("android.view.im", Resource = "@xml/input_method")]
public sealed class ShuangpinInputMethod : InputMethodService
{
    private const string ComponentName = "com.xiaoshuang.ime.ShuangpinInputMethod";
    private const string LogTag = "XiaoShuangIme";
    private const string LexiconName = "lexicon.bin";
    private const string GrammarName = "wanxiang-lts-zh-hans.gram";
    private readonly LexiconStore _lexicon = new();
    private readonly ShuangpinScheme _scheme = SchemeCatalog.CreateXiaohe();
    private ImeEngine _engine = null!;
    private ISharedPreferences _preferences = null!;
    private KeyboardCanvasView? _keyboard;
    private string _userDictPath = "";
    private bool _showHints;
    private bool _darkTheme;
    private bool _chinese = true;
    private bool _asciiField;
    private bool _numericField;
    private volatile bool _destroyed;
    private int _selectionStart;
    private int _selectionEnd;
    private int _expectedSelection = -1;
    private ImeAction? _enterAction;
    private string _enterLabel = "换行 ↵";

    public override void OnCreate()
    {
        base.OnCreate();
        _preferences = GetSharedPreferences("ime", FileCreationMode.Private)!;
        _engine = new ImeEngine(_lexicon, _scheme) { PageSize = 100 };
        var mode = (InputMode)_preferences.GetInt("mode", (int)InputMode.HybridShuangpinAndQuanpin);
        if (mode is InputMode.ShuangpinOnly or InputMode.QuanpinOnly)
            _engine.InputMode = mode;
        _showHints = _preferences.GetBoolean("hints", false);
        bool systemDark = (Resources?.Configuration?.UiMode & global::Android.Content.Res.UiMode.NightMask) ==
            global::Android.Content.Res.UiMode.NightYes;
        _darkTheme = _preferences.GetBoolean("dark", systemDark);
        _userDictPath = Path.Combine(FilesDir!.AbsolutePath, "learning.json");
        _lexicon.LoadUserDict(_userDictPath);

        string cachePath = Path.Combine(NoBackupFilesDir!.AbsolutePath, LexiconName);
        string grammarPath = Path.Combine(FilesDir.AbsolutePath, GrammarName);
        long packageStamp = File.GetLastWriteTimeUtc(ApplicationInfo!.SourceDir!).Ticks;
        if (_preferences.GetLong("lexiconPackageStamp", -1) != packageStamp ||
            _lexicon.LoadBinaryCache(cachePath, grammarPath) == 0)
        {
            _ = Task.Run(() => InstallPackagedLexicon(cachePath, grammarPath, packageStamp));
        }
    }

    public override View OnCreateInputView()
    {
        _keyboard = new KeyboardCanvasView(this, _scheme, OnKey, SelectCandidate, RequestHide);
        UpdateKeyboard();
        return _keyboard;
    }

    public override bool OnEvaluateFullscreenMode() => false;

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
        ConfigureEditor(attribute);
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
        EndSession();
        _keyboard = null;
        _lexicon.Dispose();
        base.OnDestroy();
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
        _engine.LearnFromCommits = !privateField &&
            !(OperatingSystem.IsAndroidVersionAtLeast(26) && flags.HasFlag(ImeFlags.NoPersonalizedLearning));

        _enterAction = null;
        _enterLabel = "换行 ↵";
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
            case "双拼":
            case "全拼":
            case "混输":
                FlushComposition(connection);
                _engine.ResetInputContext();
                _engine.InputMode = key switch
                {
                    "双拼" => InputMode.ShuangpinOnly,
                    "全拼" => InputMode.QuanpinOnly,
                    _ => InputMode.HybridShuangpinAndQuanpin
                };
                _chinese = true;
                _preferences.Edit()!.PutInt("mode", (int)_engine.InputMode)!.Apply();
                break;
            case "提示":
                _showHints = !_showHints;
                _preferences.Edit()!.PutBoolean("hints", _showHints)!.Apply();
                break;
            case "主题":
                _darkTheme = !_darkTheme;
                _preferences.Edit()!.PutBoolean("dark", _darkTheme)!.Apply();
                break;
            default:
                if (IsChinese && key.Length == 1 &&
                    (char.IsAsciiLetterLower(key[0]) || (key == "'" && _engine.HasActiveComposition)))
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
                        CommitText(connection, key == "," && IsChinese ? "，" : key);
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

    private bool IsChinese => _chinese && !_asciiField;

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

    private void UpdateKeyboard() => _keyboard?.SetState(_engine.GetViewState(), _engine.HasActiveComposition,
        IsChinese, _asciiField, _showHints, _darkTheme, _enterLabel, _enterAction.HasValue);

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
                _preferences.Edit()!.PutLong("lexiconPackageStamp", packageStamp)!.Apply();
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
