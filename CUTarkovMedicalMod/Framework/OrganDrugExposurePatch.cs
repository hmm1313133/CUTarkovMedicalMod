using System;
using System.Collections.Generic;
using CUTarkovMedicalMod.Core;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 器官负担通用入口。液体走 WaterContainerItem.Drink/Inject/ApplyToLimb（能拿到实际 ml 和液体 id），
/// 固体食物/口服/针剂走 Body.UseItem/UseItemInHand，外用/包扎走 PlayerCamera.ApplyWoundItem。
/// 有 WaterContainerItem 且液体确实被消耗时跳过物品层，避免与液体入口重复结算。
/// v0.5：补全可空注解、把空 catch 改成带目标名的日志。
/// </summary>
internal static class OrganBurdenPatchHelper
{
    internal sealed class LiquidDose
    {
        internal readonly List<string> Ids = new();
        internal readonly List<float> Amounts = new();
        internal float Before;
    }

    internal static LiquidDose? CaptureLiquid(WaterContainerItem? container, float amount)
    {
        if (container == null || amount <= 0f) return null;
        try
        {
            if (container.CurrentTotal <= 0f) return null;
            var drains = container.CalculateDrain(amount);
            if (drains == null || drains.Count == 0) return null;

            int count = Mathf.Min(drains.Count, container.stack.Count);
            var state = new LiquidDose { Before = container.CurrentTotal };
            for (int i = 0; i < count; i++)
            {
                if (drains[i] <= 0f) continue;
                state.Ids.Add(container.stack[i].liquidId);
                state.Amounts.Add(drains[i]);
            }
            return state.Ids.Count > 0 ? state : null;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[OrganBurden] CaptureLiquid failed: {ex.Message}");
            return null;
        }
    }

    internal static void ApplyLiquid(WaterContainerItem? container, Body? body,
        LiquidDose? state, OrganRoute route)
    {
        if (container == null || body == null || state == null) return;
        try
        {
            // 只有液体真的被扣除才结算（原方法可能提前 return）。
            if (container.CurrentTotal >= state.Before - 0.001f) return;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[OrganBurden] ApplyLiquid probe failed: {ex.Message}");
            return;
        }

        for (int i = 0; i < state.Ids.Count; i++)
            OrganBurdenRules.ApplyLiquid(body, state.Ids[i], route, state.Amounts[i]);
    }

    internal sealed class ItemUse
    {
        internal Item? Item;
        internal WaterContainerItem? Water;
        /// <summary>使用前的耐久：用来判断这次调用是否真的把物品用掉了。</summary>
        internal float ConditionBefore;
        internal int InstanceId;
        /// <summary>使用前容器里每种液体的毫升数：只对手动 Drain 的物品（lrd / makeshiftlrd）有用。</summary>
        internal Dictionary<string, float>? LiquidsBefore;
    }

    internal static ItemUse? CaptureItem(Item? item)
    {
        if (item == null || item.Stats == null) return null;
        var state = new ItemUse
        {
            Item = item,
            ConditionBefore = item.condition,
            InstanceId = item.GetInstanceID(),
        };
        if (item.TryGetComponent<WaterContainerItem>(out var water))
        {
            state.Water = water;
            state.LiquidsBefore = LiquidTotals(water);
        }
        return state;
    }

