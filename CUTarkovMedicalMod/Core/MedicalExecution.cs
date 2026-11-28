using System;
using CUCoreLib.Networking;
using UnityEngine;

namespace CUTarkovMedicalMod.Core;

/// <summary>
/// 唯一的执行权威判定。全部基于 CUCoreLib 1.1 的 MultiplayerApi
/// （其 MultiplayerBridge 已内置 Together 5.x / KrokoshaCasualtiesMP 别名表与版本探测），
/// 不再反射 Together.Net 的私有状态属性，也不再依赖两个反射方法解析出的 Ready 标志。
/// </summary>
public static class MedicalExecution
{
    /// <summary>进程级会话标识，用于 SyncEnvelope 去重。</summary>
    public static readonly string SessionId = Guid.NewGuid().ToString("N");

    public static bool IsAvailable => MultiplayerApi.IsAvailable;

    public static bool IsRunning => MultiplayerApi.IsAvailable && MultiplayerApi.IsRunning;

    public static bool IsMultiplayer => IsRunning;

    /// <summary>
    /// 是否由本机执行医疗效果。主机/服务器/单机为 true；纯客户端为 false。
    /// 纯客户端的效果由 CUCoreLib StatusRegistry 的主机快照同步过来。
    /// </summary>
    public static bool IsAuthority =>
        !MultiplayerApi.IsAvailable || !MultiplayerApi.IsRunning || MultiplayerApi.IsServer;

    public static bool IsClientOnly =>
        MultiplayerApi.IsAvailable && MultiplayerApi.IsRunning &&
        MultiplayerApi.IsClient && !MultiplayerApi.IsServer;

    public static bool IsHost => MultiplayerApi.IsHost;

    /// <summary>
    /// useAction / useLimbAction 的统一守卫：过滤 Together 的 phantom 重放调用，
    /// 保证只有权威端施加效果，避免远程 Body 被附加控制器、物品被双重销毁。
    /// </summary>
    public static bool ShouldApplyUseEffect(Body body, Item item)
    {
        if (body == null || item == null) return false;
        if (!IsAuthority) return false;
        return true;
    }

    public static bool TryGetLocalBody(out Body body) => MultiplayerApi.TryGetLocalBody(out body);
}
