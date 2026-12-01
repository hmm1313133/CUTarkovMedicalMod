using System;
using System.Collections.Generic;

namespace CUTarkovMedicalMod.Core.Effects;

/// <summary>
/// 效果时间线的纯计算：阶段推进、当前生效的持续操作、倒计时、时间窗与显示选择。
/// 主机推进状态；每台机器的表现层用同一组函数从复制过来的状态推导画面。
/// </summary>
public static class EffectTimeline
{
    /// <summary>
    /// 推进 dt 秒。跨越阶段边界时把多出的时间带入下一个阶段，并把进入过的阶段序号写进 entered。
    /// 返回 true 表示最后一个阶段已经结束（效果完成）。
    /// </summary>
    public static bool Advance(EffectSpec spec, ref int phase, ref float elapsed, float dt, List<int>? entered = null)
    {
        if (spec.Phases.Count == 0) return true;
        if (phase < 0) phase = 0;
        if (float.IsNaN(dt) || dt < 0f) dt = 0f;

        elapsed += dt;
        while (phase < spec.Phases.Count)
        {
            var duration = Math.Max(0f, spec.Phases[phase].Duration);
            if (elapsed < duration) return false;
            elapsed -= duration;
            phase++;
            if (phase < spec.Phases.Count) entered?.Add(phase);
        }
        phase = spec.Phases.Count;
        elapsed = 0f;
        return true;
    }

    public static bool IsComplete(EffectSpec spec, int phase) => phase >= spec.Phases.Count;

    public static string? PhaseId(EffectSpec spec, int phase) =>
        phase >= 0 && phase < spec.Phases.Count ? spec.Phases[phase].Id : null;

    public static bool IsWindowOpen(WindowSpec window, string? phaseId, float elapsed) =>
        phaseId != null && window.PhaseId == phaseId &&
        elapsed >= window.Start && elapsed < window.Start + window.Duration;

    public static bool IsWindowOpen(EffectSpec spec, string windowId, int phase, float elapsed)
    {
        var phaseId = PhaseId(spec, phase);
        foreach (var w in spec.Windows)
            if (w.Id == windowId && IsWindowOpen(w, phaseId, elapsed)) return true;
        return false;
    }

    /// <summary>
    /// 当前应当生效的持续操作，带稳定的 key（"p:阶段:序号" / "w:窗口:序号"），
    /// 主机据此对比已生效集合，决定哪些操作需要进入、维持或撤销。
    /// injectionCount ≥ 2 时排除 <see cref="EffectSpec.FirstInjectionOnlyOps"/> 里的操作。
    /// </summary>
    public static List<KeyValuePair<string, OpSpec>> ActiveOps(EffectSpec spec, int phase, float elapsed, int injectionCount = 1)
    {
        var result = new List<KeyValuePair<string, OpSpec>>();
        var phaseId = PhaseId(spec, phase);
        if (phaseId == null) return result;
        bool repeat = injectionCount >= 2 && spec.FirstInjectionOnlyOps.Count > 0;

        var current = spec.Phases[phase];
        for (int i = 0; i < current.Ops.Count; i++)
        {
            var key = $"p:{current.Id}:{i}";
            if (repeat && spec.FirstInjectionOnlyOps.Contains(key)) continue;
            result.Add(new KeyValuePair<string, OpSpec>(key, current.Ops[i]));
        }

        foreach (var w in spec.Windows)
        {
            if (!IsWindowOpen(w, phaseId, elapsed)) continue;
            for (int i = 0; i < w.Ops.Count; i++)
            {
                var key = $"w:{w.Id}:{i}";
                if (repeat && spec.FirstInjectionOnlyOps.Contains(key)) continue;
                result.Add(new KeyValuePair<string, OpSpec>(key, w.Ops[i]));
            }
        }
        return result;
    }

