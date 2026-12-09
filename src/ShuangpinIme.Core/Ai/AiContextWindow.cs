using System.Text;

namespace ShuangpinIme.Core.Ai;

/// <summary>
/// Thread-safe sliding window that retains the most recent 30-60 committed characters
/// for local LLM context reranking and ghost text continuation.
/// </summary>
public sealed class AiContextWindow
{
    private readonly Lock _sync = new();
    private readonly StringBuilder _buffer = new(128);
    private readonly int _maxChars;

    public AiContextWindow(int maxChars = 60)
    {
        _maxChars = Math.Clamp(maxChars, 20, 200);
    }

    public int Length
    {
        get
        {
            lock (_sync) return _buffer.Length;
        }
    }

    public void Append(string? text)
    {
        if (string.IsNullOrEmpty(text)) return;

        lock (_sync)
        {
            foreach (char ch in text)
            {
                if (ch is '\r' or '\n')
                {
                    // Newline resets short-range sentence context
                    _buffer.Clear();
                    continue;
                }
                if (char.IsControl(ch)) continue;
                _buffer.Append(ch);
            }

            TrimToMaxLocked();
        }
    }

    public void Backspace(int count = 1)
    {
        if (count <= 0) return;
        lock (_sync)
        {
            int remove = Math.Min(count, _buffer.Length);
            if (remove > 0)
                _buffer.Remove(_buffer.Length - remove, remove);
        }
    }

    public void Clear()
    {
        lock (_sync) _buffer.Clear();
    }

    public string GetSnapshot(int? maxChars = null)
    {
        lock (_sync)
        {
            if (_buffer.Length == 0) return "";
            int take = maxChars.HasValue ? Math.Min(maxChars.Value, _buffer.Length) : _buffer.Length;
            return _buffer.ToString(_buffer.Length - take, take);
        }
    }

    private void TrimToMaxLocked()
    {
        if (_buffer.Length > _maxChars)
            _buffer.Remove(0, _buffer.Length - _maxChars);
    }
}
