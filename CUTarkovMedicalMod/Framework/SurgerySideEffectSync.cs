using System;
using CUTarkovMedicalMod.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 手术小游戏的副作用与耐久消耗统一走主机裁决。
///
/// v0.6 实机双端日志暴露两类问题：
/// 1. 消毒丢失：<c>SetDisinfect</c> 只写在 <c>ApplyProcedure</c> 的主机本地分支，客机走
///    <see cref="LimbProcedureSync"/> 请求，而主机 handler 用 <see cref="LimbSurgery.StopBleed"/>
///    只清出血、不消毒，于是联机止血后从不消毒。
/// 2. 疼痛/出血/皮肤丢失：切开、缝合、钉骨阶段的增量直接写本地 <c>_limb</c>，而
///    <c>pain</c>/<c>bleedAmount</c>/<c>skinHealth</c> 属于 <c>FieldSync.HealthSynced</c>，
///    会被主机快照覆盖，客机的本地写入既没上报也被冲掉。
/// 3. 耐久不扣：<see cref="SurgeryCost.Consume"/> 等直接 <c>SetCondition</c>，客机日志里
///    每次都从 1 起算（<c>1 → 0.94</c> 反复出现），主机端没有任何记录。
///
/// 这里把三类写入都收敛成「客机提交增量 → 主机写入」：
/// - 副作用按增量（delta）提交，主机在权威状态上累加，不覆盖主机自己的其它改动；
/// - 消毒作为独立动作提交，主机调用原版 <c>Limb.SetDisinfect</c>；
/// - 耐久按「物品网络 id + 扣减量」提交，主机按网络 id 定位自己那份物品再扣。
///   物品在客机与主机是两个实例，必须按网络 id 找，不能按本地对象。
/// </summary>
internal static class SurgerySideEffectSync
{
    private const string Kind = "surgery.side";

    internal static void Install()
    {
        MedicalSync.RegisterKind(Kind, serverHandler: OnServerRequest);
    }

    /// <summary>
    /// 肢体副作用增量：疼痛 += pain、出血 += bleed、皮肤 -= skin。
    /// 单机/主机直接写；客机提交给主机。
    /// </summary>
    internal static void AddLimbDelta(Limb limb, float pain, float bleed, float skin)
    {
        if (limb == null || limb.body == null) return;
        if (pain == 0f && bleed == 0f && skin == 0f) return;

        if (MedicalExecution.IsAuthority)
        {
            Runtime.Simulation.FieldWrites.AddLimbSurgeryDelta(limb, pain, bleed, skin);
            return;
        }

        Submit(limb, new JObject
        {
            ["pain"] = pain,
            ["bleed"] = bleed,
            ["skin"] = skin,
        }, "delta");
    }

    /// <summary>消毒：与原版一致用 SetDisinfect（取最大值，不回退）。</summary>
    internal static void Disinfect(Limb limb, float seconds)
    {
        if (limb == null || limb.body == null || seconds <= 0f) return;

        if (MedicalExecution.IsAuthority)
        {
            Runtime.Simulation.FieldWrites.SetDisinfect(limb, seconds);
            return;
        }

        Submit(limb, new JObject { ["disinfect"] = seconds }, "disinfect");
    }

    /// <summary>把皮肤完整度抬到下限（收尾用）：主机取 Max，不回退。</summary>
    internal static void RaiseSkinFloor(Limb limb, float floor)
    {
        if (limb == null || limb.body == null) return;

        if (MedicalExecution.IsAuthority)
        {
            Runtime.Simulation.FieldWrites.RaiseSkinFloor(limb, floor);
            return;
        }

        Submit(limb, new JObject { ["skinFloor"] = floor }, "skinFloor");
    }

    /// <summary>出血清零（收尾用）。</summary>
    internal static void ClearBleed(Limb limb)
    {
        if (limb == null || limb.body == null) return;

        if (MedicalExecution.IsAuthority)
        {
            Runtime.Simulation.FieldWrites.ClearBleed(limb);
            return;
        }

        Submit(limb, new JObject { ["clearBleed"] = true }, "clearBleed");
    }

    /// <summary>
    /// 缝合进度：出血取 Min(当前, 目标)、皮肤取 Max(当前, 目标)。
    /// 传目标值而不是增量，是因为缝合是「逐步收敛到目标」而不是累加。
    /// </summary>
    internal static void ApplySutureTargets(Limb limb, float bleedTarget, float skinTarget)
    {
        if (limb == null || limb.body == null) return;

        if (MedicalExecution.IsAuthority)
        {
            Runtime.Simulation.FieldWrites.ApplySutureTargets(limb, bleedTarget, skinTarget);
            return;
        }

        Submit(limb, new JObject
        {
            ["bleedCap"] = bleedTarget,
            ["skinFloor"] = skinTarget,
        }, "suture");
    }

    /// <summary>
    /// 骨折内固定进度：boneHealTimer 按比例推进，钉满时解除骨折。
    /// 这两个字段同样属于 FieldSync.HealthSynced，客机不能本地写。
    /// </summary>
    internal static void SetFractureProgress(Limb limb, float healTimer, bool healed)
    {
        if (limb == null || limb.body == null) return;

        if (MedicalExecution.IsAuthority)
        {
            Runtime.Simulation.FieldWrites.SetFractureProgress(limb, healTimer, healed);
            return;
        }

        Submit(limb, new JObject
        {
            ["boneHealTimer"] = healTimer,
            ["healed"] = healed,
        }, "fracture");
    }

