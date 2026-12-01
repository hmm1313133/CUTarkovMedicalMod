using System;
using CUTarkovMedicalMod.Core.Effects;
using CUTarkovMedicalMod.Framework;
using UnityEngine;

namespace CUTarkovMedicalMod.Runtime.Simulation;

/// <summary>
/// 新框架里唯一写原版 Body / Limb 字段的地方。每个字段都必须登记在
/// <see cref="FieldSync"/> 里（测试检查），以便知道它是否会被 Together 同步。
/// 按名称读写只接受下面 switch 里列出的字段；未知字段返回 false 并记日志，不抛异常。
/// </summary>
internal static class FieldWrites
{
    // ---- 按名称读写（效果定义用 BodyField 常量引用）----

    public static bool TryGet(Body body, string field, out float value)
    {
        switch (field)
        {
            case BodyField.Hunger: value = body.hunger; return true;
            case BodyField.Thirst: value = body.thirst; return true;
            case BodyField.Happiness: value = body.happiness; return true;
            case BodyField.Stamina: value = body.stamina; return true;
            case BodyField.SicknessAmount: value = body.sicknessAmount; return true;
            case BodyField.BloodVolume: value = body.bloodVolume; return true;
            case BodyField.BloodViscosity: value = body.bloodViscosity; return true;
            case BodyField.BrainHealth: value = body.brainHealth; return true;
            case BodyField.BrainGrowSickness: value = body.brainGrowSickness; return true;
            case BodyField.StrokeAmount: value = body.strokeAmount; return true;
            case BodyField.TraumaAmount: value = body.traumaAmount; return true;
            case BodyField.HearingLoss: value = body.hearingLoss; return true;
            case BodyField.WeightOffset: value = body.weightOffset; return true;
            case BodyField.FibrillationProgress: value = body.fibrillationProgress; return true;
            case BodyField.Consciousness: value = body.consciousness; return true;
            case BodyField.Temperature: value = body.temperature; return true;
            case BodyField.ClawHealth: value = body.clawHealth; return true;
            case BodyField.VenomCurrent: value = body.venomCurrent; return true;
            case BodyField.VenomTotal: value = body.venomTotal; return true;
            case BodyField.SepticShock: value = body.septicShock; return true;
            case BodyField.RadiationSickness: value = body.radiationSickness; return true;
            case BodyField.InternalBleeding: value = body.internalBleeding; return true;
            case BodyField.Hemothorax: value = body.hemothorax; return true;
            case BodyField.BloodOxygen: value = body.bloodOxygen; return true;
            case BodyField.HeartRate: value = body.heartRate; return true;
            default: value = 0f; return Unknown(field);
        }
    }

    public static bool TrySet(Body body, string field, float value)
    {
        switch (field)
        {
            case BodyField.Hunger: body.hunger = value; return true;
            case BodyField.Thirst: body.thirst = value; return true;
            case BodyField.Happiness: body.happiness = value; return true;
            case BodyField.Stamina: body.stamina = value; return true;
            case BodyField.SicknessAmount: body.sicknessAmount = value; return true;
            case BodyField.BloodVolume: body.bloodVolume = value; return true;
            case BodyField.BloodViscosity: body.bloodViscosity = value; return true;
            case BodyField.BrainHealth: body.brainHealth = value; return true;
            case BodyField.BrainGrowSickness: body.brainGrowSickness = value; return true;
            case BodyField.StrokeAmount: body.strokeAmount = value; return true;
            case BodyField.TraumaAmount: body.traumaAmount = value; return true;
            case BodyField.HearingLoss: body.hearingLoss = value; return true;
            case BodyField.WeightOffset: body.weightOffset = value; return true;
            case BodyField.FibrillationProgress: body.fibrillationProgress = value; return true;
            case BodyField.Consciousness: body.consciousness = value; return true;
            case BodyField.Temperature: body.temperature = value; return true;
            case BodyField.ClawHealth: body.clawHealth = value; return true;
            case BodyField.VenomCurrent: body.venomCurrent = value; return true;
            case BodyField.VenomTotal: body.venomTotal = value; return true;
            case BodyField.SepticShock: body.septicShock = value; return true;
            case BodyField.RadiationSickness: body.radiationSickness = value; return true;
            case BodyField.InternalBleeding: body.internalBleeding = value; return true;
            case BodyField.Hemothorax: body.hemothorax = value; return true;
            case BodyField.BloodOxygen: body.bloodOxygen = value; return true;
            case BodyField.HeartRate: body.heartRate = value; return true;
            default: return Unknown(field);
        }
    }

