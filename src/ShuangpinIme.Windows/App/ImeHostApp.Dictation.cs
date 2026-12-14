using System.Diagnostics;
using ShuangpinIme.Core.Text;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Channels;
using static ShuangpinIme.Windows.Native.Win32;

namespace ShuangpinIme.Windows.App;

internal sealed partial class ImeHostApp
{
    private CancellationTokenSource? _voiceStop;
    private bool _voiceTargetChanged, _voiceFinishing;
    private long _voiceStarted;
    private volatile int _voiceLevel;
    private volatile string _voiceSourceLabel = "";
    private volatile int _processed;
    private string? _pendingText;
    private (nint Foreground, nint Focus) _dictationTarget;
    internal int VoiceLevel => _voiceLevel;
    internal bool VoiceTesting { get; private set; }
    internal string TestStatus { get; private set; } = "";
    internal bool Dictating => _voiceStop != null && !VoiceTesting;

    [DllImport("winmm.dll")]
    private static extern uint waveInGetNumDevs();
    [DllImport("winmm.dll")]
    private static extern unsafe uint waveInGetDevCapsW(nuint id, byte* caps, uint size);

    internal static unsafe string[] VoiceDevices()
    {
        List<string> devices = [];
        byte* caps = stackalloc byte[80];
        for (uint i = 0; i < waveInGetNumDevs(); i++)
        {
            if (waveInGetDevCapsW(i, caps, 80) != 0) { devices.Add("不可用"); continue; }
            devices.Add(new string((char*)(caps + 8)));
        }
        return devices.ToArray();
    }

