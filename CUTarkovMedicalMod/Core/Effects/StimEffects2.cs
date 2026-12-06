namespace CUTarkovMedicalMod.Core.Effects;

// R2 第二批针剂：数值逐项照搬 v0.5 对应 *ItemSystem.cs 的代码行为（不是注释）。

/// <summary>
/// SJ9 TGLabs：1200 秒体温锁定 31℃；第 600 秒起每秒胸口肌肉 -0.2（下限 0）并把胸口疼痛抬到不低于 15；
/// 每次注射患病 +15、韧性经验 -200。
/// v0.5 注释写「胸口持续疼痛 15」，代码是每秒把疼痛下限抬到 15。
/// </summary>
public static class Sj9Effect
{
    public const float TotalDuration = 1200f;
    public const float SideEffectDelay = 600f;
    public const float TargetTemperature = 31f;
    public const float SicknessOnUse = 15f;
    public const float ResExpPenalty = 200f;
    public const float ChestPainFloor = 15f;
    public const float ChestMuscleDrainPerSec = 0.2f;

    public static EffectSpec Build() => new()
    {
        Id = "sj9",
        ItemId = "sj9",
        Display = new DisplayVariant { NameKey = "sj9.buff", PositiveKeys = new[] { "sj9.pos.0" } },
        Phases =
        {
            new PhaseSpec
            {
                Id = "main", Duration = TotalDuration,
                Ops = { OpSpec.FieldSet(BodyField.Temperature, TargetTemperature) },
            },
        },
        Windows =
        {
            new WindowSpec
            {
                Id = "side", PhaseId = "main", Start = SideEffectDelay, Duration = TotalDuration - SideEffectDelay,
                Ops =
                {
                    OpSpec.LimbFieldTick(LimbFilter.Chest, BodyField.LimbMuscleHealth, -ChestMuscleDrainPerSec, min: 0f),
                    OpSpec.LimbFieldFloorTick(LimbFilter.Chest, BodyField.LimbPain, ChestPainFloor),
                },
                Display = new DisplayVariant { NameKey = "sj9.buff", NegativeKeys = new[] { "sj9.neg.0", "sj9.neg.1" } },
            },
        },
        OnRefresh = { ActionSpec.Note("sj9.ot.0") },
        OnApply =
        {
            ActionSpec.AddSickness(SicknessOnUse),
            ActionSpec.ReduceExp(SkillStat.Resilience, ResExpPenalty),
            ActionSpec.Note("sj9.ot.1", negative: true),
            ActionSpec.Note("sj9.ot.2", negative: true),
        },
    };
}

/// <summary>
/// 3-(b-TG)：780 秒听觉 +3dB；前 600 秒每秒耐力 +0.2（上限 100）；第 120–240 秒每 2 秒饱食 -0.1；
/// 第 600 秒起颤抖覆盖为 30；每次注射韧性经验 +100。
/// v0.5 的颤抖剩余时间以两倍速消耗，约 690 秒处有一帧中断并再次提示；这里按设计时长 180 秒连续颤抖，只提示一次。
/// v0.5 的「可听范围 +15%」没有任何读取方，不迁移。
/// </summary>
public static class ThreeBtgEffect
{
    public const float TotalDuration = 780f;
    public const float BuffDuration = 600f;
    public const float StaminaPerSec = 0.2f;
    public const float HearingDb = 3f;
    public const float ResExpBonus = 100f;
    public const float HungerDelay = 120f;
    public const float HungerDuration = 120f;
    public const float HungerDrainPerTick = 0.1f;
    public const float HungerTickInterval = 2f;
    public const float TremorDelay = 600f;
    public const float TremorDuration = 180f;
    public const float TremorIntensity = 30f;

    private static readonly string[] Positive = { "3btg.pos.0", "3btg.pos.1" };

