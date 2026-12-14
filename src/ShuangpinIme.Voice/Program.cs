using System.Buffers.Binary;
using System.Text;
using NAudio.Wave;
using SherpaOnnx;

const int sampleRate = 16000;
const int limitBytes = sampleRate * 2 * 30;
Console.OutputEncoding = new UTF8Encoding(false);
if (args.Length is < 1 or > 2) return 2;

try
{
    if (args.Length == 2 && args[0] == "--capture")
    {
        int device = int.Parse(args[1]);
        using var capture = new WaveInEvent
        {
            DeviceNumber = device, WaveFormat = new WaveFormat(sampleRate, 16, 1), BufferMilliseconds = 25
        };
        using var output = Console.OpenStandardOutput();
        var stopped = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        capture.DataAvailable += (_, e) =>
        {
            try { output.Write(e.Buffer, 0, e.BytesRecorded); }
            catch (IOException error) { stopped.TrySetResult(error); }
        };
        capture.RecordingStopped += (_, e) => stopped.TrySetResult(e.Exception);
        capture.StartRecording();
        var finish = Task.Run(() => Console.ReadLine());
        var wake = await Task.WhenAny(finish, stopped.Task);
        capture.StopRecording();
        var error = await stopped.Task.WaitAsync(TimeSpan.FromSeconds(3));
        return error == null && wake == finish ? 0 : 3;
    }

    var config = new OfflineRecognizerConfig();
    config.FeatConfig.SampleRate = sampleRate;
    config.FeatConfig.FeatureDim = 80;
    config.ModelConfig.Tokens = "tokens.txt";
    config.ModelConfig.SenseVoice.Model = "model.int8.onnx";
    // Prefer Chinese-primary decoding (still supports Chinese+English code-switching)
    // to eliminate SenseVoice "auto" language hallucinations like trailing "Yeah." / "Okay." on breath/click noise.
    config.ModelConfig.SenseVoice.Language = "zh";
    config.ModelConfig.SenseVoice.UseInverseTextNormalization = 1;
    config.ModelConfig.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 2, 6);
    config.ModelConfig.Provider = "cpu";
    config.DecodingMethod = "greedy_search";
    if (!File.Exists(Path.Combine(args[0], config.ModelConfig.Tokens)) || !File.Exists(Path.Combine(args[0], config.ModelConfig.SenseVoice.Model)))
        return 2;

    if (args.Length == 2 && args[1] == "--worker")
    {
        Directory.SetCurrentDirectory(Path.GetFullPath(args[0]));
        using var input = Console.OpenStandardInput();
        await RunWorker(input, config);
        return 0;
    }

    float[] samples;
    if (args.Length == 2 && args[1] == "--pcm-stdin")
    {
        using var input = Console.OpenStandardInput();
        var bytes = new byte[limitBytes + 1];
        int length = 0;
        while (length < bytes.Length)
        {
            int n = await input.ReadAsync(bytes.AsMemory(length));
            if (n == 0) break;
            length += n;
        }
        if (length > limitBytes || (length & 1) != 0) return 2;
        samples = ToSamples(bytes.AsSpan(0, length));
        Array.Clear(bytes);
    }
    else if (args.Length == 2)
    {
        using var wave = new WaveFileReader(args[1]);
        if (wave.WaveFormat.Encoding != WaveFormatEncoding.Pcm ||
            wave.WaveFormat.SampleRate != sampleRate || wave.WaveFormat.Channels != 1 ||
            wave.WaveFormat.BitsPerSample != 16 || wave.Length > limitBytes || (wave.Length & 1) != 0)
            return 2;
        byte[] pcm = new byte[(int)wave.Length];
        wave.ReadExactly(pcm);
        samples = ToSamples(pcm);
    }
    else
    {
        using var pcm = new MemoryStream();
        using var capture = new WaveInEvent { WaveFormat = new WaveFormat(sampleRate, 16, 1), BufferMilliseconds = 50 };
        var stopped = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var atLimit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        capture.DataAvailable += (_, e) =>
        {
            int remaining = limitBytes - (int)pcm.Length;
            pcm.Write(e.Buffer, 0, Math.Min(remaining, e.BytesRecorded));
            if (pcm.Length == limitBytes) atLimit.TrySetResult();
        };
        capture.RecordingStopped += (_, e) => stopped.TrySetResult(e.Exception);
        capture.StartRecording();
        var stopRequest = Task.Run(() => Console.ReadLine());
        var wake = await Task.WhenAny(stopRequest, stopped.Task, atLimit.Task, Task.Delay(TimeSpan.FromSeconds(30)));
        capture.StopRecording();
        var captureError = await stopped.Task.WaitAsync(TimeSpan.FromSeconds(3));
        if (captureError is not null) throw captureError;
        // EOF means the parent quit; do not recognize or output anything.
        if (wake == stopRequest && await stopRequest != "stop") return 0;
        if (wake == stopped.Task) return 3;
        samples = ToSamples(pcm.ToArray());
    }

    if (samples.Length == 0) return 0;
    // Native path handling on Windows may not accept non-ASCII absolute paths.
    Directory.SetCurrentDirectory(Path.GetFullPath(args[0]));
    using var recognizer = new OfflineRecognizer(config);
    using var stream = recognizer.CreateStream();
    stream.AcceptWaveform(sampleRate, samples);
    recognizer.Decode(new[] { stream });
    string text = stream.Result.Text.Trim();
    if (text.Length > 0 && text.Length <= 1500)
        Console.WriteLine("TEXT " + Convert.ToBase64String(Encoding.UTF8.GetBytes(text)));
    return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine(e.GetType().Name + ": " + e.Message);
    return 3;
}

