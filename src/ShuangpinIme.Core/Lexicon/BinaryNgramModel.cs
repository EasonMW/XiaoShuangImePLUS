using System.Buffers.Binary;
using System.Globalization;
using System.IO.MemoryMappedFiles;
using System.Runtime.CompilerServices;
using System.Text;

namespace ShuangpinIme.Core.Lexicon;

/// <summary>
/// Zero-GC-heap memory-mapped binary N-gram language model (XSNG v1).
/// Supports O(log N) binary search for UTF-8 2-gram ("w1\tw2") and 3-gram ("w1\tw2\tw3") transition scores
/// directly over OS-paged virtual memory with ~0 MB managed heap overhead.
/// </summary>
public sealed unsafe class BinaryNgramModel : IDisposable
{
    private const uint Magic = 0x474E5358; // "XSNG"
    private const uint FormatVersion = 1;
    private const int HeaderSize = 32;
    private const int EntrySize = 12; // uint KeyOffset (4) + ushort KeyLen (2) + ushort Flags (2) + float Score (4)

    private MemoryMappedFile? _mmf;
    private MemoryMappedViewAccessor? _accessor;
    private byte* _basePtr;
    private long _fileSize;

    public int BigramCount { get; private set; }
    public int TrigramCount { get; private set; }
    public bool IsLoaded => _basePtr != null;

    private long _bigramTableOffset;
    private long _trigramTableOffset;
    private long _stringPoolOffset;

    public static BinaryNgramModel? TryOpen(string path)
    {
        if (!File.Exists(path)) return null;
        var fi = new FileInfo(path);
        if (fi.Length < HeaderSize) return null;

        var model = new BinaryNgramModel();
        try
        {
            model._fileSize = fi.Length;
            model._mmf = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
            model._accessor = model._mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            byte* ptr = null;
            model._accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
            model._basePtr = ptr + model._accessor.PointerOffset;

            uint magic = *(uint*)(model._basePtr + 0);
            uint ver = *(uint*)(model._basePtr + 4);
            if (magic != Magic || ver != FormatVersion)
            {
                model.Dispose();
                return null;
            }

            model.BigramCount = *(int*)(model._basePtr + 8);
            model.TrigramCount = *(int*)(model._basePtr + 12);
            model._bigramTableOffset = *(uint*)(model._basePtr + 16);
            model._trigramTableOffset = *(uint*)(model._basePtr + 20);
            model._stringPoolOffset = *(uint*)(model._basePtr + 24);

            long minExpected = model._stringPoolOffset;
            if (model.BigramCount < 0 || model.TrigramCount < 0 || minExpected > model._fileSize)
            {
                model.Dispose();
                return null;
            }

            return model;
        }
        catch
        {
            model.Dispose();
            return null;
        }
    }

    public bool TryGetBigramScore(string prev, string curr, out float score)
    {
        score = 0f;
        if (_basePtr == null || BigramCount == 0 || string.IsNullOrEmpty(prev) || string.IsNullOrEmpty(curr))
            return false;

        Span<byte> keyBuf = stackalloc byte[128];
        if (!TryEncodeKey2(prev, curr, keyBuf, out int keyLen))
            return false;

        return BinarySearchTable(_bigramTableOffset, BigramCount, keyBuf[..keyLen], out score);
    }

    public bool TryGetTrigramScore(string prev2, string prev1, string curr, out float score)
    {
        score = 0f;
        if (_basePtr == null || TrigramCount == 0 ||
            string.IsNullOrEmpty(prev2) || string.IsNullOrEmpty(prev1) || string.IsNullOrEmpty(curr))
            return false;

        Span<byte> keyBuf = stackalloc byte[192];
        if (!TryEncodeKey3(prev2, prev1, curr, keyBuf, out int keyLen))
            return false;

        return BinarySearchTable(_trigramTableOffset, TrigramCount, keyBuf[..keyLen], out score);
    }

    private bool BinarySearchTable(long tableOffset, int count, ReadOnlySpan<byte> target, out float score)
    {
        int lo = 0, hi = count - 1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            byte* entryPtr = _basePtr + tableOffset + (long)mid * EntrySize;
            uint strOff = *(uint*)entryPtr;
            ushort strLen = *(ushort*)(entryPtr + 4);

            var candidate = new ReadOnlySpan<byte>(_basePtr + _stringPoolOffset + strOff, strLen);
            int cmp = candidate.SequenceCompareTo(target);
            if (cmp == 0)
            {
                score = *(float*)(entryPtr + 8);
                return true;
            }
            if (cmp < 0) lo = mid + 1;
            else hi = mid - 1;
        }

