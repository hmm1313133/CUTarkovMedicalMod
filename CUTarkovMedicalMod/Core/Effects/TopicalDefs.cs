using System;
using System.Collections.Generic;

namespace CUTarkovMedicalMod.Core.Effects;

// 液体药品与外用药的数据定义（纯数据）。数值逐项照搬 v0.5 的 *ItemSystem.cs（以代码为准），
// 测试里写死旧值核对。持续效果（布洛芬、利巴汀、金星药膏、复合维生素）在 SupportEffects.cs。

/// <summary>物品怎样消耗液体。</summary>
public enum LiquidUseMode
{
    /// <summary>整体用：WaterContainerItem.Drink(body, Ml, "drink")。</summary>
    Drink,
    /// <summary>肢体用：WaterContainerItem.ApplyToLimb(limb, Ml)。</summary>
    ApplyToLimb,
    /// <summary>肢体用：开注射器小游戏，回调 Inject(limb, 深度 × dt × Capacity)。</summary>
    SyringeMinigame,
}

/// <summary>一种自定义液体与装它的物品。</summary>
public sealed class LiquidDef
{
    public string LiquidId = "";
    public string ItemId = "";
    public string Name = "";
    public Rgba Color;
    public float ValuePerLiter;
    public bool Injectable;
    public float InjectionSickness;
    public bool HealthUsable;

    public LiquidUseMode Mode;
    /// <summary>每次使用消耗的毫升数（注射器小游戏不用）。</summary>
    public float Ml;
    /// <summary>容器容量（与物品表的 Capacity 一致；注射器小游戏按它把深度换算成毫升）。</summary>
    public float Capacity;
    /// <summary>施救者本机的音效（Framework/Assets 下 wav，不含扩展名）；空字符串不播放。</summary>
    public string Sound = "";
    /// <summary>
    /// 液体回调触发的持续效果 id（EffectCatalog）；为空表示由命名钩子处理（AI-2、凡士林）。
    /// </summary>
    public string EffectId = "";
}

/// <summary>AI-2 每 10ml 的效果（v0.5 onHealthUse：p = ml × 0.1，按 p 线性缩放）。</summary>
public static class Ai2Dose
{
    public const float PerMl = 0.1f;
    public const float RadiationReduce = 3.3f;
    public const float Opiate = 0.2f;
    public const float InternalBleedReduce = 2f;
    public const float Sickness = 3f;
    public const float ImmunityReduce = 10f;
    /// <summary>每次回调登记一条独立的免疫减幅，各自 300 秒后过期（v0.5 ImmunityReductionManager.AddReduction）。</summary>
    public const float ImmunityReduceSeconds = 300f;
    public const float FoodWaterCost = 1f;
    public static readonly Rgba MilkyWhite = new(0.95f, 0.92f, 0.85f);
}

/// <summary>凡士林每次涂抹（v0.5 onHealthUse，与毫升数无关）。</summary>
public static class VaselineDose
{
    public const float DirtReduce = 2f;
    public const float SkinHeal = 10f;
    /// <summary>涂在手臂（Limb.isArm）上时爪子 +10，上限 100。</summary>
    public const float ClawHealOnArm = 10f;
}

/// <summary>双氧水（v0.5 H2O2ItemSystem：5 次用完，耐久为 0 时不生效）。</summary>
public static class H2O2Dose
{
    public const float DisinfectSeconds = 480f;
    /// <summary>疼痛 += Lerp(PainAtNoSkin, PainAtFullSkin, Clamp01(skinHealth / 100))，上限 100。</summary>
    public const float PainAtNoSkin = 90f;
    public const float PainAtFullSkin = 1f;
    public const float ConditionCost = 1f / 5f;
    /// <summary>扣耐久后残余低于此值归零，保证 destroyAtZeroCondition 触发。</summary>
    public const float ConditionSnapBelow = 0.001f;
}

/// <summary>注射器收纳盒（v0.5 InjectorBoxItemSystem）。</summary>
public static class InjectorBoxDef
{
    public const string ItemId = "injectorbox";
    public const float ContainerMaxWeight = 1.05f;
    public const float ContainerMaxWeightPerItem = 0.1f;

    /// <summary>可以放进收纳盒的物品（v0.5 ModStimIds，21 种针剂，不含 AI-2）。</summary>
    public static readonly string[] AllowedItems =
    {
        "etg_c", "mule", "sj1", "sj6", "sj9", "sj12", "propital", "pnb",
        "obdolbos", "obdolbos2", "blueblood", "xtg12", "mildronate",
        "2a2btg", "zagustin", "r1e", "cu_morphine", "trimadol", "p22", "3btg", "adrenaline",
    };
}

public static class TopicalDefs
{
    public static readonly Rgba White = new(1f, 1f, 1f);

    public static readonly IReadOnlyList<LiquidDef> Liquids = new List<LiquidDef>
    {
        new()
        {
            LiquidId = "ibuprofen_liquid", ItemId = "ibuprofen", Name = "Ibuprofen",
            Color = ItemUseDefs.SilverGray, ValuePerLiter = 80f, HealthUsable = false,
            Mode = LiquidUseMode.Drink, Ml = 2f, Capacity = 10f, Sound = "bottle", EffectId = "ibuprofen",
        },
        new()
        {
            LiquidId = "libatine_liquid", ItemId = "libatine", Name = "Libatine",
            Color = ItemUseDefs.SilverGray, ValuePerLiter = 70f, HealthUsable = false,
            Mode = LiquidUseMode.Drink, Ml = 2f, Capacity = 2f, Sound = "bottle", EffectId = "libatine",
        },
        new()
        {
            LiquidId = "goldenstar_liquid", ItemId = "goldenstar", Name = "Golden Star",
            Color = White, ValuePerLiter = 80f, HealthUsable = true,
            Mode = LiquidUseMode.ApplyToLimb, Ml = 2f, Capacity = 10f, Sound = "vg", EffectId = "goldenstar",
        },
        new()
        {
            LiquidId = "vaseline_liquid", ItemId = "vaseline", Name = "Vaseline",
            Color = White, ValuePerLiter = 100f, HealthUsable = true,
            Mode = LiquidUseMode.ApplyToLimb, Ml = 2f, Capacity = 10f, Sound = "vg",
        },
        new()
        {
            LiquidId = "ai2_liquid", ItemId = "ai2", Name = "AI-2",
            Color = Ai2Dose.MilkyWhite, ValuePerLiter = 70f, Injectable = true, HealthUsable = false,
            Mode = LiquidUseMode.SyringeMinigame, Capacity = 100f,
        },
    };

    public static LiquidDef? ByItem(string itemId)
    {
        foreach (var l in Liquids)
            if (string.Equals(l.ItemId, itemId, StringComparison.OrdinalIgnoreCase)) return l;
        return null;
    }

    public static LiquidDef? ByLiquid(string liquidId)
    {
        foreach (var l in Liquids)
            if (string.Equals(l.LiquidId, liquidId, StringComparison.OrdinalIgnoreCase)) return l;
        return null;
    }
}