static float[] ToSamples(ReadOnlySpan<byte> pcm)
{
    int count = pcm.Length / 2;
    if (count < sampleRate / 5) return [];

    // 1. Convert PCM16 to float and measure DC offset.
    var raw = new float[count];
    double sum = 0;
    for (int i = 0; i < count; i++)
    {
        float v = BinaryPrimitives.ReadInt16LittleEndian(pcm.Slice(i * 2, 2)) / 32768f;
        raw[i] = v;
        sum += v;
    }
    float dc = (float)(sum / count);

    // 2. Remove DC offset and measure peak, RMS, and sustained active speech frames (20ms/frame).
    // Rejects short keyboard clicks, gentle exhalations, and background hum that trigger ASR hallucinations.
    float peak = 0;
    double sqSum = 0;
    const int frameLen = sampleRate / 50; // 320 samples = 20ms
    int activeFrames = 0;
    int maxConsecutiveActive = 0;
    int currentRun = 0;
    for (int i = 0; i < count; i += frameLen)
    {
        int end = Math.Min(count, i + frameLen);
        double frameSq = 0;
        for (int j = i; j < end; j++)
        {
            float v = raw[j] - dc;
            raw[j] = v;
            float a = Math.Abs(v);
            if (a > peak) peak = a;
            frameSq += v * v;
        }
        sqSum += frameSq;
        double frameRms = Math.Sqrt(frameSq / (end - i));
        if (frameRms >= 0.011)
        {
            activeFrames++;
            currentRun++;
            if (currentRun > maxConsecutiveActive) maxConsecutiveActive = currentRun;
        }
        else
        {
            currentRun = 0;
        }
    }
    double rms = Math.Sqrt(sqSum / count);
    if (peak < 0.016f || rms < 0.0032 || activeFrames < 4 || maxConsecutiveActive < 3)
    {
        Array.Clear(raw);
        return [];
    }

    // 3. Conservative Soft AGC for genuinely quiet speech without amplifying trailing noise/clicks.
    float gain = (rms >= 0.0055 && peak < 0.28f) ? Math.Min(3.0f, 0.55f / peak) : 1.0f;

    // 4. Pad 200ms silence on both ends so SenseVoice LFR framing never truncates the first or last syllable.
    const int pad = sampleRate / 5;
    var padded = new float[count + pad * 2];
    if (gain > 1.01f)
    {
        for (int i = 0; i < count; i++)
            padded[pad + i] = Math.Clamp(raw[i] * gain, -0.98f, 0.98f);
    }
    else
    {
        raw.CopyTo(padded, pad);
    }
    Array.Clear(raw);
    return padded;
}

// Each request is a bounded segment, independent of total dictation length.
static async Task RunWorker(Stream input, OfflineRecognizerConfig config)
{
    using var engine = new OfflineRecognizer(config);
    try
    {
        while (true)
        {
            int size = await ReadSize(input);
            if (size <= 0 || size > limitBytes || (size & 1) != 0) throw new InvalidDataException();
            var pcm = new byte[size];
            await input.ReadExactlyAsync(pcm);
            string result = "";
            var samples = ToSamples(pcm);
            Array.Clear(pcm);
            if (samples.Length > 0)
            {
                using var stream = engine.CreateStream();
                stream.AcceptWaveform(sampleRate, samples);
                engine.Decode(new[] { stream });
                result = stream.Result.Text.Trim();
            }
            Array.Clear(samples);
            Console.WriteLine(result.Length is > 0 and <= 1500
                ? "TEXT " + Convert.ToBase64String(Encoding.UTF8.GetBytes(result)) : "EMPTY");
        }
    }
    catch (EndOfStreamException) { }
}

static async Task<int> ReadSize(Stream input)
{
    var header = new byte[4];
    await input.ReadExactlyAsync(header);
    return BinaryPrimitives.ReadInt32LittleEndian(header);
}
