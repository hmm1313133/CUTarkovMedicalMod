using CUTarkovMedicalMod.Core.Effects;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Runtime.Simulation;

/// <summary>
/// 本 mod 夹板（item = 不归还标记）的两处原版行为修改，与 v0.5 AluSplint 的补丁一致：
/// 取下时不生成物品；挂着时每帧额外推进骨折恢复。
/// </summary>
[HarmonyPatch(typeof(SplintLimb), nameof(SplintLimb.TakeOff))]
internal static class NoReturnSplintTakeOffPatch
{
    private static bool Prefix(SplintLimb __instance)
    {
        if (__instance == null || __instance.item != ItemUseDefs.NoReturnSplintMarker) return true;
        var limb = __instance.GetComponent<Limb>();
        if (limb != null) FieldWrites.SetSplinted(limb, false);
        Object.Destroy(__instance);
        return false;
    }
}

[HarmonyPatch(typeof(SplintLimb), nameof(SplintLimb.Update))]
internal static class NoReturnSplintUpdatePatch
{
    private static void Postfix(SplintLimb __instance)
    {
        if (__instance == null || __instance.item != ItemUseDefs.NoReturnSplintMarker) return;
        var limb = __instance.GetComponent<Limb>();
        if (limb != null) FieldWrites.ExtraBoneHeal(limb, Time.deltaTime * ItemUseDefs.NoReturnSplintExtraBoneHeal);
    }
}
