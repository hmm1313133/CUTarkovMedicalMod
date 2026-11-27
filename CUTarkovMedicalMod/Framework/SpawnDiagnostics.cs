using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 控制台 spawn 失败时原版只显示 ex.Message，不写 BepInEx 日志。
/// 这里仅在异常发生时额外记录完整堆栈，方便定位自定义物品生成链的空引用。
/// </summary>
[HarmonyPatch]
internal static class UtilsCreateDiagnostics
{
    private static MethodBase? TargetMethod()
        => AccessTools.Method(AccessTools.TypeByName("Utils"), "Create",
            new[] { typeof(string), typeof(Vector2), typeof(float) });

    [HarmonyFinalizer]
    private static Exception? Finalizer(Exception? __exception, string id)
    {
        if (__exception != null)
            Plugin.Log.LogError($"[SpawnDiag] Utils.Create('{id}') failed:\n{__exception}");
        return __exception;
    }
}

[HarmonyPatch]
internal static class ConsoleCommandDiagnostics
{
    private static MethodBase? TargetMethod()
        => AccessTools.Method(typeof(ConsoleScript), "TryExecuteCommand");

    [HarmonyFinalizer]
    private static Exception? Finalizer(Exception? __exception, string[] args)
    {
        if (__exception != null)
            Plugin.Log.LogError($"[SpawnDiag] Console command '{(args != null && args.Length > 0 ? args[0] : "?")}' failed:\n{__exception}");
        return __exception;
    }
}
