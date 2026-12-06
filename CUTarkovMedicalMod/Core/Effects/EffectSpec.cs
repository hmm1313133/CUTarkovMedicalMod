using System;
using System.Collections.Generic;

namespace CUTarkovMedicalMod.Core.Effects;

// 本文件只放纯数据类型（不引用 Unity / 游戏 / CUCoreLib），
// 主项目和测试项目编译同一份源码，物品数值可以在测试里逐项核对。

/// <summary>持续型操作：进入阶段/窗口时生效，阶段内维持，离开时撤销。</summary>
public enum OpKind
{
    /// <summary>每帧把 Body.stimulantMultiplier 设为 A；离开时归零。</summary>
    StimulantMultiplier,
    /// <summary>进入时记录 jumpSpeed 基准并乘以 (1 + A)；离开时还原基准。</summary>
    JumpScale,
    /// <summary>向耐力上限多来源管理器登记加成 A（来源 = 效果 id）；最强来源时按峰值×(1+A) 限制耐力。</summary>
    StaminaCapBonus,
    /// <summary>向耐力恢复多来源管理器登记加成 A；最强来源时每帧额外恢复 staminaStrength(energy)×dt×A。</summary>
    StaminaRecoveryBonus,
    /// <summary>每帧 stamina -= staminaStrength(energy)×dt×A（不判断是否正在恢复，与 v0.5 Obdolbos2 一致）。</summary>
    StaminaRecoveryPenalty,
    /// <summary>进入时记录当前耐力为基准，之后每帧 stamina 不高于 基准×A。不经过管理器。</summary>
    StaminaCapFixed,
    /// <summary>本机屏幕管视，强度在 [A, B] 之间波动（表现层）。</summary>
    TunnelVision,
    /// <summary>本机屏幕颤抖，强度不低于 A（表现层）。</summary>
    Tremor,

    /// <summary>每帧 Field += A × dt，再按 [Min, Max] 钳制。</summary>
    FieldRate,
    /// <summary>每满 Interval 秒 Field += A，再按 [Min, Max] 钳制。进入时累加器清零。</summary>
    FieldTick,
    /// <summary>
    /// 每帧按「游戏显示的升数」给血容量加 A 升/秒：内部刻度增量 = A ÷（原版 bloodToLiters(1) × body.bloodScale），
    /// 再按 [Min, Max] 钳制（内部刻度，100 = 满）。角色 bloodScale 不同，同样的升数换算出的内部增量不同。
    /// </summary>
    BloodVolumeLiters,
    /// <summary>每满 Interval 秒，对符合 Limbs 的每个肢体 Field += A，再按 [Min, Max] 钳制。</summary>
    LimbFieldTick,
    /// <summary>Field 不高于 A。Interval &gt; 0 时按该周期节流，否则每帧。</summary>
    FieldCap,
    /// <summary>每帧 Field = A。</summary>
    FieldSet,
    /// <summary>每帧 Field = 当前阶段剩余秒数（用于驱动原版 moodle）。</summary>
    FieldEqualsPhaseRemaining,
    /// <summary>
    /// 每帧 temperature += A × dt，界限为「注射时记录的体温 + B」：A &lt; 0 取 Max(界限, …)，
    /// A &gt; 0 取 Min(界限, …)。与 v0.5 一致，越界时会被拉回界限。
    /// </summary>
    TemperatureDrift,
    /// <summary>负重上限 +A，由 MedicalFormula 与其他来源相加。</summary>
    CarryWeightBonus,
    /// <summary>每帧把未断肢的 blockedBleeding 设为 true；离开时设为 false（与 v0.5 一致，不区分来源）。</summary>
    BlockBleeding,
    /// <summary>每帧检测肢体 muscleHealth 下降，把降幅减少 A（例如 0.3 = 少掉 30%）。</summary>
    MuscleDamageReduction,