    /// <summary>当前打开的时间窗（按定义顺序）。</summary>
    public static List<WindowSpec> OpenWindows(EffectSpec spec, int phase, float elapsed)
    {
        var result = new List<WindowSpec>();
        var phaseId = PhaseId(spec, phase);
        if (phaseId == null) return result;
        foreach (var w in spec.Windows)
            if (IsWindowOpen(w, phaseId, elapsed)) result.Add(w);
        return result;
    }

    /// <summary>
    /// 当前应显示的名称与描述：最后一个定义了 Display 的打开窗口 &gt; 当前阶段的 Display &gt; 效果默认显示。
    /// injectionCount ≥ 2 时窗口与默认显示优先用 RepeatDisplay。
    /// </summary>
    public static DisplayVariant DisplayFor(EffectSpec spec, int phase, float elapsed, int injectionCount = 1)
    {
        bool repeat = injectionCount >= 2;
        DisplayVariant? chosen = null;
        foreach (var w in OpenWindows(spec, phase, elapsed))
        {
            var d = repeat && w.RepeatDisplay != null ? w.RepeatDisplay : w.Display;
            if (d != null) chosen = d;
        }
        if (chosen != null) return chosen;
        if (phase >= 0 && phase < spec.Phases.Count && spec.Phases[phase].Display != null)
            return spec.Phases[phase].Display!;
        return repeat && spec.RepeatDisplay != null ? spec.RepeatDisplay : spec.Display;
    }

    /// <summary>当前阶段剩余秒数。</summary>
    public static float PhaseRemaining(EffectSpec spec, int phase, float elapsed)
    {
        if (phase < 0 || phase >= spec.Phases.Count) return 0f;
        return Math.Max(0f, spec.Phases[phase].Duration - elapsed);
    }

    /// <summary>
    /// buff 倒计时：当前阶段剩余，加上紧随其后、CountdownGroup 相同的阶段时长。
    /// CountdownGroup 为空的阶段只计自身剩余。
    /// </summary>
    public static float CountdownRemaining(EffectSpec spec, int phase, float elapsed)
    {
        if (phase < 0 || phase >= spec.Phases.Count) return 0f;
        float total = PhaseRemaining(spec, phase, elapsed);
        var group = spec.Phases[phase].CountdownGroup;
        if (string.IsNullOrEmpty(group)) return total;
        for (int i = phase + 1; i < spec.Phases.Count && spec.Phases[i].CountdownGroup == group; i++)
            total += Math.Max(0f, spec.Phases[i].Duration);
        return total;
    }

    /// <summary>buff 名称后面的 (m:ss)。</summary>
    public static string FormatCountdown(float seconds)
    {
        if (float.IsNaN(seconds) || seconds < 0f) seconds = 0f;
        int mins = (int)Math.Floor(seconds / 60f);
        int secs = (int)Math.Floor(seconds % 60f);
        return $"{mins}:{secs:D2}";
    }

    /// <summary>
    /// 某个周期性操作在 [prev, prev+dt) 内应触发几次：累加器 acc 自己维护，满 interval 触发一次。
    /// </summary>
    public static int Ticks(ref float accumulator, float dt, float interval)
    {
        if (interval <= 0f || float.IsNaN(dt) || dt <= 0f) return 0;
        accumulator += dt;
        int n = 0;
        while (accumulator >= interval)
        {
            accumulator -= interval;
            n++;
        }
        return n;
    }

    /// <summary>硬钳制：NaN 表示不限制。</summary>
    public static float Clamp(float value, float min, float max)
    {
        if (!float.IsNaN(min) && value < min) value = min;
        if (!float.IsNaN(max) && value > max) value = max;
        return value;
    }

    /// <summary>
    /// 软钳制：只阻止本次变化越过界限，变化前已经越界的值保持不变
    /// （例如血容量已高于 100 时补血不会把它压回 100）。
    /// </summary>
    public static float SoftClamp(float before, float after, float min, float max)
    {
        if (after > before && !float.IsNaN(max))
            return before >= max ? before : Math.Min(after, max);
        if (after < before && !float.IsNaN(min))
            return before <= min ? before : Math.Max(after, min);
        return after;
    }
}
