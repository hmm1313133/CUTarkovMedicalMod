using System;
using System.Collections.Generic;

namespace CUTarkovMedicalMod.Core.Effects;

// 本文件只放纯数据类型（不引用 Unity / 游戏 / CUCoreLib），
// 主项目和测试项目编译同一份源码，物品数值可以在测试里逐项核对。

/// <summary>持续型操作：进入阶段/窗口时生效，阶段内每帧维持，离开时撤销。</summary>
public enum OpKind
{
    /// <summary>每帧把 Body.stimulantMultiplier 设为 A；离开时归零。</summary>
    StimulantMultiplier,
    /// <summary>进入时记录 jumpSpeed 基准并乘以 (1 + A)；离开时还原基准。</summary>
    JumpScale,
    /// <summary>向耐力上限多来源管理器登记加成 A（来源 = 效果 id）；最强来源时按峰值×(1+A) 限制耐力。</summary>
    StaminaCapBonus,
    /// <summary>本机屏幕管视，强度在 [A, B] 之间波动。</summary>
    TunnelVision,
    /// <summary>本机屏幕颤抖，强度不低于 A。</summary>
    Tremor,
}

/// <summary>瞬时操作：注射、刷新或自然结束时执行一次。</summary>
public enum ActionKind
{
    /// <summary>Body.sicknessAmount += Amount。</summary>
    AddSickness,
    /// <summary>直接扣除技能经验 Amount（Stat 见 <see cref="SkillStat"/>），不受经验倍率影响。</summary>
    ReduceExp,
    /// <summary>在该效果的 buff 描述里追加一条 10 秒的提示。</summary>
    Note,
}

/// <summary>与游戏 Skills.AddExp 的 stat 编号一致。</summary>
public static class SkillStat
{
    public const int Strength = 0;
    public const int Resilience = 1;
    public const int Intelligence = 2;
}

public sealed class OpSpec
{
    public OpKind Kind;
    public float A;
    public float B;

    public static OpSpec StimulantMultiplier(float value) => new() { Kind = OpKind.StimulantMultiplier, A = value };
    public static OpSpec JumpScale(float bonus) => new() { Kind = OpKind.JumpScale, A = bonus };
    public static OpSpec StaminaCapBonus(float bonus) => new() { Kind = OpKind.StaminaCapBonus, A = bonus };
    public static OpSpec TunnelVision(float min, float max) => new() { Kind = OpKind.TunnelVision, A = min, B = max };
    public static OpSpec Tremor(float intensity) => new() { Kind = OpKind.Tremor, A = intensity };
}

public sealed class ActionSpec
{
    public ActionKind Kind;
    public float Amount;
    public int Stat;
    public string Key = "";
    public bool Negative;
    public string[] Args = Array.Empty<string>();

    public static ActionSpec AddSickness(float amount) => new() { Kind = ActionKind.AddSickness, Amount = amount };
    public static ActionSpec ReduceExp(int stat, float amount) => new() { Kind = ActionKind.ReduceExp, Stat = stat, Amount = amount };
    public static ActionSpec Note(string key, bool negative = false, params string[] args) =>
        new() { Kind = ActionKind.Note, Key = key, Negative = negative, Args = args ?? Array.Empty<string>() };
}

public sealed class PhaseSpec
{
    public string Id = "";
    public float Duration;
    public List<OpSpec> Ops = new();
}

/// <summary>某个阶段内的一段时间窗：从阶段开始后 Start 秒打开，持续 Duration 秒。</summary>
public sealed class WindowSpec
{
    public string Id = "";
    public string PhaseId = "";
    public float Start;
    public float Duration;
    public List<OpSpec> Ops = new();
}

/// <summary>buff 显示。描述行用本地化 key，渲染时再翻译。</summary>
public sealed class EffectDisplaySpec
{
    public string NameKey = "";
    public string[] PositiveKeys = Array.Empty<string>();
    public string[] NegativeKeys = Array.Empty<string>();

    /// <summary>倒计时覆盖的阶段：剩余时间 = 当前阶段剩余 + 之后列出阶段的完整时长。</summary>
    public string[] CountdownPhases = Array.Empty<string>();

    /// <summary>该窗口打开时改用 Alt* 的名称与描述（例如副作用期）。</summary>
    public string? AlternateWindow;
    public string AltNameKey = "";
    public string[] AltPositiveKeys = Array.Empty<string>();
    public string[] AltNegativeKeys = Array.Empty<string>();
}

/// <summary>一个持续型医疗效果的完整定义。</summary>
public sealed class EffectSpec
{
    public string Id = "";
    public string ItemId = "";

    /// <summary>效果存在期间让游戏显示「兴奋」状态（Body.onHardStimulants）。</summary>
    public bool Stimulated;

    public List<PhaseSpec> Phases = new();
    public List<WindowSpec> Windows = new();

    /// <summary>每次注射都执行（首次与再次注射）。</summary>
    public List<ActionSpec> OnApply = new();

    /// <summary>效果已存在时再次注射：先撤销所有生效中的操作，再执行这些动作，然后从第一个阶段重新开始。</summary>
    public List<ActionSpec> OnRefresh = new();

    /// <summary>最后一个阶段自然结束时执行。</summary>
    public List<ActionSpec> OnComplete = new();

    public EffectDisplaySpec Display = new();

    public PhaseSpec? FindPhase(string id)
    {
        foreach (var p in Phases) if (p.Id == id) return p;
        return null;
    }

    public float TotalDuration
    {
        get
        {
            float total = 0f;
            foreach (var p in Phases) total += p.Duration;
            return total;
        }
    }
}
