using System.Net;
using System.Security.Cryptography;
using System.Text;
using ShuangpinIme.Core.Engine;
using ShuangpinIme.Core.Lexicon;
using ShuangpinIme.Core.Models;
using ShuangpinIme.Core.Pinyin;
using ShuangpinIme.Core.Schemes;
using ShuangpinIme.Core.Updater;
using ShuangpinIme.Core.Text;

int passed = 0, failed = 0;

void Assert(bool cond, string name, string detail = "")
{
    if (cond)
    {
        Console.WriteLine($"[PASS] {name}");
        passed++;
    }
    else
    {
        Console.WriteLine($"[FAIL] {name} :: {detail}");
        failed++;
    }
}

void TypeAndCheck(ImeEngine eng, string keys, string expectedTop, string testName)
{
    eng.Clear();
    foreach (char c in keys) eng.ProcessChar(c);
    var state = eng.GetViewState();
    string top = state.Candidates.Count > 0 ? state.Candidates[0].Text : "<empty>";
    Assert(top == expectedTop, testName, $"input='{keys}', expected='{expectedTop}', got='{top}' (preedit='{state.PreeditDisplay}')");
}

var lexicon = new LexiconStore();
var xiaohe = SchemeCatalog.CreateXiaohe();
var ms = SchemeCatalog.CreateMicrosoft();
var zrm = SchemeCatalog.CreateZiranma();
var yx = SchemeCatalog.CreateXiaoheYinXing();

// 1. Hybrid Shuangpin + Full Pinyin (Xiaohe)
var engine = new ImeEngine(lexicon, xiaohe) { InputMode = InputMode.HybridShuangpinAndQuanpin };
TypeAndCheck(engine, "vsgo", "中国", "小鹤双拼：vsgo -> 中国");
TypeAndCheck(engine, "zhongguo", "中国", "双全混输(全拼)：zhongguo -> 中国");
TypeAndCheck(engine, "ulpb", "双拼", "小鹤双拼：ulpb -> 双拼");
TypeAndCheck(engine, "shuangpin", "双拼", "双全混输(全拼)：shuangpin -> 双拼");
TypeAndCheck(engine, "womfjbtmtmqibuco", "我们今天天气不错", "小鹤双拼整句：womfjbtmtmqibuco -> 我们今天天气不错");
TypeAndCheck(engine, "womenjintiantianqibucuo", "我们今天天气不错", "双全混输(全拼整句)：womenjintiantianqibucuo -> 我们今天天气不错");
var separatedEngine = new ImeEngine(lexicon, xiaohe) { InputMode = InputMode.QuanpinOnly, PageSize = 100 };
TypeAndCheck(separatedEngine, "wo'men'jin'tian'tian'qi'bu'cuo", "我们今天天气不错", "全拼隔音符保留明确音节边界");
TypeAndCheck(separatedEngine, "wo'men", "我们", "含隔音符的全拼词组可选");
int prefixChoice = separatedEngine.GetViewState().Candidates.FindIndex(c => c.Text == "我");
Assert(separatedEngine.SelectCandidate(prefixChoice) == "我" && separatedEngine.RawInput == "men",
    "全拼部分上屏正确消耗紧随词尾的隔音符", $"candidateIndex={prefixChoice}, remaining='{separatedEngine.RawInput}'");

// 2. Xiaohe YinXing (Shape Assist)
engine.ActiveScheme = yx;
engine.InputMode = InputMode.XiaoheYinXing;
TypeAndCheck(engine, "mkry", "明", "小鹤音形：mkry -> 明");
TypeAndCheck(engine, "hcnz", "好", "小鹤音形：hcnz -> 好");

// 3. Microsoft Shuangpin (with semicolon ; = ing)
engine.ActiveScheme = ms;
engine.InputMode = InputMode.HybridShuangpinAndQuanpin;
TypeAndCheck(engine, "m;", "明", "微软双拼分号键：m; -> 明");
TypeAndCheck(engine, "vsgo", "中国", "微软双拼：vsgo -> 中国");

// 4. Ziranma
engine.ActiveScheme = zrm;
TypeAndCheck(engine, "vsgo", "中国", "自然码：vsgo -> 中国");

// 5. Smart Next-Word Association
engine.ActiveScheme = xiaohe;
engine.Clear();
foreach (char c in "womf") engine.ProcessChar(c);
string? committed = engine.SelectCandidate(0);
var assocState = engine.GetViewState();
Assert(committed == "我们" && assocState.IsAssociationMode && assocState.Candidates.Count > 0,
    "提交后触发智能联想", $"committed='{committed}', assocCount={assocState.Candidates.Count}");
engine.ResetInputContext();
Assert(!engine.HasActiveComposition && !engine.HasCandidates && !engine.GetViewState().IsAssociationMode,
    "切换输入焦点清除组词和联想");

// 6. Dynamic User Frequency Learning
lexicon.RecordCommit("自造测试词", "zi zao ce shi ci", null);
lexicon.RecordCommit("自造测试词", "zi zao ce shi ci", null);
TypeAndCheck(engine, "zizaoceshici", "自造测试词", "动态自学习词库调频");

// 7. Rime .dict.yaml Loader
string tmpYaml = Path.Combine(Path.GetTempPath(), "spime_test.dict.yaml");
File.WriteAllText(tmpYaml, "---\nname: test\n...\n量子计算\tliang zi ji suan\t99999\n", Encoding.UTF8);
int yamlAdded = lexicon.LoadRimeYaml(tmpYaml);
File.Delete(tmpYaml);
Assert(yamlAdded >= 1, "Rime/雾凇 .dict.yaml 导入", $"added={yamlAdded}");
TypeAndCheck(engine, "liangzijisuan", "量子计算", "导入词库立即生效(全拼)");
TypeAndCheck(engine, "llzijisr", "量子计算", "导入词库立即生效(小鹤双拼)");

