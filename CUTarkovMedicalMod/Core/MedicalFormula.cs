using System;
using CUCoreLib.Helpers;
using CUTarkovMedicalMod.Framework;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Core;

/// <summary>
/// 数值加成统一走 CUCoreLib CCLBody（其内部 BodyFormulaData 由 CUCoreLib 自己维护
/// HandlePeriodicChecks 的 IL 锚点），彻底删除本 mod 的两个脆弱 Transpiler
/// （MuleEncumberancePatch / ImmunityReductionPatch，即 v0.4.6 changelog 的未修根因）。
/// 免疫力「减幅」必须在 Clamp 之后生效，因此用一个稳定的 Postfix 实现。
/// </summary>
public static class MedicalFormula
{
    public static void Apply(Body body)
    {
        if (body == null) return;
        try
        {
            using (CCLBody.Use(body))
            {
                CCLBody.Immunity = ImmunityBonusManager.GetTopBonus(body);
                CCLBody.MaxEncumberance = MuleEncumberancePatch.GetEncumberanceBonus(body);
                CCLBody.MaxSpeed = 0f;
                CCLBody.JumpSpeed = 0f;
                CCLBody.AveragePain = 0f;
                CCLBody.TotalEncumberance = 0f;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[MedicalFormula] Apply failed for '{body?.name}': {ex.Message}");
        }
    }

    public static void Reset(Body body)
    {
        if (body == null) return;
        try
        {
            using (CCLBody.Use(body))
            {
                CCLBody.Immunity = 0f;
                CCLBody.MaxEncumberance = 0f;
                CCLBody.MaxSpeed = 0f;
                CCLBody.JumpSpeed = 0f;
                CCLBody.AveragePain = 0f;
                CCLBody.TotalEncumberance = 0f;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[MedicalFormula] Reset failed: {ex.Message}");
        }
    }
}

/// <summary>
/// 免疫力减幅在原生 Clamp 之后应用（与原 Transpiler 语义一致），
/// 用 Postfix 而非 IL 注入，游戏版本更新不会失效。
/// </summary>
[HarmonyPatch(typeof(Body), "HandlePeriodicChecks")]
internal static class MedicalImmunityReductionPostfix
{
    private static void Postfix(Body __instance)
    {
        try
        {
            var reduction = ImmunityReductionManager.GetTotalReduction(__instance);
            if (reduction > 0f && __instance != null)
                __instance.immunity = Mathf.Max(0f, __instance.immunity - reduction);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[MedicalFormula] immunity reduction postfix failed: {ex.Message}");
        }
    }
}
