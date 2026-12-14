using System.Diagnostics;
using System.IO.Ports;
using System.Text.RegularExpressions;

internal sealed partial class DesktopPanel
{
    private string adbHint = "正在检测 USB 调试设备…";
    private (string Device, string Port)? tunnel;
    private bool scanning;
    private bool watchingDirect = true;

    private static string? AdbPath()
    {
        string[] roots = [AppContext.BaseDirectory,
            Path.Combine(Environment.GetEnvironmentVariable("ANDROID_HOME") ?? "", "platform-tools"),
            Path.Combine(Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT") ?? "", "platform-tools"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk", "platform-tools"),
            @"C:\zandroid\sdk\platform-tools", .. (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')];
        return roots.Where(Path.IsPathFullyQualified).Select(root => Path.Combine(root, "adb.exe")).FirstOrDefault(File.Exists);
    }

    private static async Task<string> Adb(params string[] args)
    {
        var start = new ProcessStartInfo(AdbPath() ?? throw new IOException("找不到 adb.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException();
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(4500);
        try { await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { if (!process.HasExited) process.Kill(); throw new IOException("ADB 超时"); }
        await error.ConfigureAwait(false);
        if (process.ExitCode != 0) throw new IOException("ADB 命令失败");
        return await output.ConfigureAwait(false);
    }

    private async Task ScanDirect()
    {
        if (scanning || closing || updateStatus || mode.SelectedIndex < 3 || endpoint == null || !watchingDirect) return;
        scanning = true;
        var saved = endpoint;
        var kind = Modes[mode.SelectedIndex];
        List<Route> found = [];
        try
        {
            if (kind == "adb")
            {
                var local = routes.FirstOrDefault(r => r.Kind == "loop");
                adbHint = "用数据线连接并解锁手机，开启开发者选项中的 USB 调试。";
                if (AdbPath() == null) adbHint = "找不到 adb.exe，请安装 Android SDK Platform-Tools 并加入 PATH。";
                else if (local != null)
                {
                    string listing = await Adb("devices", "-l");
                    foreach (var line in listing.Split('\n'))
                    {
                        var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                        if (fields.Length < 2 || fields[0].Contains(':') || fields[0].StartsWith("emulator-")) continue;
                        if (fields[1] == "unauthorized") adbHint = "请解锁手机，确认本机的 USB 调试授权。";
                        if (fields[1] == "offline") adbHint = "USB 调试设备离线，请重新连接数据线。";
                        if (fields[1] != "device" || !fields.Any(x => x.StartsWith("usb:"))) continue;
                        var name = fields.FirstOrDefault(x => x.StartsWith("model:"))?[6..] ?? "Android";
                        found.Add(new(local.Key, "app", "adb", $"USB 直连 · {name} · {fields[0][Math.Max(0, fields[0].Length - 4)..]}", fields[0]));
                    }
                }
            }
            else
            {
                using var map = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM");
                var ports = SerialPort.GetPortNames();
                foreach (string device in (map?.GetValueNames() ?? []).OrderByDescending(d => d.Contains("Prolific", StringComparison.OrdinalIgnoreCase)))
                {
                    if (device.StartsWith(@"\Device\Serial", StringComparison.OrdinalIgnoreCase) ||
                        map?.GetValue(device) is not string port || !ports.Contains(port) || !Regex.IsMatch(port, @"^COM[1-9]\d*$")) continue;
                    string type = device.Contains("Prolific", StringComparison.OrdinalIgnoreCase) ? "Prolific" : "串口";
                    found.Add(new("serial-" + port, "app", "serial", $"{type} · {port} · 115200", port));
                }
            }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        { adbHint = "ADB 无法读取手机，请检查驱动和调试授权。"; }
        finally { scanning = false; }
        if (closing || saved != endpoint || updateStatus || busy) return;
        routes.RemoveAll(r => r.Kind == kind);
        routes.AddRange(found);
        SelectRoutes();
        Publish();
    }

    private async Task RemoveTunnel()
    {
        if (tunnel is not { } t) return;
        tunnel = null;
        try { await Adb("-s", t.Device, "reverse", "--remove", t.Port).ConfigureAwait(false); }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }
}
