using System;
using CUTarkovMedicalMod.Core;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 兼容门面（P0 清障后）：只保留仍被活代码引用的成员。
/// - ContextBody：由 MedicalEffectContextPatch 注入、StimBuffIndicator 消费；
///   P1 把状态收进 MedicalBodyState 后可整文件删除。
/// - IsAuthority / Install：转发到 MedicalExecution / MedicalSync。
/// 已删除（全库核实无消费方 / 空壳）：TunnelViews、SetTunnel、ClearTunnel、
/// Ready、每帧 Tick（原来每帧 new List&lt;Body&gt; 清理死字典）。
/// </summary>
internal static class MedicalAuthorityService
{
    [ThreadStatic] internal static Body? ContextBody;

    internal static bool IsAuthority => MedicalExecution.IsAuthority;

    internal static void Install() => MedicalSync.Install();
}
