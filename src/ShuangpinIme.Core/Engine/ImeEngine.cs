using ShuangpinIme.Core.Lexicon;
using ShuangpinIme.Core.Models;
using ShuangpinIme.Core.Pinyin;
using ShuangpinIme.Core.Text;

namespace ShuangpinIme.Core.Engine;

public sealed partial class ImeEngine
{
    public LexiconStore Lexicon { get; }
    public ShuangpinScheme ActiveScheme { get; set; }
    public InputMode InputMode { get; set; } = InputMode.HybridShuangpinAndQuanpin;
    public int PageSize { get; set; } = 5;
    public bool IsChineseMode { get; set; } = true;
    public bool LearnFromCommits { get; set; } = true;
    public bool TraditionalChinese { get; set; } = false;
    public bool SymbolCandidatesEnabled
    {
        get => _symbolCandidatesEnabled;
        set
        {
            if (_symbolCandidatesEnabled == value) return;
            _symbolCandidatesEnabled = value;
            if (!HasActiveComposition) return;
            _pageIndex = 0;
            _highlightIndex = 0;
            RebuildCandidates();
        }
    }
    public Func<string, string>? TraditionalConverter { get; set; }

    private string _rawInput = "";
    private string? _prev2CommittedWord;
    private string? _lastCommittedWord;
    private string _pendingPhraseText = "";
    private string _pendingPhrasePinyin = "";
    private List<CandidateItem> _allCandidates = [];
    private bool _symbolCandidatesEnabled = true;
    private int? _shortFirstPageCount;
    private int _pageIndex;
    private int _highlightIndex;
    private bool _isAssociationMode;
    private string _preeditDisplay = "";

