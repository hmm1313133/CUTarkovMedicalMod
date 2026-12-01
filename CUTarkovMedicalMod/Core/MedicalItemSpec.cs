using System;
using System.Collections.Generic;
using System.Linq;
using CUCoreLib.Data;
using CUTarkovMedicalMod.Framework;

namespace CUTarkovMedicalMod.Core;

/// <summary>物品基于哪个原版预制体建模。</summary>
public enum MedicalPrefab
{
    /// <summary>注射器/液体容器（syringe / waterbottle）。</summary>
    Syringe,
    /// <summary>急救包/工具/药膏（bruisekit / bandage）。</summary>
    Bruisekit,
    /// <summary>夹板（splint）。</summary>
    Splint,
}

/// <summary>物品的使用入口类型。仅用于生成可用标志与派生视图，不承载玩法。</summary>
public enum MedicalUseKind
{
    /// <summary>点击直接使用（useAction）。</summary>
    Instant,
    /// <summary>饮用（液体回调）。</summary>
    Drink,
    /// <summary>注射（液体回调）。</summary>
    Inject,
    /// <summary>贴肢使用（useLimbAction / 液体回调）。</summary>
    ApplyToLimb,
    /// <summary>启动小游戏（useLimbAction）。</summary>
    Minigame,
    /// <summary>可穿戴容器。</summary>
    Container,
    /// <summary>夹板。</summary>
    Splint,
    /// <summary>不可直接使用（配方/手术阶段消耗）。</summary>
    None,
}

/// <summary>
/// 医疗物品的**唯一**定义。所有其它清单（目录、生成映射、i18n、图标、buff、
/// 效果注册表、条件修复 key）都必须由本表派生，禁止再手写第二份 id 列表。
/// </summary>
public sealed class MedicalItemSpec
{
    public string Id { get; init; } = "";
    public MedicalPrefab Prefab { get; init; }
    public float Capacity { get; init; }
    public string? LiquidId { get; init; }
    public string IconFile { get; init; } = "";
    /// <summary>
    /// 旧版 CUCoreLibMode.AdjustIconToWorldSize 的 worldSizeMultiplier（通过 PPU 除法放大图标）。
    /// v0.5.1 起**不再**写入 CustomItemInfo.SpriteScale：官方 SpriteScale 会直接设置
    /// item.transform.localScale，语义完全不同。仅保留数据以免改动 42 条定义。
    /// </summary>
    public float IconScale { get; init; } = 1f;
    public string[] Tags { get; init; } = Array.Empty<string>();
    public float Weight { get; init; } = 0.1f;
    public int Value { get; init; } = 10;
    public int Recognition { get; init; } = 8;
    public MedicalUseKind Use { get; init; }
    /// <summary>旧框架的 [MedicalEffect] 控制器 id；已迁到 EffectCatalog 的物品为 null。</summary>
    public string? EffectId { get; init; }
    /// <summary>旧框架的物品系统类型；已迁到 EffectCatalog 的物品为 null。</summary>
    public Type? SystemType { get; init; }
    public DropPool Pools { get; init; } = DropPool.None;
    public float SpawnFrequency { get; init; } = 1f;
    public string? RecipeId { get; init; }
    public string? ContainerId { get; init; }
    public bool Wearable { get; init; }
    public bool OrganItem { get; init; }
    /// <summary>战利品分组：stim / medicine / ""（不参与容器掉落）。</summary>
    public string LootGroup => MedicalItems.LootGroupOf(Id);
    /// <summary>容器掉落权重（由 MedicalItems.LootWeight 单一表提供）。</summary>
    public int LootWeight => MedicalItems.LootWeight(Id);

    public string PrefabName => Prefab switch
    {
        MedicalPrefab.Syringe => "syringe",
        MedicalPrefab.Splint => "splint",
        _ => "bruisekit",
    };

    public string TagString => string.Join(",", Tags);
}

/// <summary>单一物品表。新增物品只需在这里加一行。</summary>
public static class MedicalItems
{
    private static readonly List<MedicalItemSpec> _all = new();
    private static readonly Dictionary<string, MedicalItemSpec> _byId =
        new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<MedicalItemSpec> All => _all;
    public static IReadOnlyDictionary<string, MedicalItemSpec> ById => _byId;
    public static IEnumerable<string> Ids => _all.Select(s => s.Id);

