using System.Text.Json;
using ShuangpinIme.Core.Models;

namespace ShuangpinIme.Core.Schemes;

public static class SchemeCatalog
{
    private static KeyMapping K(string? initial, string? shapeHint, params string[] finals) => new()
    {
        Initial = initial,
        ShapeHint = shapeHint,
        Finals = finals
    };

    public static ShuangpinScheme CreateXiaohe() => new()
    {
        Id = "xiaohe",
        Name = "小鹤双拼",
        ShortName = "小鹤",
        ZeroInitialMode = ZeroInitialMode.FlypyStyle,
        ZeroInitialHint = "零声母：aa/oo/ee、双字母直打(ai/an/er)、三字母首字+韵母(ah=ang)；支持双拼+全拼混输",
        ShowSemicolonKey = false,
        SupportsShapeAssist = true,
        IsBuiltIn = true,
        Keys = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Q"] = K(null, "犭七", "iu"),
            ["W"] = K(null, "王文", "ei"),
            ["E"] = K(null, "耳二", "e"),
            ["R"] = K(null, "日人", "uan"),
            ["T"] = K(null, "土扌", "ue", "üe"),
            ["Y"] = K(null, "月讠", "un"),
            ["U"] = K("sh", "山手", "u"),
            ["I"] = K("ch", "虫车", "i"),
            ["O"] = K(null, "广囗", "o", "uo"),
            ["P"] = K(null, "丿皮", "ie"),

            ["A"] = K(null, "艹厂", "a"),
            ["S"] = K(null, "氵纟", "ong", "iong"),
            ["D"] = K(null, "刀丶", "ai"),
            ["F"] = K(null, "方攵", "en"),
            ["G"] = K(null, "工戈", "eng"),
            ["H"] = K(null, "禾火", "ang"),
            ["J"] = K(null, "钅巾", "an"),
            ["K"] = K(null, "口框", "ing", "uai"),
            ["L"] = K(null, "力丨", "iang", "uang"),

            ["Z"] = K(null, "辶子", "ou"),
            ["X"] = K(null, "忄小", "ia", "ua"),
            ["C"] = K(null, "艹寸", "ao"),
            ["V"] = K("zh", "⺮舟", "ui", "ü"),
            ["B"] = K(null, "宀贝", "in"),
            ["N"] = K(null, "女牛", "iao"),
            ["M"] = K(null, "木目", "ian"),
        }
    };

    public static ShuangpinScheme CreateXiaoheYinXing()
    {
        var s = CreateXiaohe();
        s.Id = "xiaohe_yx";
        s.Name = "小鹤音形";
        s.ShortName = "鹤形";
        s.ZeroInitialHint = "音形：前2码小鹤双拼 + 后1~2码鹤形首末字根（如 明=mkry，好=hcnz）";
        s.SupportsShapeAssist = true;
        return s;
    }

    public static ShuangpinScheme CreateMicrosoft() => new()
    {
        Id = "microsoft",
        Name = "微软双拼",
        ShortName = "微软",
        ZeroInitialMode = ZeroInitialMode.FixedO,
        ZeroInitialHint = "零声母：O + 韵母键（如 啊=oa，爱=ol，安=oj，昂=oh）；支持双拼+全拼混输",
        ShowSemicolonKey = true,
        IsBuiltIn = true,
        Keys = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Q"] = K(null, null, "iu"),
            ["W"] = K(null, null, "ia", "ua"),
            ["E"] = K(null, null, "e"),
            ["R"] = K(null, null, "er", "uan"),
            ["T"] = K(null, null, "ue"),
            ["Y"] = K(null, null, "uai", "ü"),
            ["U"] = K("sh", null, "u"),
            ["I"] = K("ch", null, "i"),
            ["O"] = K(null, null, "o", "uo"),
            ["P"] = K(null, null, "un"),

            ["A"] = K(null, null, "a"),
            ["S"] = K(null, null, "ong", "iong"),
            ["D"] = K(null, null, "iang", "uang"),
            ["F"] = K(null, null, "en"),
            ["G"] = K(null, null, "eng"),
            ["H"] = K(null, null, "ang"),
            ["J"] = K(null, null, "an"),
            ["K"] = K(null, null, "ao"),
            ["L"] = K(null, null, "ai"),
            [";"] = K(null, null, "ing"),

            ["Z"] = K(null, null, "ei"),
            ["X"] = K(null, null, "ie"),
            ["C"] = K(null, null, "iao"),
            ["V"] = K("zh", null, "ui", "üe"),
            ["B"] = K(null, null, "ou"),
            ["N"] = K(null, null, "in"),
            ["M"] = K(null, null, "ian"),
        }
    };

    public static ShuangpinScheme CreateZiranma() => new()
    {
        Id = "ziranma",
        Name = "自然码",
        ShortName = "自然码",
        ZeroInitialMode = ZeroInitialMode.FlypyStyle,
        ZeroInitialHint = "零声母：aa/oo/ee、双字母直打(ai/an/er)、三字母首字+韵母(ah=ang)；支持双拼+全拼混输",
        ShowSemicolonKey = false,
        IsBuiltIn = true,
        Keys = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Q"] = K(null, null, "iu"),
            ["W"] = K(null, null, "ia", "ua"),
            ["E"] = K(null, null, "e"),
            ["R"] = K(null, null, "er", "uan"),
            ["T"] = K(null, null, "ue", "üe"),
            ["Y"] = K(null, null, "ing", "uai"),
            ["U"] = K("sh", null, "u"),
            ["I"] = K("ch", null, "i"),
            ["O"] = K(null, null, "o", "uo"),
            ["P"] = K(null, null, "un"),

            ["A"] = K(null, null, "a"),
            ["S"] = K(null, null, "ong", "iong"),
            ["D"] = K(null, null, "iang", "uang"),
            ["F"] = K(null, null, "en"),
            ["G"] = K(null, null, "eng"),
            ["H"] = K(null, null, "ang"),
            ["J"] = K(null, null, "an"),
            ["K"] = K(null, null, "ao"),
            ["L"] = K(null, null, "ai"),

            ["Z"] = K(null, null, "ei"),
            ["X"] = K(null, null, "ie"),
            ["C"] = K(null, null, "iao"),
            ["V"] = K("zh", null, "ui", "ü"),
            ["B"] = K(null, null, "ou"),
            ["N"] = K(null, null, "in"),
            ["M"] = K(null, null, "ian"),
        }
    };

    public static ShuangpinScheme CreateSogou() => new()
    {
        Id = "sogou",
        Name = "搜狗双拼",
        ShortName = "搜狗",
        ZeroInitialMode = ZeroInitialMode.FixedO,
        ZeroInitialHint = "零声母：O + 韵母键（与微软基本一致，ing 在分号 ; 键）",
        ShowSemicolonKey = true,
        IsBuiltIn = true,
        Keys = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Q"] = K(null, null, "iu"),
            ["W"] = K(null, null, "ia", "ua"),
            ["E"] = K(null, null, "e"),
            ["R"] = K(null, null, "er", "uan"),
            ["T"] = K(null, null, "ue"),
            ["Y"] = K(null, null, "uai", "ü"),
            ["U"] = K("sh", null, "u"),
            ["I"] = K("ch", null, "i"),
            ["O"] = K(null, null, "o", "uo"),
            ["P"] = K(null, null, "un"),

            ["A"] = K(null, null, "a"),
            ["S"] = K(null, null, "ong", "iong"),
            ["D"] = K(null, null, "iang", "uang"),
            ["F"] = K(null, null, "en"),
            ["G"] = K(null, null, "eng"),
            ["H"] = K(null, null, "ang"),
            ["J"] = K(null, null, "an"),
            ["K"] = K(null, null, "ao"),
            ["L"] = K(null, null, "ai"),
            [";"] = K(null, null, "ing"),

            ["Z"] = K(null, null, "ei"),
            ["X"] = K(null, null, "ie"),
            ["C"] = K(null, null, "iao"),
            ["V"] = K("zh", null, "ui", "üe"),
            ["B"] = K(null, null, "ou"),
            ["N"] = K(null, null, "in"),
            ["M"] = K(null, null, "ian"),
        }
    };

    public static ShuangpinScheme CreateSmartAbc() => new()
    {
        Id = "abc",
        Name = "智能ABC",
        ShortName = "ABC",
        ZeroInitialMode = ZeroInitialMode.FixedO,
        ZeroInitialHint = "零声母：O + 韵母键；特殊声母 A=zh, E=ch, V=sh",
        ShowSemicolonKey = false,
        IsBuiltIn = true,
        Keys = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Q"] = K(null, null, "ei"),
            ["W"] = K(null, null, "ian"),
            ["E"] = K("ch", null, "e"),
            ["R"] = K(null, null, "er", "iu"),
            ["T"] = K(null, null, "iang", "uang"),
            ["Y"] = K(null, null, "ing"),
            ["U"] = K(null, null, "u"),
            ["I"] = K(null, null, "i"),
            ["O"] = K(null, null, "o", "uo"),
            ["P"] = K(null, null, "uan"),

            ["A"] = K("zh", null, "a"),
            ["S"] = K(null, null, "ong", "iong"),
            ["D"] = K(null, null, "ia", "ua"),
            ["F"] = K(null, null, "en"),
            ["G"] = K(null, null, "eng"),
            ["H"] = K(null, null, "ang"),
            ["J"] = K(null, null, "an"),
            ["K"] = K(null, null, "ao"),
            ["L"] = K(null, null, "ai"),

            ["Z"] = K(null, null, "iao"),
            ["X"] = K(null, null, "ie"),
            ["C"] = K(null, null, "in", "uai"),
            ["V"] = K("sh", null, "ü"),
            ["B"] = K(null, null, "ou"),
            ["N"] = K(null, null, "un"),
            ["M"] = K(null, null, "ue", "ui", "üe"),
        }
    };

    public static ShuangpinScheme CreateZiguang() => new()
    {
        Id = "ziguang",
        Name = "紫光双拼",
        ShortName = "紫光",
        ZeroInitialMode = ZeroInitialMode.FixedO,
        ZeroInitialHint = "零声母：O + 韵母键；特殊声母 U=zh, A=ch, I=sh，分号 ;=ing",
        ShowSemicolonKey = true,
        IsBuiltIn = true,
        Keys = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Q"] = K(null, null, "ao"),
            ["W"] = K(null, null, "en"),
            ["E"] = K(null, null, "e"),
            ["R"] = K(null, null, "an"),
            ["T"] = K(null, null, "eng"),
            ["Y"] = K(null, null, "in", "uai"),
            ["U"] = K("zh", null, "u"),
            ["I"] = K("sh", null, "i"),
            ["O"] = K(null, null, "o", "uo"),
            ["P"] = K(null, null, "ai"),

            ["A"] = K("ch", null, "a"),
            ["S"] = K(null, null, "ang"),
            ["D"] = K(null, null, "ie"),
            ["F"] = K(null, null, "ian"),
            ["G"] = K(null, null, "iang", "uang"),
            ["H"] = K(null, null, "ong", "iong"),
            ["J"] = K(null, null, "er", "iu"),
            ["K"] = K(null, null, "ei"),
            ["L"] = K(null, null, "uan"),
            [";"] = K(null, null, "ing"),

            ["Z"] = K(null, null, "ou"),
            ["X"] = K(null, null, "ia", "ua"),
            ["C"] = K(null, null, "ing"),
            ["V"] = K(null, null, "ü", "ui"),
            ["B"] = K(null, null, "iao"),
            ["N"] = K(null, null, "ue", "üe"),
            ["M"] = K(null, null, "un"),
        }
    };

    public static ShuangpinScheme CreatePinyinJiajia() => new()
    {
        Id = "jiajia",
        Name = "拼音加加",
        ShortName = "加加",
        ZeroInitialMode = ZeroInitialMode.FixedO,
        ZeroInitialHint = "零声母：O + 韵母键（或双写）；特殊声母 V=zh, U=ch, I=sh",
        ShowSemicolonKey = false,
        IsBuiltIn = true,
        Keys = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Q"] = K(null, null, "er", "ing"),
            ["W"] = K(null, null, "ei"),
            ["E"] = K(null, null, "e"),
            ["R"] = K(null, null, "en"),
            ["T"] = K(null, null, "eng"),
            ["Y"] = K(null, null, "ong", "iong"),
            ["U"] = K("ch", null, "u"),
            ["I"] = K("sh", null, "i"),
            ["O"] = K(null, null, "o", "uo"),
            ["P"] = K(null, null, "ou"),

            ["A"] = K(null, null, "a"),
            ["S"] = K(null, null, "ai"),
            ["D"] = K(null, null, "ao"),
            ["F"] = K(null, null, "an"),
            ["G"] = K(null, null, "ang"),
            ["H"] = K(null, null, "iang", "uang"),
            ["J"] = K(null, null, "ian"),
            ["K"] = K(null, null, "iao"),
            ["L"] = K(null, null, "in"),

            ["Z"] = K(null, null, "un"),
            ["X"] = K(null, null, "uai", "ue", "üe"),
            ["C"] = K(null, null, "uan"),
            ["V"] = K("zh", null, "ui", "ü"),
            ["B"] = K(null, null, "ia", "ua"),
            ["N"] = K(null, null, "iu"),
            ["M"] = K(null, null, "ie"),
        }
    };

    public static readonly Dictionary<string, string> Wubi86KeyHints = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Q"] = "金勺缺点无尾鱼", ["W"] = "人和八", ["E"] = "月彡乃用家衣底", ["R"] = "白手看头三二斤", ["T"] = "禾竹一撇双人立",
        ["Y"] = "言文方广在四一", ["U"] = "立辛两点六门疒", ["I"] = "水旁兴头小倒立", ["O"] = "火业头四点米", ["P"] = "之字军盖道建底",
        ["A"] = "工戈草头右框七", ["S"] = "木丁西", ["D"] = "大犬三羊古石厂", ["F"] = "土士二干十寸雨", ["G"] = "王旁青头戋五一",
        ["H"] = "目具上止卜虎皮", ["J"] = "日早两竖与虫依", ["K"] = "口与川", ["L"] = "田甲方框四车力",
        ["Z"] = "万能学习键", ["X"] = "慈母无心弓和匕", ["C"] = "又巴马", ["V"] = "女刀九臼山朝西", ["B"] = "子耳了也框向上",
        ["N"] = "已半巳满不出己", ["M"] = "山由贝"
    };

    public static List<ShuangpinScheme> GetBuiltIns() =>
    [
        CreateXiaohe(),
        CreateXiaoheYinXing(),
        CreateMicrosoft(),
        CreateZiranma(),
        CreateSogou(),
        CreateSmartAbc(),
        CreateZiguang(),
        CreatePinyinJiajia()
    ];

    public static List<ShuangpinScheme> LoadAll(string schemesDirectory)
    {
        var list = GetBuiltIns();
        if (!Directory.Exists(schemesDirectory))
            return list;

        foreach (var file in Directory.EnumerateFiles(schemesDirectory, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var scheme = LoadFromFile(file);
                if (scheme is null) continue;

                // Skip bundled example templates (e.g. sogou_example.json) that duplicate an existing built-in scheme
                bool isExampleTemplate = Path.GetFileNameWithoutExtension(file).EndsWith("_example", StringComparison.OrdinalIgnoreCase);
                if (isExampleTemplate && list.Any(s =>
                    s.Id.Equals(scheme.Id, StringComparison.OrdinalIgnoreCase) ||
                    s.Name.Equals(scheme.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                if (list.Any(s => s.Id.Equals(scheme.Id, StringComparison.OrdinalIgnoreCase)))
                    scheme.Id = $"{scheme.Id}_{Path.GetFileNameWithoutExtension(file)}";
                list.Add(scheme);
            }
            catch
            {
                // Ignore malformed custom JSON files
            }
        }

        return list;
    }

    public static ShuangpinScheme? LoadFromFile(string filePath)
    {
        var json = File.ReadAllText(filePath);
        var scheme = JsonSerializer.Deserialize(json, CoreJsonContext.Default.ShuangpinScheme);
        if (scheme is null || scheme.Keys.Count == 0)
            return null;

        if (string.IsNullOrWhiteSpace(scheme.Name))
            scheme.Name = Path.GetFileNameWithoutExtension(filePath);
        if (string.IsNullOrWhiteSpace(scheme.Id))
            scheme.Id = "custom_" + Path.GetFileNameWithoutExtension(filePath).ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(scheme.ShortName))
            scheme.ShortName = scheme.Name.Length <= 4 ? scheme.Name : scheme.Name[..4];

        var normalized = new Dictionary<string, KeyMapping>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in scheme.Keys)
            normalized[kv.Key.Trim().ToUpperInvariant()] = kv.Value;

        scheme.Keys = normalized;
        if (normalized.ContainsKey(";"))
            scheme.ShowSemicolonKey = true;

        scheme.IsBuiltIn = false;
        scheme.SourcePath = filePath;
        return scheme;
    }

    public static ShuangpinScheme ImportFile(string externalFilePath, string schemesDirectory)
    {
        var scheme = LoadFromFile(externalFilePath)
            ?? throw new InvalidDataException("规则文件无效：未找到有效的 keys 映射。");

        Directory.CreateDirectory(schemesDirectory);
        var destPath = Path.Combine(schemesDirectory, Path.GetFileName(externalFilePath));
        if (!Path.GetFullPath(externalFilePath).Equals(Path.GetFullPath(destPath), StringComparison.OrdinalIgnoreCase))
            File.Copy(externalFilePath, destPath, overwrite: true);

        scheme.SourcePath = destPath;
        return scheme;
    }

    public static void ExportTemplate(string destPath, ShuangpinScheme scheme)
    {
        var json = JsonSerializer.Serialize(scheme, CoreJsonContext.Default.ShuangpinScheme);
        File.WriteAllText(destPath, json);
    }
}
