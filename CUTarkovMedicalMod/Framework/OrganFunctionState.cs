using System;
using CUCoreLib.Helpers;
using CUTarkovMedicalMod.Core;
using CUTarkovMedicalMod.Core.Effects;
using CUTarkovMedicalMod.Runtime.Compat;
using CUTarkovMedicalMod.Runtime.Replication;
using CUTarkovMedicalMod.Runtime.Simulation;
using HarmonyLib;
using UnityEngine;
using LoadStage = CUTarkovMedicalMod.Core.Effects.LoadStage;
using OrganStage = CUTarkovMedicalMod.Core.Effects.OrganStage;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// v0.6：肝肾状态的数值存在 <see cref="MedicalBodyState.Organs"/>（随存档持久化、由 StateReplicator 复制给所有客户端），
/// 计算公式在 <see cref="OrganMath"/>（测试工程直接核对）。本组件只负责每秒在主机推进，以及把原版字段的副作用写回 Body。
///
/// v0.5 的数值是这个 MonoBehaviour 的字段：客户端读队友的器官时拿到的是本地新建组件的默认值 100/100，
/// 于是客户端永远判断「没有衰竭」，器官手术打不开（双端日志修订记录 E）。
/// </summary>
internal sealed class OrganFunctionState : MonoBehaviour
{
    internal const float LiverDamageThreshold = OrganMath.LiverDamageThreshold;
    internal const float KidneyDamageThreshold = OrganMath.KidneyDamageThreshold;
    internal const float LiverFailureThreshold = OrganMath.LiverFailureThreshold;
    internal const float KidneyFailureThreshold = OrganMath.KidneyFailureThreshold;
    internal const float MaxLoad = OrganMath.MaxLoad;

    private Body _body = null!;
    private float _elapsed;

    /// <summary>
    /// 只读视图：主机 / 单机读本地状态；客户端读主机复制过来的状态（本机与队友都正确）。
    /// 复制还没到达时返回 null，调用方应按「未知」处理而不是按默认 100/100。
    /// </summary>
    internal static OrganData? Read(Body body)
    {
        if (body == null) return null;
        return StateReplicator.StateFor(body)?.Organs;
    }

    /// <summary>可写组件：只应在主机 / 单机上用于结算；挂上组件后由它每秒推进。</summary>
    internal static OrganFunctionState Get(Body body)
    {
        var state = body.GetComponent<OrganFunctionState>();
        if (state == null) state = body.gameObject.AddComponent<OrganFunctionState>();
        state._body = body;
        return state;
    }

    private OrganData Data => _body.GetStatus<MedicalBodyState>().Organs;

    internal float LiverLoad => Data.LiverLoad;
    internal float KidneyLoad => Data.KidneyLoad;
    internal float LiverIntegrity => Data.LiverIntegrity;
    internal float KidneyIntegrity => Data.KidneyIntegrity;

    internal void Dose(string id, float liver, float kidney, float multiplier = 1f, float window = 0f,
        float minDose = 0f, int minRepeats = 2, float doseMl = 0f)
    {
        if (!MedicalExecution.IsAuthority || _body == null || !_body.alive) return;
        OrganMath.Dose(Data, id, liver, kidney, multiplier, window, minDose, minRepeats, doseMl);
        Touch();
    }

    internal void Support(bool liver)
    {
        if (!MedicalExecution.IsAuthority || _body == null) return;
        OrganMath.Support(Data, liver);
        Touch();
    }

    /// <summary>
    /// CMS / 多功能工具多环节手术的修复结算：只允许在器官低于衰竭阈值、且该器官的修复次数未用尽时执行。
    /// 返回值区分「没衰竭」与「修复次数用尽」，调用方据此提示玩家（不消耗手术包）。
    /// </summary>
    internal RepairResult Repair(bool liver)
    {
        if (!MedicalExecution.IsAuthority || _body == null) return RepairResult.NotFailing;
        var result = OrganMath.Repair(Data, liver);
        if (result == RepairResult.Ok) { Touch(); TogetherCompat.PushHealth(_body); }
        return result;
    }

