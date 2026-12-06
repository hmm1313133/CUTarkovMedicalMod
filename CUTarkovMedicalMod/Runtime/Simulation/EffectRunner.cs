using System;
using System.Collections.Generic;
using CUCoreLib.Helpers;
using CUTarkovMedicalMod.Core;
using CUTarkovMedicalMod.Core.Effects;
using CUTarkovMedicalMod.Framework;
using CUTarkovMedicalMod.Runtime.Compat;
using UnityEngine;

namespace CUTarkovMedicalMod.Runtime.Simulation;

/// <summary>
/// 只在主机（或单机）推进效果、修改数值。不调用任何界面、音效、屏幕效果。
/// 每个 Body 一个组件，挂在 Body 自己的 GameObject 上。
/// </summary>
public sealed class EffectRunner : MonoBehaviour
{
    private const float NoteTick = 0.25f;

    private Body _body = null!;
    private float _noteAccumulator;
    private bool _hadEffects;

    /// <summary>
    /// 已向多来源管理器（耐力上限 / 耐力恢复）登记过的 "效果id|op" （运行时，不存档）。
    /// 这些管理器是静态表并按 Time.time 过期，读档后为空；维持时发现未登记会重新登记剩余时长。
    /// </summary>
    private readonly HashSet<string> _registered = new(StringComparer.Ordinal);

    /// <summary>当前正在处理的实例作用的肢体下标（<see cref="LimbFilter.Target"/> 用）；-1 表示没有目标肢体。</summary>
    private int _targetLimb = -1;

    public static EffectRunner Ensure(Body body)
    {
        var runner = body.gameObject.GetComponent<EffectRunner>();
        if (runner == null) runner = body.gameObject.AddComponent<EffectRunner>();
        runner._body = body;
        return runner;
    }

    /// <summary>
    /// 注射。效果不存在（或已结束）时新建并执行 OnFirstApply、OnApply；仍在进行时撤销生效中的操作、
    /// 执行 OnRefresh、OnRepeatApply、OnApply，从第一个阶段重新开始。
    /// 叠加型效果（Stacking）每次都新建一个独立实例；有随机结果的效果在新建时由主机掷骰。
    /// </summary>
    public static void Apply(Body body, EffectSpec spec, int limbIndex = -1)
    {
        if (body == null || spec == null) return;
        var state = body.GetStatus<MedicalBodyState>();
        var runner = Ensure(body);
        if (!spec.PerLimb) limbIndex = -1;
        runner._targetLimb = limbIndex;
        var singleKey = spec.PerLimb ? $"{spec.Id}@{limbIndex}" : spec.Id;

        if (!spec.Stacking && state.Effects.TryGetValue(singleKey, out var existing) && !existing.Completed &&
            EffectCatalog.TryResolve(existing, out var resolvedExisting))
        {
            runner.RevertAll(resolvedExisting, existing);
            runner.RunActions(existing, spec.OnRefresh);
            existing.Phase = 0;
            existing.Elapsed = 0f;
            existing.Completed = false;
            existing.InjectionCount++;
            existing.Accumulators.Clear();
            existing.OpenedWindows.Clear();
            existing.LimbLast.Clear();
            existing.Snapshots.Clear();
            runner.RunActions(existing, spec.OnRepeatApply);
            runner.RunActions(existing, spec.OnApply);
            FieldWrites.Log($"[EffectRunner] '{spec.Id}' refreshed on {body.name} (injection #{existing.InjectionCount}).");
        }
        else
        {
            var key = spec.Stacking ? $"{spec.Id}#{state.NextInstanceId++}" : singleKey;
            var instance = new EffectInstance { Id = spec.Id, Key = key, LimbIndex = limbIndex };
            if (spec.Outcomes.Count > 0)
            {
                // 主机掷骰；结果写进实例状态，存档与复制都保留，读档不重抽。
                instance.Outcome = EffectCatalog.PickOutcome(spec, UnityEngine.Random.Range(0, EffectCatalog.TotalWeight(spec)));
                FieldWrites.Log($"[EffectRunner] '{spec.Id}' rolled outcome '{spec.Outcomes[instance.Outcome].Id}'.");
            }
            state.Effects[key] = instance;
            runner.RunActions(instance, spec.OnFirstApply);
            runner.RunActions(instance, spec.OnApply);
            FieldWrites.Log($"[EffectRunner] '{spec.Id}' applied on {body.name} as '{key}'.");
        }

        state.Revision++;
        TogetherCompat.PushHealth(body);
    }