    /// <summary>每帧对符合 Limbs 的每个肢体 Field += A × dt，再按 [Min, Max] 钳制（连续变化，不是整秒）。</summary>
    LimbFieldRate,
    /// <summary>每满 Interval 秒，把符合 Limbs 的每个肢体的 Field 抬到不低于 A。</summary>
    LimbFieldFloorTick,
    /// <summary>向免疫力多来源管理器登记 +A（取所有来源最大值）；Interval &gt; 0 时登记时长为 Interval 秒，否则为阶段剩余。</summary>
    ImmunityBonus,
    /// <summary>进入时登记免疫力减幅 A（时长为阶段剩余）；离开时清除该 Body 的所有减幅（与 v0.5 一致）。</summary>
    ImmunityReduction,
    /// <summary>本机屏幕颤抖：每帧覆盖为 A，离开时归零（表现层）。与 <see cref="Tremor"/> 只保证下限不同。</summary>
    TremorOverride,
    /// <summary>本机听觉增强：每帧在混音器 Volume 上加 A dB（表现层，只作用于本机玩家）。</summary>
    HearingBoost,
    /// <summary>
    /// 进入时快照符合 Limbs 的每个肢体的 Field；之后每满 Interval 秒减去 快照 × A（下限 0）。
    /// 用于「Duration 秒内线性清除初始值的 A×(Duration/Interval)」。
    /// </summary>
    LimbFieldLinearClear,

    /// <summary>
    /// 进入时快照 Field，之后每帧 Field = 快照 × (1 − (1 − B) × 窗口进度)，窗口进度 = 已过时间 / 窗口时长。
    /// B 是窗口结束时剩下的比例（0 = 清零、0.2 = 剩 20%）。Limbs 非空时作用于每个肢体。
    /// 与 v0.5 Obdolbos 天神下凡一致：每帧直接覆盖，期间新增的量会被抹掉。
    /// </summary>
    FieldScaleFromSnapshot,
    /// <summary>LimbFieldScaleFromSnapshot：同上，作用于符合 Limbs 的每个肢体的 Field。</summary>
    LimbFieldScaleFromSnapshot,
    /// <summary>Field 以每秒 A 的速度趋近 B（一步够到时直接设为 B）。</summary>
    FieldTowards,
    /// <summary>进入时快照 Field，之后每帧 Field = Lerp(快照, A, 窗口进度)。</summary>
    FieldLerpFromSnapshot,
    /// <summary>心脏停搏（heartRate &lt; 20）时：fibrillationProgress = 0、fibrillationForced = false、heartRate = A。</summary>
    Pacemaker,
    /// <summary>每帧 fibrillationForced = false。</summary>
    ClearForcedFibrillation,
    /// <summary>
    /// 叠加型移速：进入时 stimulantMultiplier += A、jumpSpeed *= (1 + B)；离开时 stimulantMultiplier = Max(0, −A)、jumpSpeed /= (1 + B)。
    /// 与 v0.5 Obdolbos 战斗兴奋一致（可多次叠加），不像 StimulantMultiplier 每帧覆盖。
    /// </summary>
    StackingSpeedBoost,
    /// <summary>
    /// 每帧对符合 Limbs 的每个肢体 Field = Lerp(v, v × B, A)（与帧率相关，v0.5 金星药膏止痛写法）。
    /// </summary>
    LimbFieldFrameLerp,
}

/// <summary>瞬时操作：注射、刷新、阶段进入、窗口打开或自然结束时执行一次。</summary>
public enum ActionKind
{
    /// <summary>Body.sicknessAmount += Amount（不钳制）。</summary>
    AddSickness,
    /// <summary>直接扣除技能经验 Amount（Stat 见 <see cref="SkillStat"/>），不受经验倍率影响，可降级。</summary>
    ReduceExp,
    /// <summary>在该效果的 buff 描述里追加一条 10 秒的提示。</summary>
    Note,
    /// <summary>Field += Amount，再按 [Min, Max] 钳制。</summary>
    AddField,
    /// <summary>Field *= Amount。</summary>
    ScaleField,
    /// <summary>布尔字段 Field = Flag。</summary>
    SetFlag,
    /// <summary>原版 Painkillers 组件 opiateAmount += Amount（不存在则创建）。</summary>
    AddOpiate,
    /// <summary>调用原版 Body.Eat(Amount, 0)。</summary>
    CallEat,
    /// <summary>调用原版 Body.Drink(Amount)。</summary>
    CallDrink,
    /// <summary>所有未断肢 bleedAmount = 0、blockedBleeding = true；internalBleeding = hemothorax = 0。</summary>
    StopAllBleeding,
    /// <summary>对符合 Limbs 的第一个肢体 Field += Amount；命中后执行 Then，未命中则什么都不做。</summary>
    AddFirstLimbField,
    /// <summary>对符合 Limbs 的每个肢体 Field += Amount，再按 [Min, Max] 钳制。</summary>
    AddLimbsField,
    /// <summary>直接增加技能经验 Amount，不受经验倍率影响，可升级。</summary>
    AddExp,
    /// <summary>调用原版 Body.vomiter.Vomit()。</summary>
    Vomit,
    /// <summary>Field = Amount（直接赋值）。</summary>
    SetField,
    /// <summary>调用原版液体 Key 的 onDrink(Amount, body)；Flag = true 时在没有 MindwipeScript 时补挂（v0.5 Obdolbos 精神抹除）。</summary>
    DrinkLiquid,
    /// <summary>向免疫力多来源管理器登记 +Amount，持续 Min 秒（来源 = 效果实例）。</summary>
    AddImmunityBonus,
    /// <summary>body.alive 且 brainHealth &gt; 0 时才执行 Then（v0.5 天神下凡守卫）。</summary>
    IfAlive,
    /// <summary>调用原版液体 Key 的 onHealthUse(Amount, 第一个未断肢肢体)。</summary>
    InjectLiquid,
    /// <summary>记录当前体温，作为 TemperatureDrift 的基准。</summary>
    RecordTemperatureBaseline,
    /// <summary>以概率 Amount 执行 Then（只在主机掷骰）。</summary>
    Chance,
    /// <summary>对符合 Limbs 的每个肢体调用原版 SetDisinfect(Amount)：disinfectionTime = Max(当前, Amount)。</summary>
    LimbDisinfect,
}

