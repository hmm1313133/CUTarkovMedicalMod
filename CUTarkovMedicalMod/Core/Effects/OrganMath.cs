using System;

namespace CUTarkovMedicalMod.Core.Effects;

/// <summary>负担分档。数值来自策划定义，状态栏与面板都按它显示。</summary>
public enum LoadStage
{
    Clear,
    Mild,
    Moderate,
    Severe,
    Overdrawn,
}

/// <summary>器官完好度阶段。</summary>
public enum OrganStage
{
    Normal,
    Damaged,
    Failure,
}

/// <summary>
/// 肝肾数值的纯计算（不引用 Unity / 游戏）。常量与公式逐项照搬 v0.5 OrganFunctionState，
/// 测试工程直接编译同一份源码核对。
/// </summary>
public static class OrganMath
{
    public const float LiverDamageThreshold = 60f;
    public const float KidneyDamageThreshold = 80f;
    public const float LiverFailureThreshold = 25f;
    public const float KidneyFailureThreshold = 30f;
    public const float MildLoadThreshold = 30f;
    public const float ModerateLoadThreshold = 55f;
    public const float SevereLoadThreshold = 70f;
    public const float OverdrawnLoadThreshold = 100f;
    public const float MaxLoad = 200f;
    public const float SupportDuration = 300f;
    public const float MuscleLossScale = 4f;

