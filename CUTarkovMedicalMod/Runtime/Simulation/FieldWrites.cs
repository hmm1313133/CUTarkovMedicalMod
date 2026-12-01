using System;
using CUTarkovMedicalMod.Framework;
using UnityEngine;

namespace CUTarkovMedicalMod.Runtime.Simulation;

/// <summary>
/// 新框架里唯一写原版 Body 字段的地方。每个字段都必须登记在
/// <see cref="Core.Effects.FieldSync"/> 里（测试检查），以便知道它是否会被 Together 同步。
/// </summary>
internal static class FieldWrites
{
    // ---- HealthSync 覆盖的字段：只在主机写，写完由 EffectRunner 调用 ForceHealth ----

    public static void SetStimulantMultiplier(Body body, float value) => body.stimulantMultiplier = value;

    public static float GetJumpSpeed(Body body) => body.jumpSpeed;
    public static void SetJumpSpeed(Body body, float value) => body.jumpSpeed = value;

    public static void AddSickness(Body body, float amount) => body.sicknessAmount += amount;

    public static float GetStamina(Body body) => body.stamina;
    public static void SetStamina(Body body, float value) => body.stamina = value;

    public static void SetHardStimulants(Body body) => body.onHardStimulants = true;

    /// <summary>技能经验（"skills"）。沿用 v0.5 的降级逻辑。</summary>
    public static void ReduceExp(Body body, int stat, float amount) =>
        SkillEffectHelper.ReduceExpDirect(body, stat, amount);

    // ---- HealthSync 不覆盖的字段：每台机器由表现层根据复制来的状态在本地写 ----

    /// <summary>颤抖（"miscShakeIntensity"）：原版每帧会衰减，这里只保证不低于目标值。</summary>
    public static void MaintainTremor(Body body, float intensity)
    {
        if (intensity <= 0f) return;
        if (body.miscShakeIntensity < intensity) body.miscShakeIntensity = intensity;
    }

    public static void Log(string message) => Plugin.Log.LogInfo(message);

    public static void Warn(string message, Exception ex) => Plugin.Log.LogWarning($"{message}: {ex.Message}");
}