    /// <summary>
    /// 手术包 / 修复药耐久消耗。客机不能本地扣（主机的权威耐久会覆盖回来），
    /// 必须按物品网络 id 让主机扣自己那份。
    /// keepFloor 随请求一起提交：手术包要留下限（避免中途归零被销毁），修复药要能扣到 0。
    /// </summary>
    internal static void ConsumeCondition(Item item, float amount, string stage, bool keepFloor = false)
    {
        if (item == null || amount <= 0f) return;

        if (MedicalExecution.IsAuthority)
        {
            SurgeryCost.Consume(item, amount, stage, keepFloor);
            return;
        }

        var syncId = Runtime.Compat.TogetherCompat.ItemSyncIdOf(item);
        if (syncId == 0)
        {
            // 拿不到网络 id 时不能本地扣：主机会把耐久覆盖回满，等于白扣。
            Plugin.Log.LogWarning($"[SurgerySideEffect] drop durability '{stage}': item '{item.id}' has no network id.");
            return;
        }

        try
        {
            MedicalSync.Submit(Kind, new JObject
            {
                ["itemSyncId"] = syncId,
                ["amount"] = amount,
                ["stage"] = stage ?? "",
                ["keepFloor"] = keepFloor,
            });
            Plugin.Log?.LogInfo($"[SurgerySideEffect] submitted durability '{stage}' -{amount:0.###} (itemSyncId={syncId}).");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[SurgerySideEffect] durability '{stage}' submit failed: {ex.Message}");
        }
    }

    private static void Submit(Limb limb, JObject payload, string what)
    {
        try
        {
            if (limb == null || limb.body == null) return;
            var pid = Runtime.Compat.TogetherCompat.PidOf(limb.body) ?? "";
            if (string.IsNullOrEmpty(pid))
            {
                // 与 LimbProcedureSync 一致：客机查不到 pid 时禁止本地结算。
                Plugin.Log.LogWarning($"[SurgerySideEffect] drop {what}: target pid unresolved.");
                return;
            }

            int limbIndex = Array.IndexOf(limb.body.limbs, limb);
            if (limbIndex < 0) return;

            payload["pid"] = pid;
            payload["limbIndex"] = limbIndex;
            MedicalSync.Submit(Kind, payload, pid);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[SurgerySideEffect] {what} submit failed: {ex.Message}");
        }
    }

    private static JObject OnServerRequest(JObject payload)
    {
        try
        {
            if (!MedicalExecution.IsAuthority) return new JObject();

            // 耐久：按网络 id 找主机自己的物品实例。
            var itemSyncId = payload.Value<long?>("itemSyncId") ?? 0;
            if (itemSyncId != 0)
            {
                var amount = payload.Value<float?>("amount") ?? 0f;
                var stage = payload.Value<string>("stage") ?? "";
                var keepFloor = payload.Value<bool?>("keepFloor") ?? false;
                if (amount <= 0f) return new JObject();

                var item = Runtime.Compat.TogetherCompat.ItemOfSyncId(itemSyncId);
                if (item == null)
                {
                    Plugin.Log.LogWarning($"[SurgerySideEffect] durability '{stage}': no item for syncId {itemSyncId}.");
                    return new JObject();
                }
                SurgeryCost.Consume(item, amount, stage, keepFloor);
                return new JObject();
            }

            // 肢体副作用。
            var pid = payload.Value<string>("pid") ?? "";
            int limbIndex = payload.Value<int?>("limbIndex") ?? -1;
            if (limbIndex < 0 || string.IsNullOrEmpty(pid)) return new JObject();

            var body = Runtime.Compat.TogetherCompat.BodyOf(pid);
            if (body == null || body.limbs == null || limbIndex >= body.limbs.Length) return new JObject();

            var limb = body.limbs[limbIndex];
            if (limb == null) return new JObject();

            var disinfect = payload.Value<float?>("disinfect") ?? 0f;
            if (disinfect > 0f)
            {
                Runtime.Simulation.FieldWrites.SetDisinfect(limb, disinfect);
                Plugin.Log?.LogInfo($"[SurgerySideEffect] server disinfect {disinfect:0.###}s on '{pid}' limb {limbIndex}.");
                return new JObject();
            }

            var skinFloor = payload.Value<float?>("skinFloor") ?? 0f;
            if (skinFloor > 0f)
            {
                // 缝合请求同时带 bleedCap，两者一起结算。
                Runtime.Simulation.FieldWrites.ApplySutureTargets(limb,
                    payload.Value<float?>("bleedCap") ?? -1f, skinFloor);
                return new JObject();
            }

            if (payload.Value<bool?>("clearBleed") ?? false)
            {
                Runtime.Simulation.FieldWrites.ClearBleed(limb);
                return new JObject();
            }

            if (payload.ContainsKey("boneHealTimer"))
            {
                Runtime.Simulation.FieldWrites.SetFractureProgress(limb,
                    payload.Value<float?>("boneHealTimer") ?? limb.boneHealTimer,
                    payload.Value<bool?>("healed") ?? false);
                return new JObject();
            }

            Runtime.Simulation.FieldWrites.AddLimbSurgeryDelta(limb,
                payload.Value<float?>("pain") ?? 0f,
                payload.Value<float?>("bleed") ?? 0f,
                payload.Value<float?>("skin") ?? 0f);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[SurgerySideEffect] server apply failed: {ex.Message}");
        }
        return new JObject();
    }
}
