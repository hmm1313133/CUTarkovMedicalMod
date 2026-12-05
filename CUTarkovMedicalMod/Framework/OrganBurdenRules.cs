using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>给药途径。液体按 Drink/Inject/ApplyToLimb，物品按 UseItem/ApplyWoundItem。</summary>
internal enum OrganRoute
{
    Oral,
    Injection,
    Limb
}

/// <summary>单个 id 的器官负担规则，数值来自《器官负担物品表》。</summary>
internal readonly struct OrganBurdenRule
{
    /// <summary>S = 三路同值；D = 注射/口服两用；T = 口服/外敷两组。</summary>
    internal readonly char Kind;
    internal readonly float LiverOral;
    internal readonly float KidneyOral;
    internal readonly float LiverInjection;
    internal readonly float KidneyInjection;
    internal readonly float LiverLimb;
    internal readonly float KidneyLimb;
    /// <summary>0 = 每次（1 支/片/份/袋）；否则按 ml / UnitMl 折算。</summary>
    internal readonly float UnitMl;
    internal readonly float Multiplier;
    internal readonly float Window;
    internal readonly float MinDose;
    internal readonly int MinRepeats;

    internal OrganBurdenRule(char kind, float liverOral, float kidneyOral, float liverInjection,
        float kidneyInjection, float liverLimb, float kidneyLimb, float unitMl, float multiplier,
        float window, float minDose, int minRepeats)
    {
        Kind = kind;
        LiverOral = liverOral;
        KidneyOral = kidneyOral;
        LiverInjection = liverInjection;
        KidneyInjection = kidneyInjection;
        LiverLimb = liverLimb;
        KidneyLimb = kidneyLimb;
        UnitMl = unitMl;
        Multiplier = multiplier;
        Window = window;
        MinDose = minDose;
        MinRepeats = minRepeats;
    }

    internal float LiverOf(OrganRoute route) => route switch
    {
        OrganRoute.Injection => LiverInjection,
        OrganRoute.Limb => LiverLimb,
        _ => LiverOral
    };

    internal float KidneyOf(OrganRoute route) => route switch
    {
        OrganRoute.Injection => KidneyInjection,
        OrganRoute.Limb => KidneyLimb,
        _ => KidneyOral
    };
}

/// <summary>
/// 全量器官负担表（原版食物/饮品/注射药 + 本模组全部物品）。
/// 所有入口最终都调用 <see cref="Apply"/>，由 OrganFunctionState 统一结算。
/// 表格式：type|id|字段...|unit|mult|window|minDose|minRepeats（后 5 项可省略）。
/// S = 三路同值；D = 注射/口服两用；T = 口服/外用两组。
/// </summary>
internal static class OrganBurdenRules
{
    /// <summary>Dune 物种在 body.charType 里的编号。</summary>
    internal const int DuneCharType = 2;

    private static readonly Dictionary<string, OrganBurdenRule> Rules = Build();
    private static readonly Dictionary<string, OrganBurdenRule> DuneRules = BuildFrom(DuneTable);

    /// <summary>自定义液体 id → 物品 id；液体挂在 WaterContainerItem 上，用别名回到物品规则。</summary>
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ai2_liquid"] = "ai2",
        ["ibuprofen_liquid"] = "ibuprofen",
        ["libatine_liquid"] = "libatine",
        ["goldenstar_liquid"] = "goldenstar",
        ["vaseline_liquid"] = "vaseline",
        // lrd/makeshiftlrd 实际注射 lrdserum；表内口服为 —，所以饮用走 oral 0/0。
        ["lrdserum"] = "lrd",
        // 自动注射版与手打版同配方，沿用同一组数值。
        ["obdolbos2"] = "obdolbos"
    };

    private const string Table = @"
