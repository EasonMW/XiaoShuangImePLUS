using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

using var listener = new TcpListener(IPAddress.Loopback, 0);
listener.Start();
var session = new MicSession();
var code = session.Begin();
using var serial = new SerialMic(session);
using var aes = new AesGcm(SHA256.HashData(Encoding.ASCII.GetBytes(code)), 16);
var java = new ProcessStartInfo(Path.Combine(Environment.GetEnvironmentVariable("JAVA_HOME")!, "bin", "java"))
{
    UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true
};
java.ArgumentList.Add("-cp");
java.ArgumentList.Add(args[0]);
java.ArgumentList.Add("com.xiaoshuang.phonemic.SerialProbe");
java.ArgumentList.Add(((IPEndPoint)listener.LocalEndpoint).Port.ToString());
using var peer = Process.Start(java)!;
peer.StandardInput.WriteLine(code);
using var client = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(8));
using var pipe = client.GetStream();
pipe.ReadTimeout = 3500;
if (pipe.ReadByte() != 'X' || pipe.ReadByte() != 'S') throw new InvalidDataException();
var exchange = Task.Run(() =>
{
    try { serial.Exchange(pipe, aes, code); }
    catch (AuthenticationTagMismatchException) { return true; }
    return false;
});
if (!SpinWait.SpinUntil(() => session.Status() == "ready", 3000) || !session.Start()) throw new Exception("Handshake");
peer.StandardInput.WriteLine("go");
if (await peer.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)) != "received") throw new Exception("Missing audio acknowledgment");
var pcm = session.Take() ?? throw new Exception("No audio");
if (pcm.Length != 32000) throw new Exception("Wrong PCM length");
for (int i = 0; i < pcm.Length; i += 2)
{
    int expected = (i % 8 < 4) ? 10000 : -10000;
    if (Math.Abs(BitConverter.ToInt16(pcm, i) - expected) > 500) throw new Exception("Bad mu-law decode");
}
peer.StandardInput.WriteLine("tamper");
if (!await exchange.WaitAsync(TimeSpan.FromSeconds(5)) || session.Status() != "empty") throw new Exception("Bad packet accepted");
await peer.WaitForExitAsync();
if (peer.ExitCode != 0) throw new Exception("Java peer failed");
Console.WriteLine("PASS Java/C# authenticated SPP frames, 1s PCM, invalid tag rejected and session closed");

// A rolling drain must not change the phone recording ID or repeat the previous audio.
var continuous = new MicSession();
var auth = continuous.Claim(continuous.Begin()) ?? throw new Exception("Claim failed");
if (continuous.Poll(auth) != "idle" || !continuous.Start()) throw new Exception("No recording");
var takeId = continuous.Poll(auth)!;
for (int second = 0; second < 65; second++)
{
    byte[] secondPcm = new byte[32000];
    Array.Fill(secondPcm, (byte)second);
    if (continuous.Poll(auth) != takeId || !continuous.Append(auth, takeId, secondPcm))
        throw new Exception("Recording ID changed");
    var read = second == 64 ? continuous.Take() : continuous.Drain();
    if (read == null || !read.SequenceEqual(secondPcm)) throw new Exception("Lost or repeated samples");
}
if (continuous.Drain() != null || continuous.Poll(auth) != "idle" || continuous.Append(auth,takeId,pcm))
    throw new Exception("Accepted stale samples after release");
Console.WriteLine("PASS 65 seconds of PCM through rolling capture, stale data rejected");

var next = continuous.WaitForTakeAsync(auth, CancellationToken.None);
if (next.IsCompleted || !continuous.Start()) throw new Exception("Idle wait did not arm");
string? started = await next.WaitAsync(TimeSpan.FromMilliseconds(400));
if (started is null or "idle" || started != continuous.Poll(auth)) throw new Exception("Missed start");
if (await continuous.WaitForTakeAsync(auth, CancellationToken.None) != started) throw new Exception("Active state blocked");
continuous.Take();
var abandoned = continuous.WaitForTakeAsync(auth, CancellationToken.None);
continuous.End();
if (await abandoned.WaitAsync(TimeSpan.FromMilliseconds(400)) != null) throw new Exception("Stale session");
Console.WriteLine("PASS idle wake, active polling and disconnect during wait");

// Streaming audio via Append without calling Poll must keep the session online past the 10s poll window.
var longStream = new MicSession();
var streamAuth = longStream.Claim(longStream.Begin()) ?? throw new Exception("Claim failed");
if (longStream.Poll(streamAuth) != "idle" || !longStream.Start()) throw new Exception("Start failed");
var streamTake = longStream.Poll(streamAuth)!;
byte[] tickPcm = new byte[1920];
for (int i = 0; i < 12; i++)
{
    await Task.Delay(1000);
    if (!longStream.Append(streamAuth, streamTake, tickPcm))
        throw new Exception($"Append rejected at second {i + 1} (pollAt heartbeat missing)");
    var drained = longStream.Drain();
    if (drained == null || drained.Length != tickPcm.Length)
        throw new Exception($"Drain failed at second {i + 1}");
}
longStream.Take();
Console.WriteLine("PASS 12s continuous Append/Drain without Poll stays online");
