using HarmonyLib;
using CUTarkovMedicalMod.Core;
using CUTarkovMedicalMod.Framework;

namespace CUTarkovMedicalMod.Runtime.Simulation;

/// <summary>
/// 原版 <c>Body.Heal()</c>（控制台的 <c>heal</c> 指令走的就是它）只恢复肢体与原版身体数值：
/// brainHealth、bloodVolume、血氧、肢体肌肉与皮肤……
/// 它完全不知道本 mod 的肝肾状态存在 <c>MedicalBodyState.Organs</c> 里，
/// 于是「heal」之后肝肾仍然是衰竭的、器官负担也没有清掉 —— 看起来像是 heal 没生效。
///
/// 这里在原版 Heal 之后补一次器官恢复：完好度回到该器官的修复上限、负担清零、术后虚弱清除。
/// 只在权威端执行：器官状态由主机结算并复制给客户端，客户端自己改会被主机状态覆盖
/// （原版字段也是同样的道理，客机的 heal 指令本来就只对本地生效）。
/// </summary>
[HarmonyPatch(typeof(Body), "Heal")]
internal static class OrganHealPatch
{
    private static void Postfix(Body __instance)
    {
        if (__instance == null || !MedicalExecution.IsAuthority) return;
        OrganFunctionState.HealState(__instance);
    }
}