S|naloxone|5|4|100
S|ceftriaxone|4|10|100
D|morphine|40|10|55|15|100|1.5|300|100|2
D|opium|35|5|40|10|100|1.5|300|120|2
D|heroin|60|20|76|29|100|1.5|300|50|2
D|fentanyl|180|40|250|60|100|1.2|300|50|2
D|biochem|120|170|120|170|100
D|chloroform|300|40|300|40|100
D|highgradestimulant|35|18|42|18|100|1.5|600|100|2
D|midgradestimulant|38|16|47|15|100|1.5|600|100|2
D|lowgradestimulant|44|13|53|13|100|1.5|600|100|2
D|oxyline|8|8|26|25|100|2|600|100|2
D|amiodarone|20|3|20|8|100|3|300|30|2
D|vasopressin|5|2|11|7|20
D|sodiumnitroprusside|6|8|5|7|20
D|streptokinase|8|6|8|6|100
D|procoagulant|6|14|6|14|100
D|epinephrine|6|4|6|4|100|3|200|100|2
D|keratinbooster|3|12|3|12|100
D|localanesthetic|2|1|2|1|100
D|antiserum|24|8|24|8|100
D|antivenom|6|8|24|9|100
D|radwater|13|27|13|26|100
D|saline|0|-10|0|-1|100
D|ringersolution|0|-12|0|-1|100
D|blood|0|-8|4|5|100
D|bloodbag|0|-8|4|5|100
D|bloodbaghuman|0|-8|4|5|100
D|redblood|21|32|5|11|100
D|bloodsac|0|-8|4|5
D|alienblood|15|22|5|10
D|lrd|10|17|0|0|0|3|600|0|4
D|makeshiftlrd|10|17|0|0|0|3|600|0|4
S|combatpen|8|9|0|3|600|0|2
S|antibiotics|10|5|20|1.5|600|0|4
S|naltrexone|29|10|20|1.5|600|0|4
S|painkillers|50|15|100|1.5|600|100|2
S|antirad|16|6|20
S|antidepressants|10|3|20|3|600|60|2
S|sleepingpills|4|6|20|3|600|60|2
S|braingrow|4|3
S|mindwipe|15|16
S|mold|6|4
S|mercury|400|500|100
S|bleach|200|220|100
S|reliefcream|0|0
S|woundglue|0|4
T|disinfectant|8|6|1|1
S|soap|0|0
S|clottingmush|12|3
S|water|0|-1|100
S|carbonatedwater|0|0|100
S|sportsdrink|0|3|100
S|milk|3|2|100
S|powderedmilk|3|2|100
S|applejuice|0|0|100
S|orangejuice|-1|-1|100
S|lemonade|-1|0|100
S|icetea|1|3|100
S|producejuice|1|1|100
S|refinedjuice|2|1|100
S|soup|5|6|100
S|cereal|2|1
S|ketchup|1|15|100
S|coffee|20|1|100
S|soda|2|1|100
S|energydrink|25|2|100
S|alcohol|30|3|100
S|groundwater|4|5|100
S|dirtywater|10|12|100
S|urine|12|6|100
S|lumalgae|60|50|100
S|redsludge|200|200|100
S|oil|300|300|100
S|sap|5|5|100
S|fat|8|2.5|100
S|oliveoil|4|1.5|100
S|icecream|1.5|1.5|100
S|yogurt|1.5|1.5|100
S|hotsauce|2.5|1.5|100
S|chocolatemilk|40|7|100
S|dogfood|0|0
S|bread|0|0
S|banana|0|0
S|burger|2|2
S|pancake|1|0
S|pizzaslice|1|0
S|bucketofchicken|3|0
S|popcorn|1|0
S|steak|2|0
S|pemmican|0|0
S|chips|2|0
S|hardcandy|1|1
S|paprikash|1|0
S|nondescriptcan|25|25
S|nutrientbar|1|0
S|foliagemeal|2|2
S|cookies|2|1
S|candybar|3|1
S|chocolatebar|20|2
S|cake|3|2
S|animalflesh|5|1
S|fleshchunk|4|1
S|experimentflesh|17|2
S|internalorgans|26|12
S|blobflesh|6|2
S|cactusflesh|2|1
S|musharm|0|0
S|geofruit|1|1
S|frigiantfruit|5|0
S|popfruit|5|0
S|stonefruitclosed|0|0
S|stonefruitopen|2|3
S|mushpear|3|1
S|mushtail|2|0
S|aquapple|3|0
S|foliage|21|10
S|dryfoliage|21|10
S|exposedcore|-5|-5
S|bunchunk|20|20
S|rosepod|0|0
S|helluce|-5|0
S|browncap|8.5|8.5
S|venomgland|23|13
S|alyonka|14|0.5
S|cookednoodles|1|1
S|crackers|0.5|1
S|croutons|1|0.5
S|iskra|2.5|2
S|mre|3|2
S|noodles|2|2.5
S|peas|-0.5|-0.5
S|slickers|23|4
S|sugar|1.2|3.5
S|tarker|1.5|3
S|etg_c|27|22|0|2|1260
S|zagustin|4|14|0|1.5|900
S|cu_morphine|50|34
S|sj12|6|15|0|2|1200
S|mule|24|10|0|1.5|2760
S|propital|26|12|0|2.5|1200
S|sj6|30|24|0|3|1800
S|sj1|18|22|0|1.5|900
S|pnb|10|8
S|obdolbos|15|15
S|sj9|12|17|0|2|2100
S|blueblood|12|14|0|2|320
S|xtg12|-5|2
S|mildronate|18|6|0|2|2100
S|2a2btg|5|14|0|2|1500
S|r1e|22|10|0|4|1380
S|trimadol|12|8|0|2|880
S|p22|6|5|0|2|900
S|3btg|6|5
S|adrenaline|0|3
S|ai2|4|1.5|100
S|goldenstar|2|1
S|vaseline|0|0
S|h2o2|0|0
S|grizzlykit|0|0
S|afak|0|0
S|ifak|0|0
S|salewa|0|0
S|multitool|0|0
S|cms|0|0
S|alusplint|0|0
S|tigzresq|0|0
S|ibuprofen|55|18
S|libatine|20|6|0|2|600
S|multivitamin|1|1
S|hepatic_support|0|0
S|renal_support|0|0
S|hepatic_surgery|0|0
S|renal_surgery|0|0
S|injectorbox|0|0
S|aquapeps|0|0
";

    /// <summary>
    /// Dune 物种（body.charType == 2）的负担覆盖表：只写与主表不同的物品，未列出的沿用主表。
    /// 依据：Dune 对植物/生食（foodType 2）会直接呕吐，主食是肉（foodType 1），代谢更快且不能生病。
    /// 因此加工食品/糖更伤肝，肉类负担更低，生食反而更重。
    /// </summary>
    private const string DuneTable = @"
