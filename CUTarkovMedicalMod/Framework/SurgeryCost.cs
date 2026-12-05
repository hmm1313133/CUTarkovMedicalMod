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
    internal const float CmsBleedSuture = 0.20f;       // 止血：缝合 6 针
    internal const float CmsBleedGauze = 0.05f;        // 止血：敷纱布
    internal const float CmsOrganCut = 0.15f;          // 器官：切开
    internal const float CmsOrganRetract = 0.1f;      // 器官：撑开
    internal const float CmsOrganInject = 0.05f;       // 器官：注射
    internal const float CmsOrganSuture = 0.20f;       // 器官：缝合
    internal const float CmsShrapnel = 0.05f;          // 拔出破片
    internal const float CmsDislocation = 0.05f;       // 复位脱臼

    // ================= Surv12 =================
    internal const float SurvBleedSuture = 0.06f;
    internal const float SurvBleedGauze = 0.04f;
    internal const float SurvOrganCut = 0.05f;
    internal const float SurvOrganRetract = 0.01f;
    internal const float SurvOrganInject = 0.04f;
    internal const float SurvOrganSuture = 0.06f;
    internal const float SurvFractureCut = 0.05f;      // 骨折：切开
    internal const float SurvFractureRetract = 0.01f;  // 骨折：撑开
    internal const float SurvFractureStaple = 0.03f;   // 骨折：每钉一枚
    internal const float SurvFractureSuture = 0.06f;   // 骨折：缝合
    internal const float SurvShrapnel = 0.02f;
    internal const float SurvDislocation = 0.02f;

    // ================= 取值 =================
    internal static float BleedSuture(bool cms) => cms ? CmsBleedSuture : SurvBleedSuture;
    internal static float BleedGauze(bool cms) => cms ? CmsBleedGauze : SurvBleedGauze;
    internal static float OrganCut(bool cms) => cms ? CmsOrganCut : SurvOrganCut;
    internal static float OrganRetract(bool cms) => cms ? CmsOrganRetract : SurvOrganRetract;
    internal static float OrganInject(bool cms) => cms ? CmsOrganInject : SurvOrganInject;
    internal static float OrganSuture(bool cms) => cms ? CmsOrganSuture : SurvOrganSuture;
    internal static float Shrapnel(bool cms) => cms ? CmsShrapnel : SurvShrapnel;
    internal static float Dislocation(bool cms) => cms ? CmsDislocation : SurvDislocation;

    /// <summary>
    /// 扣一次耐久并打日志（stage 仅用于排查）。
    /// 联机客机不能本地扣：主机的权威耐久会把它覆盖回满（v0.6 日志里每次都从 1 起算），
    /// 因此客机改为经 <see cref="SurgerySideEffectSync"/> 让主机按网络 id 扣自己那份。
    /// </summary>
    internal static void Consume(Item item, float amount, string stage)
    {
        if (item == null || amount <= 0f) return;
        if (!MedicalExecution.IsAuthority)
        {
            SurgerySideEffectSync.ConsumeCondition(item, amount, stage);
            return;
        }
        try
        {
            float before = item.condition;
            item.SetCondition(Mathf.Max(0f, before - amount));
            Plugin.Log?.LogInfo($"[SurgeryCost] {stage}: -{amount:0.###} ({before:0.###} → {item.condition:0.###})");
        }
        catch (System.Exception ex)
        {
            Plugin.Log.LogWarning($"[SurgeryCost] {stage} failed: {ex.Message}");
        }
    }
}