    /// <summary>
    /// 完全治疗：原版 heal 指令（<c>Body.Heal</c>）之后把肝肾状态一起恢复。
    /// 写成静态方法是为了不依赖推进组件是否已经挂上（世界生成阶段也会调用 <c>Body.Heal</c>）。
    /// </summary>
    internal static void HealState(Body? body)
    {
        if (!MedicalExecution.IsAuthority || body == null) return;
        var state = body.GetStatus<MedicalBodyState>();
        OrganMath.Heal(state.Organs);
        state.Revision++;
        TogetherCompat.PushHealth(body);
    }

    private void Touch() => _body.GetStatus<MedicalBodyState>().Revision++;

    private void Update()
    {
        if (_body == null || !_body.alive ||
            (WorldGeneration.world != null && (WorldGeneration.world.generatingWorld || WorldGeneration.world.cutsceneActive))) return;

        // v0.6：只在主机推进。v0.5 认为肢体健康是客户端权威，所以让客户端自己结算肌肉损耗、主机跳过远程玩家；
        // 实测 Together 5.5.5 的肢体 muscleHealth 在 HealthSync 里由主机下发（CharacterLimbHealthState.Apply），
        // 客户端改了会被覆盖，所以统一由主机结算并下发。
        if (!MedicalExecution.IsAuthority) return;

        _elapsed += Time.deltaTime;
        if (_elapsed < 1f) return;
        float dt = Mathf.Min(_elapsed, 2f);
        _elapsed = 0f;

        var o = Data;
        if (OrganMath.IsDefault(o) && !HasExternalStress()) return;

        // 诊断（排查器官完整度突然归零）：记录这一秒推进前后的完整度、负担与触发侵蚀的身体数值。
        float liverBefore = o.LiverIntegrity;
        float kidneyBefore = o.KidneyIntegrity;
        float liverLoadBefore = o.LiverLoad;
        float kidneyLoadBefore = o.KidneyLoad;
        var v = Vitals();

        OrganMath.TickSecond(o, v, dt);

        float liverDrop = liverBefore - o.LiverIntegrity;
        float kidneyDrop = kidneyBefore - o.KidneyIntegrity;
        float liverLoadDelta = o.LiverLoad - liverLoadBefore;
        float kidneyLoadDelta = o.KidneyLoad - kidneyLoadBefore;

        // 触发条件补齐了「负担变化」这一维度。
        // 之前只看完整度下跌 > 0.5，而负担 0→155 的过程对应损耗只有 0.1~0.2/秒，
        // 全程低于阈值，于是「开局正常、后来突然归零」的关键累积期一条日志都没有。
        bool integrityEvent = liverDrop > 0.5f || kidneyDrop > 0.5f ||
                              o.LiverIntegrity <= 0f || o.KidneyIntegrity <= 0f;
        // 负担单秒变化超过 2 视为异常堆积（正常用药一次也是几十，需要能看到）。
        bool loadEvent = Mathf.Abs(liverLoadDelta) > 2f || Mathf.Abs(kidneyLoadDelta) > 2f;
        // 跨档位也要留痕：进入 Severe / Overdrawn 是完整度开始快速下跌的分界点。
        bool stageEvent = OrganMath.LoadStageOf(liverLoadBefore) != OrganMath.LoadStageOf(o.LiverLoad) ||
                          OrganMath.LoadStageOf(kidneyLoadBefore) != OrganMath.LoadStageOf(o.KidneyLoad);

        if (integrityEvent || loadEvent || stageEvent)
        {
            Plugin.Log.LogInfo($"[OrganDiag] body={_body.name} dt={dt:0.##} " +
                               $"liver {liverBefore:0.##}→{o.LiverIntegrity:0.##} (drop {liverDrop:0.##}) " +
                               $"kidney {kidneyBefore:0.##}→{o.KidneyIntegrity:0.##} (drop {kidneyDrop:0.##}) " +
                               $"load L={o.LiverLoad:0.##} (Δ{liverLoadDelta:+0.##;-0.##;0}) " +
                               $"K={o.KidneyLoad:0.##} (Δ{kidneyLoadDelta:+0.##;-0.##;0}) " +
                               $"stage L={OrganMath.LoadStageOf(o.LiverLoad)} K={OrganMath.LoadStageOf(o.KidneyLoad)} " +
                               $"vitals hunger={v.Hunger:0.##} thirst={v.Thirst:0.##} " +
                               $"bloodO2={v.BloodOxygen:0.##} septic={v.SepticShock:0.##} " +
                               $"venom={v.VenomTotal:0.##} bloodVol={v.BloodVolume:0.##}");
        }

        float liverDamage = OrganMath.LiverSeverity(o.LiverIntegrity);
        float kidneyDamage = OrganMath.KidneySeverity(o.KidneyIntegrity);
        bool liverFailure = o.LiverIntegrity < LiverFailureThreshold;
        bool kidneyFailure = o.KidneyIntegrity < KidneyFailureThreshold;

        // 持续副作用：肝损伤消耗体力、抑制食欲；肾损伤加剧口渴。
        _body.energy = Mathf.Max(0f, _body.energy - liverDamage * 0.06f * dt);
        _body.hunger = Mathf.Max(0f, _body.hunger - liverDamage * 0.03f * dt);
        _body.thirst -= kidneyDamage * 0.12f * dt;

        // 衰竭期急性症状：肝内出血、肾性尿毒症。内出血交给原版机制处理。
        if (liverFailure)
            _body.internalBleeding = Mathf.Clamp(_body.internalBleeding + 0.2f * dt, 0f, 100f);
        if (kidneyFailure)
            _body.thirst -= 0.3f * dt;

        ApplyMuscleLoss(OrganMath.MuscleLossRate(o), dt);
        Touch();
    }

