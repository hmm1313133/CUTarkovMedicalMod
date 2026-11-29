using System.Collections.Generic;
using CUCoreLib.Data;
using Newtonsoft.Json.Linq;

namespace CUTarkovMedicalMod.Core;

/// <summary>
/// 所有医疗效果的**可存档 / 可联机同步**状态。由 CUCoreLib 的
/// BuiltInBodyStatusSaveProvider 自动 JObject.FromObject 持久化，并由
/// StatusRegistry / MultiplayerPlayerStatusSync 自动做主机→客户端快照。
/// 不再有 Eff.ESD、MedicalEffectStateSchema 白名单、4 个自定义 SaveProvider。
/// </summary>
[StatusOptions(Key = "cutarkovmedical.effects", SaveEnabled = true, ClientAuthoritative = false)]
public sealed class MedicalEffectStatus : BodyStatus
{
    /// <summary>key = "slot:effectId"（slot 为 -1 表示 Body，否则为 limb 索引）。</summary>
    public Dictionary<string, JObject> Controllers { get; set; } = new();

    /// <summary>主机每次捕获后递增；客户端据此判断是否需要重建控制器。</summary>
    public int Revision { get; set; }

    /// <summary>捕获内容摘要，避免内容未变化时无谓地递增 Revision / 触发同步。</summary>
    public string Signature { get; set; } = "";
}