    public ImeEngine(LexiconStore lexicon, ShuangpinScheme activeScheme, TimeProvider? timeProvider = null)
    {
        Lexicon = lexicon;
        ActiveScheme = activeScheme;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public bool HasActiveComposition => _rawInput.Length > 0;
    public bool HasCandidates => _allCandidates.Count > 0;
    public string RawInput => _rawInput;

    private int FirstPageCount => _shortFirstPageCount ?? Math.Min(PageSize, _allCandidates.Count);
    private int TotalPages => !HasCandidates ? 0 : 1 + (_allCandidates.Count - FirstPageCount + PageSize - 1) / PageSize;
    private int CurrentPageStart => _pageIndex == 0 ? 0 : FirstPageCount + (_pageIndex - 1) * PageSize;
    private int CurrentPageCount => _pageIndex == 0 ? FirstPageCount : Math.Min(PageSize, _allCandidates.Count - CurrentPageStart);

    public void Clear()
    {
        _rawInput = "";
        _preeditDisplay = "";
        _spellingBeforeBackspace = null;
        _pendingPhraseText = "";
        _pendingPhrasePinyin = "";
        _allCandidates.Clear();
        _shortFirstPageCount = null;
        _pageIndex = 0;
        _highlightIndex = 0;
        _isAssociationMode = false;
    }

    public void ResetInputContext()
    {
        EndHabitSentence();
        Clear();
        _prev2CommittedWord = null;
        _lastCommittedWord = null;
        _lastCommitLearning = null;
    }

    public void DismissAssociation()
    {
        if (_isAssociationMode)
        {
            _allCandidates.Clear();
            _isAssociationMode = false;
            _pageIndex = 0;
            _highlightIndex = 0;
        }
    }

    public void ProcessChar(char ch)
    {
        _isAssociationMode = false;
        if (_habitBoundaryPending)
            EndHabitSentence();
        else
            SettleIdleHabitSentence();
        _lastCommitLearning = null;
        _settledSentence = null;
        _rawInput += char.ToLowerInvariant(ch);
        _pageIndex = 0;
        _highlightIndex = 0;
        RebuildCandidates();
    }

    public bool Backspace()
    {
        if (_rawInput.Length == 0)
        {
            DismissAssociation();
            return false;
        }

        if (AdaptiveFuzzyEnabled && LearnFromCommits)
            _spellingBeforeBackspace ??= _rawInput;
        _rawInput = _rawInput[..^1];
        _pageIndex = 0;
        _highlightIndex = 0;
        if (_rawInput.Length == 0)
        {
            string? original = _spellingBeforeBackspace;
            Clear();
            _spellingBeforeBackspace = original;
        }
        else
            RebuildCandidates();
        return true;
    }

    public bool NextPage()
    {
        if (_pageIndex + 1 < TotalPages)
        {
            _pageIndex++;
            _highlightIndex = 0;
            return true;
        }
        return false;
    }

    public bool PrevPage()
    {
        if (_pageIndex > 0)
        {
            _pageIndex--;
            _highlightIndex = 0;
            return true;
        }
        return false;
    }

    public void MoveHighlight(int delta)
    {
        var pageItems = GetCurrentPageCandidates();
        if (pageItems.Count == 0) return;
        _highlightIndex = (_highlightIndex + delta + pageItems.Count) % pageItems.Count;
    }

    public string? CommitHighlighted() => SelectCandidate(_highlightIndex);

    public string? CommitRawEnglish()
    {
        if (_rawInput.Length == 0) return null;
        string raw = _rawInput;
        EndHabitSentence();
        Clear();
        return raw;
    }

    public string? SelectCandidate(int indexOnPage, Func<string, bool>? sendOutput = null)
    {
        if (indexOnPage < 0 || indexOnPage >= CurrentPageCount) return null;

        int globalIdx = CurrentPageStart + indexOnPage;
        var chosen = _allCandidates[globalIdx];
        string committed = chosen.Text;
        bool isSymbol = chosen.SourceTag == SymbolCatalog.CandidateTag;
        string committedOutput = isSymbol ? committed : ApplyOutputTransform(committed);

        if (sendOutput is not null && !sendOutput(committedOutput)) return null;

        if (isSymbol)
        {
            // Treat the symbol as a sentence boundary. Leave any preceding Han text
            // for normal sentence settlement, and never add the symbol to learning.
            Clear();
            _habitBoundaryPending = true;
            _lastCommitLearning = null;
            _settledSentence = null;
            _prev2CommittedWord = _lastCommittedWord = null;
            return committedOutput;
        }

        bool completesComposition = _isAssociationMode || chosen.ConsumedLength <= 0 || chosen.ConsumedLength >= _rawInput.Length;
        // Non-top selection signals a stronger preference for the chosen word.
        int boost = globalIdx > 0 ? 3 : 1;

        if (LearnFromCommits && !_isAssociationMode && !string.IsNullOrWhiteSpace(chosen.PinyinDisplay))
        {
            _pendingPhraseText += committed;
            _pendingPhrasePinyin = string.IsNullOrEmpty(_pendingPhrasePinyin)
                ? chosen.PinyinDisplay
                : $"{_pendingPhrasePinyin} {chosen.PinyinDisplay}";
        }

        LearnCandidate(chosen, committedOutput, boost, completesComposition);
        _prev2CommittedWord = LearnFromCommits ? _lastCommittedWord : null;
        _lastCommittedWord = LearnFromCommits ? committed : null;

        if (completesComposition)
        {
            Clear();
            TriggerAssociation(committed, committedOutput);
        }
        else
        {
            // Partial selection (e.g. selected first part of a longer buffer)
            _rawInput = _rawInput[chosen.ConsumedLength..];
            _pageIndex = 0;
            _highlightIndex = 0;
            RebuildCandidates();
        }

        return committedOutput;
    }

    private string ApplyOutputTransform(string text)
    {
        if (TraditionalChinese && TraditionalConverter is not null && !string.IsNullOrEmpty(text))
            return TraditionalConverter(text);
        return text;
    }

    private void TriggerAssociation(string committedWord, string committedOutput)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        var nextWords = Lexicon.GetNextWordAssociations(committedWord, PageSize * 2, _prev2CommittedWord)
            .Where(x =>
            {
                string output = ApplyOutputTransform(x.Word);
                return !IsRedundantAssociation(committedOutput, output) && used.Add(output);
            })
            .ToList();
        if (nextWords.Count == 0) return;

        _allCandidates = nextWords.Select(x => new CandidateItem
        {
            Text = x.Word,
            PinyinDisplay = "",
            SourceTag = "联想",
            Score = x.Score,
            ConsumedLength = 0
        }).ToList();
        _isAssociationMode = true;
        _preeditDisplay = "联想";
        _pageIndex = 0;
        _highlightIndex = 0;
    }

    public List<CandidateItem> GetCurrentPageCandidates()
    {
        int count = CurrentPageCount;
        if (count <= 0) return [];
        var slice = _allCandidates.GetRange(CurrentPageStart, count);
        if (!TraditionalChinese || TraditionalConverter is null)
            return slice;

        var converted = new List<CandidateItem>(slice.Count);
        foreach (var c in slice)
        {
            converted.Add(new CandidateItem
            {
                Text = c.SourceTag == SymbolCatalog.CandidateTag ? c.Text : TraditionalConverter(c.Text),
                PinyinDisplay = c.PinyinDisplay,
                ShapeCode = c.ShapeCode,
                SourceTag = c.SourceTag,
                Score = c.Score,
                ConsumedLength = c.ConsumedLength
            });
        }
        return converted;
    }