    private bool HasExternalStress() =>
        _body.venomTotal > 0f || _body.septicShock > 0f ||
        _body.bloodVolume < OrganMath.LowBloodVolumeThreshold ||
        _body.thirst < OrganMath.ThirstStressThreshold ||
        _body.hunger < OrganMath.HungerStressThreshold ||
        _body.bloodOxygen < OrganMath.HypoxiaThreshold;

    private BodyVitals Vitals() => VitalsOf(_body);

    /// <summary>读取原版身体数值快照：主机结算与健康面板的「当前影响因素」共用同一份。</summary>
    internal static BodyVitals VitalsOf(Body body) => new()
    {
        VenomTotal = body.venomTotal,
        SepticShock = body.septicShock,
        BloodVolume = body.bloodVolume,
        Thirst = body.thirst,
        Hunger = body.hunger,
        BloodOxygen = body.bloodOxygen,
    };

    /// <summary>按每秒总速率损耗全身肌肉（平摊到所有未截肢肢体）。</summary>
    private void ApplyMuscleLoss(float totalPerSecond, float dt)
    {
        if (totalPerSecond <= 0f || _body.limbs == null) return;
        int count = 0;
        foreach (var limb in _body.limbs) if (limb != null && !limb.dismembered) count++;
        if (count <= 0) return;
        float perLimb = totalPerSecond / count * dt;
        foreach (var limb in _body.limbs)
        {
            if (limb == null || limb.dismembered) continue;
            limb.muscleHealth = Mathf.Max(0f, limb.muscleHealth - perLimb);
        }
    }

    internal static LoadStage LoadStageOf(float load) => OrganMath.LoadStageOf(load);
    internal static OrganStage StageOf(bool liver, float integrity) => OrganMath.StageOf(liver, integrity);
    internal static float LiverSeverity(float integrity) => OrganMath.LiverSeverity(integrity);
    internal static float KidneySeverity(float integrity) => OrganMath.KidneySeverity(integrity);
}

