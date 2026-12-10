namespace ShuangpinIme.Core.Pinyin;

public static class FuzzyPinyin
{
    public static IReadOnlyList<string> PairNames { get; } =
        Array.AsReadOnly<string>(["in/ing", "en/eng", "an/ang", "z/zh", "c/ch", "s/sh", "n/l", "f/h"]);

    private static readonly (string Short, string Long)[] Pairs =
        [("in", "ing"), ("en", "eng"), ("an", "ang"), ("z", "zh"), ("c", "ch"), ("s", "sh"), ("n", "l"), ("f", "h")];

    private static string? Alternate(string syllable, int pair)
    {
        var (shortPart, longPart) = Pairs[pair];
        string? alternate = pair < 3
            ? syllable.EndsWith(longPart, StringComparison.Ordinal) ? syllable[..^longPart.Length] + shortPart
                : syllable.EndsWith(shortPart, StringComparison.Ordinal) ? syllable[..^shortPart.Length] + longPart : null
            : syllable.StartsWith(longPart, StringComparison.Ordinal) ? shortPart + syllable[longPart.Length..]
                : syllable.StartsWith(shortPart, StringComparison.Ordinal) ? longPart + syllable[shortPart.Length..] : null;
        return alternate is not null && PinyinTable.ValidSyllables.Contains(alternate) ? alternate : null;
    }

    internal static string? FindCorrection(string[] original, string[] committed)
    {
        if (original.Length != committed.Length) return null;
        int changed = -1;
        for (int i = 0; i < original.Length; i++)
        {
            if (original[i] == committed[i]) continue;
            if (changed >= 0) return null;
            changed = i;
        }
        if (changed < 0) return null;

        for (int pair = 0; pair < Pairs.Length; pair++)
            if (Alternate(original[changed], pair) == committed[changed])
                return PairNames[pair];
        return null;
    }

    internal static IEnumerable<string> Expand(string[] syllables, int activePairs)
    {
        const int maxVariants = 4;
        var changes = new List<(int Position, string Value)>(maxVariants);
        var variant = (string[])syllables.Clone();
        for (int pos = 0; pos < syllables.Length; pos++)
        {
            for (int pair = 0; pair < Pairs.Length; pair++)
            {
                if ((activePairs & (1 << pair)) == 0 || Alternate(syllables[pos], pair) is not { } value)
                    continue;
                changes.Add((pos, value));
                variant[pos] = value;
                yield return string.Join(' ', variant);
                variant[pos] = syllables[pos];
                if (changes.Count == maxVariants) yield break;
            }
        }

        int yielded = changes.Count;
        for (int i = 0; i < changes.Count; i++)
        {
            var (first, firstValue) = changes[i];
            for (int j = i + 1; j < changes.Count; j++)
            {
                var (second, secondValue) = changes[j];
                if (first == second) continue;
                variant[first] = firstValue;
                variant[second] = secondValue;
                yield return string.Join(' ', variant);
                variant[first] = syllables[first];
                variant[second] = syllables[second];
                if (++yielded == maxVariants) yield break;
            }
        }
    }
}