    /// <summary>按液体 id 汇总容器里的毫升数；读取失败返回 null（调用方按「不结算」处理）。</summary>
    private static Dictionary<string, float>? LiquidTotals(WaterContainerItem water)
    {
        try
        {
            var totals = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            foreach (var stack in water.stack)
            {
                if (stack == null || string.IsNullOrEmpty(stack.liquidId)) continue;
                totals[stack.liquidId] = totals.TryGetValue(stack.liquidId, out var v) ? v + stack.amount : stack.amount;
            }
            return totals;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[OrganBurden] liquid totals failed: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 手动 Drain 的容器物品（lrd / makeshiftlrd）：按使用前后每种液体的差额结算。
    /// 它们的 useLimbAction 直接 component.Drain(CalculateDrainSingleLiquid(...))，
    /// 不调用 WaterContainerItem.Inject / ApplyToLimb，液体路径永远不会触发。
    /// </summary>
    private static void ApplyDrainedLiquids(Body body, ItemUse state, OrganRoute route)
    {
        if (state.Water == null || state.LiquidsBefore == null) return;
        var after = LiquidTotals(state.Water);
        if (after == null) return;

        foreach (var pair in state.LiquidsBefore)
        {
            after.TryGetValue(pair.Key, out var left);
            float drained = pair.Value - left;
            if (drained > 0.001f) OrganBurdenRules.ApplyLiquid(body, pair.Key, route, drained);
        }
    }

    internal static void ApplyItem(Body? body, ItemUse? state, OrganRoute route)
    {
        if (body == null || state == null) return;

        string? id;
        try { id = state.Item?.id; }
        catch { return; }
        if (string.IsNullOrEmpty(id)) return;

        // 液体容器物品：液体路径按实际毫升结算，是唯一权威，物品路径一律不结算。
        // 实机 2026-12-06：布洛芬瓶喝空后，原版按住攻击键时每帧调用 UseItemInHand（PlayerCamera.HandleAttacks），
        // 液体没被扣掉，旧逻辑就每帧按「整件物品」结算一次（+55 肝 / +18 肾），几帧内把肝肾负担顶到 200。
        if (state.Water != null)
        {
            // 唯一例外：lrd / makeshiftlrd 自己 Drain 液体，液体路径不会触发，改为按实际扣量结算。
            if (OrganBurdenRules.SettlesByItemDrain(id!)) ApplyDrainedLiquids(body, state, route);
            return;
        }

        if (!Consumed(state))
        {
            // 没被用掉就不结算：被重复使用守卫 / 冷却拦下的调用、没生效的使用都不该再加一份负担。
            // 联机客户端不本地消耗物品（数值由主机结算），看不到耐久变化，此时按「实例 + 1 秒」转发一次。
            if (MedicalExecution.IsAuthority) return;
            if (!ForwardOnce(state)) return;
        }

        OrganBurdenRules.Apply(body, id!, route);
    }

    /// <summary>
    /// 物品是否真的被用掉：被销毁（一次性针剂 / 耐久归零）或耐久下降（多次使用的物品）。
    /// 这里正是要利用 UnityEngine.Object 的 == 重载：已销毁对象会被当成 null。
    /// </summary>
    private static bool Consumed(ItemUse state)
    {
        try
        {
            if (state.Item == null) return true;
            return state.Item.condition < state.ConditionBefore - 0.001f;
        }
        catch { return false; }
    }

    private static int _lastForwardInstance;
    private static float _lastForwardTime;

    /// <summary>联机客户端转发去重：同一物品实例 1 秒内只转发一次剂量，避免每帧重复转发。</summary>
    private static bool ForwardOnce(ItemUse state)
    {
        float now = Time.unscaledTime;
        if (state.InstanceId == _lastForwardInstance && now - _lastForwardTime < 1f) return false;
        _lastForwardInstance = state.InstanceId;
        _lastForwardTime = now;
        return true;
    }
}

[HarmonyPatch(typeof(WaterContainerItem), nameof(WaterContainerItem.Drink))]
internal static class OrganLiquidDrinkPatch
{
    private static void Prefix(WaterContainerItem __instance, float amount,
        out OrganBurdenPatchHelper.LiquidDose? __state)
        => __state = OrganBurdenPatchHelper.CaptureLiquid(__instance, amount);

    private static void Postfix(WaterContainerItem __instance, Body? body,
        OrganBurdenPatchHelper.LiquidDose? __state)
        => OrganBurdenPatchHelper.ApplyLiquid(__instance, body, __state, OrganRoute.Oral);
}

[HarmonyPatch(typeof(WaterContainerItem), nameof(WaterContainerItem.Inject))]
internal static class OrganLiquidInjectPatch
{
    private static void Prefix(WaterContainerItem __instance, float amount,
        out OrganBurdenPatchHelper.LiquidDose? __state)
        => __state = OrganBurdenPatchHelper.CaptureLiquid(__instance, amount);

    private static void Postfix(WaterContainerItem __instance, Limb? limb,
        OrganBurdenPatchHelper.LiquidDose? __state)
        => OrganBurdenPatchHelper.ApplyLiquid(__instance, limb != null ? limb.body : null,
            __state, OrganRoute.Injection);
}

[HarmonyPatch(typeof(WaterContainerItem), nameof(WaterContainerItem.ApplyToLimb))]
internal static class OrganLiquidLimbPatch
{
    private static void Prefix(WaterContainerItem __instance, float amount,
        out OrganBurdenPatchHelper.LiquidDose? __state)
        => __state = OrganBurdenPatchHelper.CaptureLiquid(__instance, amount);

    private static void Postfix(WaterContainerItem __instance, Limb? limb,
        OrganBurdenPatchHelper.LiquidDose? __state)
        => OrganBurdenPatchHelper.ApplyLiquid(__instance, limb != null ? limb.body : null,
            __state, OrganRoute.Limb);
}

[HarmonyPatch(typeof(Body), nameof(Body.UseItem))]
internal static class OrganItemUsePatch
{
    private static void Prefix(Item? item, out OrganBurdenPatchHelper.ItemUse? __state)
    {
        __state = item != null && item.Stats != null && item.Stats.usable
            ? OrganBurdenPatchHelper.CaptureItem(item)
            : null;
    }

    private static void Postfix(Body __instance, OrganBurdenPatchHelper.ItemUse? __state)
        => OrganBurdenPatchHelper.ApplyItem(__instance, __state, OrganRoute.Oral);
}

[HarmonyPatch(typeof(Body), nameof(Body.UseItemInHand))]
internal static class OrganItemUseInHandPatch
{
    private static void Prefix(Body? __instance, out OrganBurdenPatchHelper.ItemUse? __state)
    {
        __state = null;
        if (__instance == null) return;
        Item? item = null;
        try
        {
            if (!__instance.HoldingItem(__instance.handSlot)) return;
            item = __instance.GetItem(__instance.handSlot);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[OrganBurden] UseItemInHand probe failed: {ex.Message}");
        }
        if (item != null && item.Stats != null && item.Stats.usable)
            __state = OrganBurdenPatchHelper.CaptureItem(item);
    }

    private static void Postfix(Body? __instance, OrganBurdenPatchHelper.ItemUse? __state)
        => OrganBurdenPatchHelper.ApplyItem(__instance, __state, OrganRoute.Oral);
}

[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.ApplyWoundItem))]
internal static class OrganWoundItemPatch
{
    private sealed class State
    {
        internal Body? Body;
        internal OrganBurdenPatchHelper.ItemUse? Item;
    }

    private static void Prefix(PlayerCamera? __instance, Item? item, out State? __state)
    {
        __state = null;
        if (__instance == null || item == null || item.Stats == null) return;

        var limb = __instance.selectedLimb;
        if (limb == null || limb.dismembered) return;
        var body = limb.body;
        if (body == null) return;

        // 与原方法保持一致：恐慌状态下只能用 ignoreDepression 的物品。
        if (!body.aboveMedicalCutoff && !item.Stats.ignoreDepression) return;
        if (!(body.conscious && item.Stats.ActuallyUsableOnLimb(item))) return;

        var captured = OrganBurdenPatchHelper.CaptureItem(item);
        if (captured != null) __state = new State { Body = body, Item = captured };
    }

    private static void Postfix(State? __state)
    {
        if (__state == null) return;
        OrganBurdenPatchHelper.ApplyItem(__state.Body, __state.Item, OrganRoute.Limb);
    }
}

/// <summary>自定义物品注册时把器官负担写进描述。</summary>
internal static class OrganInjectionExposurePatch
{
    internal static void Describe(string id, ItemInfo info) => OrganBurdenRules.Describe(id, info);
}