/// <summary>肢体过滤。所有过滤都跳过 null 与已断肢。</summary>
public enum LimbFilter
{
    All,
    /// <summary>isVital &amp;&amp; !isHead。</summary>
    VitalNonHead,
    /// <summary>LimbByName("chest") → LimbByName("torso") → limbs[1]（与 v0.5 SJ9 一致）。</summary>
    Chest,
    /// <summary>isHead || isVital（与 v0.5 Obdolbos2 一致）。</summary>
    HeadOrVital,
    /// <summary>只作用于被处置的那个肢体（<see cref="EffectSpec.PerLimb"/> 效果的实例肢体）。</summary>
    Target,
}

/// <summary>与游戏 Skills.AddExp 的 stat 编号一致。</summary>
public static class SkillStat
{
    public const int Strength = 0;
    public const int Resilience = 1;
    public const int Intelligence = 2;
}

/// <summary>新框架可以读写的原版字段名（与游戏字段同名）。</summary>
public static class BodyField
{
    public const string Hunger = "hunger";
    public const string Thirst = "thirst";
    public const string Happiness = "happiness";
    public const string Stamina = "stamina";
    public const string SicknessAmount = "sicknessAmount";
    public const string BloodVolume = "bloodVolume";
    public const string BloodViscosity = "bloodViscosity";
    public const string BrainHealth = "brainHealth";
    public const string BrainGrowSickness = "brainGrowSickness";
    public const string StrokeAmount = "strokeAmount";
    public const string TraumaAmount = "traumaAmount";
    public const string HearingLoss = "hearingLoss";
    public const string WeightOffset = "weightOffset";
    public const string FibrillationProgress = "fibrillationProgress";
    public const string FibrillationForced = "fibrillationForced";
    public const string Consciousness = "consciousness";
    public const string Temperature = "temperature";
    public const string ClawHealth = "clawHealth";
    public const string VenomCurrent = "venomCurrent";
    public const string VenomTotal = "venomTotal";
    public const string SepticShock = "septicShock";
    public const string RadiationSickness = "radiationSickness";
    public const string InternalBleeding = "internalBleeding";
    public const string Hemothorax = "hemothorax";
    public const string BloodOxygen = "bloodOxygen";
    public const string HeartRate = "heartRate";

    public const string LimbMuscleHealth = "muscleHealth";
    public const string LimbSkinHealth = "skinHealth";
    public const string LimbPain = "pain";
    public const string LimbInfectionAmount = "infectionAmount";
    public const string LimbBleedAmount = "bleedAmount";
}

public sealed class OpSpec
{
    public OpKind Kind;
    public float A;
    public float B;
    public string Field = "";
    public float Interval;
    public float Min = float.NaN;
    public float Max = float.NaN;
    public LimbFilter Limbs = LimbFilter.All;

    /// <summary>Body 已死亡（brainHealth ≤ 0）时跳过本操作的维持（v0.5 天神下凡的持续修复守卫）。</summary>
    public bool RequireAlive;