    internal static bool IsRedundantAssociation(string committedWord, string candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate)) return true;
        if (string.IsNullOrWhiteSpace(committedWord)) return false;

        // Exact repeat (e.g. "问题" -> "问题")
        if (string.Equals(candidate, committedWord, StringComparison.Ordinal)) return true;
        // Stuttering prefix repeat (e.g. "问题" -> "问题解决")
        if (candidate.StartsWith(committedWord, StringComparison.Ordinal)) return true;
        // Trailing substring repeat (e.g. "输入法" -> "法" or "入法")
        if (committedWord.EndsWith(candidate, StringComparison.Ordinal)) return true;
        // Leading substring repeat (e.g. "我们" -> "我")
        if (committedWord.StartsWith(candidate, StringComparison.Ordinal)) return true;

        return false;
    }

    public ImeViewState GetViewState() => new()
    {
        RawInput = _rawInput,
        PreeditDisplay = _preeditDisplay,
        Candidates = GetCurrentPageCandidates(),
        PageIndex = _pageIndex,
        PageSize = PageSize,
        TotalCandidates = _allCandidates.Count,
        TotalPages = TotalPages,
        HighlightIndex = _highlightIndex,
        IsAssociationMode = _isAssociationMode,
        IsChineseMode = IsChineseMode,
        ActiveSchemeName = ActiveScheme.Name,
        InputMode = InputMode
    };

    private void RebuildCandidates()
    {
        _allCandidates.Clear();
        _shortFirstPageCount = null;
        if (string.IsNullOrEmpty(_rawInput))
        {
            _preeditDisplay = "";
            return;
        }

        var merged = new Dictionary<string, CandidateItem>(StringComparer.Ordinal);
        bool runWubi = InputMode is InputMode.Wubi86 or InputMode.WubiAndPinyin;
        bool runShuangpin = InputMode is InputMode.HybridShuangpinAndQuanpin or InputMode.ShuangpinOnly or InputMode.XiaoheYinXing;
        bool runQuanpin = InputMode is InputMode.HybridShuangpinAndQuanpin or InputMode.QuanpinOnly or InputMode.WubiAndPinyin;
        bool allowShape = InputMode == InputMode.XiaoheYinXing || (InputMode == InputMode.HybridShuangpinAndQuanpin && ActiveScheme.SupportsShapeAssist);

        string? bestPreedit = null;
        double bestPreeditScore = double.NegativeInfinity;
        bool recallSentences = SentenceMemoryEnabled && LearnFromCommits && Lexicon.Habits.SentenceCount != 0 && (runShuangpin || runQuanpin);
        int activeFuzzyPairs = runQuanpin || runShuangpin ? GetActiveFuzzyPairs() : 0;
        string compactInput = recallSentences ? _rawInput.Replace("'", "", StringComparison.Ordinal) : "";
        LearnedSentence? learned = recallSentences && compactInput.Length >= 4
            ? Lexicon.Habits.FindSentence(compactInput, allowFullPinyin: runQuanpin)
            : null;
        SyllableSegmentation? fuzzySegment = null;
        double fuzzySegmentScore = double.NegativeInfinity;
        List<SyllableSegmentation> spSegs = [];
        List<SyllableSegmentation> qpSegs = [];

        if (runWubi && _rawInput.Length <= 4 && !_rawInput.Contains(';'))
        {
            var wbItems = DecodeWubi(_rawInput, InputMode == InputMode.Wubi86 ? 45.0 : 24.0, out double wbTop);
            if (wbItems.Count > 0 && wbTop > bestPreeditScore)
            {
                bestPreeditScore = wbTop;
                bestPreedit = $"五笔: {_rawInput}";
            }
            MergeCandidates(merged, wbItems);
        }

        if (runShuangpin)
        {
            spSegs = PinyinTable.SegmentShuangpin(ActiveScheme, _rawInput, allowShape);
            foreach (var seg in spSegs)
            {
                double segBonus = seg.ShapeFilter is not null ? 28.0 : 4.0;
                var items = DecodeSegmentation(seg, _rawInput.Length, segBonus, out double topScore);
                if (items.Count > 0 && topScore > bestPreeditScore)
                {
                    bestPreeditScore = topScore;
                    bestPreedit = FormatPreedit(seg);
                }
                if ((recallSentences || activeFuzzyPairs != 0) && IsCompleteSpelling(seg))
                {
                    if (recallSentences && seg.Syllables.Length is >= 4 and <= 12 &&
                        Lexicon.Habits.FindSentence(string.Concat(seg.Syllables), allowFullPinyin: true, allowInitials: false) is { } match &&
                        (learned is null || match.Count > learned.Count))
                        learned = match;
                    if (activeFuzzyPairs != 0 && (fuzzySegment is null || topScore > fuzzySegmentScore))
                    {
                        fuzzySegment = seg;
                        fuzzySegmentScore = topScore;
                    }
                }
                MergeCandidates(merged, items);
            }
        }

        if (runQuanpin)
        {
            qpSegs = PinyinTable.SegmentFullPinyin(_rawInput);
            int minQpTokens = qpSegs.Count > 0
                ? qpSegs.Min(s => s.Syllables.Length + (string.IsNullOrEmpty(s.TrailingPartial) ? 0 : 1))
                : 0;
            foreach (var seg in qpSegs)
            {
                // Strongly prefer minimal-syllable full-pinyin segmentation (e.g. "shu'cai'y" over "s'hu'cai'y" or "shu'c'ai'y")
                int totalTokens = seg.Syllables.Length + (string.IsNullOrEmpty(seg.TrailingPartial) ? 0 : 1);
                double fullBonus = seg.TrailingPartial is null && seg.Syllables.All(s => s.Length >= 2) ? 10.0 : 0.0;
                fullBonus -= (totalTokens - minQpTokens) * 42.0;
                var items = DecodeSegmentation(seg, _rawInput.Length, fullBonus, out double topScore);
                if (items.Count > 0 && topScore > bestPreeditScore)
                {
                    bestPreeditScore = topScore;
                    bestPreedit = FormatPreedit(seg);
                }
                if (activeFuzzyPairs != 0 && IsCompleteSpelling(seg) && (fuzzySegment is null || topScore > fuzzySegmentScore))
                {
                    fuzzySegment = seg;
                    fuzzySegmentScore = topScore;
                }
                MergeCandidates(merged, items);
            }
        }

        // Last-resort fallback: if still empty (e.g. typo or partial prefix), match longest valid prefix so box is never dead-blank
        if (merged.Count == 0 && _rawInput.Length >= 1 && !runWubi)
        {
            for (int len = _rawInput.Length; len >= 1 && merged.Count == 0; len--)
            {
                string pref = _rawInput[..len];
                foreach (var (pyKey, e) in Lexicon.LookupPrefix(pref, 15))
                {
                    merged[e.Text] = new CandidateItem
                    {
                        Text = e.Text,
                        PinyinDisplay = pyKey,
                        ShapeCode = e.ShapeCode,
                        SourceTag = "补全",
                        Score = ScoreWord(e, pyKey),
                        ConsumedLength = len
                    };
                }
            }
        }

        if (fuzzySegment is not null)
            AddFuzzyCandidates(merged, fuzzySegment, activeFuzzyPairs);

        _allCandidates = merged.Values
            .OrderByDescending(c => c.ConsumedLength == _rawInput.Length ? 1 : 0)
            .ThenByDescending(c => c.SourceTag != "模糊音")
            .ThenByDescending(c => c.Score)
            .Take(100)
            .ToList();

        InsertLearnedSentence(learned);
        if (SymbolCandidatesEnabled)
            InsertSymbolCandidates(qpSegs.Concat(spSegs));
        _preeditDisplay = bestPreedit ?? _rawInput;
    }

    private void InsertSymbolCandidates(IEnumerable<SyllableSegmentation> segments)
    {
        var symbols = segments.Where(IsCompleteSpelling)
            .SelectMany(s => SymbolCatalog.Lookup(string.Concat(s.Syllables)))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (symbols.Count == 0 && _rawInput.Length >= 3)
        {
            symbols = segments.Where(s => s.ShapeFilter is null &&
                    s.Syllables.Length >= (s.TrailingPartial is null ? 2 : 1) &&
                    s.Syllables.All(PinyinTable.ValidSyllables.Contains))
                .SelectMany(s => SymbolCatalog.LookupPrefix(string.Concat(s.Syllables) + s.TrailingPartial))
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }
        if (symbols.Count == 0) return;

        var seen = new HashSet<string>(_allCandidates.Select(c => ApplyOutputTransform(c.Text)), StringComparer.Ordinal);
        var toInsert = symbols.Where(seen.Add).Select(symbol => new CandidateItem
        {
            Text = symbol, SourceTag = SymbolCatalog.CandidateTag, ConsumedLength = _rawInput.Length
        }).ToList();
        if (toInsert.Count == 0) return;

        // Keep the first choice and the existing learned-sentence slot.
        int insertAt = _allCandidates.Count > 1 && _allCandidates[1].SourceTag == "常用"
            ? 2 : Math.Min(1, _allCandidates.Count);
        int firstPageLimit = Math.Clamp(PageSize - insertAt, 0, Math.Min(2, toInsert.Count));
        _allCandidates.InsertRange(insertAt, toInsert.Take(firstPageLimit));

        if (toInsert.Count > firstPageLimit)
        {
            int overflowAt = Math.Min(PageSize, _allCandidates.Count);
            if (overflowAt < PageSize) _shortFirstPageCount = overflowAt;
            _allCandidates.InsertRange(overflowAt, toInsert.Skip(firstPageLimit));
        }
    }

    private List<CandidateItem> DecodeWubi(string code, double modeBonus, out double topScore)
    {
        Lexicon.EnsureWubiLoaded();
        var results = new List<CandidateItem>();
        topScore = double.NegativeInfinity;

        var exact = Lexicon.LookupWubiExact(code)
            .OrderByDescending(e => ScoreWord(e, code))
            .Take(35);

        foreach (var e in exact)
        {
            double s = ScoreWord(e, code) + modeBonus + 55.0;
            if (s > topScore) topScore = s;
            results.Add(new CandidateItem
            {
                Text = e.Text,
                PinyinDisplay = code,
                ShapeCode = code,
                SourceTag = "五笔",
                Score = s,
                ConsumedLength = code.Length
            });
        }

        if (results.Count < 15 && code.Length < 4)
        {
            foreach (var (wbCode, e) in Lexicon.LookupWubiPrefix(code, 20).OrderByDescending(x => ScoreWord(x.Entry, x.Code)))
            {
                double s = ScoreWord(e, wbCode) + modeBonus + 5.0;
                if (s > topScore) topScore = s;
                results.Add(new CandidateItem
                {
                    Text = e.Text,
                    PinyinDisplay = wbCode,
                    ShapeCode = wbCode,
                    SourceTag = "五笔",
                    Score = s,
                    ConsumedLength = code.Length
                });
            }
        }
        else if (code.Contains('z'))
        {
            foreach (var (wbCode, e) in Lexicon.LookupWubiPrefix(code, 25).OrderByDescending(x => ScoreWord(x.Entry, x.Code)))
            {
                double s = ScoreWord(e, wbCode) + modeBonus + 30.0;
                if (s > topScore) topScore = s;
                results.Add(new CandidateItem
                {
                    Text = e.Text,
                    PinyinDisplay = wbCode,
                    ShapeCode = wbCode,
                    SourceTag = "五笔",
                    Score = s,
                    ConsumedLength = code.Length
                });
            }
        }

        return results;
    }

    private static string FormatPreedit(SyllableSegmentation seg)
    {
        var baseStr = string.Join('\'', seg.Syllables);
        if (!string.IsNullOrEmpty(seg.ShapeFilter))
            return $"{baseStr} [{seg.ShapeFilter}]";
        if (!string.IsNullOrEmpty(seg.TrailingPartial))
            return string.IsNullOrEmpty(baseStr) ? seg.TrailingPartial : $"{baseStr}'{seg.TrailingPartial}";
        return baseStr;
    }

    private static void MergeCandidates(Dictionary<string, CandidateItem> merged, List<CandidateItem> items)
    {
        foreach (var item in items)
        {
            if (!merged.TryGetValue(item.Text, out var existing) || item.Score > existing.Score)
                merged[item.Text] = item;
        }
    }

    private List<CandidateItem> DecodeSegmentation(SyllableSegmentation seg, int rawLen, double modeBonus, out double topScore)
    {
        var results = new List<CandidateItem>();
        topScore = double.NegativeInfinity;

        string tag = seg.ShapeFilter is not null
            ? "音形"
            : (seg.IsShuangpin ? "双拼" : "全拼");

        // Case 1: Xiaohe YinXing / Shape filter on single syllable (e.g., "mkry" -> ming + shape "ry" -> 明)
        if (!string.IsNullOrEmpty(seg.ShapeFilter) && seg.Syllables.Length == 1)
        {
            string sylKey = seg.Syllables[0];
            var exact = Lexicon.LookupExact(sylKey);
            foreach (var e in exact)
            {
                if (e.ShapeCode is null) continue;
                bool fullMatch = e.ShapeCode.Equals(seg.ShapeFilter, StringComparison.OrdinalIgnoreCase);
                bool prefixMatch = e.ShapeCode.StartsWith(seg.ShapeFilter, StringComparison.OrdinalIgnoreCase);
                if (!fullMatch && !prefixMatch) continue;

                double s = ScoreWord(e, sylKey) + modeBonus + (fullMatch ? 35.0 : 18.0);
                if (s > topScore) topScore = s;
                results.Add(new CandidateItem
                {
                    Text = e.Text,
                    PinyinDisplay = sylKey,
                    ShapeCode = e.ShapeCode,
                    SourceTag = "音形",
                    Score = s,
                    ConsumedLength = rawLen
                });
            }
            return results;
        }

        // Case 2: Only trailing partial (e.g., single letter "l", "d", "w", or "sh")
        if (seg.Syllables.Length == 0 && !string.IsNullOrEmpty(seg.TrailingPartial))
        {
            foreach (var (pyKey, e) in LookupTopSingleCharsByPrefix(seg.TrailingPartial, 35))
            {
                double s = ScoreWord(e, pyKey) + modeBonus - 10.0;
                if (s > topScore) topScore = s;
                results.Add(new CandidateItem
                {
                    Text = e.Text,
                    PinyinDisplay = pyKey,
                    ShapeCode = e.ShapeCode,
                    SourceTag = tag,
                    Score = s,
                    ConsumedLength = rawLen
                });
            }
            return results;
        }

        // Case 3: Exact full-key phrase/char match
        string fullKey = string.Join(' ', seg.Syllables);
        bool hasTrailing = !string.IsNullOrEmpty(seg.TrailingPartial);

        if (!hasTrailing)
        {
            foreach (var e in LookupHabitExact(fullKey).OrderByDescending(x => ScoreWord(x, fullKey)).Take(60))
            {
                double s = ScoreWord(e, fullKey) + modeBonus + 40.0 + seg.Syllables.Length * 6.0;
                if (_lastCommittedWord is not null)
                    s += Lexicon.GetNgramBonus(_prev2CommittedWord, _lastCommittedWord, e.Text);
                if (s > topScore) topScore = s;
                results.Add(new CandidateItem
                {
                    Text = e.Text,
                    PinyinDisplay = fullKey,
                    ShapeCode = e.ShapeCode,
                    SourceTag = tag,
                    Score = s,
                    ConsumedLength = rawLen
                });
            }

            // 简拼 & 全简混拼 match (e.g. "shm" -> 什么, "zmyang" -> 怎么样, "weishm" -> 为什么, "zgren" -> 中国人)
            bool hasInitialToken = seg.Syllables.Any(x => x.Length == 1 || x is "zh" or "ch" or "sh");
            if (seg.Syllables.Length >= 2 && seg.Syllables.Length <= 6 && hasInitialToken)
            {
                string initKey = string.Join(' ', seg.Syllables.Select(x => x[0]));
                var initMatches = Lexicon.LookupInitials(initKey);

                // Pre-fetch valid character sets for any full-syllable positions to ensure exact match on full syllables!
                HashSet<char>?[]? fullCharFilters = null;
                for (int idx = 0; idx < seg.Syllables.Length; idx++)
                {
                    string tok = seg.Syllables[idx];
                    if (tok.Length >= 2 && tok is not ("zh" or "ch" or "sh"))
                    {
                        fullCharFilters ??= new HashSet<char>?[seg.Syllables.Length];
                        var set = new HashSet<char>();
                        foreach (var chEntry in Lexicon.LookupExact(tok))
                            if (chEntry.Text.Length == 1) set.Add(chEntry.Text[0]);
                        fullCharFilters[idx] = set;
                    }
                }

                foreach (var e in initMatches.OrderByDescending(x => ScoreWord(x, initKey)))
                {
                    if (fullCharFilters is not null)
                    {
                        if (e.Text.Length != seg.Syllables.Length) continue;
                        bool ok = true;
                        for (int idx = 0; idx < fullCharFilters.Length; idx++)
                        {
                            var fSet = fullCharFilters[idx];
                            if (fSet is not null && !fSet.Contains(e.Text[idx])) { ok = false; break; }
                        }
                        if (!ok) continue;
                    }

                    double bonus = fullCharFilters is not null ? 32.0 : 18.0;
                    double s = ScoreWord(e, initKey) + modeBonus + bonus;
                    if (s > topScore) topScore = s;
                    results.Add(new CandidateItem
                    {
                        Text = e.Text,
                        PinyinDisplay = initKey,
                        ShapeCode = e.ShapeCode,
                        SourceTag = "简拼",
                        Score = s,
                        ConsumedLength = rawLen
                    });
                    if (results.Count >= 30) break;
                }
            }
        }
        else if (seg.Syllables.Length >= 1 && !string.IsNullOrEmpty(seg.TrailingPartial))
        {
            // Prefix phrase completion (works for BOTH Full Pinyin AND odd-key Shuangpin! e.g. "shenm" -> 什么, "vsg" -> 中国)
            string phrasePrefix = $"{fullKey} {seg.TrailingPartial}";
            // Longer phrases can fill the lookup limit before later syllables are reached.
            foreach (var (pyKey, e) in Lexicon.LookupPrefix(phrasePrefix, 180)
                .Union(Lexicon.LookupPrefix(phrasePrefix, 180, matchSameSyllableCount: true))
                .OrderByDescending(x => ScoreWord(x.Entry, x.PinyinKey))
                .Take(20))
            {
                int pySylCount = pyKey.Count(c => c == ' ') + 1;
                double lenBonus = pySylCount == seg.Syllables.Length + 1 ? 36.0 : 12.0;
                double s = ScoreWord(e, pyKey) + modeBonus + lenBonus;
                if (s > topScore) topScore = s;
                results.Add(new CandidateItem
                {
                    Text = e.Text,
                    PinyinDisplay = pyKey,
                    ShapeCode = e.ShapeCode,
                    SourceTag = "补全",
                    Score = s,
                    ConsumedLength = rawLen
                });
            }
        }

        // Case 4: Top-K Beam Viterbi Whole-Sentence Decoding (works for full syllables, mixed 简拼/全简混拼, AND trailing partials!)
        string[] viterbiTokens = hasTrailing
            ? [.. seg.Syllables, seg.TrailingPartial!]
            : seg.Syllables;

        if (viterbiTokens.Length >= 2)
        {
            var sentences = DecodeViterbiTopK(viterbiTokens, topK: 3);
            foreach (var (text, score) in sentences)
            {
                double s = score + modeBonus + (hasTrailing ? 22.0 : 30.0);
                if (s > topScore) topScore = s;
                results.Add(new CandidateItem
                {
                    Text = text,
                    PinyinDisplay = fullKey,
                    SourceTag = tag,
                    Score = s,
                    ConsumedLength = rawLen
                });
            }
        }

        // Case 5: Prefix words & single-char homophones for partial selection / pagination
        bool hasSeparators = !seg.IsShuangpin && _rawInput.Contains('\'');
        for (int take = Math.Min(seg.Syllables.Length - (hasTrailing ? 0 : 1), 4); take >= 1; take--)
        {
            string subKey = string.Join(' ', seg.Syllables.Take(take));
            int consumed = seg.IsShuangpin
                ? seg.FirstShuangpinSyllableLength + (take - 1) * 2
                : seg.Syllables.Take(take).Sum(x => x.Length);
            if (hasSeparators)
            {
                int rawOffset = 0;
                int remainingLetters = consumed;
                while (rawOffset < rawLen && remainingLetters > 0)
                {
                    if (_rawInput[rawOffset++] != '\'') remainingLetters--;
                }
                while (rawOffset < rawLen && _rawInput[rawOffset] == '\'') rawOffset++;
                consumed = rawOffset;
            }
            var subMatches = LookupHabitExact(subKey)
                .OrderByDescending(e => ScoreWord(e, subKey))
                .Take(take == 1 ? 30 : 10);

            foreach (var e in subMatches)
            {
                double s = ScoreWord(e, subKey) + modeBonus - (seg.Syllables.Length - take) * 8.0;
                if (s > topScore) topScore = s;
                results.Add(new CandidateItem
                {
                    Text = e.Text,
                    PinyinDisplay = subKey,
                    ShapeCode = e.ShapeCode,
                    SourceTag = tag,
                    Score = s,
                    ConsumedLength = Math.Min(consumed, rawLen)
                });
            }
        }

        return results;
    }

    private List<(string Text, double Score)> DecodeViterbiTopK(string[] syllables, int topK = 3)
    {
        int n = syllables.Length;
        const int beamWidth = 8;
        // Word insertion penalty: strongly prefers fewer, longer coherent words/idioms (e.g. "我 + 听天由命" over "我听 + 天 + 又名")
        const double wordInsertionPenalty = 26.0;

        var dp = new List<(string Text, string Prev2Word, string LastWord, double Score)>[n + 1];
        for (int i = 0; i <= n; i++) dp[i] = [];
        dp[0].Add(("", _prev2CommittedWord ?? "", _lastCommittedWord ?? "", 0.0));

        for (int i = 0; i < n; i++)
        {
            if (dp[i].Count == 0) continue;
            if (dp[i].Count > beamWidth)
            {
                dp[i].Sort((a, b) => b.Score.CompareTo(a.Score));
                dp[i].RemoveRange(beamWidth, dp[i].Count - beamWidth);
            }

            int maxSpan = Math.Min(6, n - i);
            for (int span = 1; span <= maxSpan; span++)
            {
                // Check if this span contains any partial/initial token (e.g. "z", "m", "sh", "q")
                bool spanHasPartial = false;
                for (int k = 0; k < span; k++)
                {
                    if (!PinyinTable.ValidSyllables.Contains(syllables[i + k]))
                    {
                        spanHasPartial = true;
                        break;
                    }
                }

                string key = string.Join(' ', syllables, i, span);
                List<WordEntry> topMatches;
                double partialPenalty = 0.0;

                if (!spanHasPartial)
                {
                    var matches = LookupHabitExact(key);
                    if (matches.Count == 0) continue;
                    topMatches = matches
                        .OrderByDescending(m => ScoreWord(m, key))
                        .Take(span == 1 ? 3 : 2)
                        .ToList();
                }
                else if (span == 1)
                {
                    // Single partial/initial token (e.g. "l" -> 了/来, "d" -> 的/大, "w" -> 我/为, "sh" -> 是/时)
                    string tok = syllables[i];
                    topMatches = LookupTopSingleCharsByPrefix(tok, 3)
                        .Select(x => x.Entry)
                        .ToList();
                    if (topMatches.Count == 0) continue;
                    partialPenalty = 10.0;
                }
                else if (span <= 4)
                {
                    // Multi-token span containing initials or trailing partial (e.g. "z m" -> 怎么, "zhi lei d" -> 之类的, "jin tian tian q" -> 今天天气)
                    bool prefixSyllablesComplete = true;
                    for (int k = 0; k < span - 1; k++)
                    {
                        if (!PinyinTable.ValidSyllables.Contains(syllables[i + k]))
                        {
                            prefixSyllablesComplete = false;
                            break;
                        }
                    }

                    if (prefixSyllablesComplete)
                    {
                        // Exact prefix match for complete syllables + trailing partial (e.g. "zhi lei d" -> 之类的)
                        string pref = string.Join(' ', syllables, i, span);
                        topMatches = Lexicon.LookupPrefix(pref, 80, matchSameSyllableCount: true)
                            .Where(x => x.Entry.Text.Length == span)
                            .OrderByDescending(x => ScoreWord(x.Entry, x.PinyinKey))
                            .Take(2)
                            .Select(x => x.Entry)
                            .ToList();
                        partialPenalty = 3.0;
                    }
                    else
                    {
                        topMatches = [];
                    }

                    // Only fall back to initials-only lookup when syllables are actually short initials (avoid turning "zhi lei d" into "z l d" -> 在伦敦!)
                    if (topMatches.Count == 0 && !prefixSyllablesComplete)
                    {
                        var initChars = new char[span * 2 - 1];
                        for (int k = 0; k < span; k++)
                        {
                            initChars[k * 2] = syllables[i + k][0];
                            if (k + 1 < span) initChars[k * 2 + 1] = ' ';
                        }
                        string initKey = new string(initChars);
                        var initList = Lexicon.LookupInitials(initKey);
                        if (initList.Count == 0) continue;

                        topMatches = initList
                            .Where(e => e.Text.Length == span)
                            .OrderByDescending(e => ScoreWord(e, initKey))
                            .Take(2)
                            .ToList();
                        if (topMatches.Count == 0) continue;
                        partialPenalty = 8.0 * span;
                    }
                }
                else
                {
                    continue;
                }

                // Superlinear cohesion bonus for 3+ char words & 4-char idioms
                double spanCohesionBonus = span switch
                {
                    1 => 0.0,
                    2 => 16.0,
                    3 => 42.0,
                    4 => 76.0,
                    _ => 90.0 + (span - 4) * 18.0
                };

                foreach (var cur in dp[i])
                {
                    foreach (var m in topMatches)
                    {
                        double baseScore = ScoreWord(m, key);
                        double step = baseScore * span + spanCohesionBonus - wordInsertionPenalty - partialPenalty;
                        if (!string.IsNullOrEmpty(cur.LastWord))
                            step += Lexicon.GetNgramBonus(cur.Prev2Word, cur.LastWord, m.Text);

                        dp[i + span].Add((cur.Text + m.Text, cur.LastWord, m.Text, cur.Score + step));
                    }
                }
            }
        }

        if (dp[n].Count == 0) return [];

        dp[n].Sort((a, b) => b.Score.CompareTo(a.Score));
        var results = new List<(string Text, double Score)>(topK);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in dp[n])
        {
            if (!seen.Add(item.Text)) continue;
            double normScore = item.Score / Math.Max(1.0, n);
            results.Add((item.Text, normScore));
            if (results.Count >= topK) break;
        }
        return results;
    }

    private List<(string PinyinKey, WordEntry Entry)> LookupTopSingleCharsByPrefix(string prefix, int maxReturn)
    {
        var bestByChar = new Dictionary<string, (string Py, WordEntry Entry, double Score)>(StringComparer.Ordinal);
        foreach (var syl in PinyinTable.ValidSyllables)
        {
            if (!syl.StartsWith(prefix, StringComparison.Ordinal)) continue;
            int taken = 0;
            foreach (var e in Lexicon.LookupExact(syl))
            {
                if (e.Text.Length != 1) continue;
                double sc = ScoreWord(e, syl);
                if (!bestByChar.TryGetValue(e.Text, out var cur) || sc > cur.Score)
                    bestByChar[e.Text] = (syl, e, sc);
                if (++taken >= 5) break;
            }
        }

        return bestByChar.Values
            .OrderByDescending(x => x.Score)
            .Take(maxReturn)
            .Select(x => (x.Py, x.Entry))
            .ToList();
    }
}
