using CUTarkovMedicalMod.Core.Effects;
using CUTarkovMedicalMod.Framework;
using CUTarkovMedicalMod.Runtime.Simulation;
using UnityEngine;

namespace CUTarkovMedicalMod.Runtime.Invocation;

/// <summary>
/// 所有已迁移到 <see cref="EffectCatalog"/> 的注射类物品共用的 useAction。
/// MedicalRegistrar 为目录里的物品绑定到这里，不再需要每个物品各写一个 [MedicalUse]。
/// </summary>
internal static class EffectItemUse
{
    public static void Use(Body body, Item item)
    {
        if (body == null || item == null) return;
        if (!EffectCatalog.TryGetByItem(item.id, out var spec))
        {
            Plugin.Log.LogWarning($"[EffectItemUse] '{item.id}' is bound to the effect catalog but has no definition.");
            return;
        }

        var role = MedicalInvocation.Resolve();
        if (role == InvocationRole.Replay) return;

        // 本机反馈：只有施救者是本机时播放，主机不会替客户端的操作出声。
        if (MedicalInvocation.HealerIsLocalForBodyUse(role)) InjectorSound.Play();

        if (!MedicalInvocation.AppliesSimulation(role)) return;

        EffectRunner.Apply(body, spec);
        Plugin.Log.LogInfo($"[EffectItemUse] '{spec.Id}' used on {body.name} (role={role}).");

        // 与 v0.5 一致：只有执行数值的一端消耗物品，联机时物品删除由 Together 同步。
        try { body.DropItem(item); }
        catch (System.Exception ex) { Plugin.Log.LogWarning($"[EffectItemUse] DropItem failed: {ex.Message}"); }
        Object.Destroy(item.gameObject);
    }
}
