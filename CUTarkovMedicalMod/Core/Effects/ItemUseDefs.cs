using System;
using System.Collections.Generic;

namespace CUTarkovMedicalMod.Core.Effects;

// 非持续型物品（急救包、夹板、手术工具）的数据定义。纯数据，主项目与测试项目编译同一份源码，
// 数值逐项照搬 v0.5 的 *ItemSystem.cs 常量（以代码为准，不信注释），测试里写死旧值核对。

/// <summary>颜色（0–1 浮点），避免定义层引用 UnityEngine。</summary>
public readonly struct Rgba
{
    public readonly float R, G, B, A;
    public Rgba(float r, float g, float b, float a = 1f) { R = r; G = g; B = b; A = a; }
}

/// <summary>
/// 绷带小游戏型急救包。原版 BandageMinigame 每转 20° 回调一次 OnUse(1/18)，
/// v0.5 的回调先算 perf = normalAngle / Divisor，再按下面的系数改肢体与物品。系数为 0 表示不改该字段。
/// </summary>
public sealed class BandageKitDef
{
    public string ItemId = "";
    /// <summary>perf = normalAngle / Divisor；物品耐久每次扣 perf，所以 Divisor 圈耗尽。</summary>
    public float Divisor;

    /// <summary>bandageSlowAmount += perf × BleedSlow。</summary>
    public float BleedSlow;
    /// <summary>skinHealAmount += perf × SkinHeal（缓慢恢复）。</summary>
    public float SkinHeal;
    /// <summary>skinHealth = Min(100, skinHealth + perf × SkinDirect)（立即恢复，Grizzly）。</summary>
    public float SkinDirect;
    /// <summary>muscleHealth += perf × Muscle（不钳制，与 v0.5 一致）。</summary>
    public float Muscle;
    /// <summary>boneHealTimer = Max(0, boneHealTimer − perf × Bone)。</summary>
    public float Bone;
    /// <summary>dislocationTimer = Max(0, dislocationTimer − perf × Dislocation)。</summary>
    public float Dislocation;
    /// <summary>disinfectionTime += perf × DisinfectPerPerf。</summary>
    public float DisinfectPerPerf;
    /// <summary>disinfectionTime += normalAngle × DisinfectPerAngle（Grizzly 按整圈计）。</summary>
    public float DisinfectPerAngle;
    /// <summary>bleedAmount = Max(0, bleedAmount − perf × BleedReduce)。</summary>
    public float BleedReduce;
    /// <summary>Painkillers.opiateAmount += perf × Opiate（组件不存在则创建）。</summary>
    public float Opiate;

    public Rgba Color;

    /// <summary>
    /// 保温模式（Salewa）：开始时目标是胸部（isVital &amp;&amp; !isHead）且体温低于 ColdBelow 才启用；
    /// 启用后每次回调 temperature = Min(TempCap, before + normalAngle × TempPerAngle)，且不低于 before。
    /// ColdBelow 为 NaN 表示没有保温模式。
    /// </summary>
    public float ColdBelow = float.NaN;
    public float TempPerAngle;
    public float TempCap;
    public Rgba ThermalColor;

    public bool HasThermalMode => !float.IsNaN(ColdBelow);
}

/// <summary>
/// 夹板。v0.5：头部 / 躯干 / 已有夹板的肢体不能用；挂一个原版 SplintLimb（item 为不归还标记），
/// 每次使用扣 ConditionCost 耐久，耗尽时销毁物品。
/// </summary>
public sealed class SplintDef
{
    public string ItemId = "";
    /// <summary>SplintLimb.conditionLossMinute = 1 / DurationMinutes。</summary>
    public float DurationMinutes;
    public float ConditionCost;
    /// <summary>挂在肢体上的贴图文件（Framework/Assets 下）。</summary>
    public string LimbSprite = "Asplint.png";
    /// <summary>贴图 PPU（v0.5 Asplint 用 8）。</summary>
    public float LimbSpritePpu = 8f;
}

public static class ItemUseDefs
{
    /// <summary>夹板不归还标记：取下时不生成物品（v0.5 AluSplint / Tigzresq 共用）。</summary>
    public const string NoReturnSplintMarker = "alusplint_noreturn";

    /// <summary>不归还夹板每帧额外的骨折恢复倍率（v0.5 SplintUpdatePatch：boneHealSpeed × dt × 0.5）。</summary>
    public const float NoReturnSplintExtraBoneHeal = 0.5f;

    public static readonly Rgba SilverGray = new(0.75f, 0.75f, 0.78f);

    public static readonly IReadOnlyList<BandageKitDef> BandageKits = new List<BandageKitDef>
    {
        new()
        {
            ItemId = "grizzlykit", Divisor = 50f,
            Bone = 400f, Dislocation = 300f, DisinfectPerAngle = 10f, SkinDirect = 330f, Muscle = 300f,
            BleedReduce = 15f, BleedSlow = 490f,
            Color = new Rgba(1f, 0.84f, 0f),
        },
        new()
        {
            ItemId = "ifak", Divisor = 20f,
            Bone = 20f, Dislocation = 20f, SkinHeal = 40f, BleedSlow = 80f, DisinfectPerPerf = 800f, Opiate = 20f,
            Color = SilverGray,
        },
        new()
        {
            ItemId = "afak", Divisor = 30f,
            Bone = 39f, Dislocation = 39f, SkinHeal = 60f, BleedSlow = 126f, DisinfectPerPerf = 1800f, Opiate = 45f,
            Color = SilverGray,
        },
        new()
        {
            ItemId = "salewa", Divisor = 40f,
            Bone = 52f, Dislocation = 52f, SkinHeal = 80f, BleedSlow = 150f, DisinfectPerPerf = 1200f,
            Color = SilverGray,
            ColdBelow = 30f, TempPerAngle = 0.5f, TempCap = 36f, ThermalColor = new Rgba(0.76f, 0.69f, 0.57f),
        },
    };

    public static readonly IReadOnlyList<SplintDef> Splints = new List<SplintDef>
    {
        new() { ItemId = "alusplint", DurationMinutes = 5f, ConditionCost = 0.25f },
        new() { ItemId = "tigzresq", DurationMinutes = 6f, ConditionCost = 1f / 6f },
    };

    /// <summary>打开手术菜单的工具：物品 id → (是否 CMS, 日志标签, 断肢提示 key)。</summary>
    public static readonly IReadOnlyDictionary<string, (bool isCms, string tag, string dismemberedKey)> SurgeryTools =
        new Dictionary<string, (bool, string, string)>(StringComparer.OrdinalIgnoreCase)
        {
            ["cms"] = (true, "CMS", "cms.alert.dismembered"),
            ["multitool"] = (false, "MultiTool", "multitool.alert.dismembered"),
        };

    public static BandageKitDef? FindBandageKit(string itemId)
    {
        foreach (var k in BandageKits)
            if (string.Equals(k.ItemId, itemId, StringComparison.OrdinalIgnoreCase)) return k;
        return null;
    }

    public static SplintDef? FindSplint(string itemId)
    {
        foreach (var s in Splints)
            if (string.Equals(s.ItemId, itemId, StringComparison.OrdinalIgnoreCase)) return s;
        return null;
    }
}