        score = 0f;
        return false;
    }

    private static bool TryEncodeKey2(string a, string b, Span<byte> dest, out int written)
    {
        written = 0;
        int maxBytes = Encoding.UTF8.GetMaxByteCount(a.Length) + 1 + Encoding.UTF8.GetMaxByteCount(b.Length);
        if (maxBytes > dest.Length) return false;
        int n1 = Encoding.UTF8.GetBytes(a, dest);
        dest[n1] = (byte)'\t';
        int n2 = Encoding.UTF8.GetBytes(b, dest[(n1 + 1)..]);
        written = n1 + 1 + n2;
        return true;
    }

    private static bool TryEncodeKey3(string a, string b, string c, Span<byte> dest, out int written)
    {
        written = 0;
        int maxBytes = Encoding.UTF8.GetMaxByteCount(a.Length) + 1 +
                       Encoding.UTF8.GetMaxByteCount(b.Length) + 1 +
                       Encoding.UTF8.GetMaxByteCount(c.Length);
        if (maxBytes > dest.Length) return false;
        int n1 = Encoding.UTF8.GetBytes(a, dest);
        dest[n1] = (byte)'\t';
        int n2 = Encoding.UTF8.GetBytes(b, dest[(n1 + 1)..]);
        dest[n1 + 1 + n2] = (byte)'\t';
        int n3 = Encoding.UTF8.GetBytes(c, dest[(n1 + 2 + n2)..]);
        written = n1 + 2 + n2 + n3;
        return true;
    }

    /// <summary>
    /// Compiles an ARPA (KenLM/SRILM) or TSV/TXT N-gram file into a zero-GC mmap XSNG binary file.
    /// Returns the number of compiled 2-gram and 3-gram entries.
    /// </summary>
    public static (int Bigrams, int Trigrams) CompileFromTextFile(string sourcePath, string outputBinPath)
    {
        var bigrams = new Dictionary<string, float>(StringComparer.Ordinal);
        var trigrams = new Dictionary<string, float>(StringComparer.Ordinal);

        int arpaSection = 0; // 0 = unknown/TSV, 1 = 1-gram, 2 = 2-gram, 3 = 3-gram
        bool isArpa = sourcePath.EndsWith(".arpa", StringComparison.OrdinalIgnoreCase);

        foreach (string rawLine in File.ReadLines(sourcePath, Encoding.UTF8))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#') continue;

            if (line.StartsWith('\\'))
            {
                isArpa = true;
                if (line.Equals("\\2-grams:", StringComparison.OrdinalIgnoreCase)) arpaSection = 2;
                else if (line.Equals("\\3-grams:", StringComparison.OrdinalIgnoreCase)) arpaSection = 3;
                else if (line.Equals("\\1-grams:", StringComparison.OrdinalIgnoreCase)) arpaSection = 1;
                else arpaSection = 0;
                continue;
            }

            if (isArpa)
            {
                if (arpaSection is not (2 or 3)) continue;
                // ARPA format: <log10_prob>\t<w1 w2 [w3]>[\t<backoff>]
                int tab1 = line.IndexOf('\t');
                if (tab1 <= 0) continue;
                if (!float.TryParse(line.AsSpan(0, tab1), NumberStyles.Float, CultureInfo.InvariantCulture, out float logProb))
                    continue;

                int tab2 = line.IndexOf('\t', tab1 + 1);
                string ngramText = tab2 > tab1 ? line[(tab1 + 1)..tab2] : line[(tab1 + 1)..];
                string[] parts = ngramText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != arpaSection) continue;
                if (parts.Any(p => p.StartsWith('<') && p.EndsWith('>'))) continue;

                // Convert log10 prob (typically -6.0 .. -0.1) to positive Viterbi bonus [4.0 .. 34.0]
                float bonus = Math.Clamp((logProb + 6.5f) * 5.2f, 2.0f, 36.0f);
                if (arpaSection == 2)
                {
                    string key = $"{parts[0]}\t{parts[1]}";
                    if (!bigrams.TryGetValue(key, out float old) || bonus > old) bigrams[key] = bonus;
                }
                else
                {
                    string key = $"{parts[0]}\t{parts[1]}\t{parts[2]}";
                    if (!trigrams.TryGetValue(key, out float old) || bonus > old) trigrams[key] = bonus;
                }
            }
            else
            {
                // TSV/TXT format: "w1 w2\tcount_or_score" or "w1\tw2\tcount" or "w1 w2 w3\tcount"
                string[] tabParts = line.Split('\t', StringSplitOptions.RemoveEmptyEntries);
                string[] words;
                float rawVal = 10f;

                if (tabParts.Length == 2 && tabParts[0].Contains(' '))
                {
                    words = tabParts[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    float.TryParse(tabParts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out rawVal);
                }
                else if (tabParts.Length == 3 && float.TryParse(tabParts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float v2))
                {
                    words = [tabParts[0], tabParts[1]];
                    rawVal = v2;
                }
                else if (tabParts.Length == 4 && float.TryParse(tabParts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float v3))
                {
                    words = [tabParts[0], tabParts[1], tabParts[2]];
                    rawVal = v3;
                }
                else
                {
                    continue;
                }

                // Support both negative log-probs and positive frequency counts
                float bonus = rawVal <= 0f
                    ? Math.Clamp((rawVal + 6.5f) * 5.2f, 2.0f, 36.0f)
                    : Math.Clamp((float)(Math.Log10(rawVal + 1.0) * 6.5), 3.0f, 36.0f);

                if (words.Length == 2)
                {
                    string key = $"{words[0]}\t{words[1]}";
                    if (!bigrams.TryGetValue(key, out float old) || bonus > old) bigrams[key] = bonus;
                }
                else if (words.Length == 3)
                {
                    string key = $"{words[0]}\t{words[1]}\t{words[2]}";
                    if (!trigrams.TryGetValue(key, out float old) || bonus > old) trigrams[key] = bonus;
                }
            }
        }

        if (bigrams.Count == 0 && trigrams.Count == 0)
            return (0, 0);

        WriteBinary(bigrams, trigrams, outputBinPath);
        return (bigrams.Count, trigrams.Count);
    }

    public static void WriteBinary(
        IReadOnlyDictionary<string, float> bigrams,
        IReadOnlyDictionary<string, float> trigrams,
        string outputBinPath)
    {
        var biList = bigrams.Select(kv => (Bytes: Encoding.UTF8.GetBytes(kv.Key), Score: kv.Value)).ToList();
        var triList = trigrams.Select(kv => (Bytes: Encoding.UTF8.GetBytes(kv.Key), Score: kv.Value)).ToList();

        biList.Sort((a, b) => a.Bytes.AsSpan().SequenceCompareTo(b.Bytes));
        triList.Sort((a, b) => a.Bytes.AsSpan().SequenceCompareTo(b.Bytes));

        uint biTableOff = HeaderSize;
        uint triTableOff = biTableOff + (uint)(biList.Count * EntrySize);
        uint strPoolOff = triTableOff + (uint)(triList.Count * EntrySize);

        string tempPath = outputBinPath + $".{Guid.NewGuid():N}.tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(outputBinPath)!);
        try
        {
            using (var fs = File.Create(tempPath))
            using (var bw = new BinaryWriter(fs, Encoding.UTF8))
            {
                // Header (32 bytes)
                bw.Write(Magic);
                bw.Write(FormatVersion);
                bw.Write(biList.Count);
                bw.Write(triList.Count);
                bw.Write(biTableOff);
                bw.Write(triTableOff);
                bw.Write(strPoolOff);
                bw.Write(0u); // reserved

                uint curStrOff = 0;
                foreach (var item in biList)
                {
                    bw.Write(curStrOff);
                    bw.Write((ushort)item.Bytes.Length);
                    bw.Write((ushort)0);
                    bw.Write(item.Score);
                    curStrOff += (uint)item.Bytes.Length;
                }

                foreach (var item in triList)
                {
                    bw.Write(curStrOff);
                    bw.Write((ushort)item.Bytes.Length);
                    bw.Write((ushort)0);
                    bw.Write(item.Score);
                    curStrOff += (uint)item.Bytes.Length;
                }

                foreach (var item in biList) bw.Write(item.Bytes);
                foreach (var item in triList) bw.Write(item.Bytes);
            }

            File.Move(tempPath, outputBinPath, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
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
