using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 止血缝合的规划：把「失血速率（升/分钟）」换算成「要缝几针、每针能止住多少」，
/// 并把总针数拆到多处伤口上——每处伤口最多 <see cref="StitchesPerWound"/> 针，
/// 缝完一处再缝下一处，从根上避免一处伤口挤满针眼。
///
/// 口径全部取自原版，玩家在伤口界面看到的就是这个数：
///   Limb.bleedSpeedMult = Body.bleedingSpeedMultiplier（默认约 0.01~0.02）
///   肢体每秒掉血        = bleedAmount * bleedSpeedMult（血量单位，见 Limb.Update）
///   Body.bloodToLiters  = amount * 0.025（1 血量单位 = 0.025 升）
///   WoundView 显示的 l/m = bloodToLiters(bleedAmount * mult) * 60
///
/// 纯计算：只读原版字段，不写任何东西。手术菜单与小游戏共用同一份口径，
/// 避免「菜单按一个算法算针数、小游戏按另一个算法扣血」。
/// </summary>
internal readonly struct BleedSuturePlan
{
    /// <summary>原版 Body.bloodToLiters：1 血量单位 = 0.025 升。</summary>
    internal const float LitersPerBloodUnit = 0.025f;

    /// <summary>每缝一针减少的失血速率（升/分钟）。</summary>
    internal const float LitersPerMinutePerStitch = 0.05f;

    /// <summary>总针数下限：再小的出血也要缝出一条线。</summary>
    internal const int MinStitches = 3;

    /// <summary>
    /// 每处伤口最多的针数：超过就换下一处伤口，而不是把一处伤口挤满针眼。
    /// 这个值同时决定了针眼间距（见 OrganRepairMinigame 的排版），改它要一起看排版。
    /// </summary>
    internal const int StitchesPerWound = 6;

    /// <summary>一次手术最多处理几处伤口（受手术视野高度限制）。</summary>
    internal const int MaxWounds = 3;

    /// <summary>一次手术的总针数上限：超出部分留给下一次手术。</summary>
    internal const int MaxTotalStitches = StitchesPerWound * MaxWounds;

    /// <summary>当前失血速率（升/分钟）。</summary>
    internal readonly float BleedRateLitersPerMinute;

    /// <summary>每缝一针减掉的 bleedAmount。</summary>
    internal readonly float BleedPerStitch;

    /// <summary>本次手术要缝的总针数（已按上下限收敛）。</summary>
    internal readonly int TotalStitches;

    /// <summary>本次手术要缝几处伤口。</summary>
    internal readonly int Wounds;

    /// <summary>缝完这些针后预计还剩多少升/分钟（被总上限截断时大于 0）。</summary>
    internal readonly float ResidualLitersPerMinute;

    private BleedSuturePlan(float rate, float perStitch, int total, int wounds)
    {
        BleedRateLitersPerMinute = rate;
        BleedPerStitch = perStitch;
        TotalStitches = total;
        Wounds = wounds;
        ResidualLitersPerMinute = Mathf.Max(0f, rate - total * LitersPerMinutePerStitch);
    }

    /// <summary>第 index 处伤口要缝几针：总针数按伤口均分，余数给靠前的伤口。</summary>
    internal int StitchesInWound(int index)
    {
        if (Wounds <= 0 || index < 0 || index >= Wounds) return 0;
        int baseCount = TotalStitches / Wounds;
        int extra = TotalStitches % Wounds;
        return baseCount + (index < extra ? 1 : 0);
    }

    /// <summary>1 点 bleedAmount 在给定失血速率倍率下等于多少升/分钟。</summary>
    internal static float LitersPerMinutePerBleedUnit(float bleedSpeedMult) =>
        Mathf.Max(1e-4f, bleedSpeedMult) * LitersPerBloodUnit * 60f;

    /// <summary>肢体的失血速率倍率（拿不到肢体/身体时退回原版默认值 0.01）。</summary>
    internal static float SpeedMultOf(Limb? limb)
    {
        if (limb == null || limb.body == null) return 0.01f;
        float mult = limb.bleedSpeedMult;
        return mult > 1e-4f ? mult : 0.01f;
    }

    /// <summary>按肢体当前出血量做规划。</summary>
    internal static BleedSuturePlan For(Limb? limb, float bleedAmount)
    {
        float perUnit = LitersPerMinutePerBleedUnit(SpeedMultOf(limb));
        float rate = Mathf.Max(0f, bleedAmount) * perUnit;
        float perStitch = LitersPerMinutePerStitch / perUnit;
        int wanted = Mathf.CeilToInt(rate / LitersPerMinutePerStitch - 1e-4f);
        int total = Mathf.Clamp(wanted, MinStitches, MaxTotalStitches);
        int wounds = Mathf.Clamp(Mathf.CeilToInt(total / (float)StitchesPerWound), 1, MaxWounds);
        return new BleedSuturePlan(rate, perStitch, total, wounds);
    }
}
