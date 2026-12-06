using System;
using CUCoreLib.Helpers;
using CUTarkovMedicalMod.Framework;

namespace CUTarkovMedicalMod.Core;

/// <summary>
/// 数值加成统一走 CUCoreLib CCLBody（其内部 BodyFormulaData 由 CUCoreLib 自己维护
/// HandlePeriodicChecks 的 IL 锚点），彻底删除本 mod 的两个脆弱 Transpiler
/// （MuleEncumberancePatch / ImmunityReductionPatch，即 v0.4.6 changelog 的未修根因）。
/// 免疫力「减幅」不在这里：它必须在 Clamp 之后、且只在原版重算 immunity 的那一帧应用一次，
/// 见 Runtime/Simulation/ImmunityModifiers.cs。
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
