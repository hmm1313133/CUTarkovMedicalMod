using System;
using System.Collections.Generic;

namespace CUTarkovMedicalMod.Core.Effects;

// 效果运行时状态：纯数据，可 JSON 序列化（存档 + 网络复制）。
// 计时全部用「已经过秒数」，不用 Time.time，读档后仍然有效。

/// <summary>某个 Body 上一个效果的实例。</summary>
public sealed class EffectInstance
{
    public string Id = "";

    /// <summary>实例在 MedicalBodyState.Effects 里的 key：普通效果等于 Id，叠加型效果为 Id#序号。</summary>
    public string Key = "";

    /// <summary>抽中的随机结果序号（EffectSpec.Outcomes 下标）；-1 表示没有随机结果。</summary>
    public int Outcome = -1;

    /// <summary>PerLimb 效果作用的肢体下标（Body.limbs）；-1 表示作用于整个 Body。</summary>
    public int LimbIndex = -1;

    /// <summary>多来源管理器（免疫等）用的来源名：每个实例独立，叠加型效果之间互不覆盖。</summary>
    public string SourceKey => string.IsNullOrEmpty(Key) ? Id : Key;

    /// <summary>当前阶段序号；等于阶段数表示已结束。</summary>
    public int Phase;

    /// <summary>当前阶段已经过的秒数。</summary>
    public float Elapsed;

    /// <summary>最后一个阶段已结束且 OnComplete 已执行。</summary>
    public bool Completed;

    /// <summary>
    /// 主机端已生效的持续操作（key 见 <see cref="EffectTimeline.ActiveOps"/>），
    /// value 是撤销时需要的基准值（例如跳跃速度原值）。存档后能正确撤销。
    /// </summary>
    public Dictionary<string, float> Active = new(StringComparer.Ordinal);

    /// <summary>周期性操作的累加器（key 同 Active）。</summary>
    public Dictionary<string, float> Accumulators = new(StringComparer.Ordinal);

    /// <summary>已经打开过、执行过 OnOpen 的时间窗 id（每次注射清空）。</summary>
    public List<string> OpenedWindows = new();

    /// <summary>本次效果实例累计注射次数（首次为 1，刷新递增；效果结束后移除，再注射重新从 1 开始）。</summary>
    public int InjectionCount = 1;

    /// <summary>LimbFieldLinearClear 的快照：key = "opKey|肢体下标"。</summary>
    public Dictionary<string, float> Snapshots = new(StringComparer.Ordinal);

    /// <summary>耐力上限加成的峰值基准。</summary>
    public float StaminaBaseline;

    /// <summary>注射时记录的体温（TemperatureDrift 的基准）；NaN 表示未记录。</summary>
    public float TemperatureBaseline = float.NaN;

    /// <summary>MuscleDamageReduction 的上一帧肌肉值，按肢体下标。</summary>
    public Dictionary<int, float> LimbLast = new();

    /// <summary>显示在 buff 描述里的一次性提示。</summary>
    public List<EffectNote> Notes = new();
}

public sealed class EffectNote
{
    public const float DefaultSeconds = 10f;

    public string Key = "";
    public string[] Args = Array.Empty<string>();
    public bool Negative;
    public float Remaining = DefaultSeconds;
}

/// <summary>
/// 肝肾数值（纯数据，存在 MedicalBodyState 里随存档与复制）。字段与 v0.5 OrganFunctionState 一一对应，默认值相同。
/// </summary>
public sealed class OrganData
{
    public float LiverLoad { get; set; }
    public float KidneyLoad { get; set; }
    public float LiverIntegrity { get; set; } = 100f;
    public float KidneyIntegrity { get; set; } = 100f;
    public float LiverSupport { get; set; }
    public float KidneySupport { get; set; }

    /// <summary>肝 / 肾已经做过的手术修复次数（上限疲劳：75 / 60 / 40，第 4 次起拒绝）。</summary>
    public int LiverRepairs { get; set; }
    public int KidneyRepairs { get; set; }

    /// <summary>术后虚弱剩余秒数：期间耐力上限下降 <see cref="OrganMath.PostRepairStaminaPenalty"/>。</summary>
    public float StaminaPenalty { get; set; }

    /// <summary>重复用药窗口（剩余秒数）、窗口内次数、窗口内累计剂量（v0.5 的 _recent / _recentCounts / _recentDose）。</summary>
    public Dictionary<string, float> Recent { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, int> RecentCounts { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, float> RecentDose { get; set; } = new(StringComparer.Ordinal);
}
