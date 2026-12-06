using System;
using CUTarkovMedicalMod.Core;
using CUTarkovMedicalMod.Core.Effects;
using CUTarkovMedicalMod.Framework;
using HarmonyLib;

namespace CUTarkovMedicalMod.Runtime.Simulation;

/// <summary>
/// 免疫力的唯一修正入口。
///
/// 原版每 0.5 秒在 HandlePeriodicChecks 里重算一次 immunity（并刷新 curImmunityMult），
/// CUCoreLib 的公式加成（CCLBody.Immunity）也在同一次重算里生效。本 mod 的减幅必须跟着这个节奏：
///   - 药物减幅（AI-2 等，<see cref="ImmunityReductionManager"/>）；
///   - 肝损伤压制（<see cref="OrganMath.LiverSeverity"/> × <see cref="OrganMath.LiverImmunitySuppression"/>）。
/// 两者合并成一次减法，只在原版重算的那一帧应用，并同步刷新 curImmunityMult。
///
/// 历史：v0.5 用无门控的 Postfix 每帧减一次，两次重算之间减幅被重复应用约 30 次，
/// 免疫力在 0 与正确值之间来回跳动（一用 AI-2 就复现）。
///
/// 权威端：immunity 在 FieldSync.HealthSynced 里由主机下发，减幅也只在权威端登记，
/// 客户端不重复应用，避免与主机同步值互相覆盖。
/// </summary>
[HarmonyPatch(typeof(Body), "HandlePeriodicChecks")]
internal static class ImmunityModifierPatch
{
    private static void Prefix(Body __instance, out float __state)
        => __state = PeriodicChecks.HalfSecond(__instance);

    private static void Postfix(Body __instance, float __state)
    {
        if (__instance == null || !MedicalExecution.IsAuthority) return;
        // 只在原版重算 immunity 的那一帧应用一次；其余帧原版不写 immunity，重复减幅会把它一路压到 0。
        if (!PeriodicChecks.HalfSecondTicked(__instance, __state)) return;

        try
        {
            float suppression = ImmunityReductionManager.GetTotalReduction(__instance);
            var organs = OrganFunctionState.Read(__instance);
            if (organs != null)
                suppression += OrganMath.LiverSeverity(organs.LiverIntegrity) * OrganMath.LiverImmunitySuppression;
            if (suppression > 0f)
                FieldWrites.ApplyImmunityModifiers(__instance, suppression);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[ImmunityModifiers] apply failed: {ex.Message}");
        }
    }
}
