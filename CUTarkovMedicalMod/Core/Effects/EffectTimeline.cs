using System;
using System.Collections.Generic;

namespace CUTarkovMedicalMod.Core.Effects;

/// <summary>
/// 效果时间线的纯计算：阶段推进、当前生效的持续操作、倒计时、时间窗。
/// 主机推进状态；每台机器的表现层用同一组函数从复制过来的状态推导画面。
/// </summary>
public static class EffectTimeline
{
    /// <summary>
    /// 推进 dt 秒。跨越阶段边界时把多出的时间带入下一个阶段。
    /// 返回 true 表示最后一个阶段已经结束（效果完成）。
    /// </summary>
    public static bool Advance(EffectSpec spec, ref int phase, ref float elapsed, float dt)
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
    /// </summary>
    public static List<KeyValuePair<string, OpSpec>> ActiveOps(EffectSpec spec, int phase, float elapsed)
    {
        var result = new List<KeyValuePair<string, OpSpec>>();
        var phaseId = PhaseId(spec, phase);
        if (phaseId == null) return result;

        var current = spec.Phases[phase];
        for (int i = 0; i < current.Ops.Count; i++)
            result.Add(new KeyValuePair<string, OpSpec>($"p:{current.Id}:{i}", current.Ops[i]));

        foreach (var w in spec.Windows)
        {
            if (!IsWindowOpen(w, phaseId, elapsed)) continue;
            for (int i = 0; i < w.Ops.Count; i++)
                result.Add(new KeyValuePair<string, OpSpec>($"w:{w.Id}:{i}", w.Ops[i]));
        }
        return result;
    }

    /// <summary>当前阶段剩余秒数。</summary>
    public static float PhaseRemaining(EffectSpec spec, int phase, float elapsed)
    {
        if (phase < 0 || phase >= spec.Phases.Count) return 0f;
        return Math.Max(0f, spec.Phases[phase].Duration - elapsed);
    }

    /// <summary>
    /// buff 倒计时：当前阶段在 CountdownPhases 里时，为当前阶段剩余加上之后
    /// 所有同样在 CountdownPhases 里的阶段时长；否则为 0。
    /// </summary>
    public static float CountdownRemaining(EffectSpec spec, int phase, float elapsed)
    {
        var counted = spec.Display.CountdownPhases;
        if (phase < 0 || phase >= spec.Phases.Count) return 0f;
        if (Array.IndexOf(counted, spec.Phases[phase].Id) < 0) return 0f;

        float total = PhaseRemaining(spec, phase, elapsed);
        for (int i = phase + 1; i < spec.Phases.Count; i++)
            if (Array.IndexOf(counted, spec.Phases[i].Id) >= 0)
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
}