    public static EffectSpec Build() => new()
    {
        Id = "3btg",
        ItemId = "3btg",
        Stimulated = true,
        Display = new DisplayVariant { NameKey = "3btg.buff", PositiveKeys = Positive },
        Phases =
        {
            new PhaseSpec
            {
                Id = "main", Duration = TotalDuration,
                Ops = { OpSpec.HearingBoost(HearingDb) },
            },
        },
        Windows =
        {
            new WindowSpec
            {
                Id = "stamina", PhaseId = "main", Start = 0f, Duration = BuffDuration,
                Ops = { OpSpec.FieldTick(BodyField.Stamina, StaminaPerSec, max: 100f) },
            },
            new WindowSpec
            {
                Id = "hunger", PhaseId = "main", Start = HungerDelay, Duration = HungerDuration,
                Ops = { OpSpec.FieldTick(BodyField.Hunger, -HungerDrainPerTick, HungerTickInterval, min: 0f) },
                OnOpen = { ActionSpec.Note("3btg.ot.1", negative: true) },
            },
            // v0.5 饱食窗口结束后负面描述传 null 被保留，所以 120 秒起到颤抖前一直显示 neg.0。
            new WindowSpec
            {
                Id = "hungerShown", PhaseId = "main", Start = HungerDelay, Duration = TremorDelay - HungerDelay,
                Display = new DisplayVariant { NameKey = "3btg.buff", PositiveKeys = Positive, NegativeKeys = new[] { "3btg.neg.0" } },
            },
            new WindowSpec
            {
                Id = "tremor", PhaseId = "main", Start = TremorDelay, Duration = TremorDuration,
                Ops = { OpSpec.TremorOverride(TremorIntensity) },
                OnOpen = { ActionSpec.Note("3btg.ot.2", negative: true) },
                Display = new DisplayVariant { NameKey = "3btg.buff", PositiveKeys = Positive, NegativeKeys = new[] { "3btg.neg.1" } },
            },
        },
        OnApply = { ActionSpec.AddExp(SkillStat.Resilience, ResExpBonus) },
        // v0.5 刷新提示在加经验之后显示：OnRepeatApply 在 OnApply 之前执行，所以放在 OnApply 末尾按条件不行，
        // 这里接受提示顺序在经验之前（只影响 buff 描述里提示的先后）。
        OnRepeatApply = { ActionSpec.Note("3btg.ot.0") },
    };
}

/// <summary>
/// xTG-12：免疫力 +70（登记 300 秒）；毒素渐进清除——每秒 -0.1 游戏单位（ppm），即每秒 -1 代码单位（下限 0），
/// 不再注射瞬间清零、也不再把毒素锁在 0（实机反馈 2026-12-06）；
/// 前 120 秒每秒清除初始感染的 0.95/120、败血症 -70/120；第 180 秒 20% 概率呕吐；之后 60 秒颤抖覆盖为 60。
/// v0.5 注释写「败血症 -20%」「+70% 抵抗力」，代码是累计 -70 点和 +70 点（取所有来源最大值）。
/// </summary>
public static class Xtg12Effect
{
    public const float DetoxDuration = 300f;
    public const float TremorDuration = 60f;
    public const float TremorIntensity = 60f;
    public const float ImmunityBonus = 70f;
    public const float InfectionClearDuration = 120f;
    public const float InfectionClearRatio = 0.95f;
    public const float SepsisReduceAmount = 70f;
    public const float VomitTriggerTime = 180f;
    public const float VomitChance = 0.2f;
    /// <summary>游戏内毒素显示单位换算：原版 WoundView 用 venomCurrent × 0.1 显示 ppm，1 ppm = 10 代码单位。</summary>
    public const float VenomUnitsPerPpm = 10f;
    /// <summary>每秒清除 0.1 游戏单位（ppm）毒素（实机反馈 2026-12-06）。</summary>
    public const float VenomClearPpmPerSecond = 0.1f;
    /// <summary>换算成代码单位的每秒清除量：0.1 ppm × 10 = 1 代码单位/秒。</summary>
    public const float VenomClearPerSecond = VenomClearPpmPerSecond * VenomUnitsPerPpm;

