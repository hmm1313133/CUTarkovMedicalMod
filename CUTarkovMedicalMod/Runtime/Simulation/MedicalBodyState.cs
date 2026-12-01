using System;
using System.Collections.Generic;
using CUCoreLib.Data;
using CUTarkovMedicalMod.Core.Effects;

namespace CUTarkovMedicalMod.Runtime.Simulation;

/// <summary>
/// 新框架下每个 Body 的医疗状态（纯数据）。
///
/// 存档：由 CUCoreLib 内置的 BuiltInBodyStatusSaveProvider 持久化。单机、QoL 存档槽、
/// Together 主机按玩家（mp_save/&lt;pid&gt;）嵌套存档都会经过它；其读档路径不检查
/// ClientAuthoritative，所以下面的 true 不影响存档。
///
/// 网络：ClientAuthoritative = true 让 CUCoreLib 的「客户端每秒拉自己 Body」同步跳过本状态，
/// 改由 <see cref="Replication.StateReplicator"/> 把所有玩家的状态从主机广播出去，
/// 每台机器都能拿到自己和队友的状态。
/// </summary>
[StatusOptions(Key = "cutarkovmedical.body.v6", SaveEnabled = true, ClientAuthoritative = true)]
public sealed class MedicalBodyState : BodyStatus
{
    public int Version { get; set; } = 1;

    public Dictionary<string, EffectInstance> Effects { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>主机每次修改后递增；广播与客户端应用都靠它判断是否有变化。</summary>
    public long Revision { get; set; }

    /// <summary>叠加型效果的实例序号（存档保留，读档后不会与已有实例重名）。</summary>
    public int NextInstanceId { get; set; }

    /// <summary>
    /// 肝肾状态（v0.5 是挂在 Body 上的本地 MonoBehaviour 字段，客户端读到的恒为默认 100/100）。
    /// 放进这里后随存档持久化，并由 StateReplicator 复制给所有客户端（包括队友的）。
    /// </summary>
    public OrganData Organs { get; set; } = new();
}