    private void Awake()
    {
        _body = GetComponent<Body>();
        if (_body == null) Destroy(this);
    }

    private void Update()
    {
        if (_body == null || !MedicalExecution.IsAuthority) return;
        var state = _body.GetStatus<MedicalBodyState>();
        if (state.Effects.Count == 0)
        {
            // 最后一个效果移除后再写一次公式贡献（负重等），避免残留。
            if (_hadEffects) { _hadEffects = false; MedicalFormula.Apply(_body); }
            return;
        }
        _hadEffects = true;

        var dt = Time.deltaTime;
        bool changed = false;
        bool pushHealth = false;
        List<string>? finished = null;
        var entered = new List<int>();

        _noteAccumulator += dt;
        bool tickNotes = _noteAccumulator >= NoteTick;
        float noteDt = tickNotes ? _noteAccumulator : 0f;
        if (tickNotes) _noteAccumulator = 0f;

        foreach (var kv in state.Effects)
        {
            var instance = kv.Value;
            if (string.IsNullOrEmpty(instance.Key)) instance.Key = kv.Key;
            _targetLimb = instance.LimbIndex;
            if (!EffectCatalog.TryResolve(instance, out var spec))
            {
                (finished ??= new List<string>()).Add(kv.Key);
                continue;
            }

            if (tickNotes && instance.Notes.Count > 0)
            {
                foreach (var n in instance.Notes) n.Remaining -= noteDt;
                if (instance.Notes.RemoveAll(n => n.Remaining <= 0f) > 0) changed = true;
            }

            if (instance.Completed)
            {
                if (instance.Notes.Count == 0) (finished ??= new List<string>()).Add(kv.Key);
                continue;
            }

            entered.Clear();
            bool complete = EffectTimeline.Advance(spec, ref instance.Phase, ref instance.Elapsed, dt, entered);
            if (entered.Count > 0) changed = true;

            if (complete)
            {
                RevertAll(spec, instance);
                RunActions(instance, spec.OnComplete);
                instance.Completed = true;
                changed = true;
                pushHealth = true;
                FieldWrites.Log($"[EffectRunner] '{spec.Id}' completed on {_body.name}.");
                continue;
            }

            if (Reconcile(spec, instance)) { changed = true; pushHealth = true; }

            foreach (var p in entered)
                if (spec.Phases[p].OnEnter.Count > 0) { RunActions(instance, spec.Phases[p].OnEnter); pushHealth = true; }

            foreach (var w in EffectTimeline.OpenWindows(spec, instance.Phase, instance.Elapsed))
            {
                if (instance.OpenedWindows.Contains(w.Id)) continue;
                instance.OpenedWindows.Add(w.Id);
                changed = true;
                if (w.OnOpen.Count > 0) { RunActions(instance, w.OnOpen); pushHealth = true; }
            }

            Maintain(spec, instance, dt);
        }

        if (finished != null)
        {
            foreach (var id in finished) state.Effects.Remove(id);
            changed = true;
        }

        MedicalFormula.Apply(_body);
        if (changed) state.Revision++;
        if (pushHealth) TogetherCompat.PushHealth(_body);
    }

    // ------------------------------------------------------------------ 持续操作

    /// <summary>对比「应生效」与「已生效」：进入新操作、撤销离开的操作。返回是否有变化。</summary>
    private bool Reconcile(EffectSpec spec, EffectInstance instance)
    {
        var desired = EffectTimeline.ActiveOps(spec, instance.Phase, instance.Elapsed, instance.InjectionCount);
        var desiredKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var d in desired) desiredKeys.Add(d.Key);
        bool changed = false;

