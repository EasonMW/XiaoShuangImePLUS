using System.Buffers.Binary;
using System.IO.Ports;
using System.Security.Cryptography;
using System.Text;

internal sealed class SerialMic(MicSession session) : IDisposable
{
    private SerialPort? port;
    private Thread? worker;
    private volatile bool stopping;

    internal bool Start(string name, string code)
    {
        if (!SerialPort.GetPortNames().Contains(name) || !System.Text.RegularExpressions.Regex.IsMatch(name, @"^COM[1-9]\d*$")) return false;
        try
        {
            port = new SerialPort(name, 115200, Parity.None, 8, StopBits.One) { ReadTimeout = 500, WriteTimeout = 700 };
            port.Open();
            port.DiscardInBuffer();
            stopping = false;
            var active = port;
            worker = new Thread(() => Serve(active, code)) { IsBackground = true };
            worker.Start();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        { Stop(); return false; }
    }

    // XS | length (big endian) | 8-byte random connection ID | counter | ciphertext | GCM tag.
    // Response counters have bit 31 set. Each QR grants one session.
    private void Serve(SerialPort link, string code)
    {
        using var aes = new AesGcm(SHA256.HashData(Encoding.ASCII.GetBytes(code)), 16);
        try
        {
            using var input = new PortStream(link);
            while (!stopping)
            {
                if (session.Status() == "empty") break;
                try { if (link.ReadByte() != 'X') continue; }
                catch (TimeoutException) { continue; }
                if (link.ReadByte() != 'S') continue;
                link.ReadTimeout = 2000;
                Exchange(input, aes, code);
                break;
            }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or TimeoutException or CryptographicException or UnauthorizedAccessException) { }
        finally
        {
            link.Dispose();
        }
    }

    internal void Exchange(Stream stream, AesGcm aes, string code)
    {
        string? token = null;
        byte[]? id = null;
        try
        {
            for (int counter = 0; !stopping; counter++)
            {
                if (counter > 0 && (stream.ReadByte() != 'X' || stream.ReadByte() != 'S')) break;
                int size = (stream.ReadByte() << 8) | stream.ReadByte();
                if (size is < 29 or > 1024) break;
                var frame = new byte[size];
                stream.ReadExactly(frame);
                var nonce = frame.AsSpan(0, 12);
                id ??= nonce[..8].ToArray();
                if (!nonce[..8].SequenceEqual(id) || BinaryPrimitives.ReadInt32BigEndian(nonce[8..]) != counter) break;
                var data = new byte[size - 28];
                aes.Decrypt(nonce, frame.AsSpan(12, data.Length), frame.AsSpan(size - 16), data);
                if (counter == 0)
                {
                    if (data[0] != 1 || (token = session.Claim(code)) == null) break;
                }
                if (data[0] == 4 || token == null) break;
                var take = session.Poll(token);
                if (take == null) break;
                if (data[0] == 3 && data.Length > 49 && take != "idle")
                {
                    var pcm = Decode(data.AsSpan(49));
                    session.Append(token, Encoding.ASCII.GetString(data, 1, 48), pcm);
                    Array.Clear(pcm);
                }
                Array.Clear(data);
                var state = Encoding.ASCII.GetBytes(take);
                var reply = new byte[32 + state.Length];
                reply[0] = (byte)'X'; reply[1] = (byte)'S'; reply[3] = (byte)(reply.Length - 4);
                nonce[8] |= 0x80;
                nonce.CopyTo(reply.AsSpan(4));
                aes.Encrypt(nonce, state, reply.AsSpan(16, state.Length), reply.AsSpan(16 + state.Length));
                stream.Write(reply);
            }
        }
        finally { if (token != null) session.End(token); }
    }

    // 8 kHz G.711 mu-law -> 16 kHz signed PCM for the existing recognizer.
    internal static byte[] Decode(ReadOnlySpan<byte> audio)
    {
        var pcm = new byte[audio.Length * 4];
        for (int i = 0; i < audio.Length; i++)
        {
            int u = ~audio[i] & 255;
            int sample = (((u & 15) * 8 + 132) << ((u >> 4) & 7)) - 132;
            short value = (short)((u & 128) == 0 ? sample : -sample);
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 4), value);
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 4 + 2), value);
        }
        return pcm;
    }

    internal void Stop()
    {
        stopping = true;
        if (worker?.Join(550) == false)
        {
            port?.Close();
            worker.Join(1000);
        }
        port?.Dispose();
        worker = null;
        port = null;
    }
    public void Dispose() => Stop();

    private sealed class PortStream(SerialPort serial) : Stream
    {
        public override int Read(byte[] buffer, int offset, int count) => serial.Read(buffer, offset, count);
        public override void Write(byte[] buffer, int offset, int count) => serial.Write(buffer, offset, count);
        public override bool CanRead => true;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
