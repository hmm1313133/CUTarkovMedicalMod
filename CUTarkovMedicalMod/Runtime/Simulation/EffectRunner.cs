using System;
using System.Collections.Generic;
using System.Linq;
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

    /// <summary>
    /// 已向耐力上限多来源管理器登记过的效果（运行时，不存档）。该管理器是静态表且按
    /// Time.time 过期，读档后为空；Maintain 发现未登记时会重新登记剩余时长。
    /// </summary>
    private readonly HashSet<string> _capRegistered = new(StringComparer.Ordinal);

    public static EffectRunner Ensure(Body body)
    {
        var runner = body.gameObject.GetComponent<EffectRunner>();
        if (runner == null) runner = body.gameObject.AddComponent<EffectRunner>();
        runner._body = body;
        return runner;
    }

    /// <summary>注射：效果不存在则新建；已存在则撤销生效中的操作、执行 OnRefresh，从头开始。</summary>
    public static void Apply(Body body, EffectSpec spec)
    {
        if (body == null || spec == null) return;
        var state = body.GetStatus<MedicalBodyState>();
        var runner = Ensure(body);

        if (state.Effects.TryGetValue(spec.Id, out var existing) && !existing.Completed)
        {
            runner.RevertAll(spec, existing);
            RunActions(body, existing, spec.OnRefresh);
            existing.Phase = 0;
            existing.Elapsed = 0f;
            existing.Completed = false;
            RunActions(body, existing, spec.OnApply);
            FieldWrites.Log($"[EffectRunner] '{spec.Id}' refreshed on {body.name}.");
        }
        else
        {
            var instance = new EffectInstance { Id = spec.Id };
            state.Effects[spec.Id] = instance;
            RunActions(body, instance, spec.OnApply);
            FieldWrites.Log($"[EffectRunner] '{spec.Id}' applied on {body.name}.");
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
        if (state.Effects.Count == 0) return;

        var dt = Time.deltaTime;
        bool changed = false;
        bool pushHealth = false;
        List<string>? finished = null;

        _noteAccumulator += dt;
        bool tickNotes = _noteAccumulator >= NoteTick;
        float noteDt = tickNotes ? _noteAccumulator : 0f;
        if (tickNotes) _noteAccumulator = 0f;

        foreach (var kv in state.Effects)
        {
            var instance = kv.Value;
            if (!EffectCatalog.TryGet(instance.Id, out var spec))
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

            int phaseBefore = instance.Phase;
            bool complete = EffectTimeline.Advance(spec, ref instance.Phase, ref instance.Elapsed, dt);
            if (instance.Phase != phaseBefore) changed = true;

            if (complete)
            {
                RevertAll(spec, instance);
                RunActions(_body, instance, spec.OnComplete);
                instance.Completed = true;
                changed = true;
                pushHealth = true;
                FieldWrites.Log($"[EffectRunner] '{spec.Id}' completed on {_body.name}.");
                continue;
            }

            if (Reconcile(spec, instance)) { changed = true; pushHealth = true; }
            Maintain(spec, instance);
        }

        if (finished != null)
        {
            foreach (var id in finished) state.Effects.Remove(id);
            changed = true;
        }

        if (changed) state.Revision++;
        if (pushHealth) TogetherCompat.PushHealth(_body);
    }

    /// <summary>对比「应生效」与「已生效」：进入新操作、撤销离开的操作。返回是否有变化。</summary>
    private bool Reconcile(EffectSpec spec, EffectInstance instance)
    {
        var desired = EffectTimeline.ActiveOps(spec, instance.Phase, instance.Elapsed);
        bool changed = false;

        foreach (var key in instance.Active.Keys.ToList())
        {
            if (desired.Any(d => d.Key == key)) continue;
            var op = FindOp(spec, key);
            if (op != null) Revert(spec, op, instance.Active[key]);
            instance.Active.Remove(key);
            changed = true;
        }

        foreach (var d in desired)
        {
            if (instance.Active.ContainsKey(d.Key)) continue;
            instance.Active[d.Key] = Enter(spec, instance, d.Value);
            changed = true;
        }
        return changed;
    }

    private float Enter(EffectSpec spec, EffectInstance instance, OpSpec op)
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
                RegisterCap(spec, instance, op);
                return 0f;
            case OpKind.StimulantMultiplier:
                FieldWrites.SetStimulantMultiplier(_body, op.A);
                return 0f;
            default:
                // 管视、颤抖属于本机屏幕效果，由表现层根据复制来的状态处理。
                return 0f;
        }
    }

    private void Maintain(EffectSpec spec, EffectInstance instance)
    {
        foreach (var key in instance.Active.Keys)
        {
            var op = FindOp(spec, key);
            if (op == null) continue;
            switch (op.Kind)
            {
                case OpKind.StimulantMultiplier:
                    FieldWrites.SetStimulantMultiplier(_body, op.A);
                    break;
                case OpKind.StaminaCapBonus:
                    if (!_capRegistered.Contains(spec.Id)) RegisterCap(spec, instance, op);
                    if (!StaminaCapBonusManager.IsTopSource(_body, spec.Id)) break;
                    var stamina = FieldWrites.GetStamina(_body);
                    if (stamina > instance.StaminaBaseline) instance.StaminaBaseline = stamina;
                    var cap = instance.StaminaBaseline * (1f + op.A);
                    if (stamina > cap) FieldWrites.SetStamina(_body, cap);
                    break;
            }
        }
    }

    private void RegisterCap(EffectSpec spec, EffectInstance instance, OpSpec op)
    {
        StaminaCapBonusManager.AddBonus(_body, op.A, RemainingInCurrentPhase(spec, instance), spec.Id);
        _capRegistered.Add(spec.Id);
    }

    private void Revert(EffectSpec spec, OpSpec op, float baseline)
    {
        switch (op.Kind)
        {
            case OpKind.JumpScale:
                if (baseline > 0f) FieldWrites.SetJumpSpeed(_body, baseline);
                break;
            case OpKind.StaminaCapBonus:
                StaminaCapBonusManager.ClearBonus(_body, spec.Id);
                _capRegistered.Remove(spec.Id);
                break;
            case OpKind.StimulantMultiplier:
                FieldWrites.SetStimulantMultiplier(_body, 0f);
                break;
        }
    }

    private void RevertAll(EffectSpec spec, EffectInstance instance)
    {
        foreach (var kv in instance.Active)
        {
            var op = FindOp(spec, kv.Key);
            if (op != null) Revert(spec, op, kv.Value);
        }
        instance.Active.Clear();
    }

    private static void RunActions(Body body, EffectInstance instance, List<ActionSpec> actions)
    {
        foreach (var a in actions)
        {
            try
            {
                switch (a.Kind)
                {
                    case ActionKind.AddSickness:
                        FieldWrites.AddSickness(body, a.Amount);
                        break;
                    case ActionKind.ReduceExp:
                        FieldWrites.ReduceExp(body, a.Stat, a.Amount);
                        break;
                    case ActionKind.Note:
                        instance.Notes.Add(new EffectNote { Key = a.Key, Args = a.Args, Negative = a.Negative });
                        break;
                }
            }
            catch (Exception ex)
            {
                FieldWrites.Warn($"[EffectRunner] action {a.Kind} on '{instance.Id}' failed", ex);
            }
        }
    }

    private static float RemainingInCurrentPhase(EffectSpec spec, EffectInstance instance) =>
        Math.Max(0.1f, EffectTimeline.PhaseRemaining(spec, instance.Phase, instance.Elapsed));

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
            foreach (var w in spec.Windows)
                if (w.Id == parts[1]) return index >= 0 && index < w.Ops.Count ? w.Ops[index] : null;
        }
        return null;
    }
}