    private void StartVoice(bool test = false)
    {
        if (_voiceStop != null || _pendingText != null) return;
        if (!test)
        {
            if (!_config.ImeEnabled) { VoiceNotice("请先启用小双输入法"); return; }
            RefreshInputTarget();
            if (_inputTarget.Focus == 0 || GetExternalInputWindow() == 0)
            { VoiceNotice("请先点击需要听写的输入框"); return; }
        }
        var process = test ? null : WarmVoice();
        if (!test && process == null) { VoiceNotice("本地识别组件未就绪"); return; }
        _dictationTarget = _inputTarget;
        _voiceTargetChanged = false;
        _voiceFinishing = false;
        _processed = _voiceLevel = 0;
        VoiceTesting = test;
        TestStatus = test ? "正在测试，最长 10 秒" : "";
        _voiceStarted = Environment.TickCount64;
        _voiceSourceLabel = "正在连接";
        var source = test ? 1 : _config.VoiceSource;
        var device = _config.VoiceDevice;
        var endpoint = _phoneEndpoint;
        var key = _phoneKey;
        var seconds = test ? 10 : _config.VoiceSeconds;
        bool split = _config.VoiceSplit;
        var stop = _voiceStop = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        if (seconds is 10 or 30 or 60 or 180 or 300) stop.CancelAfter(seconds * 1000);
        if (!test) ShowVoiceProgress();
        _ = Task.Run(async () =>
        {
            var parts = Channel.CreateBounded<byte[]>(8);
            var text = new StringBuilder();
            string? error = null;
            async Task Consume()
            {
                try
                {
                    await foreach (var data in parts.Reader.ReadAllAsync(_shutdown.Token))
                    {
                        try
                        {
                            if (process == null) continue;
                            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
                            timeout.CancelAfter(90000);
                            async Task<string> Recognize(byte[] pcm)
                            {
                                var input = process.StandardInput.BaseStream;
                                await input.WriteAsync(BitConverter.GetBytes(pcm.Length), timeout.Token).AsTask().WaitAsync(timeout.Token);
                                await input.WriteAsync(pcm, timeout.Token).AsTask().WaitAsync(timeout.Token);
                                string? line = await process.StandardOutput.ReadLineAsync(timeout.Token).AsTask().WaitAsync(timeout.Token);
                                if (line == "EMPTY") return "";
                                if (line == null || !line.StartsWith("TEXT ", StringComparison.Ordinal)) throw new IOException();
                                return Encoding.UTF8.GetString(Convert.FromBase64String(line[5..]));
                            }
                            string raw = await Recognize(data);
                            string result = DictationText.CleanSegment(raw);
                            if (result.Length == 0) continue;
                            if (text.Length > 0 && result.Length > 0 && char.IsAsciiLetterOrDigit(text[^1]) && char.IsAsciiLetterOrDigit(result[0])) text.Append(' ');
                            text.Append(result);
                            _processed++;
                        }
                        finally { Array.Clear(data); }
                    }
                }
                catch { stop.Cancel(); throw; }
            }
            var consumer = Consume();
            try
            {
                using var segments = new VoiceSegments(parts.Writer, split);
                void Receive(byte[] data, int count)
                {
                    int peak = 0;
                    for (int i = 0; i + 1 < count; i += 2)
                        peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(data, i)));
                    _voiceLevel = Math.Min(100, (int)(Math.Sqrt(peak / 32768.0) * 120));
                    if (!test) segments.Add(data.AsSpan(0, count));
                }
                bool phone = source != 1 && endpoint != null && key != null &&
                    await CapturePhone(endpoint, key, Receive, stop.Token);
                if (!phone && !stop.IsCancellationRequested)
                {
                    if (source == 2) throw new VoiceError("手机未连接，请先配对");
                    await CaptureComputer(device, Receive, stop.Token);
                }
                segments.Flush();
            }
            catch (VoiceError e) { error = e.Message; }
            catch (Exception e) when (e is IOException or OperationCanceledException or HttpRequestException or InvalidOperationException or System.ComponentModel.Win32Exception or TimeoutException)
            { error = "音频连接中断，请检查设备"; }
            finally
            {
                parts.Writer.TryComplete();
                PostToUi(() => { if (_voiceStop == stop && !test) FinishVoiceProgress(); });
            }
            try { await consumer; }
            catch (Exception e) when (e is IOException or InvalidOperationException or OperationCanceledException or FormatException or System.ComponentModel.Win32Exception)
            { error = "识别失败，请检查本地模型"; }
            finally { while (parts.Reader.TryRead(out var left)) Array.Clear(left); }
            PostToUi(() =>
            {
                if (_voiceStop != stop) return;
                _voiceStop = null;
                stop.Dispose();
                _voiceLevel = 0;
                VoiceTesting = false;
                if (test)
                {
                    TestStatus = error ?? "测试已结束";
                    _settingsWindow.RedrawIfVisible();
                    return;
                }
                if (consumer.IsFaulted || consumer.IsCanceled) ReleaseVoice();
                else _ = ExpireVoiceAsync(++_voiceGeneration, _shutdown.Token);
                if (error != null) { VoiceNotice(error); return; }
                CompleteDictation(text.ToString());
            });
        });
    }

    internal void ToggleVoiceTest()
    {
        if (VoiceTesting) _voiceStop?.Cancel();
        else if (!Dictating) StartVoice(true);
    }

    private void StopVoice()
    {
        if (_voiceStop == null || _voiceFinishing) return;
        _voiceStop.Cancel();
        if (!VoiceTesting) FinishVoiceProgress();
    }

    private async Task CaptureComputer(string device, Action<byte[], int> receive, CancellationToken stop)
    {
        if (stop.IsCancellationRequested) return;
        var list = VoiceDevices();
        if (list.Length == 0) throw new VoiceError("没有可用的电脑麦克风");
        int index = string.IsNullOrEmpty(device) ? -1 : Array.IndexOf(list, device);
        if (index < 0 && !string.IsNullOrEmpty(device)) throw new VoiceError("所选麦克风已断开");
        string exe = Path.Combine(AppContext.BaseDirectory, "voice", "XiaoShuangVoice.exe");
        using var capture = Process.Start(new ProcessStartInfo(exe, $"--capture {index}")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        }) ?? throw new IOException();
        using var registration = stop.Register(() =>
        {
            try { capture.StandardInput.Close(); }
            catch (Exception e) when (e is IOException or InvalidOperationException) { }
        });

        var block = new byte[3200];
        try
        {
            while (true)
            {
                int count = await capture.StandardOutput.BaseStream.ReadAsync(block.AsMemory()).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
                if (count == 0) break;
                _voiceSourceLabel = "电脑麦克风";
                receive(block, count);
            }
            if (!stop.IsCancellationRequested) throw new VoiceError("麦克风不可用，请检查权限");
        }
        finally
        {
            Array.Clear(block);
            try { if (!capture.HasExited) capture.Kill(); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }

    private async Task<bool> CapturePhone(Uri endpoint, string key, Action<byte[], int> receive, CancellationToken stop)
    {
        async Task<HttpResponseMessage> Send(string path)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(endpoint,"/desktop/" + path));
            req.Headers.Add("X-Mic-Key", key);
            return await PhoneMicHttp.SendAsync(req, _shutdown.Token);
        }
        if (stop.IsCancellationRequested) return false;
        using var start = await Send("start");
        if (start.StatusCode == HttpStatusCode.Conflict) return false;
        start.EnsureSuccessStatusCode();
        bool receivedAudio = false;
        bool done = false;
        try
        {
            while (!done)
            {
                try { await Task.Delay(receivedAudio ? 70 : 20, stop); } catch (OperationCanceledException) { }
                bool last = stop.IsCancellationRequested;
                using var response = await Send(last ? "take" : "drain");
                response.EnsureSuccessStatusCode();
                done = last;
                var data = await response.Content.ReadAsByteArrayAsync();
                if (data.Length > 0)
                {
                    receivedAudio = true;
                    _voiceSourceLabel = "手机麦克风";
                }
                try { if (receivedAudio) receive(data, data.Length); }
                finally { Array.Clear(data); }
            }
            return true;
        }
        finally
        {
            if (!done) { using var cancel = await Send("cancel"); }
        }
    }

    private void CompleteDictation(string text)
    {
        text = DictationText.CleanSegment(text);
        if (text.Length > 0)
            text = VoicePhrases.Correct(text);
        var corrections = _config.VoiceCorrection ? GetVoiceCorrections() : null;
        text = DictationText.Format(text, _config.VoicePunctuation, corrections);
        if (string.IsNullOrWhiteSpace(text)) { VoiceNotice("没有识别到语音"); return; }
        if (!TargetValid()) { VoiceNotice("输入目标已切换，未上屏"); return; }
        if (!_config.VoiceInsert) { _pendingText = text; ShowVoiceProgress(); return; }
        InsertDictation(text);
    }

    private bool TargetValid() => !_voiceTargetChanged && _config.ImeEnabled && GetInputTarget() == _dictationTarget;

    private static unsafe bool IsConsoleWindow(nint hwnd)
    {
        if (hwnd == 0) return false;
        char* buf = stackalloc char[64];
        int len = GetClassNameW(hwnd, buf, 64);
        if (len <= 0) return false;
        var cls = new ReadOnlySpan<char>(buf, len);
        return cls.SequenceEqual("ConsoleWindowClass");
    }

    private void InsertDictation(string text)
    {
        // Wait briefly if the user is still holding Ctrl/Alt/Shift/Win from the shortcut (e.g. Ctrl+Alt+V),
        // otherwise Qt6/WeChat or target apps treat injected input as a modified chord or drop the first char.
        if (CurrentMods() != 0)
        {
            var expectedTarget = _dictationTarget;
            _ = Task.Run(async () =>
            {
                for (int i = 0; i < 30 && CurrentMods() != 0; i++)
                    await Task.Delay(20, _shutdown.Token);
                PostToUi(() =>
                {
                    if (_dictationTarget == expectedTarget)
                        CommitDictationNow(text);
                });
            });
            return;
        }
        CommitDictationNow(text);
    }

    private void CommitDictationNow(string text)
    {
        if (!TargetValid()) { VoiceNotice("输入目标已切换，未上屏"); return; }

        // Prefer clipboard-preserving Ctrl+V paste for GUI apps (WeChat Qt6, Electron, browsers, editors):
        // WeChat 4.0 (Qt6) mis-pairs batched SendInput(KEYEVENTF_UNICODE) WM_CHAR messages right after
        // fullwidth punctuation (e.g. "啊，你会用吗？怎么可能？" -> "啊，，会用吗？？么可能？").
        // Clipboard markers exclude transient voice text from Windows Clipboard History (Win+V).
        if (!IsConsoleWindow(_dictationTarget.Foreground) &&
            TryWriteTransientClipboardText(_hudHwnd, text, out var backup))
        {
            bool pasted = SendPasteChord();
            if (backup != null)
            {
                _ = Task.Run(async () =>
                {
                    try { await Task.Delay(240, _shutdown.Token); }
                    catch (OperationCanceledException) { }
                    PostToUi(() => RestoreClipboardBackup(_hudHwnd, backup));
                });
            }
            if (pasted)
            {
                HideVoiceOverlay();
                return;
            }
        }

        // Fallback for legacy console windows or locked clipboard: punctuation-safe chunked SendInput.
        for (int i = 0; i < text.Length;)
        {
            int count = Math.Min(128, text.Length - i);
            if (char.IsHighSurrogate(text[i + count - 1]) && count > 1) count--;
            if (!TargetValid() || !SendUnicodeTextSafe(text.Substring(i, count)))
            { VoiceNotice("输入目标改变或不接受输入"); return; }
            i += count;
        }
        HideVoiceOverlay();
    }

    private sealed class VoiceError(string message) : Exception(message);
    private sealed class VoiceSegments(ChannelWriter<byte[]> output, bool split) : IDisposable
    {
        private readonly MemoryStream audio = new();
        private int quiet;
        private int speechRun;
        private bool hasSpeech;

        internal void Add(ReadOnlySpan<byte> data)
        {
            while (!data.IsEmpty)
            {
                int n = Math.Min(data.Length, 640 - (int)(audio.Length % 640));
                audio.Write(data[..n]);
                data = data[n..];
                if (audio.Length % 640 != 0) continue;
                var frame = MemoryMarshal.Cast<byte, short>(audio.GetBuffer().AsSpan((int)audio.Length - 640, 640));
                long energy = 0;
                foreach (var sample in frame) energy += (long)sample * sample;
                bool silent = energy < 280L * 280L * frame.Length;
                bool voiced = energy >= 400L * 400L * frame.Length;
                quiet = silent ? quiet + 1 : 0;
                if (voiced)
                {
                    if (++speechRun >= 4) hasSpeech = true;
                }
                else if (silent)
                {
                    speechRun = 0;
                }

                // Only cut on natural pause (>= 640ms) once meaningful speech exists; drop pure trailing silence/click segments.
                if (audio.Length >= 22 * 32000 || (split && hasSpeech && audio.Length >= 28 * 3200 && quiet >= 32))
                    Flush();
            }
        }
        internal void Flush()
        {
            if (hasSpeech && audio.Length > 0)
            {
                if (audio.Length < 8000) audio.SetLength(8000);
                var segment = audio.ToArray();
                if (!output.TryWrite(segment))
                {
                    Array.Clear(segment);
                    throw new VoiceError("识别处理过慢，请稍后重试");
                }
            }
            Array.Clear(audio.GetBuffer(), 0, (int)audio.Length);
            audio.SetLength(0);
            quiet = 0;
            speechRun = 0;
            hasSpeech = false;
        }
        public void Dispose() { Array.Clear(audio.GetBuffer()); audio.Dispose(); }
    }
}
