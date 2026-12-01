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

    /// <summary>肢体用（useLimbAction）时施救者是否是本机：主机上读 Together 记录的施救者。</summary>
    public static bool HealerIsLocalForLimbUse(InvocationRole role)
    {
        if (role != InvocationRole.Authority)
            return InvocationRules.HealerIsLocal(role, healerKnown: true, healerLocal: true);
        if (!MedicalExecution.IsRunning)
            return true;
        var healer = TogetherCompat.LastWoundItemUser;
        var local = PlayerCamera.main != null ? PlayerCamera.main.body : null;
        return InvocationRules.HealerIsLocal(role, healer != null, healer != null && healer == local);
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
