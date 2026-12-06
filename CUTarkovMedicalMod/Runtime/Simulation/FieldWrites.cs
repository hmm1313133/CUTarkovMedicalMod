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

    /// <summary>
    /// 耐力上限裁剪（只降不升）。术后虚弱每帧把耐力压到上限以内：
    /// 原版耐力恢复会一直把 stamina 顶回自然上限，必须每帧裁一次。
    /// </summary>
    public static void ClampStamina(Body body, float cap)
    {
        if (body == null) return;
        if (body.stamina > cap) body.stamina = cap;
    }

    /// <summary>staminaStrength.Evaluate(energy × 0.01)，与 v0.5 耐力恢复加成 / 惩罚的公式一致。</summary>
    public static float StaminaRecoveryRate(Body body) =>
        body.staminaStrength != null ? body.staminaStrength.Evaluate(body.energy * 0.01f) : 0f;

    public static void SetHardStimulants(Body body) => body.onHardStimulants = true;

    /// <summary>
    /// 1 个内部血容量单位对应多少升：原版 bloodToLiters(1) × body.bloodScale（角色血容量倍率）。
    /// 原版显示的血量升数 = bloodToLitersBody(bloodVolume) × bloodScale = (2.5 + bloodVolume × 0.025) × bloodScale，
    /// 所以按升给药时要除以这个值换算回内部刻度（内部 100 = 满，各角色都一样）。
    /// </summary>
    public static float BloodLitersPerUnit(Body body)
    {
        if (body == null) return 0f;
        float perUnit = body.bloodToLiters(1f) * body.bloodScale;
        return perUnit > 0f ? perUnit : 0f;
    }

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

    // ---- 急救包、夹板（肢体字段；skinHealAmount 不在 HealthSync 里，其余都在 CharacterLimbHealthState 里）----

    /// <summary>
    /// 绷带小游戏的一次回调（原版每转 20° 调一次 OnUse(1/18)）。数值与 v0.5 各急救包回调逐项一致，
    /// 系数为 0 的字段不写。thermal 由开始时的胸部 + 低体温判定决定（Salewa）。
    /// </summary>
    public static void BandageStep(Limb limb, Item item, BandageKitDef kit, float normalAngle, bool thermal)
    {
        var perf = normalAngle / kit.Divisor;
        item.condition = Mathf.Max(0f, item.condition - perf);
        if (kit.Bone > 0f) limb.boneHealTimer = Mathf.Max(0f, limb.boneHealTimer - perf * kit.Bone);
        if (kit.Dislocation > 0f) limb.dislocationTimer = Mathf.Max(0f, limb.dislocationTimer - perf * kit.Dislocation);
        if (kit.DisinfectPerAngle > 0f) limb.disinfectionTime += normalAngle * kit.DisinfectPerAngle;
        if (kit.SkinHeal > 0f) limb.skinHealAmount += perf * kit.SkinHeal;
        if (kit.SkinDirect > 0f) limb.skinHealth = Mathf.Min(100f, limb.skinHealth + perf * kit.SkinDirect);
        if (kit.Muscle > 0f) limb.muscleHealth += perf * kit.Muscle;
        if (kit.BleedReduce > 0f) limb.bleedAmount = Mathf.Max(0f, limb.bleedAmount - perf * kit.BleedReduce);
        if (kit.BleedSlow > 0f) limb.bandageSlowAmount += perf * kit.BleedSlow;

        var body = limb.body;
        if (thermal && body != null)
        {
            var before = body.temperature;
            body.temperature = Mathf.Min(kit.TempCap, before + normalAngle * kit.TempPerAngle);
            if (body.temperature < before) body.temperature = before;
        }
        if (kit.DisinfectPerPerf > 0f) limb.disinfectionTime += perf * kit.DisinfectPerPerf;
        if (kit.Opiate > 0f && body != null) AddOpiate(body, perf * kit.Opiate);
    }

    /// <summary>"temperature"：Salewa 保温模式的开始判定。</summary>
    public static float TemperatureOf(Body body) => body != null ? body.temperature : float.NaN;

    /// <summary>
    /// 挂不归还的夹板（"splinted" 由原版 SplintLimb 设置，随 HealthSync 的 has_splint 同步）。
    /// 与 v0.5 一致：conditionLossMinute = 1 / 持续分钟，condition = 1。
    /// </summary>
    public static void AttachSplint(Limb limb, SplintDef def)
    {
        var splint = limb.gameObject.AddComponent<SplintLimb>();
        splint.conditionLossMinute = 1f / def.DurationMinutes;
        splint.condition = 1f;
        splint.item = ItemUseDefs.NoReturnSplintMarker;
    }

    // ---- 液体药品与外用药的命名钩子（数值见 Core/Effects/TopicalDefs.cs，与 v0.5 回调逐项一致）----

    /// <summary>
    /// AI-2 一次注射回调（v0.5 onHealthUse，p = ml × 0.1）："radiationSickness"、"internalBleeding"、"sicknessAmount"、
    /// 阿片、免疫减幅（每次回调一条，各自 300 秒）、原版 Eat / Drink 各 −p。
    /// </summary>
    public static void Ai2Injected(Body body, float ml)
    {
        var p = ml * Ai2Dose.PerMl;
        body.radiationSickness = Mathf.Max(0f, body.radiationSickness - Ai2Dose.RadiationReduce * p);
        AddOpiate(body, Ai2Dose.Opiate * p);
        body.internalBleeding = Mathf.Max(0f, body.internalBleeding - Ai2Dose.InternalBleedReduce * p);
        body.sicknessAmount += Ai2Dose.Sickness * p;
        ImmunityReductionManager.AddReduction(body, Ai2Dose.ImmunityReduce * p, Ai2Dose.ImmunityReduceSeconds);
        body.Eat(-Ai2Dose.FoodWaterCost * p, 0f);
        body.Drink(-Ai2Dose.FoodWaterCost * p);
    }

    /// <summary>
    /// 免疫修正的唯一写入口：原版重算 immunity 之后，一次性减去本 mod 的全部修正量（药物减幅 + 肝损伤压制），
    /// 并同步刷新 curImmunityMult（原版在同一处重算里已经算过一次，这里按修正后的值重算）。
    /// 只保证不低于 0；上界由原版 Clamp 与 CUCoreLib 的公式加成决定，这里不再二次封顶。
    /// 调用方必须保证只在原版重算 immunity 的那一帧调用（见 ImmunityModifiers）。
    /// </summary>
    public static void ApplyImmunityModifiers(Body body, float suppression)
    {
        if (body == null || suppression <= 0f) return;
        body.immunity = Mathf.Max(0f, body.immunity - suppression);
        body.curImmunityMult = body.immunityInfectionSpeed.Evaluate(body.immunity);
    }

    /// <summary>凡士林一次涂抹（v0.5 onHealthUse，与毫升数无关）："dirtyness"、肢体 "skinHealth"、手臂时 "clawHealth"。</summary>
    public static void VaselineApplied(Limb limb)
    {
        var body = limb.body;
        if (body == null) return;
        body.dirtyness = Mathf.Max(0f, body.dirtyness - VaselineDose.DirtReduce);
        limb.skinHealth = Mathf.Min(100f, limb.skinHealth + VaselineDose.SkinHeal);
        if (limb.isArm) body.clawHealth = Mathf.Min(100f, body.clawHealth + VaselineDose.ClawHealOnArm);
    }

    /// <summary>双氧水一次使用（v0.5 H2O2UseLimbAction）：消毒 480 秒、疼痛按表皮完整度增加、耐久 −1/5。耐久为 0 时不生效。</summary>
    public static void H2O2Applied(Limb limb, Item item)
    {
        if (item.condition <= 0f) return;
        limb.SetDisinfect(H2O2Dose.DisinfectSeconds);
        var integrity = Mathf.Clamp01(limb.skinHealth / 100f);
        limb.pain = Mathf.Min(100f, limb.pain + Mathf.Lerp(H2O2Dose.PainAtNoSkin, H2O2Dose.PainAtFullSkin, integrity));
        ConsumeCondition(item, H2O2Dose.ConditionCost, H2O2Dose.ConditionSnapBelow);
    }

    // ---- Dune 物种针剂缩放（v0.5 DuneDrugScaling：正面 ×0.8、负面 ×1.1，数值不变）----

    /// <summary>
    /// 用针剂前后的快照把差值按好坏方向缩放后写回。字段：energy、stamina、happiness、immunity、hunger、thirst、
    /// bloodVolume、adrenaline、sicknessAmount、radiationSickness、internalBleeding；每个肢体 muscleHealth、skinHealth、bleedAmount、pain。
    /// goodSign：越大越好填 +1，反之 −1。
    /// </summary>
    public static void ApplyDuneScaling(Body body, DuneSnapshot before, Func<float, float, float, float> fix)
    {
        body.energy = fix(before.Energy, body.energy, 1f);
        body.stamina = fix(before.Stamina, body.stamina, 1f);
        body.happiness = fix(before.Happiness, body.happiness, 1f);
        body.immunity = fix(before.Immunity, body.immunity, 1f);
        body.hunger = fix(before.Hunger, body.hunger, 1f);
        body.thirst = fix(before.Thirst, body.thirst, 1f);
        body.bloodVolume = fix(before.Blood, body.bloodVolume, 1f);
        body.adrenaline = fix(before.Adrenaline, body.adrenaline, 1f);
        body.sicknessAmount = fix(before.Sickness, body.sicknessAmount, -1f);
        body.radiationSickness = fix(before.Radiation, body.radiationSickness, -1f);
        body.internalBleeding = fix(before.InternalBleeding, body.internalBleeding, -1f);

        var limbs = body.limbs;
        if (limbs == null) return;
        for (int i = 0; i < limbs.Length && i < before.Muscle.Length; i++)
        {
            var limb = limbs[i];
            if (limb == null) continue;
            limb.muscleHealth = fix(before.Muscle[i], limb.muscleHealth, 1f);
            limb.skinHealth = fix(before.Skin[i], limb.skinHealth, 1f);
            limb.bleedAmount = fix(before.Bleed[i], limb.bleedAmount, -1f);
            limb.pain = fix(before.Pain[i], limb.pain, -1f);
        }
    }

    // ---- 噩梦（本机玩家；specialCrying / eyePanicTime 不在 HealthSync，happiness / consciousness 在）----

    /// <summary>"happiness" += amount（不钳制，与 v0.5 噩梦一致）。</summary>
    public static void AddHappiness(Body body, float amount) => body.happiness += amount;

    /// <summary>噩梦惊醒：consciousness 不低于 minConsciousness；eyePanicTime = panicSeconds。</summary>
    public static void NightmareWake(Body body, float minConsciousness, float panicSeconds)
    {
        body.consciousness = Mathf.Max(body.consciousness, minConsciousness);
        body.eyePanicTime = panicSeconds;
    }

    /// <summary>"specialCrying"：噩梦后的流泪表情。</summary>
    public static void SetCrying(Body body, bool crying) => body.specialCrying = crying;

    /// <summary>"splinted"。</summary>
    public static void SetSplinted(Limb limb, bool value) => limb.splinted = value;

    /// <summary>"boneHealTimer"：v0.5 不归还夹板每帧 boneHealTimer −= boneHealSpeed × dt × 0.5（只在 &gt; 0 时）。</summary>
    public static void ExtraBoneHeal(Limb limb, float scaledDt)
    {
        if (limb.boneHealTimer > 0f) limb.boneHealTimer -= Limb.boneHealSpeed * scaledDt;
    }

    /// <summary>"disinfectionTime"：原版 SetDisinfect = Max(当前, seconds)。</summary>
    public static void SetDisinfect(Limb limb, float seconds) => limb.SetDisinfect(seconds);

    // ---- 手术副作用（Framework/SurgerySideEffectSync 的主机侧写入）----
    // 这几个字段都是 HealthSynced：只有主机写，客机经 SurgerySideEffectSync 提交增量。

    /// <summary>手术副作用增量：pain += pain、bleedAmount += bleed、skinHealth -= skin。</summary>
    public static void AddLimbSurgeryDelta(Limb limb, float pain, float bleed, float skin)
    {
        if (pain != 0f) limb.pain += pain;
        if (bleed != 0f) limb.bleedAmount += bleed;
        if (skin != 0f) limb.skinHealth = Mathf.Max(0f, limb.skinHealth - skin);
    }

    /// <summary>缝合收敛：bleedAmount = Min(当前, cap)、skinHealth = Max(当前, floor)。</summary>
    public static void ApplySutureTargets(Limb limb, float bleedCap, float skinFloor)
    {
        if (bleedCap >= 0f) limb.bleedAmount = Mathf.Min(limb.bleedAmount, bleedCap);
        if (skinFloor > 0f) limb.skinHealth = Mathf.Max(limb.skinHealth, skinFloor);
    }

    /// <summary>皮肤完整度下限（收尾用）。</summary>
    public static void RaiseSkinFloor(Limb limb, float floor) =>
        limb.skinHealth = Mathf.Max(limb.skinHealth, floor);

    /// <summary>出血清零（收尾用）。</summary>
    public static void ClearBleed(Limb limb) => limb.bleedAmount = 0f;

    /// <summary>骨折内固定：boneHealTimer 按进度推进，healed 时解除骨折。</summary>
    public static void SetFractureProgress(Limb limb, float healTimer, bool healed)
    {
        limb.boneHealTimer = healTimer;
        if (!healed) return;
        limb.broken = false;
        limb.boneHealTimer = 0f;
    }

    /// <summary>消耗物品耐久；snapBelow &gt; 0 时把残余的极小值归零（v0.5 双氧水，保证 destroyAtZeroCondition 触发）。</summary>
    public static void ConsumeCondition(Item item, float cost, float snapBelow = 0f)
    {
        item.condition = Mathf.Max(0f, item.condition - cost);
        if (snapBelow > 0f && item.condition < snapBelow) item.condition = 0f;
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