var regressionDir = Directory.CreateTempSubdirectory("spime-lexicon-test-");
try
{
    string customDict = Path.Combine(regressionDir.FullName, "custom.tsv");
    string invalidDict = Path.Combine(regressionDir.FullName, "invalid.tsv");
    File.WriteAllText(customDict, "龘\tda\t99999\tzz\n");
    File.WriteAllText(invalidDict, "this file has no dictionary entries\n");

    using (var newLexicon = new LexiconStore())
    {
        Assert(newLexicon.CountDictionaryEntries(customDict) == 1 &&
            newLexicon.CountDictionaryEntries(invalidDict) == 0 &&
            newLexicon.GetShapeCode("龘") is null, "验证词库内容时拒绝空词库且不改动当前词库");
        newLexicon.LoadDirectory(regressionDir.FullName);
        Assert(newLexicon.GetShapeCode("龘") == "zz", "首次建立词库缓存保留自定义鹤形码");
    }

    using var cachedLexicon = new LexiconStore();
    cachedLexicon.LoadDirectory(regressionDir.FullName);
    Assert(cachedLexicon.GetShapeCode("龘") == "zz" &&
        cachedLexicon.LookupExact("da").Any(e => e.Text == "龘" && e.ShapeCode == "zz") &&
        cachedLexicon.LookupPrefix("da").Any(e => e.Entry.Text == "龘" && e.Entry.ShapeCode == "zz"),
        "重新打开词库缓存时恢复自定义鹤形码");
    var cachedEngine = new ImeEngine(cachedLexicon, yx) { InputMode = InputMode.XiaoheYinXing };
    TypeAndCheck(cachedEngine, "dazz", "龘", "重新打开缓存后支持自定义音形选词");

    File.AppendAllText(customDict, "词库测试\tci ku ce shi\t10000\n");
    using var stopLookup = new CancellationTokenSource();
    var lookups = Task.Run(() =>
    {
        while (!stopLookup.IsCancellationRequested)
        {
            if (!cachedLexicon.LookupExact("da").Any(e => e.Text == "龘"))
                return false;
            Thread.Yield();
        }
        return true;
    });
    try
    {
        cachedLexicon.LoadDirectory(regressionDir.FullName);
    }
    finally
    {
        stopLookup.Cancel();
    }
    Assert(await lookups && cachedLexicon.LookupExact("ci ku ce shi").Any(e => e.Text == "词库测试"),
        "词库重建期间仍可查询，完成后新词生效");

    string binaryOnlyDirectory = Path.Combine(regressionDir.FullName, "binary-only");
    Directory.CreateDirectory(binaryOnlyDirectory);
    try
    {
        string binaryPath = Path.Combine(binaryOnlyDirectory, "lexicon.bin");
        File.Copy(Path.Combine(regressionDir.FullName, "lexicon.bin"), binaryPath);
        File.SetAttributes(binaryPath, FileAttributes.ReadOnly);
        string grammarPath = Path.Combine(binaryOnlyDirectory, "test.gram");
        var grammar = new byte[48];
        "Rime::Grammar/1.0"u8.CopyTo(grammar);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(grammar.AsSpan(36), 1);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(grammar.AsSpan(40), 4);
        File.WriteAllBytes(grammarPath, grammar);

        using var binaryOnly = new LexiconStore();
        Assert(binaryOnly.LoadBinaryCache(binaryPath, grammarPath) >= 2 && binaryOnly.LoadedExternalFiles == 1 &&
            binaryOnly.LookupExact("ci ku ce shi").Any(e => e.Text == "词库测试") &&
            binaryOnly.GetShapeCode("龘") == "zz" && binaryOnly.NgramModel.HasRimeGrammar,
            "预编译只读词库和可选语法模型可脱离源词库加载");

        string brokenPath = Path.Combine(binaryOnlyDirectory, "broken.bin");
        byte[] brokenCache = File.ReadAllBytes(binaryPath);
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(brokenCache.AsSpan(48), long.MaxValue);
        File.WriteAllBytes(brokenPath, brokenCache);
        Assert(binaryOnly.LoadBinaryCache(brokenPath) == 0 &&
            binaryOnly.LoadBinaryCache(Path.Combine(binaryOnlyDirectory, "missing.bin")) == 0 &&
            binaryOnly.LookupExact("ci ku ce shi").Any(e => e.Text == "词库测试") && binaryOnly.NgramModel.HasRimeGrammar,
            "错误或缺失的预编译词库不替换已有映射");

        using var noGrammar = new LexiconStore();
        Assert(noGrammar.LoadBinaryCache(binaryPath) >= 2 && !noGrammar.NgramModel.HasRimeGrammar &&
            Directory.GetFiles(binaryOnlyDirectory).Length == 3, "可单独加载预编译词库，且不在目录中生成缓存");
    }
    finally
    {
        foreach (string file in Directory.GetFiles(binaryOnlyDirectory))
        {
            File.SetAttributes(file, FileAttributes.Normal);
            File.Delete(file);
        }
        Directory.Delete(binaryOnlyDirectory);
    }
}
finally
{
    foreach (var file in regressionDir.EnumerateFiles()) file.Delete();
    regressionDir.Delete();
}

byte[] updateContent = "ordinary update test data"u8.ToArray();
string updateHash = Convert.ToHexString(SHA256.HashData(updateContent));
const string releasePage = "https://github.com/EasonMW/XiaoShuangImePLUS/releases/tag/v1.7.1";
const string versionedManifest = "https://github.com/EasonMW/XiaoShuangImePLUS/releases/download/v1.7.1/update.json";
const string latestManifest = AppUpdater.ReleasesUrl + "/download/update.json";

int apiCalls = 0;
using (var withManifest = new HttpClient(new TestUpdateServer(request =>
    request.RequestUri!.AbsoluteUri switch
    {
        latestManifest => Redirect(versionedManifest),
        versionedManifest => Redirect("https://release-assets.githubusercontent.com/update.json"),
        "https://release-assets.githubusercontent.com/update.json" => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent($$"""
                {"version":"1.7.1","notes":"Test release","sha256":"{{updateHash}}","size":{{updateContent.Length}}}
                """)
        },
        _ => RateLimited()
    })))
{
    var update = await AppUpdater.CheckForUpdateAsync(withManifest, "1.7.0");
    Assert(update.Success && update.HasUpdate && update.CanInstall && update.InstallerSha256 == updateHash &&
        update.ReleasePageUrl == releasePage && update.DownloadUrl.EndsWith("/v1.7.1/XiaoShuangImePLUS_Setup_1.7.1.exe") &&
        apiCalls == 0, "使用 GitHub Release 清单检测和校验升级，无需 API 配额");
    var current = await AppUpdater.CheckForUpdateAsync(withManifest, "1.7.1");
    Assert(current.Success && !current.HasUpdate, "升级到同一版本后不再提示更新");
}

HttpResponseMessage RateLimited()
{
    apiCalls++;
    return new HttpResponseMessage(HttpStatusCode.Forbidden);
}

static HttpResponseMessage Redirect(string url)
{
    var response = new HttpResponseMessage(HttpStatusCode.Found);
    response.Headers.Location = new Uri(url);
    return response;
}

using (var official = new HttpClient(new TestUpdateServer(request =>
    request.RequestUri!.AbsoluteUri == latestManifest ? new HttpResponseMessage(HttpStatusCode.NotFound)
        : request.RequestUri.Host == "api.github.com" ? new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent($$"""
                {"tag_name":"v1.7.1","assets":[{"name":"XiaoShuangImePLUS_Setup_1.7.1.exe","digest":"sha256:{{updateHash}}","size":{{updateContent.Length}}}]}
                """),
        }
        : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(updateContent) })))
{
    var update = await AppUpdater.CheckForUpdateAsync(official, "1.7.0");
    Assert(update.Success && update.HasUpdate && update.CanInstall && update.InstallerSha256 == updateHash,
        "软件更新使用 GitHub 官方资产的 SHA-256");

    var download = await AppUpdater.DownloadInstallerAsync(official, update);
    Assert(download.Success && download.InstallerPath is not null &&
        File.ReadAllBytes(download.InstallerPath).AsSpan().SequenceEqual(updateContent),
        "安装包校验通过后才生成可交付文件");
    if (download.InstallerPath is { } downloaded)
    {
        File.Delete(downloaded);
        Directory.Delete(Path.GetDirectoryName(downloaded)!);
    }

    var checksumMismatch = update with { InstallerSha256 = new string('0', 64) };
    var rejected = await AppUpdater.DownloadInstallerAsync(official, checksumMismatch);
    Assert(!rejected.Success && rejected.InstallerPath is null, "SHA-256 不符时中止一键升级");
}

using (var fallback = new HttpClient(new TestUpdateServer(request =>
    request.RequestUri!.AbsoluteUri switch
    {
        latestManifest => Redirect("https://example.test/update.json"),
        AppUpdater.ReleasesUrl => Redirect(releasePage),
        _ => RateLimited()
    })))
{
    var update = await AppUpdater.CheckForUpdateAsync(fallback, "1.7.0");
    var download = await AppUpdater.DownloadInstallerAsync(fallback, update);
    Assert(update.Success && update.HasUpdate && !update.CanInstall && !download.Success &&
        update.ReleasePageUrl == releasePage && apiCalls == 1, "拒绝非 GitHub 清单跳转并引导到官方发布页");
}