    public static bool TrySetFlag(Body body, string field, bool value)
    {
        switch (field)
        {
            case BodyField.FibrillationForced: body.fibrillationForced = value; return true;
            default: return Unknown(field);
        }
    }

    public static bool TryGetLimb(Limb limb, string field, out float value)
    {
        switch (field)
        {
            case BodyField.LimbMuscleHealth: value = limb.muscleHealth; return true;
            case BodyField.LimbSkinHealth: value = limb.skinHealth; return true;
            case BodyField.LimbPain: value = limb.pain; return true;
            case BodyField.LimbInfectionAmount: value = limb.infectionAmount; return true;
            case BodyField.LimbBleedAmount: value = limb.bleedAmount; return true;
            default: value = 0f; return Unknown(field);
        }
    }

    public static bool TrySetLimb(Limb limb, string field, float value)
    {
        switch (field)
        {
            case BodyField.LimbMuscleHealth: limb.muscleHealth = value; return true;
            case BodyField.LimbSkinHealth: limb.skinHealth = value; return true;
            case BodyField.LimbPain: limb.pain = value; return true;
            case BodyField.LimbInfectionAmount: limb.infectionAmount = value; return true;
            case BodyField.LimbBleedAmount: limb.bleedAmount = value; return true;
            default: return Unknown(field);
        }
    }

    // ---- 专用字段（HealthSync 覆盖：只在主机写，写完由 EffectRunner 调用 ForceHealth）----

    public static void SetStimulantMultiplier(Body body, float value) => body.stimulantMultiplier = value;
    public static float GetStimulantMultiplier(Body body) => body.stimulantMultiplier;

    /// <summary>与 v0.5 天神下凡守卫一致：alive（= brainHealth &gt; 0）且 brainHealth &gt; 0。</summary>
    public static bool IsAlive(Body body) => body != null && body.alive && body.brainHealth > 0f;

    public static bool InCardiacArrest(Body body) => body.inCardiacArrest;

    /// <summary>
    /// 调用原版液体的 onDrink(amount, body)。ensureMindwipe 时在 body.mindWipe 为空时补挂 MindwipeScript
    /// （与 v0.5 Obdolbos 精神抹除一致）。"mindWipe" 在 HealthSync 里（mindwiped）。
    /// </summary>
    public static void DrinkLiquid(Body body, string liquidId, float amount, bool ensureMindwipe)
    {
        if (Liquids.Registry.TryGetValue(liquidId, out var liquid) && liquid?.onDrink != null)
            liquid.onDrink.Invoke(amount, body);
        else
            Plugin.Log.LogWarning($"[FieldWrites] liquid '{liquidId}' not found or has no onDrink.");

        if (!ensureMindwipe || body.mindWipe != null) return;
        var mw = body.GetComponent<MindwipeScript>() ?? body.gameObject.AddComponent<MindwipeScript>();
        mw.body = body;
        body.mindWipe = mw;
    }

    public static float GetJumpSpeed(Body body) => body.jumpSpeed;
    public static void SetJumpSpeed(Body body, float value) => body.jumpSpeed = value;

    public static void AddSickness(Body body, float amount) => body.sicknessAmount += amount;

    public static float GetStamina(Body body) => body.stamina;
    public static void SetStamina(Body body, float value) => body.stamina = value;

    /// <summary>staminaStrength.Evaluate(energy × 0.01)，与 v0.5 耐力恢复加成 / 惩罚的公式一致。</summary>
    public static float StaminaRecoveryRate(Body body) =>
        body.staminaStrength != null ? body.staminaStrength.Evaluate(body.energy * 0.01f) : 0f;

    public static void SetHardStimulants(Body body) => body.onHardStimulants = true;

    /// <summary>技能经验（"skills"）。沿用 v0.5 的升降级逻辑。</summary>
    public static void ReduceExp(Body body, int stat, float amount) =>
        SkillEffectHelper.ReduceExpDirect(body, stat, amount);

    /// <summary>技能经验（"skills"）直接增加，不受经验倍率影响，可升级（v0.5 AddExpDirect）。</summary>
    public static void AddExp(Body body, int stat, float amount) =>
        SkillEffectHelper.AddExpDirect(body, stat, amount);

