using CUTarkovMedicalMod.Core;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 手术包耐久消耗（按阶段结算，CMS 与 Surv12 分开配置）。
/// 想改数值只改这里的常量即可，其余代码不用动。
/// </summary>
internal static class SurgeryCost
{
    // ================= CMS =================
    internal const float CmsBleedStitch = 0.08f;        // 止血：每缝一针（8% 耐久）
    internal const float CmsBleedGauze = 0.05f;        // 止血：敷纱布
    internal const float CmsOrganCut = 0.15f;          // 器官：切开
    internal const float CmsOrganRetract = 0.1f;      // 器官：撑开
    internal const float CmsOrganInject = 0.05f;       // 器官：注射
    internal const float CmsOrganSuture = 0.20f;       // 器官：缝合
    internal const float CmsShrapnel = 0.05f;          // 拔出破片
    internal const float CmsDislocation = 0.05f;       // 复位脱臼

    // ================= Surv12 =================
    internal const float SurvBleedStitch = 0.04f;      // 止血：每缝一针（4% 耐久）
    internal const float SurvBleedGauze = 0.04f;
    internal const float SurvOrganCut = 0.05f;
    internal const float SurvOrganRetract = 0.01f;
    internal const float SurvOrganInject = 0.04f;
    internal const float SurvOrganSuture = 0.06f;
    internal const float SurvFractureCut = 0.05f;      // 骨折：切开
    internal const float SurvFractureRetract = 0.01f;  // 骨折：撑开
    internal const float SurvFractureStaple = 0.10f;   // 骨折：每钉一枚（每钉 10% 耐久）
    internal const float SurvFractureSuture = 0.06f;   // 骨折：缝合
    internal const float SurvShrapnel = 0.02f;
    internal const float SurvDislocation = 0.02f;

    // ================= 取值 =================
    internal static float BleedStitch(bool cms) => cms ? CmsBleedStitch : SurvBleedStitch;
    internal static float BleedGauze(bool cms) => cms ? CmsBleedGauze : SurvBleedGauze;
    internal static float OrganCut(bool cms) => cms ? CmsOrganCut : SurvOrganCut;
    internal static float OrganRetract(bool cms) => cms ? CmsOrganRetract : SurvOrganRetract;
    internal static float OrganInject(bool cms) => cms ? CmsOrganInject : SurvOrganInject;
    internal static float OrganSuture(bool cms) => cms ? CmsOrganSuture : SurvOrganSuture;
    internal static float Shrapnel(bool cms) => cms ? CmsShrapnel : SurvShrapnel;
    internal static float Dislocation(bool cms) => cms ? CmsDislocation : SurvDislocation;

    // ================= 整台手术需要的耐久 =================
    /// <summary>
    /// 手术过程中手术包耐久的下限：扣到这个值就不再往下扣。
    /// 原版 Item.Update 在 condition &lt;= 0 时直接销毁物品，MinigameBase 随即因为
    /// 「没有 currentItem」静默结束小游戏——器官已经修好、创口却不缝合，玩家也看不到任何提示。
    /// 留一点耐久就能保证整台手术一定能收尾；能不能开工由 <see cref="CanAfford"/> 预检决定。
    /// </summary>
    internal const float KitFloor = 0.02f;

    /// <summary>骨折内固定最多的断口数（BuildRandomBoneLayout 随机 3~4 节 → 2~3 个断口）。</summary>
    internal const float FractureMaxStaples = 3f;

    /// <summary>器官衰竭修复：切开 + 撑开 + 注射 + 缝合。</summary>
    internal static float RequiredOrgan(bool cms) =>
        OrganCut(cms) + OrganRetract(cms) + OrganInject(cms) + OrganSuture(cms);

    /// <summary>
    /// 止血开场预检：只要还能支付一针就允许开刀。
    /// 止血按针收费（CMS 8% / Surv12 4%），手术包不够支付全部针眼时缝到用尽为止、
    /// 剩余出血保留（见 <see cref="BleedSuturePlan"/>），所以开场不要求付清整台。
    /// </summary>
    internal static bool CanStartBleed(Item item, bool cms, float alreadySpent = 0f) =>
        CanAfford(item, BleedStitch(cms), alreadySpent);

    /// <summary>骨折内固定：切开 + 撑开 + 每个断口一枚骨钉（按最坏情况算）+ 缝合。</summary>
    internal static float RequiredFracture() =>
        SurvFractureCut + SurvFractureRetract + FractureMaxStaples * SurvFractureStaple + SurvFractureSuture;

    /// <summary>
    /// 开场预检：整台手术的耐久是否够用。
    /// 客机读到的是主机复制过来的耐久，只能尽力而为；真正的兜底是 <see cref="KitFloor"/>。
    /// alreadySpent：客机本地 condition 不会因为提交而变化，要用它扣掉本次已提交的量，
    /// 否则客机会一直以为自己付得起（主机端有 <see cref="KitFloor"/> 兜底，不会把包扣坏）。
    /// </summary>
    internal static bool CanAfford(Item item, float required, float alreadySpent = 0f)
    {
        if (item == null) return false;
        return item.condition - alreadySpent > required + KitFloor;
    }

    /// <summary>
    /// 扣一次手术包耐久并打日志（stage 仅用于排查）。手术包不会因此归零，见 <see cref="KitFloor"/>。
    /// 联机客机不能本地扣：主机的权威耐久会把它覆盖回满（v0.6 日志里每次都从 1 起算），
    /// 因此客机改为经 <see cref="SurgerySideEffectSync"/> 让主机按网络 id 扣自己那份。
    /// </summary>
    internal static void Consume(Item item, float amount, string stage) =>
        Consume(item, amount, stage, keepFloor: true);

    /// <summary>
    /// 扣一次耐久。keepFloor 只对手术包为 true：修复药必须能扣到 0
    /// （原版注射小游戏把 condition 当进度，condition 归零才停止回调；中断时也要把药作废）。
    /// </summary>
    internal static void Consume(Item item, float amount, string stage, bool keepFloor)
    {
        if (item == null || amount <= 0f) return;
        if (!MedicalExecution.IsAuthority)
        {
            SurgerySideEffectSync.ConsumeCondition(item, amount, stage, keepFloor);
            return;
        }
        try
        {
            float before = item.condition;
            // 已经低于下限时不再抬回去，只是不再往下扣。
            float lowest = keepFloor ? Mathf.Min(KitFloor, before) : 0f;
            float after = Mathf.Max(lowest, before - amount);
            item.SetCondition(after);
            string clamped = keepFloor && after > before - amount + 1e-6f ? " (clamped at kit floor)" : "";
            Plugin.Log?.LogInfo($"[SurgeryCost] {stage}: -{amount:0.###} ({before:0.###} → {item.condition:0.###}){clamped}");
        }
        catch (System.Exception ex)
        {
            Plugin.Log.LogWarning($"[SurgeryCost] {stage} failed: {ex.Message}");
        }
    }
}