    public static EffectSpec Build() => new()
    {
        Id = "xtg12",
        ItemId = "xtg12",
        Display = new DisplayVariant { NameKey = "xtg12.buff", PositiveKeys = new[] { "xtg12.pos.0", "xtg12.pos.1" } },
        Phases =
        {
            new PhaseSpec
            {
                Id = "detox", Duration = DetoxDuration,
                Ops =
                {
                    // v0.5 登记 300 秒，到 360 秒（颤抖结束）才清除；管理器 300 秒后自动过期，效果等价于只覆盖 detox 阶段。
                    OpSpec.ImmunityBonus(ImmunityBonus),
                    // 毒素渐进清除：每秒 -0.1 游戏单位（ppm）= 每秒 -1 代码单位；300 秒最多清 30 ppm，下限 0，不锁 0。
                    OpSpec.FieldTick(BodyField.VenomCurrent, -VenomClearPerSecond, min: 0f),
                    OpSpec.FieldTick(BodyField.VenomTotal, -VenomClearPerSecond, min: 0f),
                },
            },
            new PhaseSpec
            {
                Id = "tremor", Duration = TremorDuration,
                Ops = { OpSpec.TremorOverride(TremorIntensity) },
                Display = new DisplayVariant { NameKey = "xtg12.buff_alt", NegativeKeys = new[] { "xtg12.neg.0" } },
            },
        },
        Windows =
        {
            new WindowSpec
            {
                Id = "clear", PhaseId = "detox", Start = 0f, Duration = InfectionClearDuration,
                Ops =
                {
                    OpSpec.LimbFieldLinearClear(LimbFilter.All, BodyField.LimbInfectionAmount, InfectionClearRatio / InfectionClearDuration),
                    OpSpec.FieldTick(BodyField.SepticShock, -SepsisReduceAmount / InfectionClearDuration, min: 0f),
                },
                Display = new DisplayVariant
                {
                    NameKey = "xtg12.buff", PositiveKeys = new[] { "xtg12.pos.0", "xtg12.pos.1", "xtg12.pos.2" },
                },
            },
            new WindowSpec
            {
                Id = "vomit", PhaseId = "detox", Start = VomitTriggerTime, Duration = DetoxDuration - VomitTriggerTime,
                OnOpen = { ActionSpec.Chance(VomitChance, ActionSpec.Vomit()) },
            },
        },
        OnRefresh = { ActionSpec.Note("xtg12.ot.0") },
        // 不再有 OnApply：毒素不再注射瞬间清零，改由 detox 阶段的 FieldTick 每秒扣 0.1 ppm（= 1 代码单位）。
    };
}

/// <summary>
/// 蓝血：立即止血、毒液 ×0.3、辐射 -33（下限 0）；前 30 秒肢体肌肉每秒 +0.25（上限 100）；前 120 秒阻断出血；
/// 第 180 秒起 60 秒免疫力 -40、每秒饱食 -0.3，进入时 33% 概率呕吐。
/// v0.5 注释写「辐射 -10gy」「免疫力 -40%」，代码是 -33 与 -40 点。
/// </summary>
public static class BluebloodEffect
{
    public const float SideEffectDelay = 180f;
    public const float SideEffectDuration = 60f;
    public const float BleedingPreventionDuration = 120f;
    public const float MuscleBoostDuration = 30f;
    public const float MuscleBoostPerSec = 0.25f;
    public const float ToxinFactor = 0.3f;
    public const float RadiationReduce = 33f;
    public const float ImmunityReduceAmount = 40f;
    public const float HungerDrainPerSec = 0.3f;
    public const float VomitChance = 0.33f;

