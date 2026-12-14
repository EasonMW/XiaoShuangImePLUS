using System.Diagnostics;
using System.Text;
using ShuangpinIme.Core.Text;
using static ShuangpinIme.Windows.Native.Win32;

namespace ShuangpinIme.Windows.App;

internal sealed partial class ImeHostApp
{
    private Process? _warmVoice;
    private int _voiceGeneration;
    private VoiceCorrectionTable _voiceCorrections = VoiceCorrectionTable.Empty;
    private DateTime _voiceCorrectionsStamp = DateTime.MinValue;
    private VoicePhraseCorrector? _voicePhraseCorrector;

    internal VoicePhraseCorrector VoicePhrases => _voicePhraseCorrector ??= new VoicePhraseCorrector(_lexicon);

    internal string VoiceCorrectionsPath => Path.Combine(_baseDir, "voice_corrections.txt");
    internal VoiceCorrectionTable VoiceCorrections => GetVoiceCorrections();

    internal VoiceCorrectionTable GetVoiceCorrections(bool forceReload = false)
    {
        try
        {
            string path = VoiceCorrectionsPath;
            if (!File.Exists(path))
            {
                _voiceCorrections = VoiceCorrectionTable.Empty;
                _voiceCorrectionsStamp = DateTime.MinValue;
                return _voiceCorrections;
            }
            DateTime stamp = File.GetLastWriteTimeUtc(path);
            if (!forceReload && stamp == _voiceCorrectionsStamp) return _voiceCorrections;
            string text = File.ReadAllText(path, Encoding.UTF8);
            _voiceCorrections = VoiceCorrectionTable.Parse(text);
            _voiceCorrectionsStamp = stamp;
            return _voiceCorrections;
        }
        catch
        {
            return _voiceCorrections;
        }
    }

    internal string OpenVoiceCorrectionsFile()
    {
        try
        {
            string path = VoiceCorrectionsPath;
            if (!File.Exists(path))
                File.WriteAllText(path, VoiceCorrectionTable.DefaultTemplate + Environment.NewLine, new UTF8Encoding(false));
            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
            return "已用记事本打开词表，保存后自动生效";
        }
        catch
        {
            return "无法打开词表文件";
        }
    }

    internal string AddVoiceCorrectionsFromClipboard(nint ownerHwnd)
    {
        string? clip = TryReadClipboardText(ownerHwnd);
        if (string.IsNullOrWhiteSpace(clip))
            return "剪贴板为空，请先复制如「小霜/小爽=小双」";
        return MergeVoiceCorrectionLines(clip);
    }

    internal string AddSampleVoiceCorrections() => MergeVoiceCorrectionLines(VoiceCorrectionTable.SampleRules);

    internal string MergeVoiceCorrectionLines(string lines)
    {
        var added = VoiceCorrectionTable.Parse(lines);
        if (added.EntryCount == 0)
            return "未识别到有效规则，格式如：小霜/小爽=小双";
        var current = GetVoiceCorrections(forceReload: true).Entries.ToList();
        int addedCount = 0;
        foreach (var entry in added.Entries)
        {
            bool exists = current.Any(e =>
                string.Equals(e.Target, entry.Target, StringComparison.Ordinal) &&
                e.Sources.SequenceEqual(entry.Sources, StringComparer.OrdinalIgnoreCase));
            if (!exists)
            {
                current.Add(entry);
                addedCount++;
            }
        }
        SaveVoiceCorrections(current);
        return addedCount > 0 ? $"已添加 {addedCount} 条规则，共 {current.Count} 条" : "这些规则已存在";
    }

    internal string DeleteVoiceCorrectionAt(int index)
    {
        var current = GetVoiceCorrections(forceReload: true).Entries.ToList();
        if (index < 0 || index >= current.Count) return "";
        string removed = current[index].DisplayLine;
        current.RemoveAt(index);
        SaveVoiceCorrections(current);
        return $"已删除：{removed}";
    }

    private void SaveVoiceCorrections(IReadOnlyList<VoiceCorrectionEntry> entries)
    {
        try
        {
            string path = VoiceCorrectionsPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, VoiceCorrectionTable.Serialize(entries), new UTF8Encoding(false));
            GetVoiceCorrections(forceReload: true);
        }
        catch { }
    }

    internal void PrewarmVoice()
    {
        if (!VoiceInstalled || _warmVoice is { HasExited: false }) return;
        _ = WarmVoice();
    }

    private Process? WarmVoice()
    {
        if (_warmVoice is { HasExited: false }) return _warmVoice;
        ReleaseVoice();
        string folder = Path.Combine(AppContext.BaseDirectory, "voice");
        string exe = Path.Combine(folder, "XiaoShuangVoice.exe");
        string models = Path.Combine(folder, "model");
        if (!File.Exists(exe) || !File.Exists(Path.Combine(models, "model.int8.onnx")) ||
            !File.Exists(Path.Combine(models, "tokens.txt"))) return null;
        var start = new ProcessStartInfo(exe)
        {
            WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.ArgumentList.Add(models);
        start.ArgumentList.Add("--worker");
        try
        {
            _warmVoice = Process.Start(start) ?? throw new InvalidOperationException();
            _ = _warmVoice.StandardError.ReadToEndAsync();
            _ = ExpireVoiceAsync(++_voiceGeneration, _shutdown.Token);
            return _warmVoice;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }

    private async Task ExpireVoiceAsync(int generation, CancellationToken shutdown)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(5), shutdown); }
        catch (OperationCanceledException) { return; }
        PostToUi(() =>
        {
            if (generation == _voiceGeneration && _voiceStop == null) ReleaseVoice();
        });
    }

    private void ReleaseVoice()
    {
        var process = _warmVoice;
        _warmVoice = null;
        if (process == null) return;
        try { if (!process.HasExited) process.Kill(); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        process.Dispose();
    }

    private unsafe void VoiceNotice(string message)
    {
        if (_config.VoiceOverlay && _hudHwnd != 0)
        {
            FlashVoice(message);
            return;
        }
        if (!_trayAdded) return;
        var data = new NOTIFYICONDATAW
        {
            cbSize = (uint)sizeof(NOTIFYICONDATAW), hWnd = _hudHwnd, uID = TrayIconId,
            uFlags = NIF_INFO, dwInfoFlags = NIIF_INFO | NIIF_NOSOUND
        };
        "小双语音输入".AsSpan().CopyTo(new Span<char>(data.szInfoTitle, 64));
        message.AsSpan(0, Math.Min(255, message.Length)).CopyTo(new Span<char>(data.szInfo, 256));
        Shell_NotifyIconW(NIM_MODIFY, &data);
    }
}