    public static float Clamp(float v, float min, float max) => v < min ? min : v > max ? max : v;
    public static float Clamp01(float v) => Clamp(v, 0f, 1f);
    public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);

    public static LoadStage LoadStageOf(float load)
        => load >= OverdrawnLoadThreshold ? LoadStage.Overdrawn
            : load >= SevereLoadThreshold ? LoadStage.Severe
            : load >= ModerateLoadThreshold ? LoadStage.Moderate
            : load >= MildLoadThreshold ? LoadStage.Mild
            : LoadStage.Clear;

    public static OrganStage StageOf(bool liver, float integrity)
    {
        float damage = liver ? LiverDamageThreshold : KidneyDamageThreshold;
        float failure = liver ? LiverFailureThreshold : KidneyFailureThreshold;
        if (integrity < failure) return OrganStage.Failure;
        return integrity < damage ? OrganStage.Damaged : OrganStage.Normal;
    }

    public static bool IsFailing(bool liver, float integrity) =>
        integrity < (liver ? LiverFailureThreshold : KidneyFailureThreshold);

    public static float LiverSeverity(float integrity)
        => integrity >= LiverDamageThreshold ? 0f
            : Clamp01((LiverDamageThreshold - integrity) / (LiverDamageThreshold - LiverFailureThreshold));

    public static float KidneySeverity(float integrity)
        => integrity >= KidneyDamageThreshold ? 0f
            : Clamp01((KidneyDamageThreshold - integrity) / (KidneyDamageThreshold - KidneyFailureThreshold));

    /// <summary>默认状态（没有负担、完好、没有支持、没有用药窗口）：不需要每秒复制。</summary>
    public static bool IsDefault(OrganData? o) =>
        o == null ||
        (o.LiverLoad <= 0f && o.KidneyLoad <= 0f && o.LiverIntegrity >= 100f && o.KidneyIntegrity >= 100f &&
         o.LiverSupport <= 0f && o.KidneySupport <= 0f && o.Recent.Count == 0);

    /// <summary>
    /// 剂量结算（v0.5 Dose）。window 为重复使用窗口（秒，0 表示不参与重复加成）；multiplier 为窗口内再次使用的倍数；
    /// minDose 为窗口内累计剂量门槛（ml，0 表示不限）；minRepeats 为从窗口内第几次使用开始乘倍率。
    /// </summary>
    public static void Dose(OrganData o, string id, float liver, float kidney, float multiplier = 1f,
        float window = 0f, float minDose = 0f, int minRepeats = 2, float doseMl = 0f)
    {
        bool tracksRepeat = window > 0f && multiplier > 1f;
        int previous = 0;
        float previousDose = 0f;
        if (tracksRepeat && o.Recent.TryGetValue(id, out var remaining) && remaining > 0f)
        {
            o.RecentCounts.TryGetValue(id, out previous);
            o.RecentDose.TryGetValue(id, out previousDose);
            if (previous < 1) previous = 1;
        }

        int repeats = previous + 1;
        float totalDose = previousDose + Math.Max(0f, doseMl);
        bool doseEligible = minDose <= 0f || totalDose >= minDose;
        bool boosted = tracksRepeat && doseEligible && repeats >= Math.Max(2, minRepeats);
        float mult = boosted ? multiplier : 1f;

        o.LiverLoad = Clamp(o.LiverLoad + liver * mult, 0f, MaxLoad);
        o.KidneyLoad = Clamp(o.KidneyLoad + kidney * mult, 0f, MaxLoad);

        if (tracksRepeat)
        {
            o.Recent[id] = window;
            o.RecentCounts[id] = repeats;
            o.RecentDose[id] = totalDose;
        }
    }

    /// <summary>肝 / 肾支持剂（v0.5 Support）：支持 300 秒，另一器官负担 +1。</summary>
    public static void Support(OrganData o, bool liver)
    {
        if (liver) { o.LiverSupport = SupportDuration; o.KidneyLoad = Clamp(o.KidneyLoad + 1f, 0f, MaxLoad); }
        else { o.KidneySupport = SupportDuration; o.LiverLoad = Clamp(o.LiverLoad + 1f, 0f, MaxLoad); }
    }

    /// <summary>CMS / 多功能工具的器官修复（v0.5 Repair）：只在衰竭时生效，完整度回到 65、负担降到 30。</summary>
    public static bool Repair(OrganData o, bool liver)
    {
        if (liver)
        {
            if (o.LiverIntegrity >= LiverFailureThreshold) return false;
            o.LiverIntegrity = 65f;
            o.LiverLoad = Math.Min(o.LiverLoad, 30f);
            o.LiverSupport = Math.Max(o.LiverSupport, 90f);
        }
        else
        {
            if (o.KidneyIntegrity >= KidneyFailureThreshold) return false;
            o.KidneyIntegrity = 65f;
            o.KidneyLoad = Math.Min(o.KidneyLoad, 30f);
            o.KidneySupport = Math.Max(o.KidneySupport, 90f);
        }
        return true;
    }

    /// <summary>每秒推进用药窗口剩余时间，到期移除（v0.5 Update 开头）。</summary>
    public static void TickRecent(OrganData o, float dt)
    {
        if (o.Recent.Count == 0) return;
        var keys = new System.Collections.Generic.List<string>(o.Recent.Keys);
        foreach (var key in keys)
        {
            var left = o.Recent[key] - dt;
            if (left <= 0f)
            {
                o.Recent.Remove(key);
                o.RecentCounts.Remove(key);
                o.RecentDose.Remove(key);
            }
            else
            {
                o.Recent[key] = left;
            }
        }
    }

    /// <summary>一个器官一步的负担消退、完整度消耗与自愈（v0.5 Step）。</summary>
    public static void Step(ref float load, ref float integrity, bool supported, float hydration, float dt,
        float failureThreshold, float externalStress)
    {
        // 存在外部压力时暂停自然消退：否则 0.1~0.5/秒的压力会被 0.5/秒的消退完全抵消。
        if (externalStress <= 0f)
            load = Clamp(load - 0.5f * hydration * (supported ? 3f : 1f) * dt, 0f, MaxLoad);

        float drain = LoadStageOf(load) switch
        {
            LoadStage.Overdrawn => 1.5f,
            LoadStage.Severe => 0.2f,
            LoadStage.Moderate => 0.1f,
            _ => 0f,
        };
        integrity = Math.Max(0f, integrity - drain * dt);

        // 非衰竭且负担清空时缓慢自愈，衰竭必须手术。
        if (load < MildLoadThreshold && integrity > failureThreshold)
            integrity = Math.Min(100f, integrity + (supported ? 0.06f : 0.02f) * dt);
    }

    /// <summary>原版健康值对肝肾造成的持续负担（每秒速率），并按 dt 累加到负担上（v0.5 ApplyExternalStress）。</summary>
    public static void ExternalStress(OrganData o, BodyVitals v, float dt,
        out float liverStress, out float kidneyStress)
    {
        float liver = 0f, kidney = 0f;
        if (v.VenomTotal > 0f)
        {
            float venom = Clamp01((v.VenomTotal - 1f) / 79f);
            liver += Lerp(0.01f, 0.6f, venom);
            kidney += Lerp(0.01f, 0.4f, venom);
        }
        if (v.SepticShock > 0f)
        {
            float septic = Clamp01(v.SepticShock / 100f);
            liver += Lerp(0.01f, 0.3f, septic);
            kidney += Lerp(0.01f, 0.2f, septic);
        }
        if (v.BloodVolume < 65f) kidney += 0.2f;
        if (v.Thirst < 30f) kidney += Lerp(0.02f, 0.5f, Clamp01((30f - v.Thirst) / 30f));
        if (v.Hunger < 0f) liver += 1f;
        else if (v.Hunger < 30f) liver += Lerp(0.02f, 0.5f, Clamp01((30f - v.Hunger) / 30f));

        if (o.LiverSupport > 0f) liver *= 0.3f;
        if (o.KidneySupport > 0f) kidney *= 0.3f;

        liverStress = liver;
        kidneyStress = kidney;
        if (liver != 0f) o.LiverLoad = Clamp(o.LiverLoad + liver * dt, 0f, MaxLoad);
        if (kidney != 0f) o.KidneyLoad = Clamp(o.KidneyLoad + kidney * dt, 0f, MaxLoad);
    }

    /// <summary>重症对器官完整度的持续侵蚀（v0.5 ApplySevereErosion）。</summary>
    public static void SevereErosion(OrganData o, BodyVitals v, float dt)
    {
        float liver = 0f, kidney = 0f;
        if (v.BloodOxygen < 88f)
        {
            float oxy = Clamp01((88f - v.BloodOxygen) / 53f);
            liver += Lerp(0.01f, 0.5f, oxy);
            kidney += Lerp(0.01f, 0.5f, oxy);
        }
        if (v.SepticShock >= 50f) { liver += 0.1f; kidney += 0.05f; }
        if (v.Thirst < 0f) kidney += 0.5f;
        if (v.Hunger < 0f) liver += 1f;

        if (liver > 0f) o.LiverIntegrity = Math.Max(0f, o.LiverIntegrity - liver * dt);
        if (kidney > 0f) o.KidneyIntegrity = Math.Max(0f, o.KidneyIntegrity - kidney * dt);
    }

    /// <summary>
    /// 主机每秒一次的完整推进（v0.5 Update 中 _elapsed ≥ 1 的分支）：用药窗口、外部压力、消退与消耗、重症侵蚀、支持计时。
    /// </summary>
    public static void TickSecond(OrganData o, BodyVitals v, float dt)
    {
        TickRecent(o, dt);
        float hydration = v.Thirst < 0f ? 0.25f : 1f;
        ExternalStress(o, v, dt, out var liverStress, out var kidneyStress);
        float liverLoad = o.LiverLoad, liverInt = o.LiverIntegrity;
        float kidneyLoad = o.KidneyLoad, kidneyInt = o.KidneyIntegrity;
        Step(ref liverLoad, ref liverInt, o.LiverSupport > 0f, 1f, dt, LiverFailureThreshold, liverStress);
        Step(ref kidneyLoad, ref kidneyInt, o.KidneySupport > 0f, hydration, dt, KidneyFailureThreshold, kidneyStress);
        o.LiverLoad = liverLoad; o.LiverIntegrity = liverInt;
        o.KidneyLoad = kidneyLoad; o.KidneyIntegrity = kidneyInt;
        SevereErosion(o, v, dt);
        o.LiverSupport = Math.Max(0f, o.LiverSupport - dt);
        o.KidneySupport = Math.Max(0f, o.KidneySupport - dt);
    }

    /// <summary>器官损伤造成的全身肌肉损耗总速率（每秒，未乘倍率）。</summary>
    public static float MuscleLossRate(OrganData o)
    {
        float rate = (LiverSeverity(o.LiverIntegrity) * 0.45f + KidneySeverity(o.KidneyIntegrity) * 0.3f) * 0.35f;
        if (o.LiverIntegrity < LiverFailureThreshold) rate += 0.5f;
        if (o.KidneyIntegrity < KidneyFailureThreshold) rate += 0.4f;
        return rate * MuscleLossScale;
    }
}

/// <summary>器官计算需要读取的原版身体数值快照。</summary>
public struct BodyVitals
{
    public float VenomTotal;
    public float SepticShock;
    public float BloodVolume;
    public float Thirst;
    public float Hunger;
    public float BloodOxygen;
}