// 8. Real rime-ice 200k+ lexicon test
string dictsDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "dicts"));
if (Directory.Exists(dictsDir))
{
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var bigLex = new LexiconStore();
    int added = bigLex.LoadDirectory(dictsDir);
    sw.Stop();
    Console.WriteLine($"[INFO] Loaded {added:N0} entries from rime-ice in {sw.ElapsedMilliseconds} ms (total={bigLex.TotalEntries:N0})");

    var bigEng = new ImeEngine(bigLex, xiaohe) { InputMode = InputMode.HybridShuangpinAndQuanpin };
    TypeAndCheck(bigEng, "oumu", "欧姆", "雾凇大词库混输 oumu 首选欧姆");
    Assert(bigEng.GetCurrentPageCandidates().Any(c => c is { Text: "Ω", SourceTag: "符号" }),
        "雾凇大词库混输 oumu 首页召回 Ω");
    TypeAndCheck(bigEng, "zmu", "欧姆", "雾凇大词库混输 zmu 首选欧姆");
    Assert(bigEng.GetCurrentPageCandidates().Any(c => c is { Text: "Ω", SourceTag: "符号" }),
        "雾凇大词库混输 zmu 首页召回 Ω");
    TypeAndCheck(bigEng, "nihao", "你好", "雾凇大词库(全拼)：nihao -> 你好");
    var stNihao = bigEng.GetViewState();
    Assert(stNihao.TotalCandidates >= 15, "雾凇大词库 nihao 多页候选词数量", $"total={stNihao.TotalCandidates}, page1={string.Join(",", stNihao.Candidates.Select(c => c.Text))}");
    Console.WriteLine($"[INFO] nihao page1: {string.Join(" | ", stNihao.Candidates.Select(c => c.Text))} (total={stNihao.TotalCandidates})");

    TypeAndCheck(bigEng, "nihc", "你好", "雾凇大词库(小鹤双拼)：nihc -> 你好");
    bigEng.Clear();
    foreach (char c in "ni") bigEng.ProcessChar(c);
    var stNi = bigEng.GetViewState();
    Assert(stNi.Candidates[0].Text == "你" && stNi.TotalCandidates >= 20, "雾凇大词库单音节 ni 首选与翻页", $"top={stNi.Candidates[0].Text}, total={stNi.TotalCandidates}");
    Console.WriteLine($"[INFO] ni page1: {string.Join(" | ", stNi.Candidates.Select(c => c.Text))} (total={stNi.TotalCandidates})");

    TypeAndCheck(bigEng, "womfjbtmtmqibuco", "我们今天天气不错", "雾凇大词库(小鹤整句)：womfjbtmtmqibuco -> 我们今天天气不错");
    TypeAndCheck(bigEng, "womenjintiantianqibucuo", "我们今天天气不错", "雾凇大词库(全拼整句)：womenjintiantianqibucuo -> 我们今天天气不错");
    TypeAndCheck(bigEng, "wotingtianyouming", "我听天由命", "雾凇大词库(全拼成语整句)：wotingtianyouming -> 我听天由命");
    TypeAndCheck(bigEng, "wotktmyzmk", "我听天由命", "雾凇大词库(小鹤成语整句)：wotktmyzmk -> 我听天由命");

    // Test automatic phrase learning from sequential partial selections
    bigEng.Clear();
    foreach (char c in "womfxk") bigEng.ProcessChar(c); // wo men + xiao/xiang
    bigEng.SelectCandidate(0); // commit first part or full
    bigEng.Clear();
    bigLex.RecordCommit("张三丰", "zhang san feng", null, boostWeight: 3);
    TypeAndCheck(bigEng, "zhangsanfeng", "张三丰", "自学习词组优先置顶：zhangsanfeng -> 张三丰");

    // Test Wubi 86 (lazy-loaded on demand!)
    bigLex.EnsureWubiLoaded();
    Assert(bigLex.WubiEntries > 50000, "五笔86按需加载大词库", $"wubiEntries={bigLex.WubiEntries}");
    bigEng.InputMode = InputMode.Wubi86;
    TypeAndCheck(bigEng, "a", "工", "五笔86一级简码：a -> 工");
    TypeAndCheck(bigEng, "khlg", "中国", "五笔86词组：khlg -> 中国");

    // Test all new mainstream Shuangpin schemes
    bigEng.InputMode = InputMode.ShuangpinOnly;
    bigEng.ActiveScheme = SchemeCatalog.CreateSmartAbc();
    TypeAndCheck(bigEng, "asgo", "中国", "智能ABC双拼：asgo -> 中国");
    bigEng.ActiveScheme = SchemeCatalog.CreateZiguang();
    TypeAndCheck(bigEng, "uhgo", "中国", "紫光双拼：uhgo -> 中国");
    bigEng.ActiveScheme = SchemeCatalog.CreatePinyinJiajia();
    TypeAndCheck(bigEng, "vygo", "中国", "拼音加加双拼：vygo -> 中国");

    // Test Quanpin 简拼 (shm/zhg) and mid-typing prefix completion (shenm/nih/zhongg)
    bigEng.InputMode = InputMode.QuanpinOnly;
    TypeAndCheck(bigEng, "shm", "什么", "全拼简拼(含sh)：shm -> 什么");
    TypeAndCheck(bigEng, "shenm", "什么", "全拼半输入补全：shenm -> 什么");
    TypeAndCheck(bigEng, "zhongg", "中国", "全拼半输入补全：zhongg -> 中国");

    bigEng.Clear(); foreach (char c in "nih") bigEng.ProcessChar(c);
    var stNih = bigEng.GetViewState().Candidates.Select(c => c.Text).ToList();
    Assert(stNih.Take(5).Contains("你好"), "全拼半输入补全：nih 首页含 你好", string.Join(",", stNih));

    bigEng.Clear(); foreach (char c in "zhg") bigEng.ProcessChar(c);
    var stZhg = bigEng.GetViewState().Candidates.Select(c => c.Text).ToList();
    Assert(stZhg.Take(5).Contains("这个") && stZhg.Count >= 5, "全拼简拼(含zh)：zhg 首页含 这个", string.Join(",", stZhg));

    // Test mixed full+initials (全简混拼)
    TypeAndCheck(bigEng, "zmyang", "怎么样", "全简混拼：zmyang -> 怎么样");
    TypeAndCheck(bigEng, "weishm", "为什么", "全简混拼：weishm -> 为什么");
    TypeAndCheck(bigEng, "zgren", "中国人", "全简混拼：zgren -> 中国人");
    TypeAndCheck(bigEng, "bjdaxue", "北京大学", "全简混拼：bjdaxue -> 北京大学");

    // Test long partial/mixed sentences (never empty, live sentence completion!)
    TypeAndCheck(bigEng, "nzmle", "你怎么了", "简拼整句：nzmle -> 你怎么了");
    TypeAndCheck(bigEng, "wxhn", "我喜欢你", "简拼整句：wxhn -> 我喜欢你");
    TypeAndCheck(bigEng, "jintiantianq", "今天天气", "长句半输入实时补全：jintiantianq -> 今天天气");
    bigEng.Clear(); foreach (char c in "zhileid") bigEng.ProcessChar(c);
    var stZld = bigEng.GetViewState();
    Assert(stZld.Candidates.Count > 0 && stZld.Candidates[0].Text == "之类的" && !stZld.Candidates.Any(c => c.Text == "在伦敦"),
        "半输入精确前缀补全：zhileid -> 之类的（绝不误出在伦敦）", string.Join(",", stZld.Candidates.Select(c => c.Text)));

    bigEng.Clear(); foreach (char c in "shucaiy") bigEng.ProcessChar(c);
    var stScy = bigEng.GetViewState();
    Assert(stScy.Candidates.Count >= 3 && stScy.Candidates.Take(3).All(c => c.Text.Length == 3) && !stScy.Candidates.Take(3).Any(c => c.Text == "社会成员"),
        "三音节全拼不被强拆为四字词：shucaiy 前3候选均为3字词", string.Join(",", stScy.Candidates.Select(c => c.Text)));

    // Post-commit backspace rollback learning test
    using var rollbackLex = new LexiconStore();
    var rollbackEng = new ImeEngine(rollbackLex, xiaohe) { InputMode = InputMode.QuanpinOnly };
    foreach (char c in "zhongguo") rollbackEng.ProcessChar(c);
    int beforeLearn = rollbackLex.UserLearnedCount;
    rollbackEng.SelectCandidate(0);
    Assert(rollbackLex.UserLearnedCount > beforeLearn, "正常选词后记录用户自学习");
    Assert(rollbackEng.NotifyPostCommitBackspace() && rollbackLex.UserLearnedCount == beforeLearn,
        "上屏后立刻按退格删字自动撤销误学习权重");
    TypeAndCheck(bigEng, "wmjttqbc", "我们今天天气不错", "纯简拼长句：wmjttqbc -> 我们今天天气不错");

    // Test odd-key Shuangpin live completion
    bigEng.InputMode = InputMode.ShuangpinOnly;
    bigEng.ActiveScheme = xiaohe;
    TypeAndCheck(bigEng, "vsg", "中国", "纯双拼奇数键补全：vsg -> 中国");
    TypeAndCheck(bigEng, "womfjbt", "我们今天", "纯双拼奇数键整句补全：womfjbt -> 我们今天");

    // Test Chinese punctuation, alternating quotes, full-width, and Traditional hook
    var tt = new ShuangpinIme.Core.Text.TextTransform();
    Assert(tt.MapChinesePunctuation(',') == "，" && tt.MapChinesePunctuation('.') == "。" && tt.MapChinesePunctuation('?') == "？", "中文标点映射");
    Assert(tt.MapChinesePunctuation('"') == "“" && tt.MapChinesePunctuation('"') == "”", "成对中文引号自动交替");
    Assert(ShuangpinIme.Core.Text.TextTransform.ToFullWidth("ABC123 ") == "ＡＢＣ１２３\u3000", "半角转全角");

    bigEng.TraditionalConverter = s => s.Replace("国", "國");
    bigEng.TraditionalChinese = true;
    TypeAndCheck(bigEng, "vsgo", "中國", "繁体输出转换钩子：vsgo -> 中國");
    bigEng.TraditionalChinese = false;

    // Test single-letter / single-initial high-frequency recall
    bigEng.InputMode = InputMode.QuanpinOnly;
    bigEng.Clear(); foreach (char c in "l") bigEng.ProcessChar(c);
    var stL = bigEng.GetViewState();
    Assert(stL.Candidates.Select(c => c.Text).Contains("了") && stL.TotalCandidates >= 20, "单字母 l 首页含 了 且多页候选", $"total={stL.TotalCandidates}, page1={string.Join(",", stL.Candidates.Select(c => c.Text))}");
    Console.WriteLine($"[INFO] l page1: {string.Join(" | ", stL.Candidates.Select(c => c.Text))} (total={stL.TotalCandidates})");
    TypeAndCheck(bigEng, "d", "的", "单字母高频召回：d -> 的");
    TypeAndCheck(bigEng, "w", "我", "单字母高频召回：w -> 我");
    bigEng.Clear(); foreach (char c in "sh") bigEng.ProcessChar(c);
    var stSh = bigEng.GetViewState();
    Assert(stSh.TotalCandidates >= 20, "双声母 sh 多页候选", $"total={stSh.TotalCandidates}, page1={string.Join(",", stSh.Candidates.Select(c => c.Text))}");

    // Test TypingStatsTracker speed, accuracy & rating
    var tracker = new ShuangpinIme.Core.Stats.TypingStatsTracker();
    for (int i = 0; i < 20; i++) tracker.RecordKeystroke();
    tracker.RecordBackspace();
    tracker.RecordCommit(10, isFirstChoice: true);
    var summary = tracker.GetSummary();
    Assert(summary.SessionChars == 10 && summary.AccuracyPercent > 90 && summary.FirstChoicePercent == 100 && summary.OverallScore > 0 && summary.Grade != "-",
        "打字速度与准确率评分系统", $"cpm={summary.CurrentCpm}, acc={summary.AccuracyPercent}, score={summary.OverallScore}, grade={summary.Grade}");

    bigEng.Clear();
    foreach (char key in "nihao") bigEng.ProcessChar(key);
    Assert(bigEng.SelectCandidate(bigEng.PageSize) is null && bigEng.GetViewState().RawInput == "nihao",
        "候选数字选择不能跨页");
    Assert(bigEng.NextPage() && bigEng.SelectCandidate(-1) is null && bigEng.GetViewState().PageIndex == 1 &&
        bigEng.SelectCandidate(0) is not null, "只允许选择当前页的候选");
}

