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

/// <summary>器官手术的判定结果（区分「没衰竭」与「修复次数用尽」两种拒绝原因）。</summary>
public enum RepairResult
{
    /// <summary>可以修复。</summary>
    Ok,
    /// <summary>器官没有衰竭，不需要修。</summary>
    NotFailing,
    /// <summary>修复次数已达上限，拒绝。</summary>
    Exhausted,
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
    /// <summary>负担自然消退的基础速率（每秒，完整度 100 时）。</summary>
    public const float BaseClearancePerSecond = 0.5f;
    /// <summary>肝损伤对免疫力的压制上限：完好度从受损阈值掉到衰竭阈值时线性拉满（v0.5 OrganImmunityPatch）。</summary>
    public const float LiverImmunitySuppression = 45f;

    // ---- 器官手术的遏制（2026-12-06 需求：遏制「无脑手术包恢复」）----
    /// <summary>
    /// 修复后的完好度上限序列：第 1 / 2 / 3 次修复分别只能恢复到 75 / 60 / 40。
    /// 上限疲劳按器官分别计数，肝与肾互不影响。
    /// </summary>
    public static readonly float[] RepairIntegrityCaps = { 75f, 60f, 40f };
    /// <summary>每个器官允许的修复次数；用满后（第 4 次起）拒绝手术，药也不消耗。</summary>
    public const int MaxOrganRepairs = 3;
    /// <summary>每次修复只减少这么多点器官负担（不再「无脑锁定」到 30）。</summary>
    public const float RepairLoadRelief = 80f;
    /// <summary>术后虚弱：每次手术后耐力上限下降的比例。</summary>
    public const float PostRepairStaminaPenalty = 0.2f;
    /// <summary>术后虚弱的持续时间（秒）。</summary>
    public const float PostRepairPenaltySeconds = 600f;
    /// <summary>原版耐力自然上限（Body.stamina 初始值 100）。</summary>
    public const float NaturalStaminaCap = 100f;

    // ---- 外部压力 / 重症侵蚀的触发阈值（2026-12-06 实机反馈：衰竭过快，收紧触发条件）----
    // 这些阈值同时被 OrganFunctionState.HasExternalStress 用来判断「这一秒是否需要推进」，
    // 必须只在这里定义一次，避免两处各写字面量。
    /// <summary>毒素负担从 0 起算，到该值拉满。</summary>
    public const float VenomStressFull = 80f;
    /// <summary>血容量低于该值时肾脏开始承压。</summary>
    public const float LowBloodVolumeThreshold = 60f;
    /// <summary>口渴低于该值时肾脏开始承压，降到 0 拉满。</summary>
    public const float ThirstStressThreshold = 20f;
    /// <summary>饥饿低于该值时肝脏开始承压，降到 0 拉满。</summary>
    public const float HungerStressThreshold = 20f;
    /// <summary>血氧低于该值时双器官开始被侵蚀。</summary>
    public const float HypoxiaThreshold = 80f;
    /// <summary>血氧从阈值再掉这么多（80 → 35）时侵蚀拉满。</summary>
    public const float HypoxiaFullSpan = 45f;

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

    /// <summary>
    /// 负担消退系数：完整度 100 时为 1，线性降到衰竭阈值处的 0（衰竭器官不再清除负担）。
    /// 2026-12-06 需求：负担减少速度与器官完整度挂钩，完整度越高消退越快。
    /// </summary>
    public static float ClearanceFactor(float integrity, float failureThreshold)
        => Clamp01((integrity - failureThreshold) / (100f - failureThreshold));

    /// <summary>默认状态（没有负担、完好、没有支持、没有用药窗口）：不需要每秒复制。</summary>
    public static bool IsDefault(OrganData? o) =>
        o == null ||
        (o.LiverLoad <= 0f && o.KidneyLoad <= 0f && o.LiverIntegrity >= 100f && o.KidneyIntegrity >= 100f &&
         o.LiverSupport <= 0f && o.KidneySupport <= 0f && o.Recent.Count == 0 && o.StaminaPenalty <= 0f);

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

    /// <summary>该器官已经做过的修复次数（肝 / 肾分别计数）。</summary>
    public static int Repairs(OrganData o, bool liver) => liver ? o.LiverRepairs : o.KidneyRepairs;

