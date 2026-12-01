using System;
using HarmonyLib;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 不能把 AI-2 注射器里的液体倒进其他容器（v0.5 AI2LiquidPourBlockPatch）。
/// 原版 CanCombine 对两个液体容器总是允许合并，这里在 CombineLiquids 之前拦截来源（wat2）是 AI-2 的情况。
/// </summary>
[HarmonyPatch(typeof(Body), nameof(Body.CombineLiquids))]
internal static class Ai2PourBlockPatch
{
    private static bool Prefix(WaterContainerItem wat1, WaterContainerItem wat2)
    {
        if (wat2 == null || wat2.item == null) return true;
        if (!string.Equals(wat2.item.id, "ai2", StringComparison.OrdinalIgnoreCase)) return true;
        Plugin.Log.LogInfo("[AI-2] Blocked liquid pour attempt from AI-2 syringe.");
        return false;
    }
}