long typingTime = 0;
var idleTracker = new ShuangpinIme.Core.Stats.TypingStatsTracker(() => typingTime);
for (int key = 0; key < 4; key++)
{
    idleTracker.RecordKeystroke();
    typingTime += 1_000;
}
idleTracker.RecordCommit(4, isFirstChoice: true);
var beforePause = idleTracker.GetSummary();
typingTime += 2_000;
bool shortPauseStable = idleTracker.GetSummary() == beforePause;
typingTime += 90_000;
Assert(shortPauseStable && idleTracker.GetSummary() == beforePause && beforePause.CurrentCpm == 60,
    "空闲时重绘不会改变字速、评分或历史最高值");

idleTracker.RecordKeystroke();
typingTime += 1_000;
idleTracker.RecordCommit(2, isFirstChoice: false);
var afterPause = idleTracker.GetSummary();
Assert(afterPause.CurrentCpm == 72 && afterPause.FirstChoicePercent == 50,
    "恢复打字后按实际输入时间和候选位置计算评分");

idleTracker.ResetSession();
var emptySession = idleTracker.GetSummary();
Assert(emptySession.Grade == "-" && emptySession.OverallScore == 0 && emptySession.TotalChars == 6 &&
    emptySession.PeakCpm == afterPause.PeakCpm, "重置会话后等待打字，保留累计字数和历史最高字速");

// 13. 普通联想回归与智能习惯
{
    using var assocLexicon = new LexiconStore();
    assocLexicon.RecordCommit("數據", "", "数据", boostWeight: 100);
    assocLexicon.RecordCommit("分析", "", "数据");
    var traditionalEng = new ImeEngine(assocLexicon, xiaohe)
    {
        InputMode = InputMode.QuanpinOnly,
        TraditionalChinese = true,
        TraditionalConverter = text => text.Replace("数据", "數據").Replace("报告", "報告")
    };
    foreach (char ch in "shuju") traditionalEng.ProcessChar(ch);
    string? traditionalCommit = traditionalEng.SelectCandidate(0);
    var lexiconWords = traditionalEng.GetViewState().Candidates.Select(c => c.Text).ToArray();
    Assert(traditionalCommit == "數據" &&
        lexiconWords.Contains("分析") && !lexiconWords.Contains("數據"),
        "词库联想按实际繁体输出过滤与已上屏词相同的候选",
        $"committed='{traditionalCommit}', candidates={string.Join(" | ", lexiconWords)}");
}

void Type(ImeEngine ime, string keys)
{
    ime.Clear();
    foreach (char key in keys) ime.ProcessChar(key);
}

bool CommitWord(ImeEngine ime, string word, Func<string, bool>? send = null)
{
    do
    {
        int index = ime.GetCurrentPageCandidates().FindIndex(c => c.Text == word);
        if (index >= 0) return ime.SelectCandidate(index, send) == word;
    } while (ime.NextPage());
    return false;
}