    /// <summary>链式设置 <see cref="RequireAlive"/>。</summary>
    public OpSpec AliveOnly() { RequireAlive = true; return this; }

    /// <summary>
    /// 从快照缩放的操作在窗口自然结束时把值精确设为 快照 × B（v0.5 布洛芬 / 利巴汀结束时的写法）。
    /// 重新注射导致的撤销不触发。
    /// </summary>
    public bool SnapOnLeave;

    /// <summary>链式设置 <see cref="SnapOnLeave"/>。</summary>
    public OpSpec SnapAtEnd() { SnapOnLeave = true; return this; }

    /// <summary>
    /// 软钳制：只阻止越过界限，不把已经越界的值拉回（例如「血容量低于 100 才补到 100」）。
    /// 默认是硬钳制（Mathf.Min / Mathf.Max），与大多数 v0.5 写法一致。
    /// </summary>
    public bool Soft;

    public static OpSpec StimulantMultiplier(float value) => new() { Kind = OpKind.StimulantMultiplier, A = value };
    public static OpSpec JumpScale(float bonus) => new() { Kind = OpKind.JumpScale, A = bonus };
    public static OpSpec StaminaCapBonus(float bonus) => new() { Kind = OpKind.StaminaCapBonus, A = bonus };
    public static OpSpec StaminaRecoveryBonus(float bonus) => new() { Kind = OpKind.StaminaRecoveryBonus, A = bonus };
    public static OpSpec StaminaRecoveryPenalty(float penalty) => new() { Kind = OpKind.StaminaRecoveryPenalty, A = penalty };
    public static OpSpec StaminaCapFixed(float ratio) => new() { Kind = OpKind.StaminaCapFixed, A = ratio };
    public static OpSpec TunnelVision(float min, float max) => new() { Kind = OpKind.TunnelVision, A = min, B = max };
    public static OpSpec Tremor(float intensity) => new() { Kind = OpKind.Tremor, A = intensity };

    public static OpSpec FieldRate(string field, float perSecond, float min = float.NaN, float max = float.NaN) =>
        new() { Kind = OpKind.FieldRate, Field = field, A = perSecond, Min = min, Max = max };
    public static OpSpec FieldTick(string field, float perTick, float interval = 1f, float min = float.NaN,
        float max = float.NaN, bool soft = false) =>
        new() { Kind = OpKind.FieldTick, Field = field, A = perTick, Interval = interval, Min = min, Max = max, Soft = soft };
    public static OpSpec BloodVolumeLiters(float litersPerSecond, float min = float.NaN, float max = float.NaN,
        bool soft = false) =>
        new() { Kind = OpKind.BloodVolumeLiters, A = litersPerSecond, Min = min, Max = max, Soft = soft };

