using System;
using System.Collections.Generic;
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
            OrganBurdenRules.Apply(body, state.Ids[i], route, state.Amounts[i]);
    }

    internal sealed class ItemUse
    {
        internal Item? Item;
        internal WaterContainerItem? Water;
        internal float WaterBefore;
    }

    internal static ItemUse? CaptureItem(Item? item)
    {
        if (item == null || item.Stats == null) return null;
        var state = new ItemUse { Item = item };
        if (item.TryGetComponent<WaterContainerItem>(out var water))
        {
            state.Water = water;
            state.WaterBefore = water.CurrentTotal;
        }
        return state;
    }

    internal static void ApplyItem(Body? body, ItemUse? state, OrganRoute route)
    {
        // 注意：不能写 state.Item == null。useAction 常会 Destroy(item)，
        // UnityEngine.Object 的 == 重载会把它当成 null，从而漏掉结算。
        if (body == null || state == null) return;

        if (state.Water != null)
        {
            bool consumed;
            try { consumed = state.Water.CurrentTotal < state.WaterBefore - 0.001f; }
            catch { consumed = false; }
            if (consumed) return;
        }

        string? id;
        try { id = state.Item?.id; }
        catch { return; }
        if (string.IsNullOrEmpty(id)) return;
        OrganBurdenRules.Apply(body, id!, route);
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