var habitDir = Directory.CreateTempSubdirectory("xs-habit-test-");
try
{
    string fixture = Path.Combine(habitDir.FullName, "habit.dict.yaml");
    File.WriteAllText(fixture, "---\nname: habit\n...\n我看一下\two kan yi xia\t100000\n马上回\tma shang hui\t100000\n琴\tqin\t180\n");
    using var habitLex = new LexiconStore();
    habitLex.LoadRimeYaml(fixture);
    var clock = new ManualHabitClock();
    var habitIme = new ImeEngine(habitLex, xiaohe, clock)
    {
        InputMode = InputMode.QuanpinOnly,
        SentenceMemoryEnabled = true,
        AppHabitsEnabled = true,
        AdaptiveFuzzyEnabled = true
    };

    bool CommitSentence(Func<string, bool>? send = null)
    {
        Type(habitIme, "wokanyixia");
        bool start = CommitWord(habitIme, "我看一下", send);
        Type(habitIme, "mashanghui");
        return CommitWord(habitIme, "马上回", send) && start;
    }

    bool RecallSentence(string keys)
    {
        Type(habitIme, keys);
        return habitIme.GetCurrentPageCandidates().Take(2).Any(c => c is { Text: "我看一下马上回", SourceTag: "常用" });
    }

    Assert(!CommitSentence(_ => false) && habitLex.UnsavedLearningOps == 0 && habitIme.HasActiveComposition,
        "失败的上屏不记录学习，也不清掉组合");
    habitIme.ResetInputContext();
    bool firstSentence = CommitSentence(_ => true);
    habitIme.EndHabitSentence();
    Assert(firstSentence && !RecallSentence("wkyxmsh"), "首次分词上屏不产生常用整句");
    habitIme.ResetInputContext();
    bool secondSentence = CommitSentence(_ => true);
    clock.Advance(TimeSpan.FromSeconds(8));
    habitIme.SettleIdleHabitSentence();
    Assert(secondSentence && habitLex.Habits.SentenceCount == 1, "8 秒停顿后结算第二次实际整句");
    Assert(habitIme.NotifyPostCommitBackspace() && habitLex.Habits.SentenceCount == 0,
        "停顿已经结算时，首次退格也同步撤销刚才的整句");
    habitIme.ResetInputContext();
    bool thirdSentence = CommitSentence(_ => true);
    habitIme.ResetInputContext();
    Assert(thirdSentence && RecallSentence("wkyxmsh") && RecallSentence("wokanyixiamashanghui"),
        "整句支持全拼与七字简拼召回并在前两位标记常用");
    habitIme.InputMode = InputMode.ShuangpinOnly;
    Assert(RecallSentence("wokjyixxmauhhv"), "小鹤双拼召回常用整句");
    habitIme.InputMode = InputMode.QuanpinOnly;

    bool scopedChoices = true;
    foreach (var (scene, choice) in new[] { ("chat", "亲"), ("code", "琴") })
    {
        habitIme.AppScene = scene;
        for (int i = 0; i < 8; i++)
        {
            habitIme.ResetInputContext();
            Type(habitIme, "qin");
            scopedChoices &= CommitWord(habitIme, choice);
        }
    }
    habitIme.ResetInputContext();
    Type(habitIme, "qin");
    Assert(scopedChoices && habitIme.GetCurrentPageCandidates()[0].Text == "琴", "编程应用优先自己的同音词");
    habitIme.ResetInputContext();
    habitIme.AppScene = "chat";
    Type(habitIme, "qin");
    Assert(habitIme.GetCurrentPageCandidates()[0].Text == "亲" && habitLex.UserLearnedCount == 0,
        "切到聊天应用生效，场景词频不会写入全局词频");
    string dictPath = Path.Combine(habitDir.FullName, "user_dict.json");
    habitLex.SaveUserDict(dictPath);
    var beforeRollback = System.Text.Json.JsonSerializer.Deserialize(File.ReadAllText(dictPath), CoreJsonContext.Default.UserDictFile);
    int chatCount = beforeRollback!.AppWordFreqs["chat"]["亲|qin"];
    habitIme.ResetInputContext();
    Type(habitIme, "qin");
    bool extraChatCommit = CommitWord(habitIme, "亲");
    habitIme.AppScene = "doc";
    Assert(extraChatCommit && habitIme.NotifyPostCommitBackspace(), "已切换场景时按原选词场景撤销");

    bool CorrectFuzzy(Func<string, bool>? send = null)
    {
        habitIme.ResetInputContext();
        Type(habitIme, "qin");
        habitIme.Backspace();
        foreach (char key in "ng") habitIme.ProcessChar(key);
        return CommitWord(habitIme, "清", send);
    }

    Assert(!CorrectFuzzy(_ => false) && habitLex.Habits.GetFuzzyCount("in/ing") == 0,
        "失败的模糊音修正不上报计数");
    Assert(CorrectFuzzy() && CorrectFuzzy() && !habitIme.IsFuzzyPairActive("in/ing") &&
        CorrectFuzzy() && habitIme.IsFuzzyPairActive("in/ing"), "同一模糊音成功修正三次后开启");
    Assert(habitIme.NotifyPostCommitBackspace() && !habitIme.IsFuzzyPairActive("in/ing") && CorrectFuzzy(),
        "立即退格可撤销触发自动开启的那次修正");
    habitIme.ResetInputContext();
    Type(habitIme, "qin");
    var candidates = new List<CandidateItem>();
    do { candidates.AddRange(habitIme.GetCurrentPageCandidates()); } while (habitIme.NextPage());
    Assert(candidates[0].SourceTag != "模糊音" && candidates.Any(c => c.Text == "清" && c.SourceTag == "模糊音"),
        "精确候选先展示，模糊音召回目标同音字");
    habitIme.FuzzyOverrides = new Dictionary<string, bool> { ["in/ing"] = false, ["z/zh"] = true };
    Assert(!habitIme.IsFuzzyPairActive("in/ing") && habitIme.IsFuzzyPairActive("z/zh"), "手动开关覆盖自动学习");

    habitIme.ResetInputContext();
    habitIme.LearnFromCommits = false;
    int previousOps = habitLex.UnsavedLearningOps;
    Type(habitIme, "qin");
    Assert(CommitWord(habitIme, "亲") && habitLex.UnsavedLearningOps == previousOps, "停学时仍能输入且不写学习记录");

    habitLex.RecordCommit("词库", "ci ku", null, boostWeight: 8);
    habitLex.SaveUserDict(dictPath);
    var saved = System.Text.Json.JsonSerializer.Deserialize(File.ReadAllText(dictPath), CoreJsonContext.Default.UserDictFile);
    Assert(saved is not null && saved.AppWordFreqs["chat"]["亲|qin"] == chatCount &&
        !saved.AppWordFreqs["doc"].ContainsKey("亲|qin"), "退格仅扣减上屏时的聊天场景词频");
    using var reloaded = new LexiconStore();
    reloaded.LoadRimeYaml(fixture);
    reloaded.LoadUserDict(dictPath);
    var persisted = new ImeEngine(reloaded, xiaohe)
    {
        InputMode = InputMode.QuanpinOnly, SentenceMemoryEnabled = true, AdaptiveFuzzyEnabled = true,
        AppHabitsEnabled = true, AppScene = "code"
    };
    Type(persisted, "qin");
    Assert(reloaded.Habits.SentenceCount == 1 && persisted.IsFuzzyPairActive("in/ing") &&
        persisted.GetCurrentPageCandidates()[0].Text == "琴" && reloaded.UserLearnedCount == 1,
        "重启后恢复整句、分应用词频和模糊音，原个人词库仍可读");
    persisted.ClearHabitLearning();
    Assert(reloaded.Habits.SentenceCount == 0 && !persisted.IsFuzzyPairActive("in/ing") && reloaded.UserLearnedCount == 1,
        "清空智能习惯保留旧版个人词库");

    bool pickedAssociations = true;
    for (int i = 0; i < 2; i++)
    {
        Type(persisted, "women");
        pickedAssociations &= CommitWord(persisted, "我们") && persisted.GetViewState().IsAssociationMode &&
            CommitWord(persisted, "今天");
        persisted.ResetInputContext();
    }
    Type(persisted, "wmjt");
    Assert(pickedAssociations && persisted.GetCurrentPageCandidates().Take(2).Any(c => c is { Text: "我们今天", SourceTag: "常用" }),
        "普通词库联想实际选出的汉字也能记进整句");
}
finally
{
    Directory.Delete(habitDir.FullName, recursive: true);
}

