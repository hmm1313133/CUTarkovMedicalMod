using System;
using System.Collections.Generic;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>负担分档。数值来自策划定义，状态栏与面板都按它显示。</summary>
internal enum LoadStage
{
    Clear,
    Mild,
    Moderate,
    Severe,
    Overdrawn
}

/// <summary>器官完好度阶段。</summary>
internal enum OrganStage
{
    Normal,
    Damaged,
    Failure
}

internal sealed class OrganFunctionState : MonoBehaviour
{
    // 开始出现副作用的完好度
    internal const float LiverDamageThreshold = 60f;
    internal const float KidneyDamageThreshold = 80f;

    // 衰竭阈值：低于此值不可自然恢复，只能手术
    internal const float LiverFailureThreshold = 25f;
    internal const float KidneyFailureThreshold = 30f;

    // 负担分档阈值
    internal const float MildLoadThreshold = 30f;
    internal const float ModerateLoadThreshold = 55f;
    internal const float SevereLoadThreshold = 70f;
    internal const float OverdrawnLoadThreshold = 100f;
    internal const float MaxLoad = 200f;

    /// <summary>肌肉损耗倍率（1 = 与原来患病值同速率，4 = 比原来的患病值快 4 倍）。</summary>
    private const float MuscleLossScale = 4f;

    internal float LiverLoad, KidneyLoad;
    internal float LiverIntegrity = 100f, KidneyIntegrity = 100f;
    internal float LiverSupport, KidneySupport;
    private Body _body = null!;
    private float _elapsed;
    private readonly Dictionary<string, float> _recent = new();
    private readonly Dictionary<string, int> _recentCounts = new();
    private readonly Dictionary<string, float> _recentDose = new();

    internal static OrganFunctionState Get(Body body)
    {
        var state = body.GetComponent<OrganFunctionState>();
        if (state == null) state = body.gameObject.AddComponent<OrganFunctionState>();
        state._body = body;
        return state;
    }

    /// <summary>
    /// 剂量结算。id 为物品标识；window 为重复使用窗口（秒，从上次使用起算，0 表示不参与重复加成）；
    /// multiplier 为窗口内再次使用的倍数；minDose 为窗口内累计剂量门槛（ml，0 表示不限）；
    /// minRepeats 为从窗口内第几次使用开始乘倍率（表内“4 次以上”= 4）。
    /// </summary>
    internal void Dose(string id, float liver, float kidney, float multiplier = 1f, float window = 0f,
        float minDose = 0f, int minRepeats = 2, float doseMl = 0f)
    {
        if (!MedicalAuthorityService.IsAuthority || _body == null || !_body.alive) return;

        bool tracksRepeat = window > 0f && multiplier > 1f;
        int previous = 0;
        float previousDose = 0f;
        if (tracksRepeat && _recent.TryGetValue(id, out var remaining) && remaining > 0f)
        {
            _recentCounts.TryGetValue(id, out previous);
            _recentDose.TryGetValue(id, out previousDose);
            if (previous < 1) previous = 1;
        }

        int repeats = previous + 1;
        float totalDose = previousDose + Mathf.Max(0f, doseMl);
        bool doseEligible = minDose <= 0f || totalDose >= minDose;
        bool boosted = tracksRepeat && doseEligible && repeats >= Mathf.Max(2, minRepeats);
        float mult = boosted ? multiplier : 1f;

        LiverLoad = Mathf.Clamp(LiverLoad + liver * mult, 0f, MaxLoad);
        KidneyLoad = Mathf.Clamp(KidneyLoad + kidney * mult, 0f, MaxLoad);

        // 窗口内累计次数与剂量始终刷新（即使还没到加成门槛），这样“累计 60ml 以上”才成立。
        if (tracksRepeat)
        {
            _recent[id] = window;
            _recentCounts[id] = repeats;
            _recentDose[id] = totalDose;
        }
    }

    internal void Support(bool liver)
    {
        if (liver) { LiverSupport = 300f; KidneyLoad = Mathf.Clamp(KidneyLoad + 1f, 0f, MaxLoad); }
        else { KidneySupport = 300f; LiverLoad = Mathf.Clamp(LiverLoad + 1f, 0f, MaxLoad); }
    }

