using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;

namespace ShuangpinIme.Core.Lexicon;

/// <summary>
/// Memory-mapped binary dictionary (XSLX).
/// Stores sorted Pinyin, Initials (简拼), and Wubi 86 tables in a flat binary file
/// and performs O(log N) binary search directly on mapped memory.
/// </summary>
internal sealed unsafe class BinaryLexicon : IDisposable
{
    private const uint Magic = 0x584C5358; // "XSLX"
    private const uint FormatVersion = 3;

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Header
    {
        public uint Magic;
        public uint Version;
        public long Fingerprint;
        public int PinyinKeyCount;
        public int PinyinEntryCount;
        public int InitialsKeyCount;
        public int InitialsEntryCount;
        public int WubiKeyCount;
        public int WubiEntryCount;
        public long StringPoolOffset;
        public long EntriesOffset;
        public long PinyinKeysOffset;
        public long InitialsKeysOffset;
        public long WubiKeysOffset;
        public long ShapesOffset;
        public int ShapeCount;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct KeyRecord
    {
        public uint StrOffset;
        public ushort StrLen;
        public ushort Reserved;
        public uint FirstEntryIdx;
        public uint EntryCount;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct EntryRecord
    {
        public uint WordOffset;
        public ushort WordLen;
        public ushort Reserved;
        public float Freq;
    }

    private MemoryMappedFile? _mmf;
    private MemoryMappedViewAccessor? _accessor;
    private byte* _basePtr;
    private Header _header;
    private Dictionary<string, string> _shapes = new(StringComparer.Ordinal);

    public int PinyinEntryCount => _header.PinyinEntryCount;
    public int WubiEntryCount => _header.WubiEntryCount;
    public long Fingerprint => _header.Fingerprint;
    public bool IsOpen => _basePtr != null;

    public string? GetShapeCode(string word) => _shapes.GetValueOrDefault(word);

    private bool TryGetStringBytes(uint offset, ushort length, out ReadOnlySpan<byte> bytes)
    {
        if ((long)offset + length > _header.EntriesOffset - _header.StringPoolOffset)
        {
            bytes = default;
            return false;
        }

        bytes = new ReadOnlySpan<byte>(_basePtr + _header.StringPoolOffset + offset, length);
        return true;
    }

    private bool FitsEntryTable(KeyRecord key) =>
        (long)key.FirstEntryIdx + key.EntryCount <= (_header.PinyinKeysOffset - _header.EntriesOffset) / sizeof(EntryRecord);

    public static BinaryLexicon? TryOpen(string binPath, long? expectedFingerprint = null)
    {
        if (!File.Exists(binPath)) return null;
        var lexicon = new BinaryLexicon();
        try
        {
            var fi = new FileInfo(binPath);
            if (fi.Length < sizeof(Header)) return null;

            lexicon._mmf = MemoryMappedFile.CreateFromFile(binPath, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
            lexicon._accessor = lexicon._mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            byte* ptr = null;
            lexicon._accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
            lexicon._basePtr = ptr;

            var hdr = *(Header*)ptr;
            if (hdr.Magic != Magic || hdr.Version != FormatVersion ||
                (expectedFingerprint.HasValue && hdr.Fingerprint != expectedFingerprint.Value) ||
                hdr.PinyinKeyCount < 0 || hdr.InitialsKeyCount < 0 || hdr.WubiKeyCount < 0 ||
                hdr.PinyinEntryCount < 0 || hdr.InitialsEntryCount < 0 || hdr.WubiEntryCount < 0 ||
                hdr.StringPoolOffset != sizeof(Header) || hdr.EntriesOffset < hdr.StringPoolOffset ||
                hdr.EntriesOffset > fi.Length || hdr.EntriesOffset - hdr.StringPoolOffset > uint.MaxValue ||
                hdr.PinyinKeysOffset - hdr.EntriesOffset !=
                    ((long)hdr.PinyinEntryCount + hdr.InitialsEntryCount + hdr.WubiEntryCount) * sizeof(EntryRecord) ||
                hdr.InitialsKeysOffset - hdr.PinyinKeysOffset != (long)hdr.PinyinKeyCount * sizeof(KeyRecord) ||
                hdr.WubiKeysOffset - hdr.InitialsKeysOffset != (long)hdr.InitialsKeyCount * sizeof(KeyRecord) ||
                hdr.ShapesOffset - hdr.WubiKeysOffset != (long)hdr.WubiKeyCount * sizeof(KeyRecord) ||
                hdr.PinyinKeysOffset < hdr.EntriesOffset || hdr.InitialsKeysOffset < hdr.PinyinKeysOffset ||
                hdr.WubiKeysOffset < hdr.InitialsKeysOffset || hdr.ShapesOffset < hdr.WubiKeysOffset ||
                hdr.ShapesOffset < sizeof(Header) || hdr.ShapesOffset > fi.Length ||
                hdr.ShapeCount < 0 || hdr.ShapeCount > (fi.Length - hdr.ShapesOffset) / 2)
            {
                lexicon.Dispose();
                return null;
            }

            lexicon._header = hdr;
            if (hdr.ShapeCount > 0)
            {
                using var stream = lexicon._mmf.CreateViewStream(hdr.ShapesOffset, 0, MemoryMappedFileAccess.Read);
                using var reader = new BinaryReader(stream, Encoding.UTF8);
                for (int i = 0; i < hdr.ShapeCount; i++)
                    lexicon._shapes.Add(reader.ReadString(), reader.ReadString());
            }
            return lexicon;
        }
        catch
        {
            lexicon.Dispose();
            return null;
        }
    }

    public static void Build(
        string binPath,
        long fingerprint,
        Dictionary<string, List<WordEntry>> pinyinMap,
        Dictionary<string, List<WordEntry>> initialsMap,
        Dictionary<string, List<WordEntry>> wubiMap,
        Dictionary<string, string> shapes)
    {
        using var stringPool = new MemoryStream(4 * 1024 * 1024);
        var entries = new List<EntryRecord>(pinyinMap.Count + wubiMap.Count);

        uint AddString(string s, out ushort byteLen)
        {
            uint offset = (uint)stringPool.Position;
            int maxBytes = Encoding.UTF8.GetByteCount(s);
            byteLen = (ushort)Math.Min(ushort.MaxValue, maxBytes);
            Span<byte> buf = maxBytes <= 256 ? stackalloc byte[maxBytes] : new byte[maxBytes];
            int written = Encoding.UTF8.GetBytes(s, buf);
            stringPool.Write(buf[..written]);
            return offset;
        }

        List<KeyRecord> BuildSection(Dictionary<string, List<WordEntry>> map, out int totalEntries)
        {
            var sortedKeys = new List<string>(map.Keys);
            sortedKeys.Sort(StringComparer.Ordinal);
            var keyRecords = new List<KeyRecord>(sortedKeys.Count);
            totalEntries = 0;

            foreach (var key in sortedKeys)
            {
                var list = map[key];
                if (list.Count == 0) continue;
                list.Sort((a, b) => b.BaseFreq.CompareTo(a.BaseFreq));

                uint keyOff = AddString(key, out ushort keyLen);
                uint firstIdx = (uint)entries.Count;
                for (int i = 0; i < list.Count; i++)
                {
                    uint wordOff = AddString(list[i].Text, out ushort wordLen);
                    entries.Add(new EntryRecord
                    {
                        WordOffset = wordOff,
                        WordLen = wordLen,
                        Freq = list[i].BaseFreq
                    });
                }
                keyRecords.Add(new KeyRecord
                {
                    StrOffset = keyOff,
                    StrLen = keyLen,
                    FirstEntryIdx = firstIdx,
                    EntryCount = (uint)list.Count
                });
                totalEntries += list.Count;
            }
            return keyRecords;
        }

        var pyKeys = BuildSection(pinyinMap, out int pyEntries);
        var initKeys = BuildSection(initialsMap, out int initEntries);
        var wbKeys = BuildSection(wubiMap, out int wbEntries);

        var hdr = new Header
        {
            Magic = Magic,
            Version = FormatVersion,
            Fingerprint = fingerprint,
            PinyinKeyCount = pyKeys.Count,
            PinyinEntryCount = pyEntries,
            InitialsKeyCount = initKeys.Count,
            InitialsEntryCount = initEntries,
            WubiKeyCount = wbKeys.Count,
            WubiEntryCount = wbEntries,
            StringPoolOffset = sizeof(Header),
            ShapeCount = shapes.Count
        };

        hdr.EntriesOffset = hdr.StringPoolOffset + stringPool.Length;
        hdr.PinyinKeysOffset = hdr.EntriesOffset + (long)entries.Count * sizeof(EntryRecord);
        hdr.InitialsKeysOffset = hdr.PinyinKeysOffset + (long)pyKeys.Count * sizeof(KeyRecord);
        hdr.WubiKeysOffset = hdr.InitialsKeysOffset + (long)initKeys.Count * sizeof(KeyRecord);
        hdr.ShapesOffset = hdr.WubiKeysOffset + (long)wbKeys.Count * sizeof(KeyRecord);

        using (var fs = new FileStream(binPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536))
        {
            fs.Write(new ReadOnlySpan<byte>(&hdr, sizeof(Header)));
            stringPool.Position = 0;
            stringPool.CopyTo(fs);

            var entrySpan = CollectionsMarshal.AsSpan(entries);
            if (entrySpan.Length > 0)
            {
                fixed (EntryRecord* pE = entrySpan)
                    fs.Write(new ReadOnlySpan<byte>(pE, entrySpan.Length * sizeof(EntryRecord)));
            }

            WriteKeySection(fs, pyKeys);
            WriteKeySection(fs, initKeys);
            WriteKeySection(fs, wbKeys);
            using var writer = new BinaryWriter(fs, Encoding.UTF8, leaveOpen: true);
            foreach (var (word, shape) in shapes)
            {
                writer.Write(word);
                writer.Write(shape);
            }
        }
    }

    private static void WriteKeySection(FileStream fs, List<KeyRecord> keys)
    {
        var span = CollectionsMarshal.AsSpan(keys);
        if (span.Length == 0) return;
        fixed (KeyRecord* p = span)
            fs.Write(new ReadOnlySpan<byte>(p, span.Length * sizeof(KeyRecord)));
    }

    public void LookupPinyinExact(string key, List<WordEntry> dest, Dictionary<string, string> charShapes, int maxTake = 64) =>
        LookupExactSection(_header.PinyinKeysOffset, _header.PinyinKeyCount, key, dest, charShapes, maxTake);

    public void LookupInitialsExact(string key, List<WordEntry> dest, int maxTake = 25) =>
        LookupExactSection(_header.InitialsKeysOffset, _header.InitialsKeyCount, key, dest, null, maxTake);

    public void LookupWubiExact(string code, List<WordEntry> dest, int maxTake = 35) =>
        LookupExactSection(_header.WubiKeysOffset, _header.WubiKeyCount, code, dest, null, maxTake);

    public void LookupPinyinPrefix(string prefix, List<(string Key, WordEntry Entry)> dest,
        Dictionary<string, string> charShapes, int limit = 16, bool matchSameSyllableCount = false) =>
        LookupPrefixSection(_header.PinyinKeysOffset, _header.PinyinKeyCount, prefix, dest, charShapes, limit,
            matchSameSyllableCount: matchSameSyllableCount);

    public void LookupWubiPrefix(string codePrefix, List<(string Code, WordEntry Entry)> dest, int limit = 25)
    {
        if (!IsOpen || string.IsNullOrEmpty(codePrefix)) return;

        if (!codePrefix.Contains('z'))
        {
            LookupPrefixSection(_header.WubiKeysOffset, _header.WubiKeyCount, codePrefix, dest, null, limit, skipExact: true);
            return;
        }

        // Wildcard 'z' search over Wubi keys
        KeyRecord* keys = (KeyRecord*)(_basePtr + _header.WubiKeysOffset);
        EntryRecord* entries = (EntryRecord*)(_basePtr + _header.EntriesOffset);
        int targetLen = codePrefix.Length;

        for (int i = 0; i < _header.WubiKeyCount && dest.Count < limit; i++)
        {
            KeyRecord key = keys[i];
            if (key.StrLen != targetLen || !TryGetStringBytes(key.StrOffset, key.StrLen, out var keyBytes) ||
                !FitsEntryTable(key)) continue;
            bool match = true;
            for (int c = 0; c < targetLen; c++)
            {
                if (codePrefix[c] != 'z' && keyBytes[c] != (byte)codePrefix[c]) { match = false; break; }
            }
            if (!match) continue;

            string codeStr = Encoding.UTF8.GetString(keyBytes);
            for (uint j = 0; j < key.EntryCount && dest.Count < limit; j++)
            {
                var er = entries[key.FirstEntryIdx + j];
                if (!TryGetStringBytes(er.WordOffset, er.WordLen, out var wordBytes)) continue;
                string word = Encoding.UTF8.GetString(wordBytes);
                dest.Add((codeStr, new WordEntry(word, er.Freq)));
            }
        }
    }

    private void LookupExactSection(long keysOffset, int keyCount, string key, List<WordEntry> dest, Dictionary<string, string>? charShapes, int maxTake)
    {
        if (!IsOpen || keyCount == 0 || string.IsNullOrEmpty(key)) return;

        int byteLen = Encoding.UTF8.GetByteCount(key);
        Span<byte> keyBytes = byteLen <= 128 ? stackalloc byte[byteLen] : new byte[byteLen];
        Encoding.UTF8.GetBytes(key, keyBytes);

        KeyRecord* keys = (KeyRecord*)(_basePtr + keysOffset);

        int lo = 0, hi = keyCount - 1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            var rec = keys[mid];
            if (!TryGetStringBytes(rec.StrOffset, rec.StrLen, out var midSpan)) return;
            int cmp = midSpan.SequenceCompareTo(keyBytes);
            if (cmp == 0)
            {
                if (!FitsEntryTable(rec)) return;
                EntryRecord* entries = (EntryRecord*)(_basePtr + _header.EntriesOffset);
                int take = (int)Math.Min(rec.EntryCount, (uint)maxTake);
                for (int i = 0; i < take; i++)
                {
                    var er = entries[rec.FirstEntryIdx + (uint)i];
                    if (!TryGetStringBytes(er.WordOffset, er.WordLen, out var wordBytes)) continue;
                    string word = Encoding.UTF8.GetString(wordBytes);
                    string? shape = charShapes is not null && word.Length == 1
                        ? GetShapeCode(word) ?? charShapes.GetValueOrDefault(word) : null;
                    dest.Add(new WordEntry(word, er.Freq, shape));
                }
                return;
            }
            if (cmp < 0) lo = mid + 1;
            else hi = mid - 1;
        }
    }

    private void LookupPrefixSection(
        long keysOffset, int keyCount, string prefix,
        List<(string Key, WordEntry Entry)> dest,
        Dictionary<string, string>? charShapes, int limit, bool skipExact = false, bool matchSameSyllableCount = false)
    {
        if (!IsOpen || keyCount == 0 || string.IsNullOrEmpty(prefix)) return;

        int byteLen = Encoding.UTF8.GetByteCount(prefix);
        Span<byte> prefixBytes = byteLen <= 128 ? stackalloc byte[byteLen] : new byte[byteLen];
        Encoding.UTF8.GetBytes(prefix, prefixBytes);

        KeyRecord* keys = (KeyRecord*)(_basePtr + keysOffset);
        EntryRecord* entries = (EntryRecord*)(_basePtr + _header.EntriesOffset);

        // Lower-bound binary search
        int lo = 0, hi = keyCount;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (!TryGetStringBytes(keys[mid].StrOffset, keys[mid].StrLen, out var midSpan)) return;
            if (midSpan.SequenceCompareTo(prefixBytes) < 0) lo = mid + 1;
            else hi = mid;
        }

        for (int i = lo; i < keyCount && dest.Count < limit; i++)
        {
            var rec = keys[i];
            if (!TryGetStringBytes(rec.StrOffset, rec.StrLen, out var curSpan)) return;
            if (!curSpan.StartsWith(prefixBytes)) break;
            if (skipExact && curSpan.Length == prefixBytes.Length) continue;
            if (matchSameSyllableCount && curSpan[prefixBytes.Length..].Contains((byte)' ')) continue;

            if (!FitsEntryTable(rec)) continue;
            string keyStr = Encoding.UTF8.GetString(curSpan);
            uint cnt = Math.Min(rec.EntryCount, 2u);
            for (uint j = 0; j < cnt && dest.Count < limit; j++)
            {
                var er = entries[rec.FirstEntryIdx + j];
                if (!TryGetStringBytes(er.WordOffset, er.WordLen, out var wordBytes)) continue;
                string word = Encoding.UTF8.GetString(wordBytes);
                string? shape = charShapes is not null && word.Length == 1
                    ? GetShapeCode(word) ?? charShapes.GetValueOrDefault(word) : null;
                dest.Add((keyStr, new WordEntry(word, er.Freq, shape)));
            }
        }
    }

    public void Dispose()
    {
        if (_basePtr != null && _accessor is not null)
        {
            _accessor.SafeMemoryMappedViewHandle.ReleasePointer();
            _basePtr = null;
        }
        _accessor?.Dispose();
        _accessor = null;
        _mmf?.Dispose();
        _mmf = null;
    }
}