    /// <summary>
    /// 该器官当前的完好度上限：没修过是 100，修过按 75 / 60 / 40 递减。
    /// 自愈（<see cref="Step"/>）不得超过这个上限。
    /// </summary>
    public static float IntegrityCap(OrganData o, bool liver)
    {
        int repairs = Repairs(o, liver);
        if (repairs <= 0) return 100f;
        int index = Math.Min(repairs, RepairIntegrityCaps.Length) - 1;
        return RepairIntegrityCaps[index];
    }

    /// <summary>
    /// 能不能修（不改动状态）：没衰竭 → NotFailing；修复次数用尽 → Exhausted。
    /// 手术菜单与主机同步都用它做前置校验，避免玩家白白消耗手术包。
    /// </summary>
    public static RepairResult CheckRepair(OrganData o, bool liver)
    {
        float integrity = liver ? o.LiverIntegrity : o.KidneyIntegrity;
        float threshold = liver ? LiverFailureThreshold : KidneyFailureThreshold;
        if (integrity >= threshold) return RepairResult.NotFailing;
        if (Repairs(o, liver) >= MaxOrganRepairs) return RepairResult.Exhausted;
        return RepairResult.Ok;
    }

    /// <summary>
    /// 器官修复：只在衰竭且修复次数未用尽时生效。
    /// 修复后完好度回到本次的上限（75 / 60 / 40 递减），负担只减少 <see cref="RepairLoadRelief"/> 点，
    /// 并进入术后虚弱（耐力上限 −20%，<see cref="PostRepairPenaltySeconds"/> 秒）。
    /// </summary>
    public static RepairResult Repair(OrganData o, bool liver)
    {
        var check = CheckRepair(o, liver);
        if (check != RepairResult.Ok) return check;

        int next = Repairs(o, liver) + 1;
        int index = Math.Min(next, RepairIntegrityCaps.Length) - 1;
        float cap = RepairIntegrityCaps[index];

        if (liver)
        {
            o.LiverRepairs = next;
            o.LiverIntegrity = cap;
            o.LiverLoad = Math.Max(0f, o.LiverLoad - RepairLoadRelief);
            o.LiverSupport = Math.Max(o.LiverSupport, 90f);
        }
        else
        {
            o.KidneyRepairs = next;
            o.KidneyIntegrity = cap;
            o.KidneyLoad = Math.Max(0f, o.KidneyLoad - RepairLoadRelief);
            o.KidneySupport = Math.Max(o.KidneySupport, 90f);
        }

        // 术后虚弱：每次治疗都刷新 10 分钟的耐力上限惩罚（不叠加比例，只延长时间）。
        o.StaminaPenalty = PostRepairPenaltySeconds;
        return RepairResult.Ok;
    }

