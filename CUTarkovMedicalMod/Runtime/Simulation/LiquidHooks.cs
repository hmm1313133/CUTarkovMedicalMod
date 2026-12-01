using System;
using System.Linq;
using CUCoreLib.Data;
using CUTarkovMedicalMod.Core.Effects;
using CUTarkovMedicalMod.Runtime.Invocation;
using UnityEngine;

namespace CUTarkovMedicalMod.Runtime.Simulation;

/// <summary>
/// 自定义液体的注册信息与回调，全部由 <see cref="TopicalDefs"/> 派生。
/// 回调只在修改数值的一端（单机 / 主机）生效：客户端施救者在注射小游戏里本地调用 Inject 时，
/// 液体照常扣除并由 Together 转发给主机，但本机不改数值（v0.5 两端都改，客户端的值随后被 HealthSync 覆盖）。
/// </summary>
internal static class LiquidHooks
{
    public static CustomLiquidInfo Build(LiquidDef def)
    {
        var info = new CustomLiquidInfo
        {
            name = def.Name,
            color = new Color(def.Color.R, def.Color.G, def.Color.B, def.Color.A),
            valuePerLiter = def.ValuePerLiter,
            injectable = def.Injectable,
            injectionSickness = def.InjectionSickness,
            healthUsable = def.HealthUsable,
        };

        switch (def.LiquidId)
        {
            case "ai2_liquid":
                info.onHealthUse = (ml, limb) => Guard("ai2", () => { if (limb?.body != null) FieldWrites.Ai2Injected(limb.body, ml); });
                break;
            case "vaseline_liquid":
                info.onHealthUse = (_, limb) => Guard("vaseline", () => { if (limb != null) FieldWrites.VaselineApplied(limb); });
                break;
            default:
                if (!EffectCatalog.TryGet(def.EffectId, out var spec))
                    throw new InvalidOperationException($"liquid '{def.LiquidId}' refers to unknown effect '{def.EffectId}'.");
                if (spec.PerLimb)
                    info.onHealthUse = (_, limb) => Guard(def.ItemId, () =>
                    {
                        if (limb?.body == null) return;
                        EffectRunner.Apply(limb.body, spec, Array.IndexOf(limb.body.limbs, limb));
                    });
                else
                    info.onDrink = (_, body) => Guard(def.ItemId, () => { if (body != null) EffectRunner.Apply(body, spec); });
                break;
        }
        return info;
    }

    /// <summary>被本 mod 液体占用的液体 id（禁止装进其他容器、不进原版小桶）。</summary>
    public static readonly string[] LiquidIds = TopicalDefs.Liquids.Select(l => l.LiquidId).ToArray();

    private static void Guard(string tag, Action action)
    {
        if (!MedicalInvocation.AppliesSimulation(MedicalInvocation.Resolve())) return;
        try { action(); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[LiquidHooks] '{tag}' callback failed: {ex.Message}"); }
    }
}
