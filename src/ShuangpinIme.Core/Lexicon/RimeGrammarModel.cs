using System.IO.MemoryMappedFiles;

namespace ShuangpinIme.Core.Lexicon;

// Read-only reader for the Rime::Grammar/1.0 Darts-clone image used by librime-octagram.
// Format reference: https://github.com/lotem/librime-octagram/blob/master/src/gram_db.h
internal sealed unsafe class RimeGrammarModel : IDisposable
{
    internal const string FileName = "wanxiang-lts-zh-hans.gram";
    private const int HeaderSize = 44;
    private const int MaxCollocationLength = 6;
    private const int MaxCachedTransitions = 4096;

    private readonly Dictionary<(string? Previous2, string Previous, string Current), double> _recentTransitions = new();
    private MemoryMappedFile? _file;
    private MemoryMappedViewAccessor? _view;
    private byte* _start;
    private uint* _units;
    private uint _count;

    public static RimeGrammarModel? TryOpen(string path)
    {
        var model = new RimeGrammarModel();
        try
        {
            if (!File.Exists(path)) return null;
            model._file = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
            model._view = model._file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            if (model._view.Capacity < HeaderSize)
            {
                model.Dispose();
                return null;
            }

            model._view.SafeMemoryMappedViewHandle.AcquirePointer(ref model._start);
            byte* header = model._start + model._view.PointerOffset;
            uint count = *(uint*)(header + 36);
            // OffsetPtr is relative to the address of the offset field itself.
            long offset = 40L + *(int*)(header + 40);
            if (!new ReadOnlySpan<byte>(header, 17).SequenceEqual("Rime::Grammar/1.0"u8) ||
                count == 0 || offset < HeaderSize || offset % sizeof(uint) != 0 ||
                offset + (long)count * sizeof(uint) > model._view.Capacity)
            {
                model.Dispose();
                return null;
            }

            model._units = (uint*)(header + offset);
            model._count = count;
            return model;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            model.Dispose();
            return null;
        }
    }

    public double GetTransitionBonus(string? previous2, string previous, string current)
    {
        if (_units == null) return 0.0;
        var key = (previous2, previous, current);
        if (_recentTransitions.TryGetValue(key, out double bonus)) return bonus;
        bonus = LookupTransition(previous2, previous, current);
        if (_recentTransitions.Count >= MaxCachedTransitions) _recentTransitions.Clear();
        _recentTransitions[key] = bonus;
        return bonus;
    }

    private double LookupTransition(string? previous2, string previous, string current)
    {
        // Use recent characters across the word boundary. The model indexes character collocations.
        Span<char> query = stackalloc char[(MaxCollocationLength - 1) * 2];
        var left = previous.AsSpan();
        left = left[^Math.Min(left.Length, MaxCollocationLength - 1)..];
        var earlier = previous2.AsSpan();
        earlier = earlier[^Math.Min(earlier.Length, MaxCollocationLength - 1 - left.Length)..];
        var right = current.AsSpan(0, Math.Min(current.Length, MaxCollocationLength - 1));
        earlier.CopyTo(query);
        left.CopyTo(query[earlier.Length..]);
        int boundary = earlier.Length + left.Length;
        right.CopyTo(query[boundary..]);
        query = query[..(boundary + right.Length)];

        double best = 0.0;
        for (int start = 0; start < boundary; start++)
        {
            uint node = Offset(_units[0]);
            int end = Math.Min(query.Length, start + MaxCollocationLength);
            for (int i = start; i < end; i++)
            {
                char ch = query[i];
                if (ch is < '\u4000' or >= '\ua000') break;
                byte low = (byte)ch;
                byte high = (byte)((ch >> 8) + 0x40);
                if (!TryAdvance(ref node, low == 0 ? (byte)0xe1 : high, out _) ||
                    !TryAdvance(ref node, low == 0 ? high : low, out uint unit)) break;

                bool spansBoundary = i >= boundary && (i - start >= 2 || (start == 0 && i == query.Length - 1));
                if (spansBoundary && (unit & 0x100) != 0 && node < _count)
                {
                    // A five- or six-character match provides stronger context than a short collocation.
                    double logWeight = (_units[node] & 0x7fffffff) / 10000.0 - 8.0;
                    double bonus = i - start >= 4
                        ? Math.Clamp(logWeight * 6.5, 0.0, 82.0)
                        : Math.Clamp(logWeight * 3.5, 0.0, 40.0);
                    best = Math.Max(best, bonus);
                }
            }
        }

        return best;
    }

    private bool TryAdvance(ref uint node, byte label, out uint unit)
    {
        node ^= label;
        unit = node < _count ? _units[node] : 0;
        if ((unit & 0x800000ff) != label) return false;
        node ^= Offset(unit);
        return true;
    }

    private static uint Offset(uint unit) => (unit >> 10) << (int)((unit & 0x200) >> 6);

    public void Dispose()
    {
        if (_start != null)
        {
            _view!.SafeMemoryMappedViewHandle.ReleasePointer();
            _start = null;
            _units = null;
        }
        _view?.Dispose();
        _view = null;
        _file?.Dispose();
        _file = null;
    }
}
