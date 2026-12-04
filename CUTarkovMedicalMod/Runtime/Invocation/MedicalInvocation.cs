using System;
using System.Reflection;
using CUTarkovMedicalMod.Core;
using CUTarkovMedicalMod.Core.Effects;
using CUTarkovMedicalMod.Runtime.Compat;
using HarmonyLib;

namespace CUTarkovMedicalMod.Runtime.Invocation;

/// <summary>
/// 物品回调的唯一入口判定。每个由新框架接管的 useAction / useLimbAction 都先调用
/// <see cref="Resolve"/>，再按角色决定做什么。
/// </summary>
internal static class MedicalInvocation
{
    [ThreadStatic] private static int _replayDepth;
    [ThreadStatic] private static int _serverRequestDepth;

    internal static void EnterReplay() => _replayDepth++;
    internal static void ExitReplay() { if (_replayDepth > 0) _replayDepth--; }
    internal static void EnterServerRequest() => _serverRequestDepth++;
    internal static void ExitServerRequest() { if (_serverRequestDepth > 0) _serverRequestDepth--; }

    public static InvocationRole Resolve() =>
        InvocationRules.Resolve(MedicalExecution.IsRunning, MedicalExecution.IsAuthority, _replayDepth > 0);

    public static bool AppliesSimulation(InvocationRole role) => InvocationRules.AppliesSimulation(role);

    /// <summary>
    /// 整体用（useAction）时施救者是否是本机。主机上，来自客户端请求的执行（Server_RequestUseItem 内部）
    /// 施救者是请求方，不是本机；其余主机上的调用来自主机本人的操作。
    /// </summary>
    public static bool HealerIsLocalForBodyUse(InvocationRole role)
    {
        bool known = role != InvocationRole.Authority || TogetherCompat.ServerRequestUseItem != null || !MedicalExecution.IsRunning;
        bool local = _serverRequestDepth == 0;
        return InvocationRules.HealerIsLocal(role, known, local);
    }

    /// <summary>
    /// 肢体用（useLimbAction）时施救者是否是本机：读 Together 记录的施救者。
    /// 拖放已改走原版 ApplyWoundItem，Together 的 Prefix（客户端）与 ForceApplyWoundItem（主机为客户端执行、
    /// 旁观客户端重放）都会在调回调之前写入该字段，所以这里对所有角色都按「施救者是不是本机」判定。
    /// 读不到时：主机按「不是本机」处理（不在主机屏幕上替别人开界面），客户端按「是本机」处理
    /// （字段缺失只可能是 Together 版本变化，宁可开界面也不要让客户端打不开菜单）。
    /// </summary>
    public static bool HealerIsLocalForLimbUse(InvocationRole role)
    {
        if (role == InvocationRole.Replay) return false;
        if (!MedicalExecution.IsRunning) return true;

        var healer = TogetherCompat.LastWoundItemUser;
        if (healer == null) return role != InvocationRole.Authority;

        var local = PlayerCamera.main != null ? PlayerCamera.main.body : null;
        return healer == local;
    }
}

/// <summary>Together 的 Client_RequestUseItemRelay 内部调用 BetterUseItem 是旁观重放。</summary>
[HarmonyPatch]
internal static class RelayReplayScopePatch
{
    private static bool Prepare() => TargetMethod() != null;
    private static MethodBase? TargetMethod() => TogetherCompat.ClientRequestUseItemRelay;
    private static void Prefix() => MedicalInvocation.EnterReplay();
    private static Exception? Finalizer(Exception? __exception)
    {
        MedicalInvocation.ExitReplay();
        return __exception;
    }
}

/// <summary>Together 的 Server_RequestUseItem 内部调用 BetterUseItem 时，施救者是发请求的客户端。</summary>
[HarmonyPatch]
internal static class ServerRequestScopePatch
{
    private static bool Prepare() => TargetMethod() != null;
    private static MethodBase? TargetMethod() => TogetherCompat.ServerRequestUseItem;
    private static void Prefix() => MedicalInvocation.EnterServerRequest();
    private static Exception? Finalizer(Exception? __exception)
    {
        MedicalInvocation.ExitServerRequest();
        return __exception;
    }
}