        List<string>? leaving = null;
        foreach (var key in instance.Active.Keys)
            if (!desiredKeys.Contains(key)) (leaving ??= new List<string>()).Add(key);
        if (leaving != null)
            foreach (var key in leaving)
            {
                var op = FindOp(spec, key);
                if (op != null)
                {
                    if (op.SnapOnLeave) SnapToEnd(key, op, instance.Active[key], instance);
                    Revert(spec, key, op, instance.Active[key], instance);
                }
                instance.Active.Remove(key);
                instance.Accumulators.Remove(key);
                changed = true;
            }

        foreach (var d in desired)
        {
            if (instance.Active.ContainsKey(d.Key)) continue;
            instance.Active[d.Key] = Enter(spec, d.Key, d.Value, instance);
            instance.Accumulators[d.Key] = 0f;
            changed = true;
        }
        return changed;
    }

    private float Enter(EffectSpec spec, string key, OpSpec op, EffectInstance instance)
    {
        switch (op.Kind)
        {
            case OpKind.JumpScale:
            {
                var baseline = FieldWrites.GetJumpSpeed(_body);
                FieldWrites.SetJumpSpeed(_body, baseline * (1f + op.A));
                return baseline;
            }
            case OpKind.StaminaCapBonus:
                if (instance.StaminaBaseline <= 0f) instance.StaminaBaseline = FieldWrites.GetStamina(_body);
                Register(spec, key, op, instance);
                return 0f;
            case OpKind.StaminaRecoveryBonus:
                Register(spec, key, op, instance);
                return 0f;
            case OpKind.StaminaCapFixed:
                return FieldWrites.GetStamina(_body);
            case OpKind.StimulantMultiplier:
                FieldWrites.SetStimulantMultiplier(_body, op.A);
                return 0f;
            case OpKind.TemperatureDrift:
                if (float.IsNaN(instance.TemperatureBaseline) &&
                    FieldWrites.TryGet(_body, BodyField.Temperature, out var t))
                    instance.TemperatureBaseline = t;
                return 0f;
            case OpKind.MuscleDamageReduction:
                instance.LimbLast.Clear();
                ForEachLimb(LimbFilter.All, (i, limb) => instance.LimbLast[i] = limb.muscleHealth);
                return 0f;
            case OpKind.ImmunityBonus:
                Register(spec, key, op, instance);
                return 0f;
            case OpKind.ImmunityReduction:
                ImmunityReductionManager.AddReduction(_body, op.A,
                    Math.Max(0.1f, EffectTimeline.PhaseRemaining(spec, instance.Phase, instance.Elapsed)));
                return 0f;
            case OpKind.LimbFieldLinearClear:
                ForEachLimb(op.Limbs, (i, limb) =>
                {
                    if (FieldWrites.TryGetLimb(limb, op.Field, out var v)) instance.Snapshots[key + "|" + i] = v;
                });
                return 0f;
            case OpKind.FieldScaleFromSnapshot:
            case OpKind.FieldLerpFromSnapshot:
                return FieldWrites.TryGet(_body, op.Field, out var snap) ? snap : 0f;
            case OpKind.LimbFieldScaleFromSnapshot:
                ForEachLimb(op.Limbs, (i, limb) =>
                {
                    if (FieldWrites.TryGetLimb(limb, op.Field, out var v)) instance.Snapshots[key + "|" + i] = v;
                });
                return 0f;
            case OpKind.StackingSpeedBoost:
                FieldWrites.SetStimulantMultiplier(_body, FieldWrites.GetStimulantMultiplier(_body) + op.A);
                FieldWrites.SetJumpSpeed(_body, FieldWrites.GetJumpSpeed(_body) * (1f + op.B));
                return 0f;
            default:
                // 管视、颤抖属于本机屏幕效果，由表现层根据复制来的状态处理；负重由公式汇总。
                return 0f;
        }
    }

    /// <summary>当前窗口（或阶段）的进度 [0, 1]：用于从快照线性过渡的操作。</summary>
    private static float Progress(EffectSpec spec, string key, EffectInstance instance)
    {
        var parts = key.Split(':');
        if (parts.Length == 3 && parts[0] == "w")
        {
            var w = spec.FindWindow(parts[1]);
            if (w != null && w.Duration > 0f) return Mathf.Clamp01((instance.Elapsed - w.Start) / w.Duration);
        }
        if (instance.Phase >= 0 && instance.Phase < spec.Phases.Count && spec.Phases[instance.Phase].Duration > 0f)
            return Mathf.Clamp01(instance.Elapsed / spec.Phases[instance.Phase].Duration);
        return 1f;
    }

    /// <summary>按定义顺序维持生效中的操作（例如先限制耐力上限，再加耐力恢复，与 v0.5 一致）。</summary>
    private void Maintain(EffectSpec spec, EffectInstance instance, float dt)
    {
        foreach (var d in EffectTimeline.ActiveOps(spec, instance.Phase, instance.Elapsed, instance.InjectionCount))
        {
            if (!instance.Active.TryGetValue(d.Key, out var baseline)) continue;
            var op = d.Value;
            if (op.RequireAlive && !FieldWrites.IsAlive(_body)) continue;
            try
            {
                MaintainOne(spec, d.Key, op, baseline, instance, dt);
            }
            catch (Exception ex)
            {
                FieldWrites.Warn($"[EffectRunner] op {op.Kind} on '{spec.Id}' failed", ex);
            }
        }
    }

    private void MaintainOne(EffectSpec spec, string key, OpSpec op, float baseline, EffectInstance instance, float dt)
    {
        switch (op.Kind)
        {
            case OpKind.StimulantMultiplier:
                FieldWrites.SetStimulantMultiplier(_body, op.A);
                break;

            case OpKind.StaminaCapBonus:
            {
                if (!_registered.Contains(spec.Id + "|" + key)) Register(spec, key, op, instance);
                if (!StaminaCapBonusManager.IsTopSource(_body, spec.Id)) break;
                var stamina = FieldWrites.GetStamina(_body);
                if (stamina > instance.StaminaBaseline) instance.StaminaBaseline = stamina;
                var cap = instance.StaminaBaseline * (1f + op.A);
                if (stamina > cap) FieldWrites.SetStamina(_body, cap);
                break;
            }

            case OpKind.StaminaRecoveryBonus:
                if (!_registered.Contains(spec.Id + "|" + key)) Register(spec, key, op, instance);
                if (StaminaBonusManager.IsTopSource(_body, spec.Id))
                    FieldWrites.SetStamina(_body, FieldWrites.GetStamina(_body) + FieldWrites.StaminaRecoveryRate(_body) * dt * op.A);
                break;

            case OpKind.StaminaCapFixed:
            {
                var cap = baseline * op.A;
                if (FieldWrites.GetStamina(_body) > cap) FieldWrites.SetStamina(_body, cap);
                break;
            }

            case OpKind.StaminaRecoveryPenalty:
                FieldWrites.SetStamina(_body, FieldWrites.GetStamina(_body) - FieldWrites.StaminaRecoveryRate(_body) * dt * op.A);
                break;

            case OpKind.FieldRate:
                if (FieldWrites.TryGet(_body, op.Field, out var rateValue))
                    FieldWrites.TrySet(_body, op.Field, EffectTimeline.Clamp(rateValue + op.A * dt, op.Min, op.Max));
                break;

            case OpKind.BloodVolumeLiters:
            {
                // 按「游戏显示的升数」给血容量：A 升/秒 ÷ 每内部单位升数 = 内部刻度/秒（角色 bloodScale 不同，换算不同）。
                var perUnit = FieldWrites.BloodLitersPerUnit(_body);
                if (perUnit <= 0f) break;
                if (!FieldWrites.TryGet(_body, BodyField.BloodVolume, out var bv)) break;
                var next = bv + op.A / perUnit * dt;
                FieldWrites.TrySet(_body, BodyField.BloodVolume,
                    op.Soft ? EffectTimeline.SoftClamp(bv, next, op.Min, op.Max)
                            : EffectTimeline.Clamp(next, op.Min, op.Max));
                break;
            }

            case OpKind.FieldTick:
            {
                int n = Tick(instance, key, dt, op.Interval);
                for (int i = 0; i < n; i++)
                {
                    if (!FieldWrites.TryGet(_body, op.Field, out var before)) break;
                    FieldWrites.TrySet(_body, op.Field, Step(before, op));
                }
                break;
            }

            case OpKind.LimbFieldTick:
            {
                int n = Tick(instance, key, dt, op.Interval);
                if (n == 0) break;
                ForEachLimb(op.Limbs, (_, limb) =>
                {
                    for (int i = 0; i < n; i++)
                    {
                        if (!FieldWrites.TryGetLimb(limb, op.Field, out var before)) return;
                        FieldWrites.TrySetLimb(limb, op.Field, Step(before, op));
                    }
                });
                break;
            }

            case OpKind.FieldCap:
            {
                if (op.Interval > 0f && Tick(instance, key, dt, op.Interval) == 0) break;
                if (FieldWrites.TryGet(_body, op.Field, out var capValue) && capValue > op.A)
                    FieldWrites.TrySet(_body, op.Field, op.A);
                break;
            }

            case OpKind.FieldSet:
                FieldWrites.TrySet(_body, op.Field, op.A);
                break;

            case OpKind.FieldEqualsPhaseRemaining:
                FieldWrites.TrySet(_body, op.Field, EffectTimeline.PhaseRemaining(spec, instance.Phase, instance.Elapsed));
                break;

            case OpKind.TemperatureDrift:
            {
                if (float.IsNaN(instance.TemperatureBaseline)) break;
                if (!FieldWrites.TryGet(_body, BodyField.Temperature, out var temp)) break;
                var bound = instance.TemperatureBaseline + op.B;
                var next = temp + op.A * dt;
                FieldWrites.TrySet(_body, BodyField.Temperature, op.A < 0f ? Mathf.Max(bound, next) : Mathf.Min(bound, next));
                break;
            }

            case OpKind.BlockBleeding:
                FieldWrites.SetBlockedBleeding(_body, true);
                break;

            case OpKind.MuscleDamageReduction:
                ForEachLimb(LimbFilter.All, (i, limb) =>
                {
                    var cur = limb.muscleHealth;
                    if (!instance.LimbLast.TryGetValue(i, out var last)) { instance.LimbLast[i] = cur; return; }
                    if (cur < last)
                    {
                        var reduced = cur + (last - cur) * op.A;
                        FieldWrites.TrySetLimb(limb, BodyField.LimbMuscleHealth, reduced);
                        instance.LimbLast[i] = reduced;
                    }
                    else if (cur > last)
                    {
                        instance.LimbLast[i] = cur;
                    }
                });
                break;

            case OpKind.LimbFieldRate:
                ForEachLimb(op.Limbs, (_, limb) =>
                {
                    if (FieldWrites.TryGetLimb(limb, op.Field, out var before))
                        FieldWrites.TrySetLimb(limb, op.Field, EffectTimeline.Clamp(before + op.A * dt, op.Min, op.Max));
                });
                break;

            case OpKind.LimbFieldFloorTick:
            {
                if (Tick(instance, key, dt, op.Interval) == 0) break;
                ForEachLimb(op.Limbs, (_, limb) =>
                {
                    if (FieldWrites.TryGetLimb(limb, op.Field, out var before) && before < op.A)
                        FieldWrites.TrySetLimb(limb, op.Field, op.A);
                });
                break;
            }

            case OpKind.LimbFieldLinearClear:
            {
                int n = Tick(instance, key, dt, op.Interval);
                if (n == 0) break;
                ForEachLimb(op.Limbs, (i, limb) =>
                {
                    if (!instance.Snapshots.TryGetValue(key + "|" + i, out var snap)) return;
                    if (!FieldWrites.TryGetLimb(limb, op.Field, out var cur)) return;
                    FieldWrites.TrySetLimb(limb, op.Field, Math.Max(0f, cur - snap * op.A * n));
                });
                break;
            }

            case OpKind.ImmunityBonus:
                if (!_registered.Contains(spec.Id + "|" + key)) Register(spec, key, op, instance);
                break;

            case OpKind.FieldScaleFromSnapshot:
            {
                var ratio = 1f - (1f - op.B) * Progress(spec, key, instance);
                FieldWrites.TrySet(_body, op.Field, baseline * ratio);
                break;
            }

            case OpKind.LimbFieldScaleFromSnapshot:
            {
                var ratio = 1f - (1f - op.B) * Progress(spec, key, instance);
                ForEachLimb(op.Limbs, (i, limb) =>
                {
                    if (instance.Snapshots.TryGetValue(key + "|" + i, out var snap))
                        FieldWrites.TrySetLimb(limb, op.Field, snap * ratio);
                });
                break;
            }

            case OpKind.FieldLerpFromSnapshot:
                FieldWrites.TrySet(_body, op.Field, Mathf.Lerp(baseline, op.A, Progress(spec, key, instance)));
                break;

            case OpKind.LimbFieldFrameLerp:
                ForEachLimb(op.Limbs, (_, limb) =>
                {
                    if (FieldWrites.TryGetLimb(limb, op.Field, out var v))
                        FieldWrites.TrySetLimb(limb, op.Field, Mathf.Lerp(v, v * op.B, op.A));
                });
                break;

            case OpKind.FieldTowards:
            {
                if (!FieldWrites.TryGet(_body, op.Field, out var cur)) break;
                var diff = op.B - cur;
                if (Mathf.Abs(diff) <= 0.01f) break;
                var step = Mathf.Sign(diff) * op.A * dt;
                FieldWrites.TrySet(_body, op.Field, Mathf.Abs(step) >= Mathf.Abs(diff) ? op.B : cur + step);
                break;
            }

            case OpKind.Pacemaker:
                if (FieldWrites.InCardiacArrest(_body))
                {
                    FieldWrites.TrySet(_body, BodyField.FibrillationProgress, 0f);
                    FieldWrites.TrySetFlag(_body, BodyField.FibrillationForced, false);
                    FieldWrites.TrySet(_body, BodyField.HeartRate, op.A);
                }
                break;

            case OpKind.ClearForcedFibrillation:
                FieldWrites.TrySetFlag(_body, BodyField.FibrillationForced, false);
                break;
        }
    }

    private static float Step(float before, OpSpec op)
    {
        var after = before + op.A;
        return op.Soft ? EffectTimeline.SoftClamp(before, after, op.Min, op.Max) : EffectTimeline.Clamp(after, op.Min, op.Max);
    }

    private static int Tick(EffectInstance instance, string key, float dt, float interval)
    {
        instance.Accumulators.TryGetValue(key, out var acc);
        int n = EffectTimeline.Ticks(ref acc, dt, interval <= 0f ? 1f : interval);
        instance.Accumulators[key] = acc;
        return n;
    }

    private void Register(EffectSpec spec, string key, OpSpec op, EffectInstance instance)
    {
        var remaining = Math.Max(0.1f, EffectTimeline.PhaseRemaining(spec, instance.Phase, instance.Elapsed));
        if (op.Kind == OpKind.StaminaCapBonus) StaminaCapBonusManager.AddBonus(_body, op.A, remaining, spec.Id);
        else if (op.Kind == OpKind.StaminaRecoveryBonus) StaminaBonusManager.AddBonus(_body, op.A, remaining, spec.Id);
        else if (op.Kind == OpKind.ImmunityBonus)
            ImmunityBonusManager.AddBonus(_body, op.A, op.Interval > 0f ? Math.Min(op.Interval, remaining) : remaining, spec.Id);
        _registered.Add(spec.Id + "|" + key);
    }

    /// <summary>窗口自然结束：把从快照缩放的值精确设为 快照 × B（v0.5 布洛芬 / 利巴汀的收尾写法）。</summary>
    private void SnapToEnd(string key, OpSpec op, float baseline, EffectInstance instance)
    {
        switch (op.Kind)
        {
            case OpKind.FieldScaleFromSnapshot:
                FieldWrites.TrySet(_body, op.Field, baseline * op.B);
                break;
            case OpKind.LimbFieldScaleFromSnapshot:
                ForEachLimb(op.Limbs, (i, limb) =>
                {
                    if (instance.Snapshots.TryGetValue(key + "|" + i, out var snap))
                        FieldWrites.TrySetLimb(limb, op.Field, snap * op.B);
                });
                break;
        }
    }

    private void Revert(EffectSpec spec, string key, OpSpec op, float baseline, EffectInstance instance)
    {
        switch (op.Kind)
        {
            case OpKind.JumpScale:
                if (baseline > 0f) FieldWrites.SetJumpSpeed(_body, baseline);
                break;
            case OpKind.StaminaCapBonus:
                StaminaCapBonusManager.ClearBonus(_body, spec.Id);
                _registered.Remove(spec.Id + "|" + key);
                break;
            case OpKind.StaminaRecoveryBonus:
                StaminaBonusManager.ClearBonus(_body, spec.Id);
                _registered.Remove(spec.Id + "|" + key);
                break;
            case OpKind.StimulantMultiplier:
                FieldWrites.SetStimulantMultiplier(_body, 0f);
                break;
            case OpKind.BlockBleeding:
                FieldWrites.SetBlockedBleeding(_body, false);
                break;
            case OpKind.MuscleDamageReduction:
                instance.LimbLast.Clear();
                break;
            case OpKind.ImmunityBonus:
                ImmunityBonusManager.ClearBonus(_body, spec.Id);
                _registered.Remove(spec.Id + "|" + key);
                break;
            case OpKind.ImmunityReduction:
                // v0.5 Cleanup 调用 ClearReductions，清除该 Body 的所有免疫减幅（不区分来源）。
                ImmunityReductionManager.ClearReductions(_body);
                break;
            case OpKind.StackingSpeedBoost:
                // v0.5：stimulantMultiplier = Max(0, -0.2)，jumpSpeed /= 1.2（与其他叠加来源相互独立）。
                FieldWrites.SetStimulantMultiplier(_body, Mathf.Max(0f, FieldWrites.GetStimulantMultiplier(_body) - op.A));
                if (1f + op.B > 0f) FieldWrites.SetJumpSpeed(_body, FieldWrites.GetJumpSpeed(_body) / (1f + op.B));
                break;
            case OpKind.LimbFieldScaleFromSnapshot:
            case OpKind.LimbFieldLinearClear:
            {
                var prefix = key + "|";
                List<string>? drop = null;
                foreach (var k in instance.Snapshots.Keys) if (k.StartsWith(prefix, StringComparison.Ordinal)) (drop ??= new List<string>()).Add(k);
                if (drop != null) foreach (var k in drop) instance.Snapshots.Remove(k);
                break;
            }
        }
    }

    private void RevertAll(EffectSpec spec, EffectInstance instance)
    {
        foreach (var kv in instance.Active)
        {
            var op = FindOp(spec, kv.Key);
            if (op != null) Revert(spec, kv.Key, op, kv.Value, instance);
        }
        instance.Active.Clear();
        instance.Accumulators.Clear();
    }

    // ------------------------------------------------------------------ 瞬时动作

    private void RunActions(EffectInstance instance, List<ActionSpec> actions)
    {
        foreach (var a in actions)
        {
            try
            {
                RunAction(instance, a);
            }
            catch (Exception ex)
            {
                FieldWrites.Warn($"[EffectRunner] action {a.Kind} on '{instance.Id}' failed", ex);
            }
        }
    }

    private void RunAction(EffectInstance instance, ActionSpec a)
    {
        switch (a.Kind)
        {
            case ActionKind.AddSickness:
                FieldWrites.AddSickness(_body, a.Amount);
                break;
            case ActionKind.ReduceExp:
                FieldWrites.ReduceExp(_body, a.Stat, a.Amount);
                break;
            case ActionKind.Note:
                instance.Notes.Add(new EffectNote { Key = a.Key, Args = a.Args, Negative = a.Negative });
                break;
            case ActionKind.AddField:
                if (FieldWrites.TryGet(_body, a.Field, out var v))
                    FieldWrites.TrySet(_body, a.Field, EffectTimeline.Clamp(v + a.Amount, a.Min, a.Max));
                break;
            case ActionKind.ScaleField:
                if (FieldWrites.TryGet(_body, a.Field, out var s))
                    FieldWrites.TrySet(_body, a.Field, s * a.Amount);
                break;
            case ActionKind.SetFlag:
                FieldWrites.TrySetFlag(_body, a.Field, a.Flag);
                break;
            case ActionKind.AddOpiate:
                FieldWrites.AddOpiate(_body, a.Amount);
                break;
            case ActionKind.CallEat:
                FieldWrites.CallEat(_body, a.Amount);
                break;
            case ActionKind.CallDrink:
                FieldWrites.CallDrink(_body, a.Amount);
                break;
            case ActionKind.StopAllBleeding:
                FieldWrites.StopAllBleeding(_body);
                break;
            case ActionKind.AddFirstLimbField:
            {
                Limb? hit = null;
                ForEachLimb(a.Limbs, (_, limb) => { if (hit == null) hit = limb; });
                if (hit == null || !FieldWrites.TryGetLimb(hit, a.Field, out var lv)) break;
                FieldWrites.TrySetLimb(hit, a.Field, EffectTimeline.Clamp(lv + a.Amount, a.Min, a.Max));
                RunActions(instance, a.Then);
                break;
            }
            case ActionKind.AddLimbsField:
                ForEachLimb(a.Limbs, (_, limb) =>
                {
                    if (FieldWrites.TryGetLimb(limb, a.Field, out var lv))
                        FieldWrites.TrySetLimb(limb, a.Field, EffectTimeline.Clamp(lv + a.Amount, a.Min, a.Max));
                });
                break;
            case ActionKind.AddExp:
                FieldWrites.AddExp(_body, a.Stat, a.Amount);
                break;
            case ActionKind.Vomit:
                FieldWrites.Vomit(_body);
                break;
            case ActionKind.SetField:
                FieldWrites.TrySet(_body, a.Field, a.Amount);
                break;
            case ActionKind.DrinkLiquid:
                FieldWrites.DrinkLiquid(_body, a.Key, a.Amount, a.Flag);
                break;
            case ActionKind.AddImmunityBonus:
                // 来源 = 实例 key，叠加型效果之间互不覆盖；管理器按 Time.time 过期，与 v0.5 一致不随存档保留。
                ImmunityBonusManager.AddBonus(_body, a.Amount, a.Min, instance.SourceKey);
                break;
            case ActionKind.IfAlive:
                if (FieldWrites.IsAlive(_body)) RunActions(instance, a.Then);
                break;
            case ActionKind.InjectLiquid:
                FieldWrites.InjectLiquid(_body, a.Key, a.Amount);
                break;
            case ActionKind.RecordTemperatureBaseline:
                if (FieldWrites.TryGet(_body, BodyField.Temperature, out var temp)) instance.TemperatureBaseline = temp;
                break;
            case ActionKind.Chance:
                if (UnityEngine.Random.value < a.Amount) RunActions(instance, a.Then);
                break;
            case ActionKind.LimbDisinfect:
                ForEachLimb(a.Limbs, (_, limb) => FieldWrites.SetDisinfect(limb, a.Amount));
                break;
        }
    }

    // ------------------------------------------------------------------ 工具

    private void ForEachLimb(LimbFilter filter, Action<int, Limb> action)
    {
        var limbs = _body.limbs;
        if (limbs == null) return;
        if (filter == LimbFilter.Target)
        {
            if (_targetLimb < 0 || _targetLimb >= limbs.Length) return;
            var target = limbs[_targetLimb];
            if (target != null && !target.dismembered) action(_targetLimb, target);
            return;
        }
        if (filter == LimbFilter.Chest)
        {
            var chest = FieldWrites.ChestLimb(_body);
            if (chest != null && !chest.dismembered) action(Array.IndexOf(limbs, chest), chest);
            return;
        }
        for (int i = 0; i < limbs.Length; i++)
        {
            var limb = limbs[i];
            if (limb == null || limb.dismembered) continue;
            if (filter == LimbFilter.VitalNonHead && !(limb.isVital && !limb.isHead)) continue;
            if (filter == LimbFilter.HeadOrVital && !(limb.isHead || limb.isVital)) continue;
            action(i, limb);
        }
    }

    private static OpSpec? FindOp(EffectSpec spec, string key)
    {
        var parts = key.Split(':');
        if (parts.Length != 3 || !int.TryParse(parts[2], out var index)) return null;
        if (parts[0] == "p")
        {
            var phase = spec.FindPhase(parts[1]);
            return phase != null && index >= 0 && index < phase.Ops.Count ? phase.Ops[index] : null;
        }
        if (parts[0] == "w")
        {
            var w = spec.FindWindow(parts[1]);
            return w != null && index >= 0 && index < w.Ops.Count ? w.Ops[index] : null;
        }
        return null;
    }
}
