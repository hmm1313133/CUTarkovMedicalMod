using System;
using System.Collections.Generic;
using CUTarkovMedicalMod.Core;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 兼容门面：保留 IsAuthority / Ready / SetTunnel / ClearTunnel / ContextBody 等公开成员
/// 供器官、小游戏、SkillEffectHelper、StimBuffIndicator 调用。
/// 主机唯一权威由 <see cref="MedicalExecution"/> 判定；效果与 buff 状态的跨端同步
/// 已交给 CUCoreLib StatusRegistry / MultiplayerPlayerStatusSync，因此这里不再
/// 每秒广播 view、不再反射 Together.Util_MPExtensions / MedicalSync.ForceHealth、
/// 也不再用 TargetMethods() 给几十个控制器方法挂 Prefix/Finalizer。
/// </summary>
internal static class MedicalAuthorityService
{
    [ThreadStatic] internal static Body? ContextBody;

    private static readonly Dictionary<Body, Vector2> TunnelViews = new();

    internal static void SetTunnel(Body body, float min, float max)
    {
        if (body != null) TunnelViews[body] = new Vector2(min, max);
    }

    internal static void ClearTunnel(Body body)
    {
        if (body != null) TunnelViews.Remove(body);
    }

    /// <summary>官方 MultiplayerApi 已带版本探测，不再依赖两个反射方法解析结果。</summary>
    internal static bool Ready => true;

    internal static bool IsAuthority => MedicalExecution.IsAuthority;

    internal static void Install() => MedicalSync.Install();

    /// <summary>
    /// 效果状态由 CUCoreLib 自动同步，本方法只做进程内缓存清理，
    /// 避免单机/多人切换时残留隧道视图。
    /// </summary>
    internal static void Tick()
    {
        if (!MedicalExecution.IsMultiplayer && TunnelViews.Count > 0)
            TunnelViews.Clear();
        foreach (var body in new List<Body>(TunnelViews.Keys))
            if (body == null) TunnelViews.Remove(body!);
    }
}