S|cake|5.9|2.6
S|pancake|2.3|1
S|popcorn|3.3|0
S|cookies|2.6|1.3
S|chips|2.6|0
S|cereal|2.6|1.3
S|hardcandy|1.3|1.3
S|candybar|3.9|1.3
S|chocolatebar|3|1.6
S|nutrientbar|1.3|0
S|alyonka|2.2|0.6
S|slickers|5.9|5.2
S|sugar|1.6|6.6
S|crackers|0.6|1.3
S|croutons|1.3|0.6
S|noodles|2.6|3.2
S|venomgland|6.1|5.1
S|burger|1.4|1.4
S|pizzaslice|0.7|0
S|bucketofchicken|2.1|0
S|steak|1.4|0
S|fleshchunk|2.8|0.7
S|paprikash|0.7|0
S|experimentflesh|1.1|1.4
S|animalflesh|1.5|0.7
S|internalorgans|2.2|5.4
S|blobflesh|1.2|1.4
S|mre|2.1|1.4
S|iskra|1.8|1.4
S|cookednoodles|0.7|0.7
S|tarker|1|2.1
S|geofruit|1.4|1.4
S|frigiantfruit|7|0
S|popfruit|7|0
S|stonefruitopen|2.8|4.2
S|foliagemeal|2.8|2.8
S|foliage|29.4|14
S|dryfoliage|29.4|14
S|cactusflesh|2.8|1.4
S|mushpear|4.2|1.4
";

    private static Dictionary<string, OrganBurdenRule> Build() => BuildFrom(Table);

    private static Dictionary<string, OrganBurdenRule> BuildFrom(string source)
    {
        var rules = new Dictionary<string, OrganBurdenRule>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in source.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var p = line.Split('|');
            if (p.Length < 4) continue;

            string type = p[0];
            string id = p[1];
            try
            {
                float F(int index, float fallback = 0f)
                    => index < p.Length && float.TryParse(p[index], NumberStyles.Float,
                        CultureInfo.InvariantCulture, out var v) ? v : fallback;
                int I(int index, int fallback = 2)
                    => index < p.Length && int.TryParse(p[index], NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out var v) ? v : fallback;

                switch (type)
                {
                    case "D":
                        // injL|injK|oralL|oralK|unit|mult|window|minDose|minRepeats
                        rules[id] = new OrganBurdenRule('D',
                            F(4), F(5), F(2), F(3), F(2), F(3),
                            F(6), F(7, 1f), F(8), F(9), I(10));
                        break;
                    case "T":
                        // oralL|oralK|topicalL|topicalK|unit|mult|window|minDose|minRepeats
                        rules[id] = new OrganBurdenRule('T',
                            F(2), F(3), F(4), F(5), F(4), F(5),
                            F(6), F(7, 1f), F(8), F(9), I(10));
                        break;
                    default:
                        // liver|kidney|unit|mult|window|minDose|minRepeats
                        rules[id] = new OrganBurdenRule('S',
                            F(2), F(3), F(2), F(3), F(2), F(3),
                            F(4), F(5, 1f), F(6), F(7), I(8));
                        break;
                }
            }
            catch (System.Exception ex)
            {
                // 单行解析失败不影响其它规则，但必须留痕便于排查规则表。
                Plugin.Log.LogDebug($"[OrganBurdenRules] skipped malformed rule line: {ex.Message}");
            }
        }

        return rules;
    }

    /// <summary>把液体/物品 id 解析为规则键。找到返回 true。</summary>
    internal static bool TryResolve(string id, out string key, out OrganBurdenRule rule)
    {
        key = string.Empty;
        rule = default;
        if (string.IsNullOrEmpty(id)) return false;
        if (Rules.TryGetValue(id, out rule))
        {
            key = id;
            return true;
        }
        if (Aliases.TryGetValue(id, out var alias) && Rules.TryGetValue(alias, out rule))
        {
            key = alias;
            return true;
        }
        return false;
    }

    /// <summary>统一结算入口。amountMl 只对 UnitMl &gt; 0 的液体规则生效，也可用于 minDose 判定。</summary>
    internal static void Apply(Body body, string id, OrganRoute route, float amountMl = 0f)
    {
        if (body == null) return;
        if (!TryResolve(id, out var key, out _)) return;

        // 多人：负担只在主机结算，但吃喝/用药是客户端本地执行的，
        // 把这份剂量转发给主机，否则客户端的器官负担永远是 0。
        if (!Core.MedicalExecution.IsAuthority)
        {
            OrganDoseSync.RequestClientDose(body, key, route, amountMl);
            return;
        }

        ApplyResolved(body, key, route, amountMl);
    }

    /// <summary>主机侧结算（多人剂量转发走这里，跳过 authority 判断）。</summary>
    internal static void ApplyAuthoritative(Body body, string id, OrganRoute route, float amountMl)
    {
        if (body == null) return;
        if (!TryResolve(id, out var key, out _)) return;
        ApplyResolved(body, key, route, amountMl);
    }

    private static void ApplyResolved(Body body, string key, OrganRoute route, float amountMl)
    {
        if (!TryResolve(key, out _, out var rule)) return;
        if (body.charType == DuneCharType && DuneRules.TryGetValue(key, out var duneRule)) rule = duneRule;

        float amount = amountMl > 0f ? amountMl : 1f;
        float scale = rule.UnitMl > 0f ? amount / rule.UnitMl : 1f;
        float liver = rule.LiverOf(route) * scale;
        float kidney = rule.KidneyOf(route) * scale;
        if (liver == 0f && kidney == 0f) return;

        // 诊断（排查器官负担静默堆积）：记录每次结算的来源与增量。
        // 之前只在完整度每秒下跌 > 0.5 时打日志，而负担 0→155 的过程（Moderate 0.1/s、
        // Severe 0.2/s）完全低于该阈值，导致「刚开局正常、后来突然归零」无法定位来源。
        // 这条日志直接给出是哪个 id、哪条给药途径、加了多少负担。
        var before = OrganFunctionState.Read(body);
        float liverBefore = before?.LiverLoad ?? 0f;
        float kidneyBefore = before?.KidneyLoad ?? 0f;

        OrganFunctionState.Get(body).Dose(key, liver, kidney, rule.Multiplier, rule.Window,
            rule.MinDose, rule.MinRepeats, amount);

        var after = OrganFunctionState.Read(body);
        if (after == null) return;
        Plugin.Log.LogInfo($"[OrganBurden] body={body.name} id={key} route={route} " +
                           $"ml={amount:0.##} scale={scale:0.###} mult={rule.Multiplier:0.##} " +
                           $"liver +{liver:0.##} kidney +{kidney:0.##} | " +
                           $"load L {liverBefore:0.##}→{after.LiverLoad:0.##} " +
                           $"K {kidneyBefore:0.##}→{after.KidneyLoad:0.##} " +
                           $"integrity L={after.LiverIntegrity:0.##} K={after.KidneyIntegrity:0.##}");
    }

    /// <summary>
    /// 把器官负担写进物品详细信息末尾：S 类型一行，D/T 类型按给药途径分行。
    /// 幂等：同一份描述不会重复追加。
    /// </summary>
    internal static void Describe(string id, ItemInfo info)
    {
        if (info == null) return;
        // 先移除上一次写入的负担段：热重载 / 语言切换后可按当前语言重写。
        string desc = StripBlock(info.description ?? string.Empty);
        if (!TryResolve(id, out _, out var rule)) return;

        string block = BuildBlock(rule);
        if (block.Length == 0) return;
        if (DuneRules.TryGetValue(id, out var dune))
            block = block.Replace("</color>",
                I18n.TrFmt("organ.load.dune", FormatAmount(dune.LiverOral), FormatAmount(dune.KidneyOral)) + "</color>");
        // 无法识别的旧块（例如自定义颜色标记被改过）不重复追加。
        if (desc.Contains("器官负担") || desc.Contains("Organ load")) return;
        info.description = desc + block;
    }

    private static string StripBlock(string description)
    {
        const string marker = "\n\n<color=#ffcc00>";
        int index = description.LastIndexOf(marker, StringComparison.Ordinal);
        if (index < 0) return description;
        string tail = description.Substring(index);
        if (!tail.Contains("器官负担") && !tail.Contains("Organ load")) return description;
        return description.Substring(0, index);
    }

    /// <summary>给 Item.GlobalItems 里的所有物品补一次器官负担描述（原版 + 自定义）。</summary>
    internal static void DescribeAll()
    {
        var items = Item.GlobalItems;
        if (items == null) return;
        foreach (var pair in items)
        {
            if (pair.Value == null) continue;
            Describe(pair.Key, pair.Value);
        }
    }

    private static string BuildBlock(OrganBurdenRule rule)
    {
        string amount = rule.UnitMl > 0f
            ? I18n.TrFmt("organ.load.perMl", FormatAmount(rule.UnitMl))
            : I18n.Tr("organ.load.perUse");

        string title = I18n.Tr("organ.load.title");
        var text = new StringBuilder(title);
        switch (rule.Kind)
        {
            case 'D':
                AppendRoute(text, "organ.load.injection", rule.LiverInjection, rule.KidneyInjection);
                AppendRoute(text, "organ.load.oral", rule.LiverOral, rule.KidneyOral);
                break;
            case 'T':
                AppendRoute(text, "organ.load.oral", rule.LiverOral, rule.KidneyOral);
                AppendRoute(text, "organ.load.limb", rule.LiverLimb, rule.KidneyLimb);
                break;
            default:
                AppendRoute(text, "organ.load.plain", rule.LiverOral, rule.KidneyOral);
                break;
        }

        // 所有途径都是 0/0 的物品不写描述。
        if (text.Length == title.Length) return string.Empty;
        text.Append(I18n.TrFmt("organ.load.note", amount));
        AppendRepeat(text, rule);
        text.Append("</color>");
        return text.ToString();
    }

    /// <summary>把该物品的重复使用代价写清楚：窗口、累计剂量门槛、起算次数、倍率。</summary>
    private static void AppendRepeat(StringBuilder text, OrganBurdenRule rule)
    {
        if (rule.Multiplier <= 1f || rule.Window <= 0f) return;

        string window = FormatAmount(rule.Window);
        string mult = FormatAmount(rule.Multiplier);
        int repeats = Mathf.Max(2, rule.MinRepeats);
        string count = repeats.ToString(CultureInfo.InvariantCulture);
        bool doseLimited = rule.MinDose > 0f;
        bool countLimited = repeats > 2;

        if (doseLimited)
        {
            string minDose = FormatAmount(rule.MinDose);
            text.Append(countLimited
                ? I18n.TrFmt("organ.load.repeatDoseCount", window, minDose, count, mult)
                : I18n.TrFmt("organ.load.repeatDose", window, minDose, mult));
        }
        else
        {
            text.Append(countLimited
                ? I18n.TrFmt("organ.load.repeatCount", window, count, mult)
                : I18n.TrFmt("organ.load.repeat", window, mult));
        }
    }

    private static void AppendRoute(StringBuilder text, string key, float liver, float kidney)
    {
        if (Mathf.Approximately(liver, 0f) && Mathf.Approximately(kidney, 0f)) return;
        text.Append(I18n.TrFmt(key, Signed(liver), Signed(kidney)));
    }

    private static string FormatAmount(float value)
        => value.ToString("0.#", CultureInfo.InvariantCulture);

    private static string Signed(float value)
    {
        if (Mathf.Approximately(value, 0f)) return "0";
        string text = Mathf.Abs(value).ToString("0.#", CultureInfo.InvariantCulture);
        return value > 0f ? "+" + text : "-" + text;
    }
}
