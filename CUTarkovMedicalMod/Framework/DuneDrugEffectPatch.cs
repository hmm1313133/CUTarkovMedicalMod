using System;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// Dune 物种（<c>body.charType == 2</c>）对针剂的反应不同：
/// **正面效果 −20%，负面效果 +10%**。
///
/// 做法：在使用针剂前后各拍一次身体状态快照，把差值的“好/坏”方向各自缩放。
/// 这样不用逐个物品改效果，所有注射类物品（原版 <c>category == "drug"</c> 与
/// 本模组的 <c>ModStim</c>）都会自动套用。
/// </summary>
internal static class DuneDrugScaling
{
    internal const int DuneCharType = 2;
    internal const float PositiveScale = 0.8f;   // 正面 −20%
    internal const float NegativeScale = 1.1f;   // 负面 +10%

    internal sealed class Snapshot : Runtime.Simulation.DuneSnapshot { }

    internal static bool IsDune(Body body) => body != null && body.charType == DuneCharType;

    internal static bool IsInjectable(Item item)
    {
        string? category = item != null && item.Stats != null ? item.Stats.category : null;
        if (string.IsNullOrEmpty(category)) return false;
        return category!.Equals("drug", StringComparison.OrdinalIgnoreCase)
               || category.Equals("ModStim", StringComparison.OrdinalIgnoreCase);
    }

    internal static Snapshot Capture(Body body)
    {
        var state = new Snapshot
        {
            Energy = body.energy,
            Stamina = body.stamina,
            Happiness = body.happiness,
            Immunity = body.immunity,
            Hunger = body.hunger,
            Thirst = body.thirst,
            Blood = body.bloodVolume,
            Adrenaline = body.adrenaline,
            Sickness = body.sicknessAmount,
            Radiation = body.radiationSickness,
            InternalBleeding = body.internalBleeding,
        };

        var limbs = body.limbs;
        int count = limbs != null ? limbs.Length : 0;
        state.Muscle = new float[count];
        state.Skin = new float[count];
        state.Bleed = new float[count];
        state.Pain = new float[count];
        for (int i = 0; i < count; i++)
        {
            var limb = limbs![i];
            if (limb == null) continue;
            state.Muscle[i] = limb.muscleHealth;
            state.Skin[i] = limb.skinHealth;
            state.Bleed[i] = limb.bleedAmount;
            state.Pain[i] = limb.pain;
        }
        return state;
    }

    /// <param name="goodSign">该数值“越大越好”填 +1，反之填 −1。</param>
    private static float Fix(float before, float after, float goodSign)
    {
        float delta = after - before;
        if (Mathf.Abs(delta) < 1e-5f) return after;
        float scale = delta * goodSign > 0f ? PositiveScale : NegativeScale;
        return before + delta * scale;
    }

    internal static void Apply(Body body, Snapshot state)
    {
        if (body == null || state == null) return;
        Runtime.Simulation.FieldWrites.ApplyDuneScaling(body, state, Fix);
    }
}

/// <summary>背包 / 径向菜单使用针剂时应用 Dune 缩放。</summary>
[HarmonyPatch(typeof(Body), nameof(Body.UseItem))]
internal static class DuneDrugUsePatch
{
    private static void Prefix(Body __instance, Item item, out DuneDrugScaling.Snapshot __state)
    {
        __state = DuneDrugScaling.IsDune(__instance) && DuneDrugScaling.IsInjectable(item)
            ? DuneDrugScaling.Capture(__instance)
            : null!;
    }

    private static void Postfix(Body __instance, DuneDrugScaling.Snapshot __state)
    {
        if (__state != null) DuneDrugScaling.Apply(__instance, __state);
    }
}

/// <summary>手持物品使用（默认攻击键）时同样应用。</summary>
[HarmonyPatch(typeof(Body), nameof(Body.UseItemInHand))]
internal static class DuneDrugUseInHandPatch
{
    private static void Prefix(Body __instance, out DuneDrugScaling.Snapshot __state)
    {
        __state = null!;
        if (!DuneDrugScaling.IsDune(__instance)) return;
        try
        {
            int slot = __instance.handSlot;
            if (!__instance.HoldingItem(slot)) return;
            var item = __instance.GetItem(slot);
            if (DuneDrugScaling.IsInjectable(item))
                __state = DuneDrugScaling.Capture(__instance);
        }
        catch (System.Exception ex) { Plugin.Log.LogWarning($"[Medical] ignored: {ex.Message}"); }
    }

    private static void Postfix(Body __instance, DuneDrugScaling.Snapshot __state)
    {
        if (__state != null) DuneDrugScaling.Apply(__instance, __state);
    }
}
