using ShuangpinIme.Core.Lexicon;
using ShuangpinIme.Core.Models;
using ShuangpinIme.Core.Pinyin;

namespace ShuangpinIme.Core.Engine;

public sealed partial class ImeEngine
{
    public bool SentenceMemoryEnabled { get; set; }
    public bool AppHabitsEnabled { get; set; }
    public bool AdaptiveFuzzyEnabled { get; set; }
    public string AppScene { get; set; } = "default";
    public IReadOnlyDictionary<string, bool> FuzzyOverrides { get; set; } = new Dictionary<string, bool>();

    private readonly TimeProvider _timeProvider;
    private string _habitText = "";
    private string _habitPinyin = "";
    private long _lastHabitCommitTimestamp;
    private bool _habitBoundaryPending;
    private string? _spellingBeforeBackspace;
    private (string Text, string Pinyin)? _settledSentence;
    private CommitLearning? _lastCommitLearning;

    private sealed record CommitLearning(
        string Word, string Pinyin, string? Prev, string? Prev2, int Boost, string? Scene,
        int SceneDelta, string? FuzzyPair, string PreviousText, string PreviousPinyin, long PreviousTimestamp,
        (string Word, string Pinyin, int SceneDelta)? AssembledPhrase);

    public bool IsFuzzyPairActive(string pair) =>
        AdaptiveFuzzyEnabled && (FuzzyOverrides.TryGetValue(pair, out bool active)
            ? active
            : Lexicon.Habits.GetFuzzyCount(pair) >= 3);

    public void EndHabitSentence()
    {
        SettleHabitSentence();
        _lastCommitLearning = null;
        _settledSentence = null;
        _spellingBeforeBackspace = null;
        _pendingPhraseText = "";
        _pendingPhrasePinyin = "";
    }

    public void SettleIdleHabitSentence()
    {
        if (_habitText.Length > 0 && _timeProvider.GetElapsedTime(_lastHabitCommitTimestamp) >= TimeSpan.FromSeconds(8))
            SettleHabitSentence();
    }

    public void ClearHabitLearning()
    {
        _habitText = "";
        _habitPinyin = "";
        _habitBoundaryPending = false;
        _settledSentence = null;
        _lastCommitLearning = null;
        _spellingBeforeBackspace = null;
        Lexicon.Habits.Clear();
    }

    private void SettleHabitSentence()
    {
        if (SentenceMemoryEnabled && _habitText.Length is >= 4 and <= 12)
        {
            Lexicon.Habits.RecordSentence(_habitText, _habitPinyin);
            _settledSentence = (_habitText, _habitPinyin);
        }
        _habitText = "";
        _habitPinyin = "";
        _habitBoundaryPending = false;
    }

    public bool NotifyPostCommitBackspace()
    {
        if (_lastCommitLearning is not { } last) return false;
        _lastCommitLearning = null;
        if (_settledSentence is { } settled)
            Lexicon.Habits.RevertSentence(settled.Text, settled.Pinyin);
        _settledSentence = null;
        _habitText = last.PreviousText;
        _habitPinyin = last.PreviousPinyin;
        _lastHabitCommitTimestamp = last.PreviousTimestamp;

        Lexicon.RevertCommitLearning(last.Word, last.Pinyin, last.Prev, last.Boost, last.Prev2, learnWord: last.Scene is null);
        if (last.Scene is { } scene && last.SceneDelta != 0)
            Lexicon.Habits.AdjustAppWord(scene, last.Word, last.Pinyin, -last.SceneDelta);
        if (last.FuzzyPair is { } pair)
            Lexicon.Habits.AdjustFuzzyCount(pair, -1);
        if (last.AssembledPhrase is { } phrase)
        {
            if (last.Scene is null)
                Lexicon.RevertCommitLearning(phrase.Word, phrase.Pinyin, null, boostWeight: 3);
            else if (phrase.SceneDelta != 0)
                Lexicon.Habits.AdjustAppWord(last.Scene, phrase.Word, phrase.Pinyin, -phrase.SceneDelta);
        }
        _lastCommittedWord = last.Prev;
        _prev2CommittedWord = last.Prev2;
        return true;
    }