    public static bool TryGet(string id, out MedicalItemSpec spec) =>
        _byId.TryGetValue(id ?? "", out spec!);

    public static bool IsMedicalItem(string id) => _byId.ContainsKey(id ?? "");

    /// <summary>
    /// 容器掉落权重表——**唯一**一份权重定义，供 WorldContainerLootSpawner /
    /// MedcrateStimSpawner 的权重数组派生，不再在那些文件里手写第二份 id 清单。
    /// </summary>
    private static readonly Dictionary<string, (string group, int weight)> Loot =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["etg_c"] = ("stim", 3), ["zagustin"] = ("stim", 3), ["cu_morphine"] = ("stim", 9),
            ["sj12"] = ("stim", 7), ["mule"] = ("stim", 5), ["propital"] = ("stim", 6),
            ["sj6"] = ("stim", 7), ["sj1"] = ("stim", 8), ["pnb"] = ("stim", 9),
            ["obdolbos"] = ("stim", 6), ["sj9"] = ("stim", 5), ["blueblood"] = ("stim", 5),
            ["xtg12"] = ("stim", 6), ["mildronate"] = ("stim", 7), ["2a2btg"] = ("stim", 6),
            ["obdolbos2"] = ("stim", 7), ["r1e"] = ("stim", 5), ["trimadol"] = ("stim", 5),
            ["p22"] = ("stim", 5), ["3btg"] = ("stim", 7), ["adrenaline"] = ("stim", 4),
            ["ai2"] = ("medicine", 8), ["goldenstar"] = ("medicine", 10),
            ["vaseline"] = ("medicine", 14), ["libatine"] = ("medicine", 11),
            ["ibuprofen"] = ("medicine", 10), ["grizzlykit"] = ("medicine", 4),
            ["afak"] = ("medicine", 6), ["ifak"] = ("medicine", 10),
            ["salewa"] = ("medicine", 8), ["multitool"] = ("medicine", 2),
            ["cms"] = ("medicine", 4), ["alusplint"] = ("medicine", 6),
            ["tigzresq"] = ("medicine", 4), ["h2o2"] = ("medicine", 8),
            ["multivitamin"] = ("medicine", 10), ["aquapeps"] = ("medicine", 10),
            ["hepatic_support"] = ("medicine", 7), ["renal_support"] = ("medicine", 7),
        };

    public static string LootGroupOf(string id) =>
        Loot.TryGetValue(id ?? "", out var v) ? v.group : "";

    public static int LootWeight(string id) =>
        Loot.TryGetValue(id ?? "", out var v) ? v.weight : 1;

    static MedicalItems()
    {
        // 一次性兴奋剂（21 种）与药品共用 syringe 预制体；capacity=0 由
        // CustomItemInfo.Syringe 表达，不再用 defaultContents 骗 ChooseTemplateId。
        Stim("etg_c",        "etg.png",            typeof(EtgCItemSystem),          effect: "etg_c");
        Stim("zagustin",     "zagustin.png",       typeof(ZagustinItemSystem),      effect: "zagustin");
        Stim("cu_morphine",  "morphine.png",       typeof(MorphineItemSystem),      effect: "cu_morphine");
        Stim("sj12",         "sj12.png",           typeof(SJ12ItemSystem),          effect: "sj12");
        Stim("mule",         "mule.png",           typeof(MuleItemSystem),          effect: "mule");
        Stim("propital",     "propital.png",       typeof(PropitalItemSystem),      effect: "propital");
        Stim("sj6",          "sj6.png",            null);   // v0.6：Core/Effects/Sj6Effect.cs
        Stim("sj1",          "sj1.png",            typeof(Sj1ItemSystem),           effect: "sj1");
        Stim("pnb",          "pnb.png",            typeof(PnbItemSystem),           effect: "pnb");
        Stim("obdolbos",     "obdolbos.png",       typeof(ObdolbosItemSystem),      effect: "obdolbos");
        Stim("sj9",          "sj9.png",            typeof(Sj9ItemSystem),           effect: "sj9");
        Stim("blueblood",    "blueblood.png",      typeof(BluebloodItemSystem),     effect: "blueblood");
        Stim("xtg12",        "xtg12.png",          typeof(Xtg12ItemSystem),         effect: "xtg12");
        Stim("mildronate",   "Mildronate.png",     typeof(MildronateItemSystem),    effect: "mildronate");
        Stim("2a2btg",       "2a2btg.png",         typeof(TwoATwoBTGItemSystem),    effect: "2a2btg");
        Stim("obdolbos2",    "obd2.png",           typeof(Obdolbos2ItemSystem),     effect: "obdolbos2");
        Stim("r1e",          "r1e.png",            typeof(R1EItemSystem),           effect: "r1e");
        Stim("trimadol",     "trimadol.png",       typeof(TrimadolItemSystem),      effect: "trimadol");
        Stim("p22",          "p22.png",            typeof(P22ItemSystem),           effect: "p22");
        Stim("3btg",         "3-(b-TG).png",       typeof(ThreeBTGItemSystem),      effect: "3btg");
        Stim("adrenaline",   "adrenaline.png",     typeof(AdrenalineItemSystem));

        // 多剂量注射器 / 液体药品：由 LiquidRegistry 官方回调表达。
        Liquid("ai2",         "ai2.png",           typeof(AI2ItemSystem),        AI2ItemSystem.LiquidId,        100f, 7);
        Liquid("goldenstar",  "goldenstar.png",    typeof(GoldenStarItemSystem), GoldenStarItemSystem.LiquidId, 10f, 8, effect: "goldenstar");
        Liquid("vaseline",    "vaseline.png",      typeof(VaselineItemSystem),   VaselineItemSystem.LiquidId,   10f, 10);
        Liquid("ibuprofen",   "ibuprofen.png",     typeof(IbuprofenItemSystem),  IbuprofenItemSystem.LiquidId,  10f, 8, effect: "ibuprofen");
        Liquid("libatine",    "libatine.png",      typeof(LibatineItemSystem),   LibatineItemSystem.LiquidId,    2f, 7, effect: "libatine");

        // 绷带 / 急救包 / 手术工具 / 药品（bruisekit 系）。
        Kit("grizzlykit",  "grizzlykit_icon.png", typeof(GrizzlyKitItemSystem), 3.25f, MedicalUseKind.Minigame, 5, 20);
        Kit("afak",        "afak_icon.png",       typeof(AfakKitItemSystem),    2.5f,  MedicalUseKind.Minigame, 5, 18);
        Kit("ifak",        "ifak_icon.png",       typeof(IfakKitItemSystem),    2.5f,  MedicalUseKind.Minigame, 5, 16);
        Kit("salewa",      "salewa_icon.png",     typeof(SalewaKitItemSystem),  1.25f, MedicalUseKind.Minigame, 5, 14);
        Kit("cms",         "cms.png",             typeof(CmsKitItemSystem),     2.5f,  MedicalUseKind.Minigame, 6, 30);
        Kit("multitool",   "multitool.png",       typeof(MultiToolItemSystem),  3.5f,  MedicalUseKind.Minigame, 6, 40);
        Kit("h2o2",        "h2o2.png",            typeof(H2O2ItemSystem),       1.04f, MedicalUseKind.ApplyToLimb, 8, 8);
        Kit("multivitamin","multivitamin.png",    typeof(MultivitaminItemSystem),1f,   MedicalUseKind.Instant, 8, 10);
        Kit("aquapeps",    "aquapeps.png",        typeof(AquapepsItemSystem),   2.5f,  MedicalUseKind.None, 4, 8, recipe: "aquapeps_water");
        Kit("injectorbox", "injectorbox.png",     typeof(InjectorBoxItemSystem),1f,   MedicalUseKind.Container, 10, 24, recipe: "injectorbox");

        // 夹板。
        Splint("alusplint", "AluSplint.png", typeof(AluSplintItemSystem), 4, 10);
        Splint("tigzresq",  "Tigzresq.png",  typeof(TigzresqItemSystem),  5, 14);

        // 器官支持/手术物品（由 OrganSupportItems 走官方 ItemRegistry 注册）。
        Organ("hepatic_support", false);
        Organ("renal_support",  false);
        Organ("hepatic_surgery", true);
        Organ("renal_surgery",  true);
    }

    private static void Add(MedicalItemSpec spec)
    {
        if (string.IsNullOrWhiteSpace(spec.Id))
            throw new InvalidOperationException("MedicalItemSpec.Id must not be empty.");
        if (_byId.ContainsKey(spec.Id))
            throw new InvalidOperationException($"Duplicate medical item id '{spec.Id}'.");
        _all.Add(spec);
        _byId[spec.Id] = spec;
    }

    private static MedicalItemSpec Stim(string id, string icon, Type? type, string? effect = null) => New(
        id, MedicalPrefab.Syringe, 0f, null, icon, 2.5f, type, MedicalUseKind.Instant,
        effect, tags: Tags("drug,medicine,medical,stim,combine,craft"),
        value: 16, recognition: 13, pools: DropPool.MedicalCrate | DropPool.DropCapsule | DropPool.CapsuleContainer,
        spawn: 0.35f);

    private static MedicalItemSpec Liquid(string id, string icon, Type type, string liquidId,
        float capacity, int recognition, string? effect = null, MedicalPrefab prefab = MedicalPrefab.Bruisekit) => New(
        id, prefab, capacity, liquidId, icon, 2.5f, type,
        prefab == MedicalPrefab.Syringe ? MedicalUseKind.Inject : MedicalUseKind.Drink,
        effect, tags: Tags("drug,medicine,medical,combine,craft"),
        value: 12, recognition: recognition, pools: DropPool.MedicalCrate | DropPool.FoodCrate,
        spawn: 0.5f);

    private static MedicalItemSpec Kit(string id, string icon, Type type, float iconScale,
        MedicalUseKind use, int recognition, int value, string? effect = null, string? recipe = null) => New(
        id, MedicalPrefab.Bruisekit, 0f, null, icon, iconScale, type, use,
        effect, tags: Tags(use == MedicalUseKind.Minigame
            ? "medicine,medical,surgery,combine,craft"
            : "drug,medicine,medical,combine,craft"),
        value: value, recognition: recognition,
        pools: DropPool.MedicalCrate | DropPool.ContainerCrate | DropPool.Corpse,
        spawn: 0.6f, recipe: recipe,
        wearable: use == MedicalUseKind.Container,
        containerId: use == MedicalUseKind.Container ? id : null);

    private static MedicalItemSpec Splint(string id, string icon, Type type, int recognition, int value) => New(
        id, MedicalPrefab.Splint, 0f, null, icon, 2.5f, type, MedicalUseKind.Splint,
        null, tags: Tags("medicine,medical,splint,combine,craft"),
        value: value, recognition: recognition, pools: DropPool.MedicalCrate, spawn: 0.4f);

    private static void Organ(string id, bool surgery)
    {
        Add(new MedicalItemSpec
        {
            Id = id,
            Prefab = MedicalPrefab.Bruisekit,
            IconFile = "",
            Tags = Tags(surgery ? "drug,medicine,medical,surgery" : "drug,medicine,medical"),
            Weight = surgery ? 0.35f : 0.1f,
            Value = surgery ? 120 : 18,
            Recognition = surgery ? 12 : 8,
            Use = surgery ? MedicalUseKind.None : MedicalUseKind.Instant,
            OrganItem = true,
        });
    }

    private static MedicalItemSpec New(string id, MedicalPrefab prefab, float capacity,
        string? liquidId, string icon, float iconScale, Type? type, MedicalUseKind use,
        string? effect, string[] tags, int value, int recognition, DropPool pools,
        float spawn, string? recipe = null, bool wearable = false, string? containerId = null)
    {
        var spec = new MedicalItemSpec
        {
            Id = id,
            Prefab = prefab,
            Capacity = capacity,
            LiquidId = liquidId,
            IconFile = icon,
            IconScale = iconScale,
            Tags = tags,
            Use = use,
            EffectId = effect,
            SystemType = type,
            Pools = pools,
            SpawnFrequency = spawn,
            RecipeId = recipe,
            Wearable = wearable,
            ContainerId = containerId,
        };
        Add(spec);
        return spec;
    }

    private static string[] Tags(string csv) => csv.Split(',');
}
