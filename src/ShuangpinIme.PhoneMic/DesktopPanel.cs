using System.Diagnostics;
using System.Drawing;
using System.Net;
using System.Net.Http;
using System.Windows.Forms;

internal sealed partial class DesktopPanel : Form
{
    private readonly ComboBox client = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
    private readonly ComboBox mode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
    private readonly ComboBox adapter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 370 };
    private readonly Label instructions = new() { AutoSize = true, MaximumSize = new Size(545, 0), Padding = new Padding(0, 5, 0, 8) };
    private readonly Label status = new() { AutoSize = true, Text = "正在检查连接…" };
    private readonly PictureBox qr = new() { Width = 250, Height = 250, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
    private readonly Button generate = new() { Text = "生成配对码", AutoSize = true, Enabled = false };
    private readonly Button copy = new() { Text = "复制 App 配对码", AutoSize = true, Enabled = false };
    private readonly Button refresh = new() { Text = "刷新连接", AutoSize = true };
    private readonly Button stop = new() { Text = "结束配对", AutoSize = true };
    private readonly System.Windows.Forms.Timer poll = new() { Interval = 600 };
    private readonly HttpClient http = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(3) };
    private Process? backend;
    private Uri? endpoint;
    private string? key, pairingText;
    private bool busy, reading, closing, updateStatus;
    private List<Route> routes = [];
    private WebConfig? web;

    private sealed record Route(string Key, string Client, string Kind, string Label, string Ip) { public override string ToString() => Label; }
    private sealed record WebConfig(string Pfx, string Password, string Mode, string Ip, string Name);
    private static readonly string[] Modes = ["wifi", "bt", "usb", "adb", "serial"];

    public static void Run(bool smoke, bool embedded)
    {
        Exception? failure = null;
        var sta = new Thread(() =>
        {
            try
            {
                ApplicationConfiguration.Initialize();
                if (smoke)
                {
                    using var panel = new DesktopPanel();
                    if (panel.mode.Items.Count != 5 || panel.generate.Enabled)
                        throw new InvalidOperationException("Five modes must be visible, with pairing disabled when offline.");
                    panel.routes = [new Route("app-0", "app", "wifi", "Wi-Fi · test", "192.168.10.1"),
                                    new Route("app-1", "app", "bt", "Bluetooth PAN · test", "192.168.10.2"),
                                    new Route("app-2", "app", "usb", "USB · test", "192.168.10.3"),
                                    new Route("app-usb", "app", "adb", "USB · test", "phone"),
                                    new Route("serial-COM7", "app", "serial", "SPP · test", "COM7")];
                    for (int i = 0; i < Modes.Length; i++)
                    {
                        panel.mode.SelectedIndex = i; panel.SelectRoutes();
                        if (!panel.generate.Enabled || panel.adapter.SelectedItem is not Route r || r.Kind != Modes[i])
                            throw new InvalidOperationException("Wrong adapter filter.");
                    }
                    panel.mode.SelectedIndex = 0;
                    panel.client.SelectedIndex = 1;
                    if (panel.generate.Enabled || !panel.instructions.Text.Contains("HTTPS"))
                        throw new InvalidOperationException("Web TLS requirements not shown.");
                    Console.WriteLine("PASS native settings: five modes, adapter states, and web fallback");
                }
                else if (embedded)
                {
                    using var panel = new DesktopPanel();
                    panel.RunEmbedded();
                }
                else Application.Run(new DesktopPanel());
            }
            catch (Exception e) { failure = e; }
        });
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start(); sta.Join();
        if (failure is not null) throw new InvalidOperationException("Phone microphone settings failed.", failure);
    }

    private DesktopPanel()
    {
        Text = "小双输入法 PLUS · 手机麦克风"; ClientSize = new Size(570, 500);
        MinimumSize = new Size(510, 450); StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 10);
        var root = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown,
            WrapContents = false, Padding = new Padding(16)
        };
        Controls.Add(root);
        root.Controls.Add(new Label { Text = "手机麦克风", AutoSize = true, Font = new Font(Font.FontFamily, 16, FontStyle.Bold) });
        client.Items.AddRange(["安卓 App", "手机网页"]); client.SelectedIndex = 0;
        mode.Items.AddRange(["Wi-Fi / 局域网", "蓝牙 PAN", "USB 网络共享", "USB 直连", "蓝牙串口"]); mode.SelectedIndex = 0;
        root.Controls.Add(Row(new Label { Text = "手机端", AutoSize = true, Padding = new Padding(0, 7, 0, 0) }, client,
                              new Label { Text = "连接方式", AutoSize = true, Padding = new Padding(10, 7, 0, 0) }, mode, refresh));
        root.Controls.Add(Row(new Label { Text = "电脑网卡", AutoSize = true, Padding = new Padding(0, 7, 0, 0) }, adapter));
        root.Controls.Add(instructions);
        var webSettings = new Button { Text = "网页 HTTPS 设置…", AutoSize = true };
        root.Controls.Add(Row(generate, stop, copy, webSettings));
        root.Controls.Add(status);root.Controls.Add(qr); qr.Visible = false;
        client.SelectedIndexChanged += (_, _) => { webSettings.Visible = client.SelectedIndex == 1; if (client.SelectedIndex == 1 && mode.SelectedIndex >= 3) mode.SelectedIndex = 0; SelectRoutes(); };
        webSettings.Visible = false;
        mode.SelectedIndexChanged += async (_, _) =>
        {
            if (mode.SelectedIndex >= 3) client.SelectedIndex = 0;
            SelectRoutes();
            if (IsHandleCreated) await ScanDirect();
        };
        adapter.SelectedIndexChanged += (_, _) => generate.Enabled = !busy && !updateStatus && adapter.SelectedItem is Route;
        refresh.Click += async (_, _) => await RestartAsync();
        generate.Click += async (_, _) => await GenerateAsync();
        stop.Click += async (_, _) => await StopPairAsync();
        copy.Click += (_, _) =>
        {
            if (pairingText is null) return;
            try { Clipboard.SetText(pairingText); status.Text = "配对码已复制，请到手机 App 粘贴。"; }
            catch (System.Runtime.InteropServices.ExternalException) { status.Text = "剪贴板暂时不可用，请直接扫码。"; }
        };
        webSettings.Click += async (_, _) => { if (!busy && EditWeb()) await RestartAsync(); };
        poll.Tick += async (_, _) => await RefreshStatusAsync();
        Shown += async (_, _) => { WatchDevices(); await RestartAsync(); };
        FormClosed += (_, _) =>
        {
            ShutdownPanel();
        };
    }

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 3, 0, 3) };
        row.Controls.AddRange(controls); return row;
    }

    private void SelectRoutes()
    {
        if (mode.SelectedIndex < 0 || client.SelectedIndex < 0) return;
        string transport = Modes[mode.SelectedIndex], target = client.SelectedIndex == 0 ? "app" : "web";
        var found = routes.Where(r => r.Client == target && r.Kind == transport).ToArray();
        var previous = (adapter.SelectedItem as Route)?.Ip;
        adapter.Items.Clear(); adapter.Items.AddRange(found);
        if (found.Length > 0) adapter.SelectedIndex = Math.Max(0, Array.FindIndex(found, r => r.Ip == previous));
        generate.Enabled = !busy && !updateStatus && found.Length > 0;
        mode.Enabled = client.Enabled = adapter.Enabled = !busy && !updateStatus;
        refresh.Enabled = !busy && !updateStatus;
        instructions.Text = transport == "adb" ? (found.Length == 0 ? adbHint : "USB 调试已授权。使用新版安卓 App 扫码，无需开启网络共享。") :
            transport == "serial" ? (found.Length == 0 ? "未检测到串口，请插入蓝牙串口适配器。" :
            "请核对适配器端口，手机先在系统蓝牙中配对，再用 App 扫码。\n实验功能，需要经典蓝牙 SPP 双向透传，115200 波特率。") :
            found.Length > 0 ? "网卡已就绪，请确认手机和电脑在同一网络。" :
            target == "web" && routes.Any(r => r.Kind == transport) ? "手机网页需要受信任的 HTTPS 证书，请打开高级设置。" :
            MicDevices.Hint(transport);
    }

    private HttpRequestMessage Request(HttpMethod method, string path)
    {
        var req = new HttpRequestMessage(method, new Uri(endpoint!, path));
        req.Headers.Add("X-Mic-Key", key);
        return req;
    }

    private async Task RestartAsync()
    {
        if (busy || closing) return;
        busy = true; reading = false; updateStatus = false; refresh.Enabled = false; generate.Enabled = false; stop.Enabled = false;
        status.Text = "正在刷新网卡…";
        ClearQr(); poll.Stop(); await RemoveTunnel(); StopBackend();
        routes = []; SelectRoutes();
        try
        {
            if (Environment.ProcessPath is not { } executable) throw new InvalidOperationException();
            var start = new ProcessStartInfo(executable)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                RedirectStandardError = true, WorkingDirectory = AppContext.BaseDirectory
            };
            start.ArgumentList.Add("--serve");
            if (web is { } cfg)
            {
                foreach (string m in Modes)
                {
                    start.Environment.Remove($"XIAOSHUANG_MIC_{m.ToUpperInvariant()}_IP");
                    start.Environment.Remove($"XIAOSHUANG_MIC_{m.ToUpperInvariant()}_NAME");
                }
                start.Environment["XIAOSHUANG_MIC_PFX"] = cfg.Pfx;
                start.Environment["XIAOSHUANG_MIC_PFX_PASSWORD"] = cfg.Password;
                string p = $"XIAOSHUANG_MIC_{cfg.Mode.ToUpperInvariant()}";
                start.Environment[p + "_IP"] = cfg.Ip;
                if (cfg.Name.Length != 0) start.Environment[p + "_NAME"] = cfg.Name;
            }

            backend = Process.Start(start) ?? throw new InvalidOperationException();
            var proc = backend;
            _ = proc.StandardError.ReadToEndAsync();
            string? line = await proc.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
            if (closing) return;
            if (line?.StartsWith("DESKTOP=", StringComparison.Ordinal) != true ||
                !Uri.TryCreate(line[8..], UriKind.Absolute, out var address) ||
                address.Scheme != "http" || address.Host != "127.0.0.1" ||
                !address.Query.StartsWith("?key=", StringComparison.Ordinal))
                throw new InvalidOperationException("No backend address");
            key = address.Query[5..]; endpoint = new Uri(address.GetLeftPart(UriPartial.Authority));
            using var get = Request(HttpMethod.Get, "/desktop/routes");
            using var response = await http.SendAsync(get);
            response.EnsureSuccessStatusCode();
            string data = await response.Content.ReadAsStringAsync();
            if (closing) return;
            routes = data.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split('\t'))
                .Where(x => x.Length == 5).Select(x => new Route(x[0], x[1], x[2], x[3], x[4])).ToList();
            Console.WriteLine(line); Console.Out.Flush();
            status.Text = routes.All(r => r.Kind == "loop") ? "等待网络连接…" : "选择连接方式，再生成配对码。";
            poll.Start();
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or TimeoutException or HttpRequestException or System.ComponentModel.Win32Exception or OperationCanceledException)
        {
            if (!closing) status.Text = "无法启动服务。若刚配置网页，请检查 PFX、密码、地址和证书名称。";
            StopBackend();
        }
        finally
        {
            busy = false;
            if (!closing) { refresh.Enabled = true; stop.Enabled = endpoint is not null; SelectRoutes(); _ = ScanDirect(); }
        }
    }

    private void StopBackend()
    {
        Console.WriteLine("DISCONNECTED"); Console.Out.Flush();
        key = null; endpoint = null;
        if (backend is not { } p) return;
        backend = null;
        using (p)
        {
            try { if (!p.HasExited) p.Kill(entireProcessTree: true); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }

    private bool EditWeb()
    {
        using var dialog = new Form { Text = "网页 HTTPS 设置", ClientSize = new Size(470, 305), FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false };
        var fields = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), FlowDirection = FlowDirection.TopDown, WrapContents = false };
        dialog.Controls.Add(fields);
        fields.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(430, 0), Text = "仅手机网页需要手机已信任的 PFX。应用后会断开现有配对；证书密码只用于本次运行，不保存。" });
        var pfx = new TextBox { Width = 293, Text = web?.Pfx ?? Environment.GetEnvironmentVariable("XIAOSHUANG_MIC_PFX") ?? "" };
        var password = new TextBox { Width = 293, UseSystemPasswordChar = true, Text = web?.Password ?? "" };
        var host = new TextBox { Width = 293, Text = web?.Name ?? "" };
        var ip = new TextBox { Width = 293, Text = (adapter.SelectedItem as Route)?.Ip ?? web?.Ip ?? "" };
        var browse = new Button { Text = "选择 PFX…", AutoSize = true };
        browse.Click += (_, _) => { using var picker = new OpenFileDialog { Filter = "PFX 文件|*.pfx;*.p12", CheckFileExists = true }; if (picker.ShowDialog(dialog) == DialogResult.OK) pfx.Text = picker.FileName; };
        fields.Controls.Add(Row(pfx, browse));
        fields.Controls.Add(Row(new Label { Text = "证书密码（可空）", AutoSize = true }, password));
        fields.Controls.Add(Row(new Label { Text = "本机 IPv4 地址", AutoSize = true }, ip));
        fields.Controls.Add(Row(new Label { Text = "证书域名（可空）", AutoSize = true }, host));
        var apply = new Button { Text = "应用并刷新", AutoSize = true };
        var cancel = new Button { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel };
        fields.Controls.Add(Row(apply, cancel)); dialog.CancelButton = cancel;
        apply.Click += (_, _) =>
        {
            if (!File.Exists(pfx.Text.Trim()) || !IPAddress.TryParse(ip.Text.Trim(), out var address) ||
                address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork || IPAddress.IsLoopback(address))
            { MessageBox.Show(dialog, "请选择有效 PFX 并填写电脑网卡的 IPv4 地址。"); return; }
            web = new WebConfig(pfx.Text.Trim(), password.Text, Modes[mode.SelectedIndex], address.ToString(), host.Text.Trim());
            dialog.DialogResult = DialogResult.OK;
        };
        return dialog.ShowDialog(Visible ? this : null) == DialogResult.OK;
    }

    private async Task GenerateAsync()
    {
        if (busy || adapter.SelectedItem is not Route route || endpoint is null) return;
        busy = true; mode.Enabled = client.Enabled = adapter.Enabled = false;
        generate.Enabled = false; refresh.Enabled = false; stop.Enabled = false;
        ClearQr();
        try
        {
            if (route.Kind == "adb")
            {
                string port = "tcp:" + routes.Single(r => r.Kind == "loop").Ip;
                await Adb("-s", route.Ip, "reverse", "--no-rebind", port, port);
                tunnel = (route.Ip, port);
                if (closing) { await RemoveTunnel(); return; }
            }
            using var req = Request(HttpMethod.Post, "/desktop/pair?format=png&mode=" + Uri.EscapeDataString(route.Key));
            using var response = await http.SendAsync(req);
            response.EnsureSuccessStatusCode();
            byte[] image = await response.Content.ReadAsByteArrayAsync();
            if (closing) return;
            using var stream = new MemoryStream(image);
            using var bmp = Image.FromStream(stream);
            qr.Image = new Bitmap(bmp); qr.Visible = true;
            modules = ReadModules(bmp);
            pairingText = response.Headers.TryGetValues("X-Mic-App-Pair", out var values) ? values.SingleOrDefault() : null;
            copy.Enabled = pairingText is not null;
            updateStatus = true; status.Text = "请在手机扫码并授权。";
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or HttpRequestException or OperationCanceledException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            await RemoveTunnel();
            if (!closing) status.Text = route.Kind switch
            {
                "adb" => "USB 转发失败，请确认手机授权后刷新连接。",
                "serial" => "无法打开串口，请检查端口是否被占用。",
                _ => "无法生成配对码，请刷新连接。"
            };
        }
        finally { busy = false; if(!closing){refresh.Enabled=true;stop.Enabled=endpoint is not null;SelectRoutes();} }
    }

    private async Task StopPairAsync()
    {
        if (busy || endpoint is null) return;
        busy = true; updateStatus = false; ClearQr(); generate.Enabled = false; refresh.Enabled = false; stop.Enabled = false;
        await RemoveTunnel();
        try { using var req = Request(HttpMethod.Post, "/desktop/stop"); using var rsp = await http.SendAsync(req); rsp.EnsureSuccessStatusCode(); if(!closing)status.Text = "已结束配对。"; }
        catch (Exception e) when (e is InvalidOperationException or HttpRequestException or OperationCanceledException)
        { if(!closing){poll.Stop();StopBackend();routes=[];status.Text = "已停止连接服务，请刷新后再配对。";} }
        finally { busy = false; if(!closing){refresh.Enabled=true;stop.Enabled=endpoint is not null;SelectRoutes();} }
    }

    private async Task RefreshStatusAsync()
    {
        if (closing || busy || reading || endpoint is null || !updateStatus) return;
        reading = true;
        var saved = endpoint;
        try
        {
            using var req = Request(HttpMethod.Get, "/desktop/status"); using var rsp = await http.SendAsync(req);
            if (!rsp.IsSuccessStatusCode) return;
            string state = await rsp.Content.ReadAsStringAsync();
            if (closing || busy || endpoint != saved || !updateStatus) return;
            if (state != "waiting") ClearQr();
            if (state == "empty") { updateStatus = false; await RemoveTunnel(); SelectRoutes(); }
            status.Text = state switch
            {
                "connecting" => "扫码成功，正在等待手机连接…",
                "offline" => "手机暂时离线。请检查手机连接，或结束配对后重新扫码。",
                "ready" => "手机麦克风已在线。按语音快捷键开始听写。",
                "recording" => "正在用手机录音。再按语音快捷键结束。",
                "waiting" => "等待手机扫码和授权。",
                _ => "未连接或配对码已过期。"
            };
        }
        catch (Exception e) when (e is InvalidOperationException or HttpRequestException or OperationCanceledException) { }
        finally { reading = false; }
    }

    private void ClearQr()
    {
        modules = ""; qr.Visible = false;
        var previous = qr.Image;qr.Image = null;previous?.Dispose();
        pairingText = null;copy.Enabled = false;
    }
}