    private void LearnCandidate(CandidateItem chosen, string output, int boost, bool completesComposition)
    {
        if (!LearnFromCommits) return;

        SettleIdleHabitSentence();
        _settledSentence = null;
        string pinyin = chosen.PinyinDisplay;
        string[] syllables = [];
        bool completePinyin = false;
        if ((SentenceMemoryEnabled || AdaptiveFuzzyEnabled) && !pinyin.Contains(';') &&
            chosen.SourceTag != "五笔" && pinyin.Length > 0)
        {
            syllables = pinyin.Split(' ');
            completePinyin = InputHabits.HasCompletePinyin(output, syllables);
        }

        string previousText = _habitText;
        string previousPinyin = _habitPinyin;
        long previousTimestamp = _lastHabitCommitTimestamp;
        if (SentenceMemoryEnabled)
        {
            bool isHan = InputHabits.IsHanText(output);
            string? sentencePinyin = completePinyin ? pinyin : null;
            if (isHan && sentencePinyin is null && _habitText.Length + output.Length <= 12 &&
                chosen.Text.Length == output.Length)
            {
                string[] readings = Lexicon.ResolveHanReadings(chosen.Text, syllables);
                if (readings.Length == output.Length) sentencePinyin = string.Join(' ', readings);
            }
            if (!isHan || (sentencePinyin is null && _habitText.Length + output.Length <= 12))
            {
                SettleHabitSentence();
                _settledSentence = null;
                previousText = previousPinyin = "";
            }
            else
            {
                // Keep one character beyond the limit as a marker for an overlong sentence.
                _habitText = (_habitText + output)[..Math.Min(_habitText.Length + output.Length, 13)];
                if (_habitText.Length <= 12)
                    _habitPinyin = _habitPinyin.Length == 0 ? sentencePinyin! : $"{_habitPinyin} {sentencePinyin}";
                _lastHabitCommitTimestamp = _timeProvider.GetTimestamp();
            }
        }

        string? pair = null;
        if (AdaptiveFuzzyEnabled && completePinyin && completesComposition &&
            _spellingBeforeBackspace is { } original && original != _rawInput &&
            chosen.SourceTag is "全拼" or "双拼")
        {
            bool shuangpin = chosen.SourceTag == "双拼";
            if (SegmentSpelling(_rawInput, shuangpin).Any(seg => seg.Syllables.SequenceEqual(syllables)))
            {
                foreach (var segment in SegmentSpelling(original, shuangpin))
                {
                    pair = FuzzyPinyin.FindCorrection(segment.Syllables, syllables);
                    if (pair is not null)
                    {
                        Lexicon.Habits.AdjustFuzzyCount(pair, 1);
                        break;
                    }
                }
            }
        }
        _spellingBeforeBackspace = null;

        string? scene = AppHabitsEnabled ? AppScene : null;
        Lexicon.RecordCommit(chosen.Text, pinyin, _lastCommittedWord, boost, _prev2CommittedWord, learnWord: scene is null);
        int sceneDelta = scene is not null && pinyin.Length != 0
            ? Lexicon.Habits.AdjustAppWord(scene, chosen.Text, pinyin, boost)
            : 0;

        (string Word, string Pinyin, int SceneDelta)? assembled = null;
        if (completesComposition && _pendingPhraseText.Length is >= 2 and <= 8 &&
            _pendingPhraseText != chosen.Text && _pendingPhrasePinyin.Length > 0)
        {
            int delta = 0;
            if (scene is null)
                Lexicon.RecordCommit(_pendingPhraseText, _pendingPhrasePinyin, null, boostWeight: 3);
            else
                delta = Lexicon.Habits.AdjustAppWord(scene, _pendingPhraseText, _pendingPhrasePinyin, 3);
            assembled = (_pendingPhraseText, _pendingPhrasePinyin, delta);
        }

        _lastCommitLearning = new CommitLearning(chosen.Text, pinyin, _lastCommittedWord, _prev2CommittedWord,
            boost, scene, sceneDelta, pair, previousText, previousPinyin, previousTimestamp, assembled);
    }