/// <summary>主机：有器官负担的 Body 读档后补挂推进组件（状态由 CUCoreLib 从存档恢复，组件不会）。</summary>
[HarmonyPatch(typeof(Body), "HandlePeriodicChecks")]
internal static class OrganRunnerAttachPatch
{
    private static void Postfix(Body __instance)
    {
        if (__instance == null || !MedicalExecution.IsAuthority) return;
        if (__instance.GetComponent<OrganFunctionState>() != null) return;
        try
        {
            if (!OrganMath.IsDefault(__instance.GetStatus<MedicalBodyState>().Organs))
                OrganFunctionState.Get(__instance);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogDebug($"[OrganFunctionState] attach failed: {ex.Message}");
        }
    }
}

[HarmonyPatch(typeof(Body), "HandlePeriodicChecks")]
internal static class OrganClottingPatch
{
    private static void Prefix(Body __instance, out float __state)
        => __state = PeriodicChecks.Second(__instance);

    private static void Postfix(Body __instance, float __state)
    {
        // 原版只在 secondCheckTime 越过 1 秒时重置凝血速度；只在那一帧补一次器官惩罚，避免每帧复利叠乘。
        if (!MedicalExecution.IsAuthority || !PeriodicChecks.SecondTicked(__instance, __state)) return;
        var o = OrganFunctionState.Read(__instance);
        if (o != null) __instance.bleedClottingSpeed *= 1f - 0.6f * OrganMath.LiverSeverity(o.LiverIntegrity);
    }
}

/// <summary>
/// 肾脏负责清除毒素：原版在 HandleBody 中把 venomTotal 每帧往 0 拉 dt/10.5，
/// 这里按肾脏完好度把其中一部分补回去，完好度越低毒素排得越慢。
/// </summary>
[HarmonyPatch(typeof(Body), "HandleBody")]
internal static class OrganToxinClearancePatch
{
    private static void Postfix(Body __instance)
    {
        if (!MedicalExecution.IsAuthority || __instance == null || __instance.venomTotal <= 0f) return;
        var o = OrganFunctionState.Read(__instance);
        if (o == null) return;

        float dt = Time.deltaTime;
        float add = 0f;
        if (o.KidneyIntegrity < OrganMath.KidneyDamageThreshold)
        {
            float factor = Mathf.Clamp((o.KidneyIntegrity - OrganMath.KidneyFailureThreshold) / 55f, 0.08f, 1f);
            add += (1f - factor) * (dt / 10.5f);
        }
        if (o.LiverIntegrity < OrganMath.LiverFailureThreshold)
        {
            add += dt / 10.5f;
            add += 0.2f * dt;
        }
        if (add > 0f)
            __instance.venomTotal = Mathf.Min(999f, __instance.venomTotal + add);
    }
}

/// <summary>
/// 术后虚弱：每次器官手术后耐力上限 −20%，持续 10 分钟（遏制「无脑手术包恢复」）。
/// 原版每帧都会把耐力恢复回自然上限，所以裁剪也必须每帧做；
/// stamina 属于主机权威字段，只有主机裁剪，客户端由 HealthSync 同步结果。
/// 原版字段只经 FieldWrites 写入。
/// </summary>
[HarmonyPatch(typeof(Body), "Update")]
internal static class OrganStaminaPenaltyPatch
{
    private static void Postfix(Body __instance)
    {
        if (__instance == null || !MedicalExecution.IsAuthority) return;
        var o = OrganFunctionState.Read(__instance);
        if (o == null || o.StaminaPenalty <= 0f) return;

        float cap = OrganMath.StaminaCapWithPenalty(
            OrganMath.NaturalStaminaCap,
            StaminaCapBonusManager.GetTopBonus(__instance),
            OrganMath.PostRepairStaminaPenalty);
        FieldWrites.ClampStamina(__instance, cap);
    }
}

[HarmonyPatch(typeof(Body), "HandleCirculation")]
internal static class OrganStaminaPatch
{
    private static void Prefix(Body __instance, out float __state) => __state = __instance.stamina;
    private static void Postfix(Body __instance, float __state)
    {
        if (!MedicalExecution.IsAuthority || __instance.stamina <= __state) return;
        var o = OrganFunctionState.Read(__instance);
        if (o != null) __instance.stamina -= (__instance.stamina - __state) * 0.5f * OrganMath.KidneySeverity(o.KidneyIntegrity);
    }
}