    /// <summary>衰竭手术：只允许在器官低于衰竭阈值时执行，术后脱离衰竭并降低负担。</summary>
    internal bool TrySurgery(bool liver)
    {
        if (!MedicalAuthorityService.IsAuthority) return false;
        if (liver)
        {
            if (LiverIntegrity >= LiverFailureThreshold) return false;
            LiverIntegrity = 40f;
            LiverLoad = Mathf.Min(LiverLoad, 50f);
            LiverSupport = Mathf.Max(LiverSupport, 90f);
        }
        else
        {
            if (KidneyIntegrity >= KidneyFailureThreshold) return false;
            KidneyIntegrity = 45f;
            KidneyLoad = Mathf.Min(KidneyLoad, 50f);
            KidneySupport = Mathf.Max(KidneySupport, 90f);
        }
        return true;
    }

    /// <summary>
    /// CMS / Surv12 多环节手术的修复结算：完整度恢复到 65，负担降到 30。
    /// 只允许在器官低于衰竭阈值时执行。
    /// </summary>
    internal bool Repair(bool liver)
    {
        if (!MedicalAuthorityService.IsAuthority) return false;
        if (liver)
        {
            if (LiverIntegrity >= LiverFailureThreshold) return false;
            LiverIntegrity = 65f;
            LiverLoad = Mathf.Min(LiverLoad, 30f);
            LiverSupport = Mathf.Max(LiverSupport, 90f);
        }
        else
        {
            if (KidneyIntegrity >= KidneyFailureThreshold) return false;
            KidneyIntegrity = 65f;
            KidneyLoad = Mathf.Min(KidneyLoad, 30f);
            KidneySupport = Mathf.Max(KidneySupport, 90f);
        }
        return true;
    }

    private void Update()
    {
        if (_body == null || !_body.alive ||
            (WorldGeneration.world != null && (WorldGeneration.world.generatingWorld || WorldGeneration.world.cutsceneActive))) return;

        // 多人客户端：器官完整度由主机每秒同步过来，但「肌肉损耗」改的是肢体健康，
        // 而肢体健康在 Together 里是客户端权威（本地上传会覆盖主机的修改）。
        // 所以客户端要用同步来的器官数值自己把这份损耗结算一次，否则等于没生效。
        if (!MedicalAuthorityService.IsAuthority)
        {
            var localBody = PlayerCamera.main != null ? PlayerCamera.main.body : null;
            if (localBody == _body) ApplyMuscleLossRate(Time.deltaTime);
            return;
        }

        _elapsed += Time.deltaTime;
        if (_elapsed < 1f) return;
        float dt = Mathf.Min(_elapsed, 2f);
        _elapsed = 0f;
        foreach (var key in new List<string>(_recent.Keys))
        {
            _recent[key] -= dt;
            if (_recent[key] <= 0f)
            {
                _recent.Remove(key);
                _recentCounts.Remove(key);
                _recentDose.Remove(key);
            }
        }

        // 严重脱水时负担消退更慢（×0.25），只影响消退、不影响压力；
        // 注意 thirst<0 本身会产生肾外部压力，消退在 Step 内会被整体跳过。
        float hydration = _body.thirst < 0f ? 0.25f : 1f;
        float liverStress, kidneyStress;
        ApplyExternalStress(dt, out liverStress, out kidneyStress);
        Step(ref LiverLoad, ref LiverIntegrity, LiverSupport > 0f, 1f, dt, LiverFailureThreshold, liverStress);
        Step(ref KidneyLoad, ref KidneyIntegrity, KidneySupport > 0f, hydration, dt, KidneyFailureThreshold, kidneyStress);
        ApplySevereErosion(dt);
        LiverSupport = Mathf.Max(0f, LiverSupport - dt);
        KidneySupport = Mathf.Max(0f, KidneySupport - dt);

        float liverDamage = LiverSeverity(LiverIntegrity);
        float kidneyDamage = KidneySeverity(KidneyIntegrity);
        bool liverFailure = LiverIntegrity < LiverFailureThreshold;
        bool kidneyFailure = KidneyIntegrity < KidneyFailureThreshold;

        // 持续副作用：肝损伤消耗体力、抑制食欲；肾损伤加剧口渴。
        _body.energy = Mathf.Max(0f, _body.energy - liverDamage * 0.06f * dt);
        _body.hunger = Mathf.Max(0f, _body.hunger - liverDamage * 0.03f * dt);
        _body.thirst -= kidneyDamage * 0.12f * dt;

        // 衰竭期急性症状：肝内出血、肾性尿毒症。
        // 内出血交给原版机制处理（自动掉血容量、触发吐血），不直接改血容量。
        if (liverFailure)
            _body.internalBleeding = Mathf.Clamp(_body.internalBleeding + 0.2f * dt, 0f, 100f);
        if (kidneyFailure)
            _body.thirst -= 0.3f * dt;

        // 患病值改为「全身肌肉损耗」（按当前器官数值结算）
        ApplyMuscleLossRate(dt);
    }