var legacyAiCfg = System.Text.Json.JsonSerializer.Deserialize(
    """{"aiEnabled":true,"aiModelFileName":"old.gguf","aiThreads":4,"imeEnabled":false}""",
    CoreJsonContext.Default.AppConfig);
Assert(legacyAiCfg is { ImeEnabled: false, SentenceMemoryEnabled: true, AppHabitsEnabled: true, AdaptiveFuzzyEnabled: true },
    "旧配置的 AI 字段被忽略，原有有效字段继续生效");

// 14. 外观主题、自定义颜色与缩放配置序列化测试
var legacyCfg = System.Text.Json.JsonSerializer.Deserialize("{}", CoreJsonContext.Default.AppConfig);
Assert(legacyCfg is not null && legacyCfg.ThemeMode == ThemeMode.FollowSystem &&
    legacyCfg.ThemePreset == "default" && legacyCfg.CornerStyle == CornerStyle.Standard &&
    legacyCfg.CandidateScalePercent == 100 && legacyCfg.CandidateOpacity == 248 &&
    legacyCfg.CandidateBgColor is null && legacyCfg.HudBgColor is null,
    "旧版 config.json 默认跟随系统主题与标准外观");

var customCfg = new AppConfig
{
    ThemeMode = ThemeMode.Light,
    ThemePreset = "sakura",
    CornerStyle = CornerStyle.Rounded,
    ScalePercent = 125,
    CandidateScalePercent = 115,
    CandidateOpacity = 230,
    CandidateBgColor = "#FFF8FA",
    CandidateTextColor = "#1E293B",
    CandidateAccentColor = "#EC4899",
    HudBgColor = "#F8FAFC",
    HudKeyColor = "#FFFFFF",
    HudAccentColor = "#DB2777"
};
string customCfgJson = System.Text.Json.JsonSerializer.Serialize(customCfg, CoreJsonContext.Default.AppConfig);
var parsedCfg = System.Text.Json.JsonSerializer.Deserialize(customCfgJson, CoreJsonContext.Default.AppConfig);
Assert(parsedCfg is not null && parsedCfg.ThemeMode == ThemeMode.Light &&
    parsedCfg.ThemePreset == "sakura" && parsedCfg.CornerStyle == CornerStyle.Rounded &&
    parsedCfg.ScalePercent == 125 && parsedCfg.CandidateScalePercent == 115 &&
    parsedCfg.CandidateOpacity == 230 && parsedCfg.CandidateBgColor == "#FFF8FA" &&
    parsedCfg.HudAccentColor == "#DB2777",
    "自定义主题、颜色与缩放配置完整持久化");

// 15. 离线中文 N-gram 语法模型 (mmap 二进制编译 + 2-gram/3-gram Viterbi 解码 + 个人 3-gram 持久化)
{
    string tmpNgDir = Path.Combine(Path.GetTempPath(), $"xs-ngram-test-{Guid.NewGuid():N}");
    Directory.CreateDirectory(tmpNgDir);
    try
    {
        string arpaPath = Path.Combine(tmpNgDir, "sample.arpa");
        string binPath = Path.Combine(tmpNgDir, "ngram.bin");
        File.WriteAllText(arpaPath,
            "\\data\\\nngram 2=2\nngram 3=1\n\n\\2-grams:\n-0.8\t深度学习 模型\n-1.2\t合同 格式\n\n\\3-grams:\n-0.5\t写 一段 代码\n\n\\end\\\n",
            System.Text.Encoding.UTF8);

        using var ngModel = new NgramLanguageModel();
        var (biCnt, triCnt) = ngModel.ImportAndCompile(arpaPath, binPath);
        Assert(biCnt == 2 && triCnt == 1 && ngModel.ExternalBigramCount == 2 && ngModel.ExternalTrigramCount == 1,
            "ARPA 语法模型编译为零 GC mmap 二进制缓存 (XSNG v1)", $"bi={biCnt}, tri={triCnt}");

        double triScore = ngModel.GetTransitionBonus("写", "一段", "代码");
        double biScore = ngModel.GetTransitionBonus(null, "合同", "格式");
        Assert(triScore > biScore && biScore > 15.0,
            "3-gram 条件概率高于 2-gram 且毫秒级精确召回", $"tri={triScore:F2}, bi={biScore:F2}");

        ngModel.RecordUserTransition("晚上", "一起", "吃火锅", 3);
        double userTri = ngModel.GetTransitionBonus("晚上", "一起", "吃火锅");
        Assert(userTri > 30.0, "个人 3-gram 聊天习惯自学习权重生效", $"userTri={userTri:F2}");

        // Verify N-gram + LexiconStore user dict 3-gram round-trip
        string uDictFile = Path.Combine(tmpNgDir, "user_dict.json");
        using var ls1 = new LexiconStore();
        ls1.RecordCommit("吃火锅", "chi huo guo", "一起", 2, "晚上");
        ls1.SaveUserDict(uDictFile);
        using var ls2 = new LexiconStore();
        ls2.LoadUserDict(uDictFile);
        Assert(ls2.GetNgramBonus("晚上", "一起", "吃火锅") > 25.0 &&
            ls2.GetNextWordAssociations("一起", 5, "晚上").Any(x => x.Word == "吃火锅"),
            "个人 3-gram 习惯持久化并在下次启动后立即用于解码与联想");
    }
    finally
    {
        try { Directory.Delete(tmpNgDir, recursive: true); } catch { }
    }
}

