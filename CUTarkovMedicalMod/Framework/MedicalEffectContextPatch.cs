using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CUTarkovMedicalMod.Core;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 恢复 v0.5 重构时丢失的「当前医疗逻辑属于哪个 Body」上下文。
///
/// StimBuffIndicator 靠 MedicalAuthorityService.ContextBody 把 buff 按 body 分桶。
/// 旧版由 TargetMethods() 给控制器方法挂 Prefix/Finalizer 注入上下文；重构删掉了
/// 那套机制却保留了变量，于是 ContextBody 恒为 null —— 所有 body（含客机）的
/// buff 都写进同一个静态 LocalBuffs，主机把客机的 buff 渲染到自己右下角。
///
/// 这里只恢复「上下文注入」这一件事，不恢复旧版每秒广播 / 自建同步。
/// 两个 patch 分开写，避免静态方法上声明 __instance 的兼容问题。
/// </summary>

/// <summary>控制器（MonoBehaviour）实例方法：从宿主 GameObject 反查所属 Body。</summary>
[HarmonyPatch]
internal static class MedicalEffectContextPatch
{
    private static readonly string[] HookedMethods =
    {
        "Awake", "OnEnable", "Update", "LateUpdate", "FixedUpdate",
        "OnDisable", "OnDestroy", "ActivateOrRefresh",
    };

    internal static IEnumerable<MethodBase> TargetMethods()
    {
        var seen = new HashSet<MethodBase>();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public |
                                   BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        foreach (var type in MedicalEffects.ControllerTypes.Values)
        {
            // 控制器可能把消息方法定义在基类里，逐层向上找并用 HashSet 去重。
            for (var cur = type; cur != null && cur != typeof(MonoBehaviour); cur = cur.BaseType)
            {
                foreach (var name in HookedMethods)
                {
                    MethodInfo? method;
                    try { method = cur.GetMethod(name, flags); }
                    catch (AmbiguousMatchException) { continue; }
                    if (method == null || method.IsAbstract || method.GetParameters().Length != 0)
                        continue;
                    if (seen.Add(method)) yield return method;
                }
            }
        }
    }

    private static void Prefix(MonoBehaviour __instance, out Body? __state)
    {
        __state = MedicalAuthorityService.ContextBody;
        MedicalAuthorityService.ContextBody = __instance != null
            ? __instance.GetComponentInParent<Body>()
            : null;
    }

    private static void Finalizer(Body? __state)
    {
        // 嵌套调用（控制器 A 的方法里调控制器 B）不会把上层上下文丢掉。
        MedicalAuthorityService.ContextBody = __state;
    }
}

/// <summary>
/// [MedicalUse] 静态使用入口：从 Body / Limb 参数取目标 Body。
/// 覆盖 useAction / useLimbAction 里的一次性提示，避免主机 phantom 重放时
/// 把客机的一次性提示也写进本地 buff 表。
/// </summary>
[HarmonyPatch]
internal static class MedicalUseContextPatch
{
    internal static IEnumerable<MethodBase> TargetMethods()
    {
        Type[] types;
        try { types = typeof(MedicalUseContextPatch).Assembly.GetTypes(); }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types.Where(t => t != null).Cast<Type>().ToArray();
        }

        const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var type in types)
        {
            if (type == null) continue;
            foreach (var method in type.GetMethods(flags))
            {
                if (method.GetCustomAttribute<MedicalUseAttribute>() == null) continue;
                if (method.GetParameters().Any(p =>
                        p.ParameterType == typeof(Body) || p.ParameterType == typeof(Limb)))
                    yield return method;
            }
        }
    }

    private static void Prefix(object[] __args, out Body? __state)
    {
        __state = MedicalAuthorityService.ContextBody;
        MedicalAuthorityService.ContextBody = BodyFromArgs(__args);
    }

    private static Body? BodyFromArgs(object[]? args)
    {
        if (args == null) return null;
        foreach (var arg in args)
        {
            if (arg is Body b) return b;
            if (arg is Limb l && l.body != null) return l.body;
        }
        return null;
    }

    private static void Finalizer(Body? __state)
    {
        MedicalAuthorityService.ContextBody = __state;
    }
}