    /// <summary>按当前器官完整度结算这一帧的全身肌肉损耗（主机与客户端共用）。</summary>
    private void ApplyMuscleLossRate(float dt)
    {
        float liverDamage = LiverSeverity(LiverIntegrity);
        float kidneyDamage = KidneySeverity(KidneyIntegrity);

        // 与原患病值同速率：(肝 0.45 + 肾 0.3) × 0.35 / 秒
        float muscleRate = (liverDamage * 0.45f + kidneyDamage * 0.3f) * 0.35f;
        if (LiverIntegrity < LiverFailureThreshold) muscleRate += 0.5f;
        if (KidneyIntegrity < KidneyFailureThreshold) muscleRate += 0.4f;

        // 远程玩家身体的肢体健康由该客户端自己上传，主机算了也会被覆盖；
        // 这里跳过，避免两边各算一份造成数值来回跳。
        if (IsRemotePlayerBody()) return;

        ApplyMuscleLoss(muscleRate * MuscleLossScale, dt);
    }

    /// <summary>这个身体是不是「别人的」玩家身体（多人主机视角）。</summary>
    private bool IsRemotePlayerBody()
    {
        try
        {
            if (!KrokMpHelper.IsMultiplayer || _body == null) return false;
            var dict = EffectBackup.GetBodyToPlayerDict();
            if (dict == null || !dict.TryGetValue(_body, out var player) || player == null) return false;
            var pid = EffectBackup.InvokeGetPersistentId(player);
            var local = EffectSyncNetwork.GetLocalPlayerPidPublic();
            return !string.IsNullOrEmpty(pid) && !string.IsNullOrEmpty(local) && pid != local;
        }
        catch { return false; }
    }

    /// <summary>原版健康值对肝肾造成的持续负担（每秒速率，按 dt 累加）。</summary>
    private void ApplyExternalStress(float dt, out float liverStress, out float kidneyStress)
    {
        float liver = 0f, kidney = 0f;

        // 毒素：线性。毒素 1 时 肝 +0.01 / 肾 +0.01，毒素 80 达到顶峰 肝 +0.6 / 肾 +0.4。
        if (_body.venomTotal > 0f)
        {
            float venom = Mathf.Clamp01((_body.venomTotal - 1f) / 79f);
            liver += Mathf.Lerp(0.01f, 0.6f, venom);
            kidney += Mathf.Lerp(0.01f, 0.4f, venom);
        }
        // 败血症：0→100 线性，肝脏 0.01→0.3/秒、肾脏 0.01→0.2/秒。
        if (_body.septicShock > 0f)
        {
            float septic = Mathf.Clamp01(_body.septicShock / 100f);
            liver += Mathf.Lerp(0.01f, 0.3f, septic);
            kidney += Mathf.Lerp(0.01f, 0.2f, septic);
        }
        // 低血容量：低于 65% 时只压肾脏。
        if (_body.bloodVolume < 65f) kidney += 0.2f;

        // 脱水：水分 30→0 线性从 0.02 升到 0.5。
        if (_body.thirst < 30f)
            kidney += Mathf.Lerp(0.02f, 0.5f, Mathf.Clamp01((30f - _body.thirst) / 30f));

        // 饥饿：30→0 线性从 0.02 升到 0.5；跌破 0 后固定 1。
        if (_body.hunger < 0f) liver += 1f;
        else if (_body.hunger < 30f)
            liver += Mathf.Lerp(0.02f, 0.5f, Mathf.Clamp01((30f - _body.hunger) / 30f));

        // 器官支持中：外部压力降至 30%。
        if (LiverSupport > 0f) liver *= 0.3f;
        if (KidneySupport > 0f) kidney *= 0.3f;

        liverStress = liver;
        kidneyStress = kidney;
        if (liver != 0f) LiverLoad = Mathf.Clamp(LiverLoad + liver * dt, 0f, MaxLoad);
        if (kidney != 0f) KidneyLoad = Mathf.Clamp(KidneyLoad + kidney * dt, 0f, MaxLoad);
    }