    public static EffectSpec Build() => new()
    {
        Id = "blueblood",
        ItemId = "blueblood",
        Display = new DisplayVariant { NameKey = "blueblood.buff", PositiveKeys = new[] { "blueblood.pos.0" } },
        Phases =
        {
            new PhaseSpec { Id = "delay", Duration = SideEffectDelay, CountdownGroup = "all" },
            new PhaseSpec
            {
                Id = "side", Duration = SideEffectDuration, CountdownGroup = "all",
                OnEnter = { ActionSpec.Chance(VomitChance, ActionSpec.Vomit()) },
                Ops =
                {
                    OpSpec.ImmunityReduction(ImmunityReduceAmount),
                    OpSpec.FieldTick(BodyField.Hunger, -HungerDrainPerSec, min: 0f),
                },
                Display = new DisplayVariant
                {
                    NameKey = "blueblood.buff", NegativeKeys = new[] { "blueblood.neg.0", "blueblood.neg.1", "blueblood.neg.2" },
                },
            },
        },
        Windows =
        {
            new WindowSpec
            {
                Id = "muscle", PhaseId = "delay", Start = 0f, Duration = MuscleBoostDuration,
                Ops = { OpSpec.LimbFieldRate(LimbFilter.All, BodyField.LimbMuscleHealth, MuscleBoostPerSec, max: 100f) },
            },
            new WindowSpec
            {
                Id = "bleed", PhaseId = "delay", Start = 0f, Duration = BleedingPreventionDuration,
                Ops = { OpSpec.BlockBleeding() },
            },
        },
        OnRefresh = { ActionSpec.Note("blueblood.ot.0") },
        OnApply =
        {
            ActionSpec.StopAllBleeding(),
            ActionSpec.ScaleField(BodyField.VenomCurrent, ToxinFactor),
            ActionSpec.ScaleField(BodyField.VenomTotal, ToxinFactor),
            ActionSpec.AddField(BodyField.RadiationSickness, -RadiationReduce, min: 0f),
            ActionSpec.Note("blueblood.ot.1"),
            ActionSpec.Note("blueblood.ot.2"),
        },
    };
}

/// <summary>
/// Obdolbos 2：1 秒延迟后 1800 秒耐力恢复惩罚 20%、耐力上限为开始时的 80%；
/// 注射后第 300–600 秒每秒饱食 / 水分 -0.1、头部与要害肢体肌肉 -0.5（下限 0）。
/// 第一针：力量 / 韧性 / 智力经验各 +350，负重 +10（之后永久，直到效果被移除）；第二针起只有提示，负重加成永久消失。
/// 增益结束后进入永久阶段（只显示「负重上限 +10u 永久」），再次注射重新计时。
/// v0.5 注释写「+8 属性」「恢复 -30%」，代码是 +350 经验和 20%。
/// </summary>
public static class Obdolbos2Effect
{
    public const float ActivationDelay = 1f;
    public const float BuffDuration = 1800f;
    public const float SideEffectDelay = 300f;
    public const float SideEffectDuration = 300f;
    public const float CarryWeightBonus = 10f;
    public const float StatExpBoost = 350f;
    public const float StaminaRecoveryPenalty = 0.20f;
    public const float StaminaMaxRatio = 0.80f;
    public const float FoodWaterDrainPerSec = 0.1f;
    public const float MuscleDrainPerSec = 0.5f;

    /// <summary>永久阶段：v0.5 组件永远不会自动禁用，这里用足够长的时长表达（约 31 年）。</summary>
    public const float PermanentDuration = 1e9f;

    private static readonly string[] Penalties = { "obdolbos2.neg.0", "obdolbos2.neg.1" };
    private static readonly string[] SidePenalties = { "obdolbos2.neg.0", "obdolbos2.neg.1", "obdolbos2.neg.2", "obdolbos2.neg.3" };

