using System.Security.Cryptography;
using System.Text;

internal sealed class MicSession
{
    private const int MaxBytes = 16000 * 2 * 30;
    private readonly object gate = new();
    private string? pair, token, take;
    private TaskCompletionSource? nextTake;
    private DateTimeOffset pairUntil, tokenUntil, pollAt, takeUntil, claimedAt;
    private byte[]? audio;
    private int length;

    internal static string NewKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    internal static bool Equal(string? expected, string actual) =>
        expected is not null && actual.Length == expected.Length &&
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(actual));
    private static DateTimeOffset Now => DateTimeOffset.UtcNow;

    internal string Begin()
    {
        lock (gate)
        {
            Reset();
            pairUntil = Now.AddMinutes(3);
            return pair = NewKey();
        }
    }

    internal string? Claim(string supplied)
    {
        lock (gate)
        {
            if (Now >= pairUntil || !Equal(pair, supplied)) return null;
            pair = null; claimedAt = Now; tokenUntil = claimedAt.AddHours(2);
            return token = NewKey();
        }
    }

    private bool Valid(string supplied) => Now < tokenUntil && Equal(token, supplied);
    private bool Online => token is not null && Now < tokenUntil && Now - pollAt < TimeSpan.FromSeconds(10);
    private bool Active => take is not null && Now < takeUntil && length < MaxBytes;
    internal bool Authorized(string supplied) { lock (gate) return Valid(supplied); }

    internal string? Poll(string supplied)
    {
        lock (gate)
        {
            if (!Valid(supplied)) return null;
            pollAt = Now;
            // Slide session expiration forward while the phone stays actively connected.
            var refreshed = Now.AddHours(2);
            if (tokenUntil < refreshed) tokenUntil = refreshed;
            return Active ? take : "idle";
        }
    }

    // Register the idle waiter under the same lock as Start so a fast press cannot be missed.
    internal async Task<string?> WaitForTakeAsync(string supplied, CancellationToken cancellation)
    {
        Task signal;
        lock (gate)
        {
            var current = Poll(supplied);
            if (current != "idle") return current;
            nextTake ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            signal = nextTake.Task;
        }
        try { await signal.WaitAsync(TimeSpan.FromMilliseconds(4000), cancellation); }
        catch (TimeoutException) { }
        return Poll(supplied);
    }

    private void WakePhone()
    {
        nextTake?.TrySetResult();
        nextTake = null;
    }

    internal string Status()
    {
        lock (gate)
        {
            if (Online) return Active ? "recording" : "ready";
            if (token is not null && Now < tokenUntil)
                return Now - claimedAt < TimeSpan.FromSeconds(5) ? "connecting" : "offline";
            return pair is not null && Now < pairUntil ? "waiting" : "empty";
        }
    }

    internal bool Start()
    {
        lock (gate)
        {
            if (!Online || Active) return false;
            if (audio is not null) Array.Clear(audio);
            audio = new byte[MaxBytes]; length = 0;
            takeUntil = Now.AddSeconds(30);
            take = NewKey();
            WakePhone();
            return true;
        }
    }

    internal bool Append(string supplied, string takeId, byte[] chunk)
    {
        lock (gate)
        {
            if (!Valid(supplied) || !Online || !Active || !Equal(take, takeId) || audio is null) return false;
            pollAt = Now;
            var refreshed = Now.AddHours(2);
            if (tokenUntil < refreshed) tokenUntil = refreshed;
            int copy = Math.Min(MaxBytes - length, chunk.Length);
            chunk.AsSpan(0, copy).CopyTo(audio.AsSpan(length));
            length += copy;
            return true;
        }
    }

    // Drain without changing the take ID, so Android keeps the same AudioRecord open.
    // The original 30-second window acts as a watchdog if the desktop disappears.
    internal byte[]? Drain()
    {
        lock (gate)
        {
            if (!Online || !Active || audio == null) return null;
            var result = audio.AsSpan(0, length).ToArray();
            Array.Clear(audio, 0, length);
            length = 0;
            takeUntil = Now.AddSeconds(30);
            if (tokenUntil < Now.AddMinutes(1)) tokenUntil = Now.AddMinutes(1);
            return result;
        }
    }

    internal byte[]? Take()
    {
        lock (gate)
        {
            byte[]? result = audio is not null && length > 0 && Now < tokenUntil && Now < takeUntil.AddSeconds(15)
                ? audio.AsSpan(0, length).ToArray() : null;
            if (audio is not null) Array.Clear(audio);
            audio = null; length = 0; take = null;
            return result;
        }
    }

    internal bool End(string? supplied = null)
    {
        lock (gate)
        {
            if (supplied is not null && !Valid(supplied)) return false;
            Reset();
            return true;
        }
    }

    internal void Expire()
    {
        lock (gate)
        {
            if (token is not null && Now >= tokenUntil) { Reset(); return; }
            if (take is not null && Now >= takeUntil.AddSeconds(15))
            {
                if (audio is not null) Array.Clear(audio);
                audio = null; take = null; length = 0;
            }
        }
    }

    private void Reset()
    {
        WakePhone();
        pair = null; token = null; take = null; pollAt = default;
        if (audio is not null) Array.Clear(audio);
        audio = null; length = 0;
    }
}