// 16. [Gemini] 特殊符号拼音直出测试（全拼 / 双拼 / 不抢首选 / 不污染学习 / 开关控制）
{
    var symbolLexicon = new LexiconStore();
    var symEng = new ImeEngine(symbolLexicon, xiaohe, new ManualHabitClock())
    {
        InputMode = InputMode.QuanpinOnly,
        SentenceMemoryEnabled = true,
        AppHabitsEnabled = true
    };
    foreach (char c in "oumu") symEng.ProcessChar(c);
    var stOumu = symEng.GetViewState();
    Assert(stOumu.Candidates.Count >= 2 && stOumu.Candidates[0].Text == "欧姆" &&
        stOumu.Candidates.Skip(1).Take(4).Any(c => c.Text == "Ω" && c.SourceTag == "符号"),
        "全拼 oumu 首页召回 Ω 且不抢占汉字第 1 位", string.Join(",", stOumu.Candidates.Select(c => c.Text)));

    symEng.InputMode = InputMode.ShuangpinOnly;
    TypeAndCheck(symEng, "zmu", "欧姆", "小鹤双拼 zmu 首选欧姆");
    Assert(symEng.GetViewState().Candidates.Skip(1).Any(c => c is { Text: "Ω", SourceTag: "符号" }),
        "小鹤双拼 zmu 首页召回 Ω");
    foreach (var scheme in SchemeCatalog.GetBuiltIns())
    {
        string Encode(string syllable) =>
            (from first in scheme.Keys.Keys
             from second in scheme.Keys.Keys
             let pair = first.ToLowerInvariant() + second.ToLowerInvariant()
             where PinyinTable.DecodeShuangpinPair(scheme, pair).Contains(syllable)
             select pair).First();

        symEng.ActiveScheme = scheme;
        string keys = Encode("ou") + Encode("mu");
        symEng.Clear(); foreach (char c in keys) symEng.ProcessChar(c);
        var candidates = symEng.GetCurrentPageCandidates();
        Assert(candidates.FirstOrDefault()?.Text == "欧姆" && candidates.Skip(1).Any(c => c is { Text: "Ω", SourceTag: "符号" }),
            $"{scheme.Name}标准编码 {keys} 首选欧姆并召回 Ω");
    }

    symEng.ActiveScheme = xiaohe;
    symEng.Clear(); foreach (char c in "oum") symEng.ProcessChar(c);
    Assert(symEng.GetCurrentPageCandidates().Any(c => c.Text == "Ω"), "小鹤双拼尾音节前缀 oum 召回 Ω");

    symEng.InputMode = InputMode.QuanpinOnly;
    symEng.Clear(); foreach (char c in "sheshid") symEng.ProcessChar(c);
    Assert(symEng.GetCurrentPageCandidates().Any(c => c.Text == "℃"), "全拼尾音节前缀 sheshid 召回 ℃");
    symEng.Clear(); foreach (char c in "sheshidu") symEng.ProcessChar(c);
    Assert(symEng.GetViewState().Candidates.Any(c => c.Text == "℃" && c.SourceTag == "符号"), "全拼 sheshidu 召回 ℃");

    symEng.Clear(); foreach (char c in "duihao") symEng.ProcessChar(c);
    Assert(symEng.GetViewState().Candidates.Any(c => c.Text == "✓" && c.SourceTag == "符号"), "全拼 duihao 召回 ✓");

    symEng.Clear(); foreach (char c in "pai") symEng.ProcessChar(c);
    Assert(symEng.GetViewState().Candidates.Any(c => c.Text == "π" && c.SourceTag == "符号"), "全拼 pai 召回 π");

    symEng.PageSize = 100;
    symEng.Clear(); foreach (char c in "jiantou") symEng.ProcessChar(c);
    var stArrow = symEng.GetViewState();
    Assert(stArrow.Candidates.Count(c => c.SourceTag == "符号") == 2 && stArrow.Candidates.Any(c => c.Text == "→") &&
        symEng.SelectCandidate(stArrow.Candidates.Count) is null && stArrow.TotalPages == 2 && symEng.NextPage() &&
        symEng.GetCurrentPageCandidates().Select(c => c.Text).SequenceEqual(["↑", "↓", "↔"]) && symEng.PrevPage(),
        "jiantou 候选不足一页时也只在首页放两个符号，翻页可选其余三个");

    symEng.PageSize = 5;
    TypeAndCheck(symEng, "womenjintian", "我们今天", "符号测试准备已输入的四字短句");
    symEng.SelectCandidate(0);
    int beforeSymLearn = symbolLexicon.UserLearnedCount;
    int beforeHabitOps = symbolLexicon.Habits.UnsavedOps;
    foreach (char c in "oumu") symEng.ProcessChar(c);
    int symbolIndex = symEng.GetCurrentPageCandidates().FindIndex(c => c.Text == "Ω");
    Assert(symEng.SelectCandidate(symbolIndex, _ => false) is null && symEng.RawInput == "oumu",
        "应用接收失败时保留符号组合串");
    Assert(symEng.SelectCandidate(symbolIndex) == "Ω" && !symEng.HasCandidates && !symEng.NotifyPostCommitBackspace() &&
        symbolLexicon.UserLearnedCount == beforeSymLearn && symbolLexicon.Habits.UnsavedOps == beforeHabitOps,
        "提交 Ω 保留原字符，不触发学习或联想");
    symEng.EndHabitSentence();
    foreach (char c in "womenjintian") symEng.ProcessChar(c);
    symEng.SelectCandidate(0);
    symEng.EndHabitSentence();
    Assert(symbolLexicon.Habits.GetSentences() is [{ Text: "我们今天", Count: 2 }],
        "重复输入整句仍只沉淀纯汉字短句");

    symEng.Clear(); foreach (char c in "oumu") symEng.ProcessChar(c);
    symEng.SymbolCandidatesEnabled = false;
    Assert(symEng.GetViewState().Candidates.All(c => c.SourceTag != "符号") && symEng.RawInput == "oumu",
        "关闭开关立即隐藏当前组合串的符号");
    symEng.SymbolCandidatesEnabled = true;
    Assert(symEng.GetViewState().Candidates.Any(c => c.Text == "Ω"), "重新打开开关立即恢复符号候选");

    var disabled = System.Text.Json.JsonSerializer.Deserialize("""{"symbolCandidatesEnabled":false}""", CoreJsonContext.Default.AppConfig);
    Assert(legacyCfg?.SymbolCandidatesEnabled == true && disabled?.SymbolCandidatesEnabled == false,
        "旧配置默认启用符号候选，显式关闭可从配置读取");
}

// 17. 清空个人词库后重新加载不残留旧学习记录且不会回写 (Android P1 回归)
{
    string tempDir = Path.Combine(Path.GetTempPath(), $"xs_clear_userdict_{Guid.NewGuid():N}");
    Directory.CreateDirectory(tempDir);
    try
    {
        string dictPath = Path.Combine(tempDir, "learning.json");
        using var clearLex = new LexiconStore();
        clearLex.RecordCommit("小双测试词", "xiao shuang ce shi ci", "今天", 1, "我们");
        clearLex.SaveUserDict(dictPath);
        Assert(clearLex.UserLearnedCount == 1 && File.Exists(dictPath), "清空前已写入旧个人词库");

        File.Delete(dictPath);
        clearLex.LoadUserDict(dictPath);
        Assert(clearLex.UserLearnedCount == 0 && clearLex.LookupExact("xiao shuang ce shi ci").All(w => w.Text != "小双测试词"),
            "删除 learning.json 后重载会清空内存旧词条");

        clearLex.RecordCommit("新词条", "xin ci tiao", null);
        clearLex.SaveUserDict(dictPath);

        using var reloaded = new LexiconStore();
        reloaded.LoadUserDict(dictPath);
        Assert(reloaded.UserLearnedCount == 1 &&
            reloaded.LookupExact("xiao shuang ce shi ci").All(w => w.Text != "小双测试词") &&
            reloaded.LookupExact("xin ci tiao").Any(w => w.Text == "新词条"),
            "清空后再学习新词保存，旧记录绝不会重新写回");
    }
    finally
    {
        try { Directory.Delete(tempDir, recursive: true); } catch { }
    }
}

