using System.Net.NetworkInformation;
using System.Text;

internal sealed partial class DesktopPanel
{
    private readonly System.Windows.Forms.Timer watch = new() { Interval = 1000 };
    private int changed;
    private string modules = "", lastFrame = "";
    private int ticks;

    private void NetworkChanged(object? sender, EventArgs e) => Interlocked.Exchange(ref changed, 1);

    private void WatchDevices()
    {
        NetworkChange.NetworkAddressChanged += NetworkChanged;
        watch.Tick += async (_, _) =>
        {
            if (closing || busy || updateStatus) return;
            if (mode.SelectedIndex >= 3) { if (++ticks % 2 == 0) await ScanDirect(); }
            else if (Interlocked.Exchange(ref changed, 0) != 0) await RestartAsync();
            else if (++ticks % 3 == 0 && adapter.Items.Count == 0) SelectRoutes();
            Publish();
        };
        watch.Start();
    }

    private void ShutdownPanel()
    {
        closing = true;
        NetworkChange.NetworkAddressChanged -= NetworkChanged;
        RemoveTunnel().GetAwaiter().GetResult();
        watch.Dispose();
        poll.Dispose();
        ClearQr();
        StopBackend();
        http.Dispose();
    }

    // The local PNG endpoint emits five pixels per QR module, including quiet zones.
    private static string ReadModules(Image image)
    {
        using var bitmap = new Bitmap(image);
        var bits = new StringBuilder();
        for (int y = 2; y < bitmap.Height; y += 5)
            for (int x = 2; x < bitmap.Width; x += 5)
                bits.Append(bitmap.GetPixel(x, y).R < 128 ? '1' : '0');
        return bits.ToString();
    }

    private bool embedded;
    private void Publish()
    {
        if (!embedded || closing) return;
        var frame = string.Join("\t", "MIC", client.SelectedIndex, mode.SelectedIndex,
            adapter.SelectedItem?.ToString() ?? "", adapter.Items.Count,
            instructions.Text.Replace("\r", "").Replace('\n', '|'), status.Text,
            generate.Enabled ? 1 : 0, updateStatus ? 1 : 0, copy.Enabled ? 1 : 0, modules);
        if (frame == lastFrame) return;
        Console.WriteLine(frame);
        lastFrame = frame;
    }

    private void RunEmbedded()
    {
        embedded = true;
        Console.OutputEncoding = Encoding.UTF8;
        _ = Handle;
        BeginInvoke(async () =>
        {
            WatchDevices();
            await RestartAsync();
            Publish();
            _ = ReadCommandsAsync();
        });
        poll.Tick += (_, _) => Publish();
        Application.Run();
        ShutdownPanel();
    }

    private async Task ReadCommandsAsync()
    {
        try
        {
            while (await Task.Run(Console.ReadLine) is { } command)
            {
                if (command == "hide") { watchingDirect = false; continue; }
                if (command == "show") { watchingDirect = true; await ScanDirect(); continue; }
                if (busy) continue;
                if (command == "stop") await StopPairAsync();
                else if (command == "copy" && pairingText != null)
                {
                    try { Clipboard.SetText(pairingText); status.Text = "配对码已复制。"; }
                    catch (System.Runtime.InteropServices.ExternalException) { status.Text = "剪贴板不可用，请扫码。"; }
                }
                else if (!updateStatus)
                {
                    switch (command)
                    {
                        case "app": client.SelectedIndex = 0; break;
                        case "web": client.SelectedIndex = 1; break;
                        case "wifi": case "bt": case "usb": case "adb": case "serial": mode.SelectedIndex = Array.IndexOf(Modes, command); break;
                        case "next" when adapter.Items.Count > 1:
                            adapter.SelectedIndex = (adapter.SelectedIndex + 1) % adapter.Items.Count; break;
                        case "pair": await GenerateAsync(); break;
                        case "refresh": await RestartAsync(); break;
                        case "https":
                            watch.Stop();
                            if (EditWeb()) await RestartAsync();
                            watch.Start();
                            break;
                    }
                }
                Publish();
            }
        }
        finally { await RemoveTunnel(); Application.ExitThread(); }
    }
}