    public static OpSpec LimbFieldTick(LimbFilter limbs, string field, float perTick, float interval = 1f,
        float min = float.NaN, float max = float.NaN, bool soft = false) =>
        new() { Kind = OpKind.LimbFieldTick, Limbs = limbs, Field = field, A = perTick, Interval = interval, Min = min, Max = max, Soft = soft };
    public static OpSpec FieldCap(string field, float cap, float interval = 0f) =>
        new() { Kind = OpKind.FieldCap, Field = field, A = cap, Interval = interval };
    public static OpSpec FieldSet(string field, float value) => new() { Kind = OpKind.FieldSet, Field = field, A = value };
    public static OpSpec FieldEqualsPhaseRemaining(string field) => new() { Kind = OpKind.FieldEqualsPhaseRemaining, Field = field };
    public static OpSpec TemperatureDrift(float perSecond, float offsetFromBaseline) =>
        new() { Kind = OpKind.TemperatureDrift, A = perSecond, B = offsetFromBaseline };
    public static OpSpec CarryWeightBonus(float bonus) => new() { Kind = OpKind.CarryWeightBonus, A = bonus };
    public static OpSpec BlockBleeding() => new() { Kind = OpKind.BlockBleeding };
    public static OpSpec MuscleDamageReduction(float fraction) => new() { Kind = OpKind.MuscleDamageReduction, A = fraction };
    public static OpSpec LimbFieldRate(LimbFilter limbs, string field, float perSecond, float min = float.NaN, float max = float.NaN) =>
        new() { Kind = OpKind.LimbFieldRate, Limbs = limbs, Field = field, A = perSecond, Min = min, Max = max };
    public static OpSpec LimbFieldFloorTick(LimbFilter limbs, string field, float floor, float interval = 1f) =>
        new() { Kind = OpKind.LimbFieldFloorTick, Limbs = limbs, Field = field, A = floor, Interval = interval };
    public static OpSpec ImmunityBonus(float amount, float registerSeconds = 0f) =>
        new() { Kind = OpKind.ImmunityBonus, A = amount, Interval = registerSeconds };
    public static OpSpec ImmunityReduction(float amount) => new() { Kind = OpKind.ImmunityReduction, A = amount };
    public static OpSpec TremorOverride(float intensity) => new() { Kind = OpKind.TremorOverride, A = intensity };
    public static OpSpec HearingBoost(float db) => new() { Kind = OpKind.HearingBoost, A = db };
    public static OpSpec LimbFieldLinearClear(LimbFilter limbs, string field, float fractionPerTick, float interval = 1f) =>
        new() { Kind = OpKind.LimbFieldLinearClear, Limbs = limbs, Field = field, A = fractionPerTick, Interval = interval };
    public static OpSpec FieldScaleFromSnapshot(string field, float endRatio) =>
        new() { Kind = OpKind.FieldScaleFromSnapshot, Field = field, B = endRatio };
    public static OpSpec LimbFieldScaleFromSnapshot(LimbFilter limbs, string field, float endRatio) =>
        new() { Kind = OpKind.LimbFieldScaleFromSnapshot, Limbs = limbs, Field = field, B = endRatio };
    public static OpSpec FieldTowards(string field, float perSecond, float target) =>
        new() { Kind = OpKind.FieldTowards, Field = field, A = perSecond, B = target };
    public static OpSpec FieldLerpFromSnapshot(string field, float target) =>
        new() { Kind = OpKind.FieldLerpFromSnapshot, Field = field, A = target };
    public static OpSpec Pacemaker(float heartRate) => new() { Kind = OpKind.Pacemaker, A = heartRate };
    public static OpSpec ClearForcedFibrillation() => new() { Kind = OpKind.ClearForcedFibrillation };
    public static OpSpec StackingSpeedBoost(float speed, float jump) => new() { Kind = OpKind.StackingSpeedBoost, A = speed, B = jump };
    public static OpSpec LimbFieldFrameLerp(LimbFilter limbs, string field, float t, float ratio) =>
        new() { Kind = OpKind.LimbFieldFrameLerp, Limbs = limbs, Field = field, A = t, B = ratio };
}

public sealed class ActionSpec
{
    public ActionKind Kind;
    public float Amount;
    public int Stat;
    public string Key = "";
    public bool Negative;
    public string[] Args = Array.Empty<string>();
    public string Field = "";
    public float Min = float.NaN;
    public float Max = float.NaN;
    public bool Flag;
    public LimbFilter Limbs = LimbFilter.All;
    /// <summary>Chance / AddFirstLimbField 成功后执行的动作。</summary>
    public List<ActionSpec> Then = new();

