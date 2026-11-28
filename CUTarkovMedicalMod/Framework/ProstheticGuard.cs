using System;
using System.Collections.Generic;
using HarmonyLib;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 假肢治疗拦截（正式版新增假肢系统）。
///
/// 原版 `bruisekit` 在 useLimbAction 里显式写了 `if (!limb.prostheticInfo.hasProsthetic)`；
/// 我们的治疗物品（急救包 / 手术工具 / 夹板 / AI-2）直接改 limb.skinHealth / muscleHealth，
/// 会在钢假肢上"治疗肌肉与皮肤"。这里在统一入口 PlayerCamera.ApplyWoundItem 拦截：
/// - 目标是假肢，且物品属于"治疗/修复"类 → 提示并拒绝使用；
/// - 消毒/清洁类（金星药膏 / 双氧水 / 凡士林）不拦，假肢仍可清洁。
/// </summary>
[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.ApplyWoundItem))]
public static class ProstheticGuardPatch
{
    private static readonly HashSet<string> HealingItems = new(StringComparer.OrdinalIgnoreCase)
    {
        GrizzlyKitItemSystem.ItemKey,
        IfakKitItemSystem.ItemKey,
        SalewaKitItemSystem.ItemKey,
        AfakKitItemSystem.ItemKey,
        CmsKitItemSystem.ItemKey,
        MultiToolItemSystem.ItemKey,
        AluSplintItemSystem.ItemKey,
        TigzresqItemSystem.ItemKey,
        AI2ItemSystem.ItemKey,
    };

    [HarmonyPrefix]
    public static bool Prefix(PlayerCamera __instance, Item item)
    {
        if (__instance == null || item == null) return true;

        var limb = __instance.selectedLimb;
        if (limb == null || !limb.prostheticInfo.hasProsthetic) return true;
        if (!HealingItems.Contains(item.id)) return true;

        try
        {
            __instance.DoAlert(I18n.Tr("prosthetic.alert"), true);
        }
        catch (System.Exception ex)
        {
            // 提示失败也要阻止治疗，但留一条 Debug 便于排查本地化缺失。
            Plugin.Log.LogDebug($"[ProstheticGuard] alert failed: {ex.Message}");
        }

        return false;
    }
}