    /// <summary>按每秒总速率损耗全身肌肉（平摊到所有未截肢肢体）。</summary>
    private void ApplyMuscleLoss(float totalPerSecond, float dt)
    {
        if (totalPerSecond <= 0f || _body == null || _body.limbs == null) return;

        int count = 0;
        var limbs = _body.limbs;
        for (int i = 0; i < limbs.Length; i++)
        {
            var limb = limbs[i];
            if (limb != null && !limb.dismembered) count++;
        }
        if (count <= 0) return;

        float perLimb = totalPerSecond / count * dt;
        for (int i = 0; i < limbs.Length; i++)
        {
            var limb = limbs[i];
            if (limb == null || limb.dismembered) continue;
            limb.muscleHealth = Mathf.Max(0f, limb.muscleHealth - perLimb);
        }
    }

    /// <summary>重症对器官完整度的持续侵蚀（每秒速率）。</summary>
    private void ApplySevereErosion(float dt)
    {
        float liver = 0f, kidney = 0f;

        // 低氧：线性。血氧 88 时开始 肝 -0.01 / 肾 -0.01，血氧 35 时达到顶峰 肝 -0.5 / 肾 -0.5。
        if (_body.bloodOxygen < 88f)
        {
            float oxy = Mathf.Clamp01((88f - _body.bloodOxygen) / 53f);
            liver += Mathf.Lerp(0.01f, 0.5f, oxy);
            kidney += Mathf.Lerp(0.01f, 0.5f, oxy);
        }
        // 败血症 50 以上。
        if (_body.septicShock >= 50f) { liver += 0.1f; kidney += 0.05f; }
        // 严重脱水：水分跌破 0 后肾脏快速受损。
        if (_body.thirst < 0f) kidney += 0.5f;
        // 严重饥饿：饥饿跌破 0 后肝脏快速受损。
        if (_body.hunger < 0f) liver += 1f;

        if (liver > 0f) LiverIntegrity = Mathf.Max(0f, LiverIntegrity - liver * dt);
        if (kidney > 0f) KidneyIntegrity = Mathf.Max(0f, KidneyIntegrity - kidney * dt);
    }

    private static void Step(ref float load, ref float integrity, bool supported, float hydration, float dt,
        float failureThreshold, float externalStress)
    {
        // 存在外部压力时暂停自然消退：否则 0.1~0.5/秒的压力会被 0.5/秒的消退完全抵消。
        if (externalStress <= 0f)
            load = Mathf.Clamp(load - 0.5f * hydration * (supported ? 3f : 1f) * dt, 0f, MaxLoad);

        float drain = LoadStageOf(load) switch
        {
            LoadStage.Overdrawn => 1.5f,   // 100+：每秒 1.5 点
            LoadStage.Severe => 0.2f,      // 70+：每 5 秒 1 点
            LoadStage.Moderate => 0.1f,    // 55+：每 10 秒 1 点
            _ => 0f
        };
        integrity = Mathf.Max(0f, integrity - drain * dt);

        // 非衰竭且负担清空时缓慢自愈，衰竭必须手术。
        if (load < MildLoadThreshold && integrity > failureThreshold)
            integrity = Mathf.Min(100f, integrity + (supported ? 0.06f : 0.02f) * dt);
    }

