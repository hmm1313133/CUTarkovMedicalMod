using CUCoreLib.Networking;
using CUTarkovMedicalMod.Core;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 兼容门面：保留原公开 API 供医疗/武器模组与遗留文件调用，内部全部转发到
/// <see cref="MedicalExecution"/>（基于 CUCoreLib 1.1 MultiplayerApi 的官方适配层）。
/// 不再反射 Together.Net 的静态属性、不再维护双版本 fallback 分支。
/// </summary>
public static class KrokMpHelper
{
    /// <summary>Together 5.x 是否可用（CUCoreLib 的桥接已就绪）。</summary>
    public static bool IsTogetherInstalled => MultiplayerApi.IsAvailable;

    /// <summary>兼容旧调用方：任一多人实现可用即返回 true。</summary>
    public static bool IsKrokMpInstalled => IsTogetherInstalled;

    public static bool IsMultiplayer => MedicalExecution.IsMultiplayer;
    public static bool IsHost => MultiplayerApi.IsHost;
    public static bool IsServer => MultiplayerApi.IsServer;
    public static bool IsClient => MultiplayerApi.IsClient;
    public static bool IsConnected => MedicalExecution.IsRunning &&
                                      (MultiplayerApi.IsClient || MultiplayerApi.IsHost);

    /// <summary>调试用：强制放行 useAction（绕过权威守卫）。</summary>
    public static bool ForceAuthoritativeUse;

    /// <summary>
    /// useAction / useLimbAction 的统一守卫：单机/主机放行，纯客户端跳过
    /// （效果由 CUCoreLib StatusRegistry 的主机快照同步过来）。
    /// </summary>
    public static bool ShouldApplyUseEffect(Body body, Item item) =>
        ForceAuthoritativeUse || MedicalExecution.ShouldApplyUseEffect(body, item);

    /// <summary>世界掉落仅由主机/服务器生成（官方 DropPool 亦按此规则）。</summary>
    public static bool ShouldSpawnLoot => !IsMultiplayer || IsHost || IsServer;
}
