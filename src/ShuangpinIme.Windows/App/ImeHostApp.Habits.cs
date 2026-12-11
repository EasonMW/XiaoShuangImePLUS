using System.Diagnostics;
using ShuangpinIme.Core.Models;
using ShuangpinIme.Core.Pinyin;
using static ShuangpinIme.Windows.Native.Win32;

namespace ShuangpinIme.Windows.App;

internal sealed unsafe partial class ImeHostApp
{
    private static readonly string[] SensitiveTitleTerms =
        ["登录", "登入", "密码", "无痕", "隐私浏览", "log in", "login", "sign in", "password", "incognito", "inprivate", "private browsing"];
    private uint _learningProcessId;
    private string _learningProcessName = "";

    public int LearnedSentenceCount => _lexicon.Habits.SentenceCount;
    public IReadOnlyList<LearnedSentence> GetLearnedSentences() => _lexicon.Habits.GetSentences();
    public string AppSceneLabel => !_config.AppHabitsEnabled ? "已关闭" : _engine.AppScene switch
    {
        "chat" => "社交",
        "code" => "编程",
        "doc" => "办公",
        _ => "通用"
    };

    public bool IsFuzzyPairActive(string pair) => _engine.IsFuzzyPairActive(pair);
    public int GetFuzzyCount(string pair) => _lexicon.Habits.GetFuzzyCount(pair);

    private void SyncHabitConfig()
    {
        _config.FuzzyOverrides ??= new(StringComparer.Ordinal);
        _engine.SentenceMemoryEnabled = _config.SentenceMemoryEnabled;
        _engine.AppHabitsEnabled = _config.AppHabitsEnabled;
        _engine.AdaptiveFuzzyEnabled = _config.AdaptiveFuzzyEnabled;
        _engine.SymbolCandidatesEnabled = _config.SymbolCandidatesEnabled;
        _engine.FuzzyOverrides = _config.FuzzyOverrides;
    }

    public void ToggleSentenceMemory()
    {
        _engine.EndHabitSentence();
        _config.SentenceMemoryEnabled = !_config.SentenceMemoryEnabled;
        ApplyHabitSettings();
    }

    public void ToggleAppHabits()
    {
        _config.AppHabitsEnabled = !_config.AppHabitsEnabled;
        ApplyHabitSettings();
    }

    public void ToggleAdaptiveFuzzy()
    {
        _config.AdaptiveFuzzyEnabled = !_config.AdaptiveFuzzyEnabled;
        ApplyHabitSettings();
    }

    public void ToggleSymbolCandidates()
    {
        _config.SymbolCandidatesEnabled = !_config.SymbolCandidatesEnabled;
        ApplyHabitSettings();
        RefreshCandidateWindow();
    }

    public void ToggleFuzzyPair(int index)
    {
        if ((uint)index >= FuzzyPinyin.PairNames.Count) return;
        string pair = FuzzyPinyin.PairNames[index];
        _config.FuzzyOverrides[pair] = !_engine.IsFuzzyPairActive(pair);
        ApplyHabitSettings();
    }

    private void ApplyHabitSettings()
    {
        SyncHabitConfig();
        SaveConfig();
    }

    public void ForgetLearnedSentence(LearnedSentence sentence)
    {
        _lexicon.Habits.ForgetSentence(sentence.Text, sentence.Pinyin);
        _lexicon.SaveUserDict(_userDictPath);
    }

    public void ClearHabitLearning()
    {
        _engine.ClearHabitLearning();
        _config.FuzzyOverrides.Clear();
        SaveConfig();
        _lexicon.SaveUserDict(_userDictPath);
    }

    private void UpdateLearningTarget()
    {
        var (foreground, focus) = _inputTarget;
        if (foreground == 0 || GetWindowThreadProcessId(foreground, out uint pid) == 0 || pid == Environment.ProcessId)
        {
            _engine.LearnFromCommits = false;
            return;
        }

        if (_learningProcessId != pid)
        {
            _learningProcessId = pid;
            _learningProcessName = "";
            try
            {
                using var process = Process.GetProcessById((int)pid);
                _learningProcessName = process.ProcessName.ToLowerInvariant();
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // A process may exit as focus changes.
            }
        }

        _engine.AppScene = _learningProcessName switch
        {
            "wechat" or "weixin" or "qq" or "dingtalk" or "feishu" or "lark" or "telegram" => "chat",
            "code" or "devenv" or "windowsterminal" or "pwsh" or "cmd" or "idea64" or "cursor" => "code",
            "winword" or "wps" or "excel" or "powerpnt" or "outlook" or "notion" => "doc",
            _ => "default"
        };

        bool canLearn = _learningProcessName.Length > 0 &&
            _learningProcessName is not ("1password" or "keepass" or "keepassxc" or "bitwarden") &&
            !IsSensitiveTitle(foreground) && !IsPasswordEdit(focus);
        if (_engine.LearnFromCommits != canLearn) _engine.EndHabitSentence();
        _engine.LearnFromCommits = canLearn;
    }

    private static bool IsSensitiveTitle(nint window)
    {
        char* buffer = stackalloc char[512];
        int length = GetWindowTextW(window, buffer, 512);
        var title = new ReadOnlySpan<char>(buffer, length);
        foreach (string term in SensitiveTitleTerms)
            if (title.Contains(term, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static bool IsPasswordEdit(nint focus)
    {
        const int esPassword = 0x20;
        if (focus == 0 || ((long)GetWindowLongPtrW(focus, GWL_STYLE) & esPassword) == 0) return false;
        char* buffer = stackalloc char[80];
        int length = GetClassNameW(focus, buffer, 80);
        var name = new ReadOnlySpan<char>(buffer, length);
        return name.Equals("Edit", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("WindowsForms10.EDIT.", StringComparison.OrdinalIgnoreCase);
    }
}
