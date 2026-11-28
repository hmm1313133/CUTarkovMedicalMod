using System.Collections;
using CUCoreLib.Helpers;
using CUTarkovMedicalMod.Core;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 兼容垫片：ObdolbosItemSystem 仍调用旧 KrokMpHealthSyncPatch 的两个静态助手与
/// CoroutineRunner。旧文件已删除（健康同步保护由 MedicalEffectStatus + CCLBody
/// 贡献自动完成，不再需要拦截 Together 健康包），这里提供等价的轻量实现。
/// </summary>
internal static class KrokMpHealthSyncPatch
{
    internal static bool HasLocalBrainAuthority(Body body) => MedicalExecution.IsAuthority;
    internal static void MarkLocalBrainChange(Body body) { }
}

internal static class CoroutineRunner
{
    internal static Coroutine Run(IEnumerator routine) => CUCoreUtils.StartCoroutine(routine);
}
