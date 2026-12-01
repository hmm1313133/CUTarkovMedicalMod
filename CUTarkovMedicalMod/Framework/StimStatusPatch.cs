using System;
using UnityEngine;
using HarmonyLib;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 补丁 Body.HandlePeriodicChecks，当特定针剂效果控制器活跃时强制 onHardStimulants=true，
/// 使游戏显示"兴奋"(stimulated)状态栏。HandlePeriodicChecks 每~0.5s 执行一次，会基于
/// CoUtils.DurationOf 重置 onHardStimulants，此 Postfix 在重置后覆盖。
/// 仅 SJ6/Mildronate/Trimadol/P22/3B-TG 触发兴奋状态。
/// </summary>
[HarmonyPatch(typeof(Body), nameof(Body.HandlePeriodicChecks))]
public static class StimStatusPatch
{
    // 仅这些针剂触发"兴奋"状态栏（SJ6 已迁到新框架，由 EffectStimulatedFlagPatch 处理）
    private static readonly Type[] StimControllerTypes =
    {
        typeof(MildronateEffectController),
        typeof(TrimadolEffectController),
        typeof(P22EffectController),
        typeof(ThreeBTGEffectController),
        typeof(Sj1EffectController),
    };

    static void Postfix(Body __instance)
    {
        foreach (var type in StimControllerTypes)
        {
            var components = __instance.GetComponents(type);
            if (components == null) continue;
            foreach (var c in components)
            {
                if (c is MonoBehaviour mb && mb.enabled)
                {
                    __instance.onHardStimulants = true;
                    return;
                }
            }
        }
    }
}
