using System.Diagnostics;
using System.Net;
using static ShuangpinIme.Windows.Native.Win32;

namespace ShuangpinIme.Windows.App;

internal sealed partial class ImeHostApp
{
    private const uint CmdPhoneMic = 3021;
    private static readonly HttpClient PhoneMicHttp = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(4)
    };
    private Process? _phoneMic;
    private Uri? _phoneEndpoint;
    private string? _phoneKey;

    private void OpenPhoneMic()
    {
        _settingsWindow.ShowPhoneMic();
    }

    internal string[]? MicFrame { get; private set; }
    internal bool MicInstalled => File.Exists(Path.Combine(AppContext.BaseDirectory, "phone-mic", "XiaoShuangPhoneMic.exe"));

    internal void SendMicCommand(string command)
    {
        if (_phoneMic is not { HasExited: false } active) { EnsureMic(); return; }
        try { active.StandardInput.WriteLine(command); }
        catch (Exception e) when (e is IOException or InvalidOperationException) { StopPhoneMic(); }
    }

    internal void PauseMicDiscovery()
    {
        if (_phoneMic is { HasExited: false }) SendMicCommand("hide");
    }

    internal void EnsureMic()
    {
        if (_phoneMic is { HasExited: false }) { SendMicCommand("show"); return; }
        StopPhoneMic();
        string path = Path.Combine(AppContext.BaseDirectory, "phone-mic", "XiaoShuangPhoneMic.exe");
        if (!File.Exists(path))
        {
            MessageBoxW(_hudHwnd, "当前版本未安装手机麦克风组件。", "小双 · 手机麦克风", MB_OK);
            return;
        }
        try
        {
            _phoneMic = Process.Start(new ProcessStartInfo(path, "--embedded")
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, StandardOutputEncoding = System.Text.Encoding.UTF8,
                RedirectStandardOutput = true, WorkingDirectory = Path.GetDirectoryName(path)!
            }) ?? throw new InvalidOperationException();
            _ = ReadPhoneMicAddressAsync(_phoneMic, _shutdown.Token);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            VoiceNotice("无法启动手机麦克风组件。");
        }
    }

    private async Task ReadPhoneMicAddressAsync(Process process, CancellationToken stop)
    {
        try
        {
            while (await process.StandardOutput.ReadLineAsync(stop) is { } line)
            {
                if (line.StartsWith("MIC\t", StringComparison.Ordinal))
                {
                    var fields = line.Split('\t');
                    if (fields.Length == 11) PostToUi(() =>
                    {
                        if (!ReferenceEquals(process, _phoneMic)) return;
                        MicFrame = fields;
                        _settingsWindow.RedrawIfVisible();
                    });
                    continue;
                }
                string? key = null;
                Uri? uri = null;
                if (line.StartsWith("DESKTOP=", StringComparison.Ordinal) &&
                    Uri.TryCreate(line[8..], UriKind.Absolute, out var candidate) &&
                    candidate.Scheme == "http" && candidate.Host == "127.0.0.1" &&
                    candidate.UserInfo.Length == 0 && candidate.Query.StartsWith("?key=", StringComparison.Ordinal))
                {
                    key = candidate.Query[5..];
                    if (key.Length == 48 && key.All(Uri.IsHexDigit)) uri = new Uri(candidate.GetLeftPart(UriPartial.Authority));
                }
                if (uri is null && line != "DISCONNECTED") continue;
                if (stop.IsCancellationRequested) break;
                PostToUi(() =>
                {
                    if (!ReferenceEquals(process, _phoneMic)) return;
                    _phoneEndpoint = uri; _phoneKey = key;
                    if (uri != null) PrewarmVoice();
                });
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or InvalidOperationException) { }
        if (!stop.IsCancellationRequested) PostToUi(() =>
        {
            if (ReferenceEquals(process, _phoneMic)) StopPhoneMic();
        });
    }

    private void StopPhoneMic()
    {
        _phoneEndpoint = null; _phoneKey = null;
        if (_phoneMic is not { } process) return;
        _phoneMic = null;
        MicFrame = null;
        _settingsWindow.RedrawIfVisible();
        using (process)
        {
            try
            {
                process.StandardInput.Close();
                if (!process.WaitForExit(1500)) process.Kill(entireProcessTree: true);
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or IOException) { }
        }
    }

}