    public static ActionSpec AddSickness(float amount) => new() { Kind = ActionKind.AddSickness, Amount = amount };
    public static ActionSpec ReduceExp(int stat, float amount) => new() { Kind = ActionKind.ReduceExp, Stat = stat, Amount = amount };
    public static ActionSpec Note(string key, bool negative = false, params string[] args) =>
        new() { Kind = ActionKind.Note, Key = key, Negative = negative, Args = args ?? Array.Empty<string>() };
    public static ActionSpec AddField(string field, float amount, float min = float.NaN, float max = float.NaN) =>
        new() { Kind = ActionKind.AddField, Field = field, Amount = amount, Min = min, Max = max };
    public static ActionSpec ScaleField(string field, float factor) => new() { Kind = ActionKind.ScaleField, Field = field, Amount = factor };
    public static ActionSpec SetFlag(string field, bool value) => new() { Kind = ActionKind.SetFlag, Field = field, Flag = value };
    public static ActionSpec AddOpiate(float amount) => new() { Kind = ActionKind.AddOpiate, Amount = amount };
    public static ActionSpec CallEat(float amount) => new() { Kind = ActionKind.CallEat, Amount = amount };
    public static ActionSpec CallDrink(float amount) => new() { Kind = ActionKind.CallDrink, Amount = amount };
    public static ActionSpec StopAllBleeding() => new() { Kind = ActionKind.StopAllBleeding };
    public static ActionSpec AddFirstLimbField(LimbFilter limbs, string field, float amount, params ActionSpec[] then) =>
        new() { Kind = ActionKind.AddFirstLimbField, Limbs = limbs, Field = field, Amount = amount, Then = new List<ActionSpec>(then) };
    public static ActionSpec AddLimbsField(LimbFilter limbs, string field, float amount, float min = float.NaN, float max = float.NaN) =>
        new() { Kind = ActionKind.AddLimbsField, Limbs = limbs, Field = field, Amount = amount, Min = min, Max = max };
    public static ActionSpec AddExp(int stat, float amount) => new() { Kind = ActionKind.AddExp, Stat = stat, Amount = amount };
    public static ActionSpec Vomit() => new() { Kind = ActionKind.Vomit };
    public static ActionSpec SetField(string field, float value) => new() { Kind = ActionKind.SetField, Field = field, Amount = value };
    public static ActionSpec DrinkLiquid(string liquidId, float amount, bool ensureMindwipe = false) =>
        new() { Kind = ActionKind.DrinkLiquid, Key = liquidId, Amount = amount, Flag = ensureMindwipe };
    public static ActionSpec AddImmunityBonus(float amount, float seconds) =>
        new() { Kind = ActionKind.AddImmunityBonus, Amount = amount, Min = seconds };
    public static ActionSpec IfAlive(params ActionSpec[] then) => new() { Kind = ActionKind.IfAlive, Then = new List<ActionSpec>(then) };
    public static ActionSpec InjectLiquid(string liquidId, float amount) => new() { Kind = ActionKind.InjectLiquid, Key = liquidId, Amount = amount };
    public static ActionSpec RecordTemperatureBaseline() => new() { Kind = ActionKind.RecordTemperatureBaseline };
    public static ActionSpec Chance(float probability, params ActionSpec[] then) =>
        new() { Kind = ActionKind.Chance, Amount = probability, Then = new List<ActionSpec>(then) };
    public static ActionSpec LimbDisinfect(LimbFilter limbs, float seconds) =>
        new() { Kind = ActionKind.LimbDisinfect, Limbs = limbs, Amount = seconds };
}

/// <summary>buff 名称与描述的一组取值。描述行可带格式化参数（Args 以 key 索引）。</summary>
public sealed class DisplayVariant
{
    public string NameKey = "";
    public string[] PositiveKeys = Array.Empty<string>();
    public string[] NegativeKeys = Array.Empty<string>();
    public Dictionary<string, string[]> Args = new(StringComparer.Ordinal);
}

public sealed class PhaseSpec
{
    public string Id = "";
    public float Duration;
    public List<OpSpec> Ops = new();
    /// <summary>从上一阶段进入本阶段时执行（第一个阶段不执行，注射动作见 OnApply）。</summary>
    public List<ActionSpec> OnEnter = new();
    /// <summary>本阶段的显示；为 null 时用效果的默认显示。</summary>
    public DisplayVariant? Display;
    /// <summary>
    /// 倒计时分组：buff 显示的剩余时间 = 当前阶段剩余 + 紧随其后、同组阶段的完整时长。
    /// </summary>
    public string CountdownGroup = "";
}

/// <summary>
/// 随机结果之一。抽中后，效果在共有的前置阶段（EffectSpec.Phases）之后接上本结果的阶段，
/// 并执行 OnEnter（进入结果的第一个阶段时）。
/// </summary>
public sealed class OutcomeSpec
{
    public string Id = "";
    public int Weight;
    public List<PhaseSpec> Phases = new();
    public List<WindowSpec> Windows = new();
}

/// <summary>某个阶段内的一段时间窗：从阶段开始后 Start 秒打开，持续 Duration 秒。</summary>
public sealed class WindowSpec
{
    public string Id = "";
    public string PhaseId = "";
    public float Start;
    public float Duration;
    public List<OpSpec> Ops = new();
    /// <summary>每次注射后窗口第一次打开时执行一次。</summary>
    public List<ActionSpec> OnOpen = new();
    /// <summary>窗口打开时的显示（优先于阶段显示）；为 null 时不改变。</summary>
    public DisplayVariant? Display;
    /// <summary>注射次数 ≥ 2 时窗口打开时的显示；为 null 时用 Display。</summary>
    public DisplayVariant? RepeatDisplay;
}