    internal static LoadStage LoadStageOf(float load)
        => load >= OverdrawnLoadThreshold ? LoadStage.Overdrawn
            : load >= SevereLoadThreshold ? LoadStage.Severe
            : load >= ModerateLoadThreshold ? LoadStage.Moderate
            : load >= MildLoadThreshold ? LoadStage.Mild
            : LoadStage.Clear;

    internal static OrganStage StageOf(bool liver, float integrity)
    {
        float damage = liver ? LiverDamageThreshold : KidneyDamageThreshold;
        float failure = liver ? LiverFailureThreshold : KidneyFailureThreshold;
        if (integrity < failure) return OrganStage.Failure;
        return integrity < damage ? OrganStage.Damaged : OrganStage.Normal;
    }

    internal static float LiverSeverity(float integrity)
        => integrity >= LiverDamageThreshold ? 0f
            : Mathf.Clamp01((LiverDamageThreshold - integrity) / (LiverDamageThreshold - LiverFailureThreshold));

    internal static float KidneySeverity(float integrity)
        => integrity >= KidneyDamageThreshold ? 0f
            : Mathf.Clamp01((KidneyDamageThreshold - integrity) / (KidneyDamageThreshold - KidneyFailureThreshold));

    internal JObject Capture()
    {
        var recent = new JObject();
        foreach (var entry in _recent) recent[entry.Key] = entry.Value;
        var recentCounts = new JObject();
        foreach (var entry in _recentCounts) recentCounts[entry.Key] = entry.Value;
        var recentDose = new JObject();
        foreach (var entry in _recentDose) recentDose[entry.Key] = entry.Value;
        return new JObject { ["version"] = 3, ["liverLoad"] = LiverLoad, ["kidneyLoad"] = KidneyLoad,
            ["liverIntegrity"] = LiverIntegrity, ["kidneyIntegrity"] = KidneyIntegrity,
            ["liverSupport"] = LiverSupport, ["kidneySupport"] = KidneySupport,
            ["recent"] = recent, ["recentCounts"] = recentCounts, ["recentDose"] = recentDose };
    }

    internal void Restore(JToken value)
    {
        LiverLoad = Read(value, "liverLoad", 0f, MaxLoad);
        KidneyLoad = Read(value, "kidneyLoad", 0f, MaxLoad);
        LiverIntegrity = Read(value, "liverIntegrity", 100f, 100f);
        KidneyIntegrity = Read(value, "kidneyIntegrity", 100f, 100f);
        LiverSupport = Read(value, "liverSupport", 0f, 300f);
        KidneySupport = Read(value, "kidneySupport", 0f, 300f);
        _elapsed = 0f;
        _recent.Clear();
        _recentCounts.Clear();
        _recentDose.Clear();
        if (value["recent"] is JObject recent)
            foreach (var entry in recent.Properties()) _recent[entry.Name] = Read(recent, entry.Name, 0f, 7200f);
        if (value["recentCounts"] is JObject counts)
            foreach (var entry in counts.Properties())
                _recentCounts[entry.Name] = Mathf.Max(1, entry.Value.Value<int>());
        if (value["recentDose"] is JObject doses)
            foreach (var entry in doses.Properties())
                _recentDose[entry.Name] = Mathf.Max(0f, entry.Value.Value<float>());
        // 旧版本存档没有 recentCounts：窗口仍在时按“已使用 1 次”处理，保证下一次仍会加成。
        foreach (var key in _recent.Keys)
            if (!_recentCounts.ContainsKey(key)) _recentCounts[key] = 1;
    }

    private static float Read(JToken value, string key, float fallback, float maximum)
    {
        float result = value[key]?.Value<float>() ?? fallback;
        return float.IsNaN(result) || float.IsInfinity(result) ? fallback : Mathf.Clamp(result, 0f, maximum);
    }
}

[HarmonyPatch(typeof(Body), "HandlePeriodicChecks")]
internal static class OrganClottingPatch
{
    private static readonly System.Reflection.FieldInfo SecondCheckField =
        AccessTools.Field(typeof(Body), "secondCheckTime");

    private static void Prefix(Body __instance, out float __state)
        => __state = (float)(SecondCheckField?.GetValue(__instance) ?? 0f);

