namespace ShuangpinIme.Core.Text;

/// <summary>
/// [Gemini] Built-in Pinyin-to-symbol lookup catalog for common scientific, mathematical,
/// Greek, directional, currency, and UI symbols.
/// Indexed by concatenated standard full Pinyin so all Shuangpin and Quanpin schemes match automatically.
/// </summary>
public static class SymbolCatalog
{
    private static readonly Dictionary<string, string[]> ByPinyin = BuildCatalog();
    private static readonly Dictionary<string, List<string>> ByPrefix = BuildPrefixes();
    internal const string CandidateTag = "符号";

    public static IReadOnlyList<string> Lookup(string compactFullPinyin)
    {
        if (string.IsNullOrEmpty(compactFullPinyin)) return [];
        return ByPinyin.TryGetValue(compactFullPinyin, out var symbols) ? symbols : [];
    }

    internal static IReadOnlyList<string> LookupPrefix(string pinyin) =>
        ByPrefix.TryGetValue(pinyin, out var symbols) ? symbols : [];

    private static Dictionary<string, List<string>> BuildPrefixes()
    {
        var prefixes = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (pinyin, symbols) in ByPinyin)
        {
            // 至少输入三字母，最多补全末尾三字母，限制短前缀的召回范围。
            for (int length = Math.Max(3, pinyin.Length - 3); length < pinyin.Length; length++)
            {
                string key = pinyin[..length];
                if (!prefixes.TryGetValue(key, out var matches))
                    prefixes[key] = matches = [];
                matches.AddRange(symbols);
            }
        }
        return prefixes;
    }

    private static Dictionary<string, string[]> BuildCatalog()
    {
        var map = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            // Physics, engineering & units
            ["oumu"] = ["Ω"],
            ["om"] = ["Ω"],
            ["sheshidu"] = ["℃"],
            ["huashidu"] = ["℉"],
            ["du"] = ["°", "℃"],
            ["dushu"] = ["°", "℃"],
            ["wei"] = ["μ"],
            ["weimi"] = ["μm"],
            ["haomi"] = ["mm"],
            ["limi"] = ["cm"],
            ["qianmi"] = ["km"],
            ["pingfangmi"] = ["㎡"],
            ["lifangmi"] = ["m³"],
            ["qianfenhao"] = ["‰"],
            ["wanfenhao"] = ["‱"],
            ["zhengfu"] = ["±"],
            ["zhengfuhao"] = ["±"],
            ["jiajian"] = ["±"],
            ["anpei"] = ["A"],
            ["fute"] = ["V"],
            ["wate"] = ["W"],
            ["hezi"] = ["Hz"],

            // Math & logic
            ["pai"] = ["π"],
            ["yuanzhoulv"] = ["π"],
            ["wuqiong"] = ["∞"],
            ["wuxian"] = ["∞"],
            ["wuxianhao"] = ["∞"],
            ["yuedengyu"] = ["≈"],
            ["budengyu"] = ["≠"],
            ["xiaoyudengyu"] = ["≤"],
            ["dayudengyu"] = ["≥"],
            ["chenghao"] = ["×"],
            ["cheng"] = ["×"],
            ["chuhao"] = ["÷"],
            ["genhao"] = ["√"],
            ["pingfang"] = ["²"],
            ["lifang"] = ["³"],
            ["qiuhe"] = ["∑"],
            ["jifen"] = ["∫"],
            ["pianwei"] = ["∂"],
            ["jiaodu"] = ["∠"],
            ["chuizhi"] = ["⊥"],
            ["pingxing"] = ["∥"],
            ["yinwei"] = ["∵"],
            ["suoyi"] = ["∴"],
            ["shuyu"] = ["∈"],
            ["baohan"] = ["⊂", "⊆"],
            ["kongji"] = ["∅"],
            ["bingji"] = ["∪"],
            ["jiaoji"] = ["∩"],

            // Greek letters
            ["aerfa"] = ["α", "Α"],
            ["beita"] = ["β", "Β"],
            ["gama"] = ["γ", "Γ"],
            ["jiama"] = ["γ", "Γ"],
            ["deerta"] = ["Δ", "δ"],
            ["daerta"] = ["Δ", "δ"],
            ["lamuda"] = ["λ", "Λ"],
            ["xita"] = ["θ", "Θ"],
            ["xigema"] = ["σ", "Σ"],
            ["sige"] = ["σ", "Σ"],
            ["fei"] = ["φ", "Φ"],
            ["oumeijia"] = ["ω", "Ω"],
            ["miu"] = ["μ"],
            ["rou"] = ["ρ"],
            ["tao"] = ["τ"],
            ["kexi"] = ["ξ"],
            ["yita"] = ["η"],

            // Arrows & directions
            ["jiantou"] = ["→", "←", "↑", "↓", "↔"],
            ["youjiantou"] = ["→", "⇒"],
            ["zuojiantou"] = ["←", "⇐"],
            ["shangjiantou"] = ["↑", "⇑"],
            ["xiajiantou"] = ["↓", "⇓"],
            ["shuangxiangjiantou"] = ["↔", "⇔"],
            ["you"] = ["→"],
            ["zuo"] = ["←"],
            ["shang"] = ["↑"],
            ["xia"] = ["↓"],

            // Checkmarks, stars & common markers
            ["duihao"] = ["✓", "✔"],
            ["dagou"] = ["✓", "✔"],
            ["gou"] = ["✓", "✔"],
            ["cuohao"] = ["×", "✗", "✘"],
            ["dacha"] = ["×", "✗", "✘"],
            ["cha"] = ["×", "✗"],
            ["xingxing"] = ["★", "☆"],
            ["wujiaoxing"] = ["★", "☆"],
            ["aixin"] = ["❤", "♥", "♡"],
            ["xin"] = ["❤", "♥"],
            ["yuandian"] = ["·", "●", "○"],
            ["heidian"] = ["●", "•"],
            ["baidian"] = ["○"],
            ["fangkuai"] = ["■", "□"],
            ["sanjiao"] = ["▲", "△", "▼"],
            ["lingxing"] = ["◆", "◇"],
            ["zhuyi"] = ["※", "⚠"],
            ["xinghao"] = ["※", "★"],
            ["dianhua"] = ["☎", "☏"],
            ["youjian"] = ["✉"],
            ["taiyang"] = ["☀"],
            ["yueliang"] = ["☽"],
            ["yinfu"] = ["♪", "♫"],

            // Currency & legal
            ["renminbi"] = ["¥"],
            ["yuan"] = ["¥"],
            ["meiyuan"] = ["$"],
            ["meijin"] = ["$"],
            ["ouyuan"] = ["€"],
            ["yingbang"] = ["£"],
            ["riyuan"] = ["¥"],
            ["banquan"] = ["©"],
            ["zhuceshangbiao"] = ["®"],
            ["shangbiao"] = ["™"],
            ["zhangjie"] = ["§"],

            // Circled numbers
            ["quanyi"] = ["①"],
            ["quaner"] = ["②"],
            ["quansan"] = ["③"],
            ["quansi"] = ["④"],
            ["quanwu"] = ["⑤"],
            ["quanliu"] = ["⑥"],
            ["quanqi"] = ["⑦"],
            ["quanba"] = ["⑧"],
            ["quanjiu"] = ["⑨"],
            ["quanshi"] = ["⑩"],
        };
        return map;
    }
}