/// <summary>一个持续型医疗效果的完整定义。</summary>
public sealed class EffectSpec
{
    public string Id = "";
    public string ItemId = "";

    /// <summary>
    /// 每次注射都新建一个独立实例（实例 key = Id#序号），不刷新已有实例，结果可以叠加（v0.5 Obdolbos）。
    /// </summary>
    public bool Stacking;

    /// <summary>同一种物品两次使用的最小间隔秒数（所有 Body 共用，与 v0.5 Obdolbos 的全局冷却一致）；0 表示不限制。</summary>
    public float UseCooldown;

    /// <summary>
    /// 随机结果：注射时由主机按权重抽一个，序号写进实例状态（存档、复制都保留，读档不重抽）。
    /// 结果的阶段 / 窗口 / 显示 / 动作在实例运行时替代本定义的同名部分；为空表示没有随机结果。
    /// </summary>
    public List<OutcomeSpec> Outcomes = new();

    /// <summary>效果存在期间让游戏显示「兴奋」状态（Body.onHardStimulants）。</summary>
    public bool Stimulated;

    /// <summary>不显示 buff（v0.5 布洛芬、利巴汀、金星药膏、复合维生素都没有 buff 界面）。</summary>
    public bool Hidden;

    /// <summary>
    /// 作用于被处置的肢体：每个肢体一个独立实例（key = Id@肢体下标），<see cref="LimbFilter.Target"/> 指向该肢体
    /// （v0.5 金星药膏的控制器挂在肢体上）。
    /// </summary>
    public bool PerLimb;

    /// <summary>
    /// 物品使用时扣除的耐久；0 表示整个物品被消耗（一次性针剂）。大于 0 时只扣耐久，
    /// 由原版 destroyAtZeroCondition 在耗尽时销毁（v0.5 复合维生素 1/6）。
    /// </summary>
    public float ConditionCost;

    /// <summary>
    /// 施救者本机播放的使用音效："injector" 为注射器音效（默认），空字符串不播放，
    /// 其他值是 Framework/Assets 下的 wav 文件名（不含扩展名），在物品位置播放。
    /// </summary>
    public string UseSound = InjectorSound;

    public const string InjectorSound = "injector";

    public List<PhaseSpec> Phases = new();
    public List<WindowSpec> Windows = new();

    /// <summary>效果不存在时注射才执行，先于 OnApply（v0.5 的「首次」：效果结束后再注射也算首次）。</summary>
    public List<ActionSpec> OnFirstApply = new();

    /// <summary>效果仍在进行时再次注射才执行（在 OnRefresh 之后、OnApply 之前）。</summary>
    public List<ActionSpec> OnRepeatApply = new();

    /// <summary>
    /// 只在第一针（InjectionCount == 1）生效的持续操作 key 前缀；第二针起这些操作被永久移除（与 v0.5 Obdolbos2 一致）。
    /// 例如 "p:buff:2" 或 "w:x:0"。
    /// </summary>
    public HashSet<string> FirstInjectionOnlyOps = new(StringComparer.Ordinal);

    /// <summary>注射次数 ≥ 2 时改用的默认显示（窗口 / 阶段的 AltDisplay 同理）。</summary>
    public DisplayVariant? RepeatDisplay;

    /// <summary>每次注射都执行（首次与再次注射）。</summary>
    public List<ActionSpec> OnApply = new();

    /// <summary>效果仍在进行时再次注射：先撤销所有生效中的操作，执行这些动作，再执行 OnApply，从第一个阶段重新开始。</summary>
    public List<ActionSpec> OnRefresh = new();

    /// <summary>最后一个阶段自然结束时执行；随后效果移除（与 v0.5 HideBuff 一致，提示一并消失）。</summary>
    public List<ActionSpec> OnComplete = new();

    /// <summary>默认显示（没有阶段或窗口覆盖时使用）。</summary>
    public DisplayVariant Display = new();

    public PhaseSpec? FindPhase(string id)
    {
        foreach (var p in Phases) if (p.Id == id) return p;
        return null;
    }

    public WindowSpec? FindWindow(string id)
    {
        foreach (var w in Windows) if (w.Id == id) return w;
        return null;
    }

    public float TotalDuration
    {
        get
        {
            float total = 0f;
            foreach (var p in Phases) total += p.Duration;
            return total;
        }
    }
}