    /// <summary>
    /// 完全治疗：肝肾完好度回到 100、负担清零、支持剂计时清零、术后虚弱清零，
    /// **修复次数也清零**。
    ///
    /// heal 走的是原版控制台的调试指令（cheat），语义是「完全恢复」：
    /// 不应该被「同一器官最多修 3 次」这个面向正常游玩的约束挡住。
    /// 用药窗口（Recent）不清：那是重复用药的判定历史，不是伤病。
    /// </summary>
    public static void Heal(OrganData o)
    {
        // 先清零修复次数，IntegrityCap 才会回到 100（上限疲劳 75/60/40 随之解除）。
        o.LiverRepairs = 0;
        o.KidneyRepairs = 0;
        o.LiverIntegrity = Clamp(IntegrityCap(o, true), 0f, 100f);
        o.KidneyIntegrity = Clamp(IntegrityCap(o, false), 0f, 100f);
        o.LiverLoad = 0f;
        o.KidneyLoad = 0f;
        o.LiverSupport = 0f;
        o.KidneySupport = 0f;
        o.StaminaPenalty = 0f;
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

    /// <summary>
    /// 一个器官一步的负担消退、完整度消耗与自愈（v0.5 Step）。
    /// cap 是该器官当前的完好度上限（修过手术后是 75 / 60 / 40），自愈不得超过它。
    /// </summary>
    public static void Step(ref float load, ref float integrity, bool supported, float hydration, float dt,
        float failureThreshold, float externalStress, float cap = 100f)
    {
        // 存在外部压力时暂停自然消退：否则 0.1~0.5/秒的压力会被 0.5/秒的消退完全抵消。
        // 消退速度与完整度挂钩：完整度 100 为原速，线性降到衰竭阈值处的 0（2026-12-06 需求）。
        if (externalStress <= 0f)
            load = Clamp(load - BaseClearancePerSecond * ClearanceFactor(integrity, failureThreshold)
                * hydration * (supported ? 3f : 1f) * dt, 0f, MaxLoad);

        float drain = LoadStageOf(load) switch
        {
            LoadStage.Overdrawn => 1.5f,
            LoadStage.Severe => 0.2f,
            LoadStage.Moderate => 0.1f,
            _ => 0f,
        };
        integrity = Math.Max(0f, integrity - drain * dt);

        // 非衰竭且负担清空时缓慢自愈，衰竭必须手术；自愈不得超过该器官的上限（上限疲劳）。
        if (load < MildLoadThreshold && integrity > failureThreshold)
            integrity = Math.Min(Math.Min(cap, 100f), integrity + (supported ? 0.06f : 0.02f) * dt);
    }

    /// <summary>影响肝肾的身体因素个数（固定顺序：毒素、败血症、血容量、水分、饱食、血氧）。</summary>
    public const int StressorCount = 6;
    /// <summary>败血症对负担的拉满点（负担速率从 0.01 线性升到 0.3 / 0.2）。</summary>
    public const float SepticStressFull = 100f;
    /// <summary>败血症从该值起开始侵蚀完整度（不是负担）。</summary>
    public const float SepticErosionThreshold = 50f;

    /// <summary>
    /// 第 index 个身体因素对肝肾的影响（每秒速率，未乘支持剂系数）。
    /// ExternalStress / SevereErosion 的结算与健康面板的显示都从这里取数，保证「面板上看到的」
    /// 和「实际结算的」是同一份公式，不会两处各写一份阈值后漂移。
    /// </summary>
    public static OrganStressor StressorAt(BodyVitals v, int index)
    {
        switch (index)
        {
            case 0: // 毒素：大于 0 即承压，到 VenomStressFull 拉满
            {
                bool on = v.VenomTotal > 0f;
                float t = Clamp01(v.VenomTotal / VenomStressFull);
                return new OrganStressor("venom", v.VenomTotal, float.NaN,
                    on ? Lerp(0.01f, 0.6f, t) : 0f, on ? Lerp(0.01f, 0.4f, t) : 0f, 0f, 0f);
            }
            case 1: // 败血症：大于 0 即承压；到 50 起侵蚀完整度
            {
                bool on = v.SepticShock > 0f;
                float t = Clamp01(v.SepticShock / SepticStressFull);
                bool erode = v.SepticShock >= SepticErosionThreshold;
                return new OrganStressor("septic", v.SepticShock, float.NaN,
                    on ? Lerp(0.01f, 0.3f, t) : 0f, on ? Lerp(0.01f, 0.2f, t) : 0f,
                    erode ? 0.1f : 0f, erode ? 0.05f : 0f);
            }
            case 2: // 血容量低：只压肾脏
            {
                bool on = v.BloodVolume < LowBloodVolumeThreshold;
                return new OrganStressor("blood", v.BloodVolume, LowBloodVolumeThreshold,
                    0f, on ? 0.2f : 0f, 0f, 0f);
            }
            case 3: // 水分低：压肾脏；跌破 0 额外侵蚀
            {
                bool on = v.Thirst < ThirstStressThreshold;
                float t = Clamp01((ThirstStressThreshold - v.Thirst) / ThirstStressThreshold);
                return new OrganStressor("thirst", v.Thirst, ThirstStressThreshold,
                    0f, on ? Lerp(0.02f, 0.5f, t) : 0f, 0f, v.Thirst < 0f ? 0.5f : 0f);
            }
            case 4: // 饥饿：压肝脏；跌破 0 时负担直接 1/秒并侵蚀
            {
                bool on = v.Hunger < HungerStressThreshold;
                float t = Clamp01((HungerStressThreshold - v.Hunger) / HungerStressThreshold);
                float load = v.Hunger < 0f ? 1f : on ? Lerp(0.02f, 0.5f, t) : 0f;
                return new OrganStressor("hunger", v.Hunger, HungerStressThreshold,
                    load, 0f, v.Hunger < 0f ? 1f : 0f, 0f);
            }
            default: // 血氧低：双器官侵蚀
            {
                bool on = v.BloodOxygen < HypoxiaThreshold;
                float t = Clamp01((HypoxiaThreshold - v.BloodOxygen) / HypoxiaFullSpan);
                return new OrganStressor("oxygen", v.BloodOxygen, HypoxiaThreshold,
                    0f, 0f, on ? Lerp(0.01f, 0.5f, t) : 0f, on ? Lerp(0.01f, 0.5f, t) : 0f);
            }
        }
    }

    /// <summary>原版健康值对肝肾造成的持续负担（每秒速率），并按 dt 累加到负担上（v0.5 ApplyExternalStress）。</summary>
    public static void ExternalStress(OrganData o, BodyVitals v, float dt,
        out float liverStress, out float kidneyStress)
    {
        float liver = 0f, kidney = 0f;
        for (int i = 0; i < StressorCount; i++)
        {
            var s = StressorAt(v, i);
            liver += s.LiverLoad;
            kidney += s.KidneyLoad;
        }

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
        for (int i = 0; i < StressorCount; i++)
        {
            var s = StressorAt(v, i);
            liver += s.LiverErosion;
            kidney += s.KidneyErosion;
        }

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
        Step(ref liverLoad, ref liverInt, o.LiverSupport > 0f, 1f, dt, LiverFailureThreshold, liverStress,
            IntegrityCap(o, true));
        Step(ref kidneyLoad, ref kidneyInt, o.KidneySupport > 0f, hydration, dt, KidneyFailureThreshold, kidneyStress,
            IntegrityCap(o, false));
        o.LiverLoad = liverLoad; o.LiverIntegrity = liverInt;
        o.KidneyLoad = kidneyLoad; o.KidneyIntegrity = kidneyInt;
        SevereErosion(o, v, dt);
        o.LiverSupport = Math.Max(0f, o.LiverSupport - dt);
        o.KidneySupport = Math.Max(0f, o.KidneySupport - dt);
        o.StaminaPenalty = Math.Max(0f, o.StaminaPenalty - dt);
    }

    /// <summary>
    /// 术后虚弱时的耐力上限：自然上限 ×（1 + 其它来源的耐力上限加成）×（1 − 惩罚比例）。
    /// 这样既压低自然上限，也不会把 SJ6 之类的加成整个抹掉。
    /// </summary>
    public static float StaminaCapWithPenalty(float naturalCap, float bonus, float penalty)
        => naturalCap * (1f + bonus) * (1f - Clamp01(penalty));

    /// <summary>器官损伤造成的全身肌肉损耗总速率（每秒，未乘倍率）。</summary>
    public static float MuscleLossRate(OrganData o)
    {
        float rate = (LiverSeverity(o.LiverIntegrity) * 0.45f + KidneySeverity(o.KidneyIntegrity) * 0.3f) * 0.35f;
        if (o.LiverIntegrity < LiverFailureThreshold) rate += 0.5f;
        if (o.KidneyIntegrity < KidneyFailureThreshold) rate += 0.4f;
        return rate * MuscleLossScale;
    }
}

/// <summary>一个正在影响肝肾的身体因素（纯数据，结算与健康面板共用）。</summary>
public readonly struct OrganStressor
{
    /// <summary>语言 key 后缀（organ.stress.{Key}）。</summary>
    public readonly string Key;
    /// <summary>当前身体数值（面板显示用）。</summary>
    public readonly float Value;
    /// <summary>触发阈值：低于该值才影响；NaN 表示没有可显示的阈值（毒素、败血症大于 0 即承压）。</summary>
    public readonly float Threshold;
    /// <summary>每秒给肝 / 肾负担加多少（未乘支持剂的 0.3 系数）。</summary>
    public readonly float LiverLoad;
    public readonly float KidneyLoad;
    /// <summary>每秒侵蚀肝 / 肾完整度多少。</summary>
    public readonly float LiverErosion;
    public readonly float KidneyErosion;

    public OrganStressor(string key, float value, float threshold,
        float liverLoad, float kidneyLoad, float liverErosion, float kidneyErosion)
    {
        Key = key;
        Value = value;
        Threshold = threshold;
        LiverLoad = liverLoad;
        KidneyLoad = kidneyLoad;
        LiverErosion = liverErosion;
        KidneyErosion = kidneyErosion;
    }

    /// <summary>是否正在影响（任一速率大于 0）。</summary>
    public bool Active => LiverLoad > 0f || KidneyLoad > 0f || LiverErosion > 0f || KidneyErosion > 0f;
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