    public static EffectSpec Build() => new()
    {
        Id = "obdolbos2",
        ItemId = "obdolbos2",
        Display = new DisplayVariant { NameKey = "obdolbos2.buff", NegativeKeys = Penalties },
        RepeatDisplay = new DisplayVariant { NameKey = "obdolbos2.buff_alt", NegativeKeys = Penalties },
        Phases =
        {
            new PhaseSpec
            {
                Id = "delay", Duration = ActivationDelay, CountdownGroup = "main",
                Display = new DisplayVariant { NameKey = "obdolbos2.buff" },
            },
            new PhaseSpec
            {
                Id = "buff", Duration = BuffDuration, CountdownGroup = "main",
                Ops =
                {
                    OpSpec.StaminaRecoveryPenalty(StaminaRecoveryPenalty),
                    OpSpec.StaminaCapFixed(StaminaMaxRatio),
                    OpSpec.CarryWeightBonus(CarryWeightBonus),
                },
            },
            new PhaseSpec
            {
                Id = "permanent", Duration = PermanentDuration,
                Ops = { OpSpec.CarryWeightBonus(CarryWeightBonus) },
                Display = new DisplayVariant
                {
                    NameKey = "obdolbos2.buff", PositiveKeys = new[] { "obdolbos2.ot.1" },
                    Args = { ["obdolbos2.ot.1"] = new[] { "10" } },
                },
            },
        },
        Windows =
        {
            new WindowSpec
            {
                // 副作用计时从注射开始；buff 阶段从第 1 秒开始，所以窗口在 buff 阶段第 299 秒打开。
                Id = "side", PhaseId = "buff", Start = SideEffectDelay - ActivationDelay, Duration = SideEffectDuration,
                Ops =
                {
                    OpSpec.FieldTick(BodyField.Hunger, -FoodWaterDrainPerSec, min: 0f),
                    OpSpec.FieldTick(BodyField.Thirst, -FoodWaterDrainPerSec, min: 0f),
                    OpSpec.LimbFieldTick(LimbFilter.HeadOrVital, BodyField.LimbMuscleHealth, -MuscleDrainPerSec, min: 0f),
                },
                Display = new DisplayVariant { NameKey = "obdolbos2.buff_side", NegativeKeys = SidePenalties },
                RepeatDisplay = new DisplayVariant { NameKey = "obdolbos2.buff_alt2", NegativeKeys = SidePenalties },
            },
        },
        FirstInjectionOnlyOps = { "p:buff:2", "p:permanent:0" },
        OnFirstApply =
        {
            ActionSpec.AddExp(SkillStat.Strength, StatExpBoost),
            ActionSpec.AddExp(SkillStat.Resilience, StatExpBoost),
            ActionSpec.AddExp(SkillStat.Intelligence, StatExpBoost),
            ActionSpec.Note("obdolbos2.ot.0", false, "350"),
            ActionSpec.Note("obdolbos2.ot.1", false, "10"),
        },
        OnRepeatApply = { ActionSpec.Note("obdolbos2.ot.2") },
    };
}

/// <summary>肾上腺素：调用原版液体 epinephrine(20) 与 oxyline(10) 的 onHealthUse，buff 只显示一次性提示 10 秒。</summary>
public static class AdrenalineEffect
{
    public const float AdrenalineAmount = 20f;
    public const float OxylineAmount = 10f;

    public static EffectSpec Build() => new()
    {
        Id = "adrenaline",
        ItemId = "adrenaline",
        // v0.5 只调用 ShowOneTimeEffect，新建的条目名称是未翻译的 "adrenaline"，持续 10 秒。
        Display = new DisplayVariant { NameKey = "adrenaline" },
        Phases = { new PhaseSpec { Id = "note", Duration = EffectNote.DefaultSeconds } },
        OnApply =
        {
            ActionSpec.InjectLiquid("epinephrine", AdrenalineAmount),
            ActionSpec.InjectLiquid("oxyline", OxylineAmount),
            ActionSpec.Note("adrenaline.ot.0"),
        },
    };
}
