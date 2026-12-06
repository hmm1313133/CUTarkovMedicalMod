using System;
using System.Collections.Generic;

namespace CUTarkovMedicalMod.Core.Effects;

/// <summary>
/// 原版 Body / Limb 字段的同步分类（依据 Together 5.5.5 CharacterHealthStateSyncPacket.Write
/// 与 CharacterLimbHealthState.Apply）。新框架写入任何原版字段之前，都必须先把它登记到下面某一类，测试会检查这一点。
/// </summary>
public static class FieldSync
{
    /// <summary>Together 的 HealthSync 会从主机下发：主机写入后调用 ForceHealth 立即同步。</summary>
    public static readonly HashSet<string> HealthSynced = new(StringComparer.Ordinal)
    {
        // Body
        "stamina", "jumpSpeed", "stimulantMultiplier", "sicknessAmount", "immunity",
        "maxSpeed", "moveForce", "brainHealth", "onHardStimulants", "skills",
        "hunger", "thirst", "happiness", "temperature", "bloodVolume", "bloodViscosity",
        "strokeAmount", "traumaAmount", "hearingLoss", "weightOffset", "fibrillationProgress",
        "brainGrowSickness", "consciousness", "internalBleeding", "hemothorax", "energy",
        "septicShock", "radiationSickness", "venomCurrent", "venomTotal", "bloodOxygen", "heartRate", "mindWipe",
        "clawHealth", "dirtyness", "adrenaline",
        // Limb（CharacterLimbHealthState.Apply）
        "muscleHealth", "skinHealth", "pain", "bleedAmount", "infectionAmount",
        "boneHealTimer", "dislocationTimer", "disinfectionTime", "bandageSlowAmount", "splinted",
    };

    /// <summary>
    /// HealthSync 不包含的字段。只在主机写入，客户端可能短暂看不到；或者由表现层在每台机器本地写入。
    /// </summary>
    public static readonly HashSet<string> NotHealthSynced = new(StringComparer.Ordinal)
    {
        "miscShakeIntensity", "fibrillationForced", "blockedBleeding",
        "specialCrying", "eyePanicTime",
        // 由 immunity 经原版曲线派生的本地字段：主机写 immunity 后客户端会自行重算，不参与 HealthSync。
        "curImmunityMult",
        // Limb
        "skinHealAmount",
    };

    /// <summary>兼容 R0 的名称：本地派生字段（表现层写入）。</summary>
    public static readonly HashSet<string> LocallyDerived = new(StringComparer.Ordinal)
    {
        "miscShakeIntensity",
    };

    public static bool IsClassified(string field) =>
        HealthSynced.Contains(field) || NotHealthSynced.Contains(field);
}
