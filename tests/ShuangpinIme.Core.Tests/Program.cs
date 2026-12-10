using System.Net;
using System.Security.Cryptography;
using System.Text;
using ShuangpinIme.Core.Ai;
using ShuangpinIme.Core.Engine;
using ShuangpinIme.Core.Lexicon;
using ShuangpinIme.Core.Models;
using ShuangpinIme.Core.Schemes;
using ShuangpinIme.Core.Updater;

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

// --- Target B: Local AI Prediction Engine Tests ---
{
    var ctxWin = new AiContextWindow(maxChars: 20);
    ctxWin.Append("今天天气真不错我们去公园玩了一整天特别开心真的很好");
    Assert(ctxWin.Length == 20 && ctxWin.GetSnapshot().EndsWith("特别开心真的很好"), "AI滑动上下文窗口按上限截断", ctxWin.GetSnapshot());
    ctxWin.Backspace(2);
    Assert(ctxWin.GetSnapshot().EndsWith("特别开心真的"), "AI上下文支持退格修正", ctxWin.GetSnapshot());
    ctxWin.Append("玩\n新的一句");
    Assert(ctxWin.GetSnapshot() == "新的一句", "AI上下文遇换行自动重置短句语境", ctxWin.GetSnapshot());

    string tempAiDir = Path.Combine(Path.GetTempPath(), $"xs-ai-test-{Guid.NewGuid():N}");
    Directory.CreateDirectory(tempAiDir);
    string fakeModel = Path.Combine(tempAiDir, "test.gguf");
    byte[] ggufBytes = new byte[2048];
    ggufBytes[0] = (byte)'G'; ggufBytes[1] = (byte)'G'; ggufBytes[2] = (byte)'U'; ggufBytes[3] = (byte)'F';
    File.WriteAllBytes(fakeModel, ggufBytes);
    string badModel = Path.Combine(tempAiDir, "bad.gguf");
    File.WriteAllBytes(badModel, new byte[2048]);
    try
    {
        Assert(AiModelManager.ValidateGgufMagic(fakeModel) && !AiModelManager.ValidateGgufMagic(badModel),
            "GGUF 模型文件头魔数校验");

        using var mockBackend = new MockLlmBackend();
        using var aiSvc = new AiPredictionService(mockBackend)
        {
            Enabled = true,
            ContextRerankEnabled = true,
            GhostCompletionEnabled = true,
            IdleUnloadMinutes = 5,
            TriggerDelayMs = 10,
            ModelPath = fakeModel
        };
        aiSvc.RecordCommittedText("我写了一段深度学");

        var candList = new List<CandidateItem>
        {
            new() { Text = "代马", PinyinDisplay = "dai ma", Score = 100, ConsumedLength = 4 },
            new() { Text = "代码", PinyinDisplay = "dai ma", Score = 95, ConsumedLength = 4 }
        };
        var rerankDone = new ManualResetEventSlim(false);
        List<CandidateItem>? rerankedOut = null;
        aiSvc.RequestContextRerank("dlma", candList, (_, res) => { rerankedOut = res; rerankDone.Set(); });
        Assert(rerankDone.Wait(3000) && rerankedOut is { Count: 2 } && rerankedOut[0].Text == "代码" && rerankedOut[0].SourceTag == "AI",
            "本地 AI 异步语境重排将更契合上下文的候选置顶并标记 AI");

        var ghostDone = new ManualResetEventSlim(false);
        string? ghostOut = null;
        aiSvc.RequestGhostCompletion((_, g) => { ghostOut = g; ghostDone.Set(); });
        Assert(ghostDone.Wait(3000) && ghostOut == "习模型的训练脚本",
            "本地 AI 异步防抖预测 Tab 幽灵字续写", ghostOut ?? "(null)");

        // Idle auto-unload test
        Assert(aiSvc.IsModelLoaded, "推理后模型处于已加载状态");
        Assert(!aiSvc.CheckIdleUnload(DateTime.UtcNow.AddMinutes(2)), "空闲 2 分钟未达阈值不卸载");
        Assert(aiSvc.CheckIdleUnload(DateTime.UtcNow.AddMinutes(6)) && !aiSvc.IsModelLoaded,
            "空闲超过 5 分钟自动卸载模型释放内存");

        // Engine stale rerank guard & Tab ghost acceptance
        var aiEng = new ImeEngine(lexicon, xiaohe) { InputMode = InputMode.HybridShuangpinAndQuanpin };
        foreach (char ch in "dlma") aiEng.ProcessChar(ch);
        Assert(!aiEng.TryApplyAiRerank("other", rerankedOut!), "输入已变更时拒绝过期 AI 重排结果");
        Assert(aiEng.TryApplyAiRerank("dlma", rerankedOut!) && aiEng.GetViewState().IsAiReranked && aiEng.GetViewState().Candidates[0].Text == "代码",
            "输入匹配时应用 AI 重排结果");

        aiEng.SetGhostText("已经跑通了");
        string? tabCombined = aiEng.AcceptGhostText();
        Assert(tabCombined == "代码已经跑通了" && !aiEng.HasGhostText && !aiEng.HasActiveComposition,
            "组合态按 Tab 一键上屏高亮候选与幽灵续写", tabCombined ?? "(null)");

        aiEng.SetGhostText("非常流畅");
        string? tabStandalone = aiEng.AcceptGhostText();
        Assert(tabStandalone == "非常流畅" && !aiEng.HasGhostText,
            "空闲态按 Tab 一键上屏独立幽灵续写", tabStandalone ?? "(null)");

        Assert(LlamaCppBackend.CleanContinuation("，测试一下续写效果很好哈哈哈哈哈哈哈哈") == "测试一下续写效果很好哈哈哈哈哈",
            "续写文本清洗前导标点并限制长度");
        Assert(LlamaCppBackend.CountMeaningfulChars("吗？") < 3 && LlamaCppBackend.CountMeaningfulChars("公园散步。") >= 3,
            "过滤无价值的过短续写尾巴（如仅 1-2 字）");
        Assert(LlamaCppBackend.IsLowValueContinuation("可以帮我纠错", "好的，我可以帮你") &&
            !LlamaCppBackend.IsLowValueContinuation("今天天气真不错，我想去", "公园散步。"),
            "过滤对话式套话续写，保留自然流畅短语");

        // Regression test: when top candidate already fits context best, FuseScores must NOT shuffle or hijack it
        var alreadyGood = new List<CandidateItem>
        {
            new() { Text = "之类的", PinyinDisplay = "zhi lei de", Score = 150, ConsumedLength = 7 },
            new() { Text = "直溜儿的", PinyinDisplay = "zhi liu er de", Score = 80, ConsumedLength = 7 }
        };
        var noShuffle = AiPredictionService.FuseScores(alreadyGood, [-12.34, -28.76]);
        Assert(noShuffle.Count == 0, "原首候选已契合语境时 AI 不得乱重排劫持候选");

        // AI Smart Association test (single-step Top-K next words)
        var assocDone = new ManualResetEventSlim(false);
        IReadOnlyList<string>? assocWords = null;
        aiSvc.SmartAssociationEnabled = true;
        aiSvc.RequestSmartAssociation(5, (_, words) => { assocWords = words; assocDone.Set(); });
        Assert(assocDone.Wait(3000) && assocWords is { Count: >= 2 } && assocWords[0] == "代码",
            "本地 AI 单步语境智能联想返回高相关下一词");
        Assert(aiEng.TryApplyAiAssociations("非常流畅", assocWords!) &&
            aiEng.GetViewState().IsAssociationMode &&
            aiEng.GetViewState().Candidates.Any(c => c.Text == "代码" && c.SourceTag == "AI联想"),
            "AI 语境联想无缝融合进联想候选栏");
        Assert(!aiEng.TryApplyAiAssociations("非常流畅", ["非常流畅", "流畅", "非常", "非常流畅啊"]),
            "AI 联想自动过滤与刚输入词相同、重复前缀或子串的无效词");

        aiSvc.ResetContext();
        aiSvc.RecordCommittedText("我");
        using var singleCharAssocDone = new ManualResetEventSlim(false);
        string? assocContext = null;
        aiSvc.RequestSmartAssociation(5, (context, _) => { assocContext = context; singleCharAssocDone.Set(); });
        Assert(singleCharAssocDone.Wait(3000) && assocContext == "我", "首个汉字上屏后即可请求 AI 联想");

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
        Assert(!traditionalEng.TryApplyAiAssociations("數據", [" 数据 ", "數據", "分析"]) &&
            traditionalEng.GetViewState().PreeditDisplay == "联想",
            "AI 联想过滤无效结果后保留原词库联想");
        bool applied = traditionalEng.TryApplyAiAssociations("數據", ["数据", "數據", "报告", "報告", "分析"]);
        var mergedWords = traditionalEng.GetViewState().Candidates.Select(c => c.Text).ToArray();
        Assert(applied &&
            traditionalEng.GetViewState().PreeditDisplay == "AI 联想" &&
            mergedWords.Contains("分析") && mergedWords.Contains("報告") && !mergedWords.Contains("數據") &&
            mergedWords.Distinct().Count() == mergedWords.Length,
            "繁体 AI 联想接受实际已上屏词，并按显示文字去重",
            $"applied={applied}, candidates={string.Join(" | ", mergedWords)}");
    }
    finally
    {
        try { Directory.Delete(tempAiDir, recursive: true); } catch { }
    }
}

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

Console.WriteLine($"\nSummary: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;

sealed class MockLlmBackend : ILocalLlmBackend
{
    public bool IsRuntimeAvailable => true;
    public bool IsLoaded { get; private set; }
    public string? LoadedModelPath { get; private set; }
    public string? LastError => null;

    public bool TryLoad(string modelPath, int threads, int contextSize = 512)
    {
        IsLoaded = true;
        LoadedModelPath = modelPath;
        return true;
    }

    public void Unload()
    {
        IsLoaded = false;
        LoadedModelPath = null;
    }

    public double[]? ScoreCandidates(string context, IReadOnlyList<string> candidates, CancellationToken ct) =>
        candidates.Select(c => c == "代码" ? -0.8 : -4.5).ToArray();

    public string? PredictContinuation(string context, int maxTokens, CancellationToken ct) =>
        "习模型的训练脚本";

    public IReadOnlyList<string>? PredictNextWords(string context, int topK, CancellationToken ct) =>
        ["代码", "模型", "算法"];

    public void Dispose() => Unload();
}

sealed class TestUpdateServer(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(respond(request));
}