    private static void Postfix(Body __instance, float __state)
    {
        if (!MedicalAuthorityService.IsAuthority || SecondCheckField == null) return;
        float now = (float)SecondCheckField.GetValue(__instance);
        // 原版只在 secondCheckTime 越过 1 秒时重置凝血速度；只在那一帧补一次器官惩罚，避免每帧复利叠乘。
        if (now >= __state) return;
        var state = __instance.GetComponent<OrganFunctionState>();
        if (state != null) __instance.bleedClottingSpeed *= 1f - 0.6f * OrganFunctionState.LiverSeverity(state.LiverIntegrity);
    }
}

/// <summary>
/// 肾脏负责清除毒素：原版在 HandleBody 中把 venomTotal 每帧往 0 拉 dt/10.5，
/// 这里按肾脏完好度把其中一部分补回去，完好度越低毒素排得越慢。
/// </summary>
[HarmonyPatch(typeof(Body), "HandleBody")]
internal static class OrganToxinClearancePatch
{
    private static void Postfix(Body __instance)
    {
        if (!MedicalAuthorityService.IsAuthority || __instance == null || __instance.venomTotal <= 0f) return;
        var state = __instance.GetComponent<OrganFunctionState>();
        if (state == null) return;

        float dt = Time.deltaTime;
        float add = 0f;

        // 肾脏：完好度 80 时正常，30 时只剩约 9%，衰竭期几乎排不出去。
        if (state.KidneyIntegrity < OrganFunctionState.KidneyDamageThreshold)
        {
            float factor = Mathf.Clamp(
                (state.KidneyIntegrity - OrganFunctionState.KidneyFailureThreshold) / 55f, 0.08f, 1f);
            add += (1f - factor) * (dt / 10.5f);
        }

        // 肝脏衰竭：完全无法分解毒素，且体内有毒素时以每秒 0.2 累积。
        if (state.LiverIntegrity < OrganFunctionState.LiverFailureThreshold)
        {
            add += dt / 10.5f;      // 抵消原版的自然清除
            add += 0.2f * dt;       // 净累积
        }

        if (add > 0f)
            __instance.venomTotal = Mathf.Min(999f, __instance.venomTotal + add);
    }
}

/// <summary>
/// 肝脏合成的蛋白直接影响免疫：原版每半秒重算 immunity，
/// 这里在同一结算帧追加肝损伤的免疫压制，并同步感染速度曲线。
/// </summary>
[HarmonyPatch(typeof(Body), "HandlePeriodicChecks")]
internal static class OrganImmunityPatch
{
    private static readonly System.Reflection.FieldInfo HalfSecondField =
        AccessTools.Field(typeof(Body), "halfSecondCheckTime");

    private static void Prefix(Body __instance, out float __state)
        => __state = (float)(HalfSecondField?.GetValue(__instance) ?? 0f);

    private static void Postfix(Body __instance, float __state)
    {
        if (!MedicalAuthorityService.IsAuthority || HalfSecondField == null) return;
        float now = (float)HalfSecondField.GetValue(__instance);
        // 只有 immunity 被重算的那一帧才追加，避免每帧复利扣减。
        if (now >= __state) return;

        var state = __instance.GetComponent<OrganFunctionState>();
        if (state == null) return;
        float severity = OrganFunctionState.LiverSeverity(state.LiverIntegrity);
        if (severity <= 0f) return;

        __instance.immunity = Mathf.Clamp(__instance.immunity - severity * 45f, 0f, 200f);
        __instance.curImmunityMult = __instance.immunityInfectionSpeed.Evaluate(__instance.immunity);
    }
}

[HarmonyPatch(typeof(Body), "HandleCirculation")]
internal static class OrganStaminaPatch
{
    private static void Prefix(Body __instance, out float __state) => __state = __instance.stamina;
    private static void Postfix(Body __instance, float __state)
    {
        if (!MedicalAuthorityService.IsAuthority || __instance.stamina <= __state) return;
        var state = __instance.GetComponent<OrganFunctionState>();
        if (state != null) __instance.stamina -= (__instance.stamina - __state) * 0.5f * OrganFunctionState.KidneySeverity(state.KidneyIntegrity);
    }
}
