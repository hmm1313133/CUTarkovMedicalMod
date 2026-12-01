using System;
using System.Collections.Generic;

namespace CUTarkovMedicalMod.Core.Effects;

// 效果运行时状态：纯数据，可 JSON 序列化（存档 + 网络复制）。
// 计时全部用「已经过秒数」，不用 Time.time，读档后仍然有效。

/// <summary>某个 Body 上一个效果的实例。</summary>
public sealed class EffectInstance
{
    public string Id = "";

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

    /// <summary>耐力上限加成的峰值基准；同一实例内跨刷新保留。</summary>
    public float StaminaBaseline;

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
