using System;
using System.Collections.Generic;

namespace CUTarkovMedicalMod.Core.Effects;

/// <summary>
/// 原版 Body 字段的同步分类（依据 Together 5.5.5 CharacterHealthStateSyncPacket.Write）。
/// 新框架写入任何原版字段之前，都必须先把它登记到下面某一类，测试会检查这一点。
/// </summary>
public static class FieldSync
{
    /// <summary>Together 的 HealthSync 会从主机下发：主机写入后调用 ForceHealth 立即同步。</summary>
    public static readonly HashSet<string> HealthSynced = new(StringComparer.Ordinal)
    {
        "stamina", "jumpSpeed", "stimulantMultiplier", "sicknessAmount", "immunity",
        "maxSpeed", "moveForce", "brainHealth", "onHardStimulants", "skills",
    };

    /// <summary>
    /// HealthSync 不包含的字段：不由主机写入，而是由每台机器的表现层根据复制过来的
    /// MedicalBodyState 在本地写入。
    /// </summary>
    public static readonly HashSet<string> LocallyDerived = new(StringComparer.Ordinal)
    {
        "miscShakeIntensity",
    };

    public static bool IsClassified(string field) =>
        HealthSynced.Contains(field) || LocallyDerived.Contains(field);
}
