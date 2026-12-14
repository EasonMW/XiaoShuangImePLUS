using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using QRCoder;

const int maxChunk = 16 * 1024;
var lab = args.Contains("--loopback-test");
var tlsLab = args.Contains("--tls-loopback-test");
if (!lab && !tlsLab && !args.Contains("--serve"))
{
    DesktopPanel.Run(args.Contains("--ui-smoke-test"), args.Contains("--embedded"));
    return;
}
var certPath = Environment.GetEnvironmentVariable("XIAOSHUANG_MIC_PFX");
X509Certificate2? webCert = null;
X509Certificate2? appCert = null;
var phones = new List<(string Mode, IPAddress Ip, string Name, string Label, bool Native)>();
if (lab) phones.Add(("wifi", IPAddress.Loopback, "127.0.0.1", "本机测试", false));
else if (tlsLab) phones.Add(("app-0", IPAddress.Loopback, "127.0.0.1", "本机 TLS 测试", true));
else
{
    phones.Add(("app-usb", IPAddress.Loopback, "127.0.0.1", "ADB", true));
    foreach (var nic in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up))
    {
        if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
        string description = nic.Name + " " + nic.Description;
        if (description.Contains("Virtual", StringComparison.OrdinalIgnoreCase) ||
            description.Contains("VPN", StringComparison.OrdinalIgnoreCase) ||
            description.Contains("TAP", StringComparison.OrdinalIgnoreCase)) continue;
        string label = MicDevices.Kind(nic) switch
        {
            "bt" => "蓝牙 PAN",
            "usb" => "USB 网络共享",
            _ => "Wi‑Fi / 局域网"
        };
        foreach (var addr in nic.GetIPProperties().UnicastAddresses.Select(u => u.Address)
            .Where(addr => addr.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && PrivateAddress(addr)))
        {
            if (phones.Any(p => p.Ip.Equals(addr)) || phones.Count >= 12) continue;
            phones.Add(($"app-{phones.Count}", addr, addr.ToString(), $"{label} · {addr}", true));
        }
    }
    if (!string.IsNullOrEmpty(certPath))
    {
        webCert = X509CertificateLoader.LoadPkcs12FromFile(certPath,
            Environment.GetEnvironmentVariable("XIAOSHUANG_MIC_PFX_PASSWORD"));
        if (!webCert.HasPrivateKey) throw new InvalidOperationException("HTTPS certificate must have a private key.");
        foreach (var (mode, label) in new[] { ("wifi", "Wi‑Fi"), ("bt", "蓝牙 PAN"), ("usb", "USB 网络共享") })
        {
            var prefix = $"XIAOSHUANG_MIC_{mode.ToUpperInvariant()}";
            var address = Environment.GetEnvironmentVariable(prefix + "_IP");
            if (string.IsNullOrWhiteSpace(address)) continue;
            if (!IPAddress.TryParse(address, out var ip) ||
                ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork ||
                IPAddress.IsLoopback(ip) || !PrivateAddress(ip))
                throw new InvalidOperationException($"Choose a private IPv4 address for {mode}.");
            var name = Environment.GetEnvironmentVariable(prefix + "_NAME") ?? ip.ToString();
            if (Uri.CheckHostName(name) is not (UriHostNameType.Dns or UriHostNameType.IPv4))
                throw new InvalidOperationException($"Set the HTTPS certificate hostname for {mode}.");
            phones.Add((mode, ip, name, label, false));
        }
    }
}
if (phones.Any(p => p.Native))
{
    using var rsa = RSA.Create(2048);
    var req = new CertificateRequest("CN=XiaoShuang Phone Mic", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    var names = new SubjectAlternativeNameBuilder();
    foreach (var ip in phones.Where(x => x.Native).Select(x => x.Ip).Distinct()) names.AddIpAddress(ip);
    req.CertificateExtensions.Add(names.Build());
    req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
    req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
    req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));
    using var signed = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
    appCert = X509CertificateLoader.LoadPkcs12(signed.Export(X509ContentType.Pkcs12), null);
}
var builder = WebApplication.CreateSlimBuilder();
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(k =>
{
    k.AddServerHeader = false;
    k.Limits.MaxRequestBodySize = maxChunk;
    k.Limits.MaxConcurrentConnections = 16;
    k.Listen(IPAddress.Loopback, 0);
    foreach (var phone in phones)
        k.Listen(phone.Ip, 0, endpoint =>
        {
            var cert = phone.Native ? appCert : webCert;
            if (cert is not null) endpoint.UseHttps(cert);
        });
});
var app = builder.Build();
var session = new MicSession();
using var serial = new SerialMic(session);
using var sweep = new System.Threading.Timer(_ => session.Expire(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
var desktopKey = MicSession.NewKey();
var encoder = HtmlEncoder.Default;
var desktopPort = 0;
var routes = new Dictionary<string, Uri>();
using var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("ShuangpinIme.PhoneMic.Phone.html")
    ?? throw new InvalidOperationException("Missing phone page.");
using var reader = new StreamReader(source);
var phonePage = reader.ReadToEnd();
using var workletResource = Assembly.GetExecutingAssembly().GetManifestResourceStream("ShuangpinIme.PhoneMic.PcmWorklet.js")!;
using var workletReader = new StreamReader(workletResource);
var workletCode = workletReader.ReadToEnd();

app.Use(async (c, next) =>
{
    c.Response.Headers["Cache-Control"] = "no-store";
    c.Response.Headers["Referrer-Policy"] = "no-referrer";
    c.Response.Headers["X-Content-Type-Options"] = "nosniff";
    c.Response.Headers["Content-Security-Policy"] = "default-src 'none'; script-src 'self' 'unsafe-inline'; style-src 'unsafe-inline'; img-src 'self' data: blob:; media-src blob:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
    c.Response.Headers["Permissions-Policy"] = c.Connection.LocalPort == desktopPort ? "camera=(), microphone=()" : "camera=(), microphone=(self)";
    await next(c);
});

bool Desktop(HttpContext c) => desktopPort != 0 && c.Connection.LocalPort == desktopPort &&
    c.Connection.RemoteIpAddress is { } remote && IPAddress.IsLoopback(remote) && c.Request.Host.Host == "127.0.0.1";
bool Phone(HttpContext c) => routes.Values.Any(uri => c.Connection.LocalPort == uri.Port && (lab || c.Request.IsHttps) &&
    string.Equals(c.Request.Host.Host, uri.Host, StringComparison.OrdinalIgnoreCase));
bool DesktopKey(HttpContext c) => Desktop(c) && MicSession.Equal(desktopKey, c.Request.Headers["X-Mic-Key"].ToString());

app.MapGet("/", (HttpContext c) =>
{
    if (!Desktop(c) || !MicSession.Equal(desktopKey, c.Request.Query["key"].ToString())) return Results.NotFound();
    var visible = phones.Where(p => p.Mode != "app-usb").ToArray();
    string note = visible.Length == 0 ? "没有可用的局域网网卡。先让手机与电脑建立连接，再重开面板。" :
        "安卓 App 扫码后不用在手机安装证书；网页端仍使用手机信任的 HTTPS。二维码 3 分钟内有效，仅可配对一次。";
    string options = string.Concat(visible.Select(p =>
        $"<option data-client='{(p.Native ? "app" : "web")}' value='{encoder.Encode(p.Mode)}'>{encoder.Encode(p.Label)}</option>"));
    string disabled = visible.Length == 0 ? " disabled" : "";
    var html = """
        <!doctype html><html lang="zh-CN"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>小双 · 手机麦克风</title>
        <style>body{font:17px system-ui;max-width:760px;margin:2rem auto;padding:0 1rem}button,select{font:inherit;padding:.5rem}img{display:block;max-width:100%;margin:1rem 0}#qr{width:220px}</style>
        <h1>小双 · 手机麦克风</h1><p>##NOTE##</p>
        <label>手机端 <select id="client"><option value="app">安卓 App</option><option value="web">手机网页</option></select></label> <label>连接方式 <select id="mode">##OPTIONS##</select></label>
        <p id="hint"></p><button id="pair"##DISABLED##>生成配对码</button> <button id="stop">结束配对</button> <button id="copy" hidden>复制 App 配对码</button>
        <p id="status" role="status"></p><img id="qr" hidden alt="手机配对二维码">
        <script>
        const key='##DESKTOP_KEY##', $=id=>document.getElementById(id);
        const headers={'X-Mic-Key':key};
        const allOptions=Array.from($('mode').options);
        let pairingText='';
        const choose=()=>{const native=$('client').value==='app';
          const modes=allOptions.filter(x=>x.dataset.client===$('client').value);
          $('mode').replaceChildren(...modes);
          $('hint').textContent=modes.length?(native?'在安卓 App 内扫码。选 USB 或蓝牙前，先在手机开启对应网络共享。':'用手机浏览器扫码，保留页面在前台。'):(native?'未发现可用网卡。':'未配置受信任的网页 HTTPS。');
          $('pair').disabled=!modes.length;
        };
        if(!allOptions.some(x=>x.dataset.client==='app'))$('client').value='web';
        choose();$('client').onchange=choose;
        $('copy').onclick=async()=>{if(pairingText)await navigator.clipboard.writeText(pairingText);};
        $('pair').onclick=async()=>{try{
          const r=await fetch('/desktop/pair?mode='+encodeURIComponent($('mode').value),{method:'POST',headers});
          if(!r.ok)throw Error(); pairingText=r.headers.get('X-Mic-App-Pair')||'';$('copy').hidden=!pairingText; if($('qr').src.startsWith('blob:'))URL.revokeObjectURL($('qr').src);$('qr').src=URL.createObjectURL(await r.blob());$('qr').hidden=false;poll=true;
          $('status').textContent='等待手机扫码和授权';
        }catch{$('status').textContent='无法配对，请检查 HTTPS 和连接设置。';}};
        $('stop').onclick=async()=>{poll=false;pairingText='';$('copy').hidden=true;await fetch('/desktop/stop',{method:'POST',headers});$('qr').hidden=true;$('status').textContent='已结束配对';};
        let busy=false, poll=false;
        setInterval(async()=>{if(busy || !poll)return;busy=true;try{
          const r=await fetch('/desktop/status',{headers}); if(!r.ok||!poll)return;
          const state=await r.text();
          $('qr').hidden=state!=='waiting'; if(state!=='waiting'){$('copy').hidden=true;pairingText='';}
          $('status').textContent=({waiting:'等待手机扫码和授权',connecting:'正在等待手机连接',offline:'手机暂时离线',ready:'手机麦克风在线。在输入框按语音快捷键开始。',recording:'正在用手机录音',empty:'未配对，请生成新二维码'})[state];
        }catch{}finally{busy=false;}},250);
        </script></html>
        """
        .Replace("##NOTE##", encoder.Encode(note))
        .Replace("##OPTIONS##", options)
        .Replace("##DISABLED##", disabled)
        .Replace("##DESKTOP_KEY##", desktopKey);
    return Results.Content(html, "text/html; charset=utf-8");
});
app.MapGet("/desktop/routes", (HttpContext c) =>
{
    if (!DesktopKey(c)) return Results.NotFound();
    var lines = phones.Select(p =>
    {
        string group = p.Mode == "app-usb" ? "loop" : p.Native
            ? p.Label.StartsWith("蓝牙", StringComparison.Ordinal) ? "bt" :
              p.Label.StartsWith("USB", StringComparison.Ordinal) ? "usb" : "wifi"
            : p.Mode;
        var address = group == "loop" ? routes[p.Mode].Port.ToString() : p.Ip.ToString();
        return $"{p.Mode}\t{(p.Native ? "app" : "web")}\t{group}\t{p.Label}\t{address}";
    });
    return Results.Text(string.Join('\n', lines), "text/plain; charset=utf-8");
});
app.MapPost("/desktop/pair", (HttpContext c) =>
{
    if (!DesktopKey(c)) return Results.NotFound();
    string mode = c.Request.Query["mode"].ToString();
    bool isSerial = mode.StartsWith("serial-", StringComparison.Ordinal);
    if (!routes.TryGetValue(mode, out var phoneUrl) && !isSerial) return Results.StatusCode(503);
    serial.Stop();
    string key = session.Begin();
    if (lab || tlsLab) c.Response.Headers["X-Camera-Test-Pair"] = key;
    string destination = phoneUrl?.GetLeftPart(UriPartial.Authority) ?? "";
    string payload = destination + "/phone#" + key;
    if (isSerial)
    {
        if (!serial.Start(mode[7..], key)) { session.End(); return Results.StatusCode(409); }
        payload = $"xiaoshuangmic://pair?serial={mode[7..]}&code={key}";
        c.Response.Headers["X-Mic-App-Pair"] = payload;
    }
    else if (mode.StartsWith("app-", StringComparison.Ordinal) && appCert is not null)
    {
        string pin = appCert.GetCertHashString(HashAlgorithmName.SHA256);
        payload = $"xiaoshuangmic://pair?url={Uri.EscapeDataString(destination)}&pin={pin}&code={key}";
        c.Response.Headers["X-Mic-App-Pair"] = payload;
    }
    using var generator = new QRCodeGenerator();
    using var matrix = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
    if (c.Request.Query["format"] == "png")
        return Results.Bytes(new PngByteQRCode(matrix).GetGraphic(5), "image/png");
    return Results.Text(new SvgQRCode(matrix).GetGraphic(6), "image/svg+xml", Encoding.UTF8);
});
app.MapPost("/desktop/stop", (HttpContext c) =>
{
    if (!DesktopKey(c)) return Results.NotFound();
    serial.Stop();
    session.End();
    return Results.NoContent();
});
app.MapGet("/desktop/status", (HttpContext c) =>
    DesktopKey(c) ? Results.Text(session.Status()) : Results.NotFound());
app.MapPost("/desktop/start", (HttpContext c) =>
    !DesktopKey(c) ? Results.NotFound() : session.Start() ? Results.NoContent() : Results.Conflict());
app.MapPost("/desktop/drain", (HttpContext c) =>
    !DesktopKey(c) ? Results.NotFound() : session.Drain() is { } chunk
        ? Results.Bytes(chunk, "application/octet-stream") : Results.Conflict());
app.MapPost("/desktop/take", (HttpContext c) =>
    !DesktopKey(c) ? Results.NotFound() : session.Take() is { Length: > 0 } audio
        ? Results.Bytes(audio, "application/octet-stream") : Results.NoContent());
app.MapPost("/desktop/cancel", (HttpContext c) =>
{
    if (!DesktopKey(c)) return Results.NotFound();
    session.Take();
    return Results.NoContent();
});
app.MapGet("/phone", (HttpContext c) => Phone(c) ? Results.Content(phonePage, "text/html; charset=utf-8") : Results.NotFound());
app.MapGet("/pcm-worklet.js", (HttpContext c) => Phone(c) ? Results.Text(workletCode, "text/javascript", Encoding.UTF8) : Results.NotFound());
app.MapPost("/phone/claim", (HttpContext c) =>
{
    if (!Phone(c)) return Results.NotFound();
    return session.Claim(c.Request.Headers["X-Pair-Key"].ToString()) is { } token ? Results.Text(token) : Results.Unauthorized();
});
app.MapGet("/phone/state", async (HttpContext c) =>
{
    if (!Phone(c)) return Results.Unauthorized();
    var token = c.Request.Headers["X-Mic-Key"].ToString();
    var state = c.Request.Query["wait"] == "1"
        ? await session.WaitForTakeAsync(token, c.RequestAborted) : session.Poll(token);
    return state == null ? Results.Unauthorized() : Results.Text(state);
});
app.MapPost("/phone/stop", (HttpContext c) =>
    Phone(c) && session.End(c.Request.Headers["X-Mic-Key"].ToString()) ? Results.NoContent() : Results.Unauthorized());
app.MapPost("/phone/audio", async (HttpContext c) =>
{
    string key = c.Request.Headers["X-Mic-Key"].ToString(), take = c.Request.Headers["X-Take-Id"].ToString();
    if (!Phone(c) || !session.Authorized(key)) return Results.Unauthorized();
    if (c.Request.ContentType != "application/octet-stream" || c.Request.ContentLength is not (>= 2 and <= maxChunk) ||
        c.Request.ContentLength % 2 != 0) return Results.BadRequest();
    var bytes = new byte[(int)c.Request.ContentLength.Value];
    await c.Request.Body.ReadExactlyAsync(bytes, c.RequestAborted);
    // Reject stale chunks without disturbing a newer recording.
    return session.Append(key, take, bytes) ? Results.NoContent() : Results.Conflict();
});

await app.StartAsync();
var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Select(x => new Uri(x)).ToArray();
desktopPort = addresses.First(x => x.Scheme == "http" && x.Host == "127.0.0.1").Port;
for (int i = 0; i < phones.Count; i++)
{
    var phone = phones[i];
    routes[phone.Mode] = new UriBuilder(lab ? "http" : "https", phone.Name, addresses[i + 1].Port).Uri;
}
var desktopUrl = $"http://127.0.0.1:{desktopPort}/?key={desktopKey}";
Console.WriteLine($"DESKTOP={desktopUrl}");
if (lab || tlsLab)
{
    Console.WriteLine($"PHONE={routes.Values.Single().GetLeftPart(UriPartial.Authority)}");
}
await app.WaitForShutdownAsync();
webCert?.Dispose();
appCert?.Dispose();

static bool PrivateAddress(IPAddress ip)
{
    byte[] b = ip.GetAddressBytes();
    return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) ||
        (b[0] == 192 && b[1] == 168);
}