// The hardware emits Win+R, Alt-numpad codes (including zero-padded codes), then Enter.
{
    static LenovoWebKey Candidate()
    {
        var k = new LenovoWebKey();
        k.Feed(91,true,0);
        if (k.Feed('R',true,34) != LenovoWebKey.Action.MaskWin) throw new Exception("Missing Run prefix");
        k.Feed('R',false,66);
        k.Feed(91,false,106);
        return k;
    }
    foreach (string url in new[] { "https://oneclick.lenovo.com.cn", "https://xbb.lenovo.com.cn/" })
    {
        var k = Candidate();
        long t = 314;
        bool eaten = true;
        foreach (char ch in url)
        {
            eaten &= k.Feed(164,true,t) == LenovoWebKey.Action.Eat;
            foreach (char d in ((int)ch).ToString(ch == '.' ? "D3" : "D"))
            {
                uint key = 96u + (uint)(d-'0');
                eaten &= k.Feed(key,true,t+=6) == LenovoWebKey.Action.Eat;
                eaten &= k.Feed(key,false,t+=6) == LenovoWebKey.Action.Eat;
            }
            eaten &= k.Feed(164,false,t+=8) == LenovoWebKey.Action.Eat;
            t += 10;
        }
        Assert(eaten && k.Feed(13,true,t) == LenovoWebKey.Action.Complete &&
            k.Feed(13,false,t+8) == LenovoWebKey.Action.Eat && !k.Pending && !k.NeedsRelease,
            "联想网址键完整匹配且只触发一次 " + url);
    }
    var manual = Candidate();
    Assert(manual.Timeout(480) == LenovoWebKey.Action.ReplayRun && manual.Timeout(520) == LenovoWebKey.Action.Pass,
        "普通快速 Win+R 只回放一次");
    var slow = new LenovoWebKey();
    slow.Feed(91,true,0);
    Assert(slow.Feed('R',true,110) == LenovoWebKey.Action.Pass, "普通慢速 Win+R 直接放行");
    Assert(Candidate().Feed('A',true,180) == LenovoWebKey.Action.ReplayRun, "普通输入中止网址候选");
    Assert(new LenovoWebKey().Feed('X',true,0) == LenovoWebKey.Action.Pass, "正常键入不触发网址宏");
}

foreach (var (raw,auto,expected) in new[]
{
    ("\u200e｡感觉这识别效果一般呀。", true, "感觉这识别效果一般呀"),
    ("你好， ，好。", true, "你好，好。"),
    ("你好。 ，第二句。", true, "你好。第二句。"),
    ("。语音输入测试。", true, "语音输入测试"),
    (" 。 音输入测试。", true, "音输入测试"),
    ("。试失败。", true, "试失败"),
    ("。。，！", true, ""),
    ("……你好！！", true, "你好！"),
    ("，。今天下雨了吗？", true, "今天下雨了吗？"),
    ("“语音输入测试。”", true, "“语音输入测试。”"),
    ("你好，，世界。。", true, "你好，世界。"),
    ("今天下午三点我们一起去开会。", true, "今天下午三点我们一起去开会。"),
    ("。今天，下午三点。", false, "今天下午三点"),
    ("版本 3.14，开会 14:30。", false, "版本 3.14开会 14:30"),
    ("。https://example.com/a?b=1。", false, "https://example.com/a?b=1"),
    (".NET 10。", false, ".NET 10"),
    ("-12.5%", true, "-12.5%")
})
{
    var actual = DictationText.Format(raw,auto);
    Assert(actual == expected,"听写标点处理 " + raw,actual);
}
Assert(DictationText.RecoverStart("。觉这识别效果一般呀。","感觉这识别效果一般呀") == "感觉这识别效果一般呀。", "复识保留一致的后文");
Assert(DictationText.RecoverStart("。音输入测试。","语音输出测试。") == "音输入测试。", "复识后文不同不改写");
Assert(DictationText.RecoverStart("。试失败。","。测试失败。") == "试失败。", "异常复识不补字");
Assert(DictationText.CleanSegment("你好。") + DictationText.CleanSegment("。第二段") == "你好。第二段",
    "分段开头不重复添加句号");

// 18. [Gemini] 语音纠错/模糊替换词表测试
{
    var table = VoiceCorrectionTable.Parse("""
        # 注释行应被忽略
        // 双斜杠注释也忽略
        小霜/小爽、小双儿=小双
        小霜输入法 -> 小双输入法
        gbt → GPT
        ai=AI
        微新|威信=微信
        甲=乙
        乙=丙
        """);
    Assert(table.EntryCount == 7 && table.RuleCount == 10, "解析多分隔符与多变体纠错词表",
        $"entries={table.EntryCount}, rules={table.RuleCount}");
    Assert(table.Apply("小霜输入法和小爽都很好用") == "小双输入法和小双都很好用",
        "最长匹配优先且多错词映射生效");
    Assert(table.Apply("问一下gbt和GBT关于ai和mail的问题") == "问一下GPT和GPT关于AI和mail的问题",
        "英文规则忽略大小写且尊重词边界不误伤 mail");
    Assert(table.Apply("甲和乙") == "乙和丙",
        "单遍前向替换不产生链式级联替换");
    Assert(DictationText.Format("。威信上问一下gbt。", true, table) == "微信上问一下GPT",
        "DictationText.Format 集成纠错词表与短句去句号");
    var roundTrip = VoiceCorrectionTable.Parse(VoiceCorrectionTable.Serialize(table.Entries));
    Assert(roundTrip.EntryCount == table.EntryCount && roundTrip.RuleCount == table.RuleCount,
        "纠错词表序列化与重读一致");
}

// 19. [Gemini] 基于雾凇大词库的同音/近音成语与固定词组后纠错测试（含日常口语防误杀验证）
if (Directory.Exists(dictsDir))
{
    using var phraseLex = new LexiconStore();
    phraseLex.LoadDirectory(dictsDir);
    var phraseCorrector = new VoicePhraseCorrector(phraseLex);

    foreach (var (input, expected, label) in new[]
    {
        ("这样做真是一举两德啊", "这样做真是一举两得啊", "同音成语：一举两德 -> 一举两得"),
        ("他破斧沉舟决定创业", "他破釜沉舟决定创业", "同音成语：破斧沉舟 -> 破釜沉舟"),
        ("这件事莫名奇妙就结束了", "这件事莫名其妙就结束了", "同音成语：莫名奇妙 -> 莫名其妙"),
        ("我们要按步就班地推进", "我们要按部就班地推进", "同音成语：按步就班 -> 按部就班"),
        ("这里简直像世外桃园一样", "这里简直像世外桃源一样", "同音成语：世外桃园 -> 世外桃源"),
        ("他吃得金金有味", "他吃得津津有味", "双字同音成语：金金有味 -> 津津有味"),
        ("希望大家再接再励", "希望大家再接再厉", "同音成语：再接再励 -> 再接再厉"),
        ("这简直不可司议", "这简直不可思议", "同音成语：不可司议 -> 不可思议"),
        ("大家都要实事求事", "大家都要实事求是", "同音成语：实事求事 -> 实事求是"),
        ("千万不能半图而废", "千万不能半途而废", "同音成语：半图而废 -> 半途而废"),
        ("做人要四事求是", "做人要实事求是", "近音平翘舌成语：四事求是 -> 实事求是"),
        ("这可是迫天荒头一回", "这可是破天荒头一回", "同音三字熟语：迫天荒 -> 破天荒"),
        // 严格防误杀：日常正常句子绝不应被改动
        ("今天天气真不错，我们一起去吃饭吧", "今天天气真不错，我们一起去吃饭吧", "防误杀：日常口语保持原样"),
        ("请问一下为什么微信上输入会出现这个问题", "请问一下为什么微信上输入会出现这个问题", "防误杀：长句提问保持原样"),
        ("下午三点在公司会议室开会讨论项目进度", "下午三点在公司会议室开会讨论项目进度", "防误杀：办公短语保持原样"),
        ("这个功能可以直接用手机麦克风录音", "这个功能可以直接用手机麦克风录音", "防误杀：技术口语保持原样")
    })
    {
        string actual = phraseCorrector.Correct(input);
        Assert(actual == expected, label, $"actual={actual}");
    }
}

Console.WriteLine($"\nSummary: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;

sealed class ManualHabitClock : TimeProvider
{
    private long _timestamp;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => _timestamp;
    public void Advance(TimeSpan duration) => _timestamp += duration.Ticks;
}

sealed class TestUpdateServer(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(respond(request));
}