    private IEnumerable<SyllableSegmentation> SegmentSpelling(string input, bool shuangpin) =>
        (shuangpin ? PinyinTable.SegmentShuangpin(ActiveScheme, input, allowShapeAssist: false)
                   : PinyinTable.SegmentFullPinyin(input))
        .Where(IsCompleteSpelling);

    private static bool IsCompleteSpelling(SyllableSegmentation seg) =>
        seg is { TrailingPartial: null, ShapeFilter: null, Syllables.Length: > 0 } &&
        seg.Syllables.All(PinyinTable.ValidSyllables.Contains);

    private double ScoreWord(WordEntry entry, string pinyin) =>
        Lexicon.GetEffectiveScore(entry, pinyin) +
        (AppHabitsEnabled && LearnFromCommits ? Lexicon.Habits.GetAppBonus(AppScene, entry.Text, pinyin) : 0);

    private int GetActiveFuzzyPairs()
    {
        if (!AdaptiveFuzzyEnabled) return 0;
        int activePairs = 0;
        for (int i = 0; i < FuzzyPinyin.PairNames.Count; i++)
            if (IsFuzzyPairActive(FuzzyPinyin.PairNames[i]))
                activePairs |= 1 << i;
        return activePairs;
    }

    private void AddFuzzyCandidates(Dictionary<string, CandidateItem> merged, SyllableSegmentation segment, int activePairs)
    {
        foreach (string key in FuzzyPinyin.Expand(segment.Syllables, activePairs))
        {
            foreach (var entry in LookupHabitExact(key))
            {
                double score = ScoreWord(entry, key);
                if (merged.TryGetValue(entry.Text, out var previous) && previous.ConsumedLength == _rawInput.Length &&
                    (previous.SourceTag != "模糊音" || previous.Score >= score))
                    continue;
                merged[entry.Text] = new CandidateItem
                {
                    Text = entry.Text, PinyinDisplay = key, SourceTag = "模糊音",
                    Score = score, ShapeCode = entry.ShapeCode, ConsumedLength = _rawInput.Length
                };
            }
        }
    }

    private IReadOnlyList<WordEntry> LookupHabitExact(string pinyin)
    {
        var entries = Lexicon.LookupExact(pinyin);
        if (!AppHabitsEnabled || !LearnFromCommits || Lexicon.Habits.GetAppPhrases(AppScene, pinyin) is not { } learned)
            return entries;

        List<WordEntry>? combined = null;
        foreach (string text in learned)
        {
            if (entries.Any(e => e.Text == text)) continue;
            combined ??= [.. entries];
            combined.Add(new WordEntry(text, 3500, isUserWord: true));
        }
        return combined is null ? entries : combined;
    }

    private void InsertLearnedSentence(LearnedSentence? sentence)
    {
        if (sentence is null) return;
        string output = ApplyOutputTransform(sentence.Text);
        int previousIndex = _allCandidates.FindIndex(c => ApplyOutputTransform(c.Text) == output);
        int insertAt = previousIndex == 0 || _allCandidates.Count == 0 ? 0 : 1;
        if (previousIndex >= 0)
            _allCandidates.RemoveAt(previousIndex);
        _allCandidates.Insert(insertAt, new CandidateItem
        {
            Text = sentence.Text, PinyinDisplay = sentence.Pinyin, SourceTag = "常用", ConsumedLength = _rawInput.Length
        });
        if (_allCandidates.Count > 100) _allCandidates.RemoveAt(100);
    }
}