    /// <summary>调用原版呕吐（由原版自己处理饱食、水分等后果）。</summary>
    public static void Vomit(Body body) => body.vomiter?.Vomit();

    /// <summary>所有未断肢：bleedAmount = 0、blockedBleeding = true；internalBleeding = hemothorax = 0。</summary>
    public static void StopAllBleeding(Body body)
    {
        if (body.limbs != null)
            foreach (var limb in body.limbs)
            {
                if (limb == null || limb.dismembered) continue;
                limb.bleedAmount = 0f;
                limb.blockedBleeding = true;
            }
        body.internalBleeding = 0f;
        body.hemothorax = 0f;
    }

    /// <summary>"blockedBleeding"：不在 HealthSync 里，客户端靠主机的 bleedAmount 同步看到效果。</summary>
    public static void SetBlockedBleeding(Body body, bool value)
    {
        if (body.limbs == null) return;
        foreach (var limb in body.limbs)
            if (limb != null && !limb.dismembered) limb.blockedBleeding = value;
    }

    /// <summary>原版 Painkillers 组件：不存在则创建并赋值，否则累加（与 v0.5 InjectOpiate 一致）。</summary>
    public static void AddOpiate(Body body, float amount)
    {
        var pk = body.GetComponent<Painkillers>();
        if (pk == null)
        {
            pk = body.gameObject.AddComponent<Painkillers>();
            pk.opiateAmount = amount;
        }
        else
        {
            pk.opiateAmount += amount;
        }
    }

    /// <summary>调用原版 Eat（"hunger"），保留原版副作用。</summary>
    public static void CallEat(Body body, float amount) => body.Eat(amount, 0f);

    /// <summary>调用原版 Drink（"thirst"），保留原版副作用。</summary>
    public static void CallDrink(Body body, float amount) => body.Drink(amount);

    /// <summary>调用原版液体的 onHealthUse(amount, 第一个未断肢肢体)，与 v0.5 Adrenaline 一致。</summary>
    public static void InjectLiquid(Body body, string liquidId, float amount)
    {
        if (!Liquids.Registry.TryGetValue(liquidId, out var liquid) || liquid?.onHealthUse == null)
        {
            Plugin.Log.LogWarning($"[FieldWrites] liquid '{liquidId}' not found or has no onHealthUse.");
            return;
        }
        if (body.limbs == null) return;
        foreach (var limb in body.limbs)
        {
            if (limb == null || limb.dismembered) continue;
            liquid.onHealthUse.Invoke(amount, limb);
            return;
        }
    }

    /// <summary>胸口肢体：LimbByName("chest") → LimbByName("torso") → limbs[1]（与 v0.5 SJ9 一致）。</summary>
    public static Limb? ChestLimb(Body body)
    {
        try
        {
            var limb = body.LimbByName("chest") ?? body.LimbByName("torso");
            if (limb != null) return limb;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogDebug($"[FieldWrites] LimbByName failed: {ex.Message}");
        }
        return body.limbs != null && body.limbs.Length > 1 ? body.limbs[1] : null;
    }

    // ---- HealthSync 不覆盖的字段：每台机器由表现层根据复制来的状态在本地写 ----

    /// <summary>颤抖（"miscShakeIntensity"）：原版每帧会衰减，这里只保证不低于目标值。</summary>
    public static void MaintainTremor(Body body, float intensity)
    {
        if (intensity <= 0f) return;
        if (body.miscShakeIntensity < intensity) body.miscShakeIntensity = intensity;
    }

    /// <summary>颤抖（"miscShakeIntensity"）直接覆盖（v0.5 3-(b-TG) / xTG-12 写法）。</summary>
    public static void SetTremor(Body body, float intensity) => body.miscShakeIntensity = intensity;

    public static void Log(string message) => Plugin.Log.LogInfo(message);

    public static void Warn(string message, Exception ex) => Plugin.Log.LogWarning($"{message}: {ex.Message}");

    private static bool _warnedUnknown;

    private static bool Unknown(string field)
    {
        if (!_warnedUnknown)
        {
            _warnedUnknown = true;
            Plugin.Log.LogWarning($"[FieldWrites] unknown field '{field}' in an effect definition.");
        }
        return false;
    }
}
