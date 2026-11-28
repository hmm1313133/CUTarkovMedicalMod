using CUTarkovMedicalMod.Core;
using HarmonyLib;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 保证每个 Body（含联机中的远程 Body）都有唯一的 <see cref="MedicalEffectBridge"/>：
/// 主机侧定期把效果控制器快照写入 MedicalEffectStatus，客户端侧按 Revision 重建控制器。
/// 用一个稳定的 Body.Start Postfix 取代过去挂在 23 个控制器上的补丁式补救。
/// </summary>
[HarmonyPatch(typeof(Body), "Start")]
internal static class MedicalBridgeBootstrap
{
    private static void Postfix(Body __instance)
    {
        if (__instance == null) return;
        MedicalEffects.EnsureBridge(__instance);
    }
}
