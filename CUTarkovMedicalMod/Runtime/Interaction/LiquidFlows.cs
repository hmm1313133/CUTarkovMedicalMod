using System;
using CUTarkovMedicalMod.Core.Effects;
using CUTarkovMedicalMod.Runtime.Invocation;
using CUTarkovMedicalMod.Runtime.Presentation;
using CUTarkovMedicalMod.Runtime.Simulation;
using UnityEngine;

namespace CUTarkovMedicalMod.Runtime.Interaction;

/// <summary>
/// 液体药品与外用药的使用流程：按回调角色决定在哪台机器扣液体、开小游戏、播音效。
/// 数值由液体回调（<see cref="LiquidHooks"/>）或 <see cref="FieldWrites"/> 处理。
/// </summary>
internal static class LiquidFlows
{
    /// <summary>喝（布洛芬、利巴汀）：只在修改数值的一端扣液体（v0.5 有 IsAuthority 守卫）；音效只在施救者本机。</summary>
    public static void Drink(Body body, Item item, LiquidDef def)
    {
        try
        {
            if (body == null || item == null) return;
            var role = MedicalInvocation.Resolve();
            if (role == InvocationRole.Replay) return;
            if (MedicalInvocation.HealerIsLocalForBodyUse(role)) UseSounds.Play(def.Sound, item.transform.position);
            if (!MedicalInvocation.AppliesSimulation(role)) return;

            var wat = item.GetComponent<WaterContainerItem>();
            if (wat == null) { Plugin.Log.LogWarning($"[{def.ItemId}] WaterContainerItem not found."); return; }
            wat.Drink(body, def.Ml, "drink");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[{def.ItemId}] drink failed: {ex.Message}");
        }
    }

    /// <summary>涂抹（金星药膏、凡士林）：只在修改数值的一端扣液体并触发回调；音效只在施救者本机。</summary>
    public static void ApplyToLimb(Limb limb, Item item, LiquidDef def)
    {
        try
        {
            if (limb == null || item == null) return;
            var role = MedicalInvocation.Resolve();
            if (role == InvocationRole.Replay) return;
            if (MedicalInvocation.HealerIsLocalForLimbUse(role)) UseSounds.Play(def.Sound, item.transform.position);
            if (!MedicalInvocation.AppliesSimulation(role)) return;

            var wat = item.GetComponent<WaterContainerItem>();
            if (wat == null) { Plugin.Log.LogWarning($"[{def.ItemId}] WaterContainerItem not found."); return; }
            wat.ApplyToLimb(limb, def.Ml);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[{def.ItemId}] apply failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 注射器小游戏（AI-2）。与急救包同理，每个非重放角色都调用 StartMinigame（Together 自己决定是否在本机打开）；
    /// 客户端施救者本地 Inject 的量由 Together 转发给主机，主机再 Inject 一次触发回调。
    /// </summary>
    public static void Syringe(Limb limb, Item item, LiquidDef def)
    {
        try
        {
            if (limb == null || item == null) return;
            if (MedicalInvocation.Resolve() == InvocationRole.Replay) return;
            var wat = item.GetComponent<WaterContainerItem>();
            if (wat == null) { Plugin.Log.LogWarning($"[{def.ItemId}] WaterContainerItem not found."); return; }
            var color = new Color(def.Color.R, def.Color.G, def.Color.B, def.Color.A);
            MinigameBase.main.StartMinigame(new SyringeMinigame(mult => wat.Inject(limb, mult * def.Capacity), limb, color), item);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[{def.ItemId}] syringe minigame failed: {ex.Message}");
        }
    }

    /// <summary>双氧水：只在修改数值的一端生效（v0.5 两端都改，客户端的值随后被覆盖）。没有音效。</summary>
    public static void H2O2(Limb limb, Item item)
    {
        try
        {
            if (limb == null || item == null) return;
            if (!MedicalInvocation.AppliesSimulation(MedicalInvocation.Resolve())) return;
            FieldWrites.H2O2Applied(limb, item);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[h2o2] apply failed: {ex.Message}");
        }
    }
}
