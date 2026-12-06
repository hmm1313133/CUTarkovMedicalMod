namespace CUTarkovMedicalMod.Core.Effects;

// R2 第一批针剂：数值逐项照搬 v0.5 对应 *ItemSystem.cs 的代码行为（不是注释）。
// 迁移时发现的注释与代码不一致之处写在各自定义上方，保留代码行为。

/// <summary>米屈肼：纤颤进度 ×0.8；1 秒延迟后 1500 秒耐力上限 +10%、耐力恢复 +50%；前 900 秒每秒饱食 / 水分 -0.1。</summary>
public static class MildronateEffect
{
    public const float ActivationDelay = 1f;
    public const float BuffDuration = 1500f;
    public const float DrainDuration = 900f;
    public const float StaminaCapBonus = 0.10f;
    public const float StaminaRecoveryBoost = 0.50f;
    public const float FibrillationFactor = 0.8f;
    public const float FoodWaterDrainPerSec = 0.1f;

    private static readonly string[] Positive = { "mildronate.pos.0", "mildronate.pos.1" };

    public static EffectSpec Build() => new()
    {
        Id = "mildronate",
        ItemId = "mildronate",
        Stimulated = true,
        Display = new DisplayVariant { NameKey = "mildronate.buff", PositiveKeys = Positive },
        Phases =
        {
            // v0.5 延迟期把正负描述都清空。
            new PhaseSpec { Id = "delay", Duration = ActivationDelay, CountdownGroup = "main",
                Display = new DisplayVariant { NameKey = "mildronate.buff" } },
            new PhaseSpec
            {
                Id = "buff", Duration = BuffDuration, CountdownGroup = "main",
                Ops = { OpSpec.StaminaCapBonus(StaminaCapBonus), OpSpec.StaminaRecoveryBonus(StaminaRecoveryBoost) },
            },
        },
        Windows =
        {
            new WindowSpec
            {
                Id = "drain", PhaseId = "buff", Start = 0f, Duration = DrainDuration,
                Ops =
                {
                    OpSpec.FieldTick(BodyField.Hunger, -FoodWaterDrainPerSec, min: 0f),
                    OpSpec.FieldTick(BodyField.Thirst, -FoodWaterDrainPerSec, min: 0f),
                },
                Display = new DisplayVariant
                {
                    NameKey = "mildronate.buff", PositiveKeys = Positive, NegativeKeys = new[] { "mildronate.neg.0" },
                },
            },
        },
        OnRefresh = { ActionSpec.Note("mildronate.ot.0") },
        OnApply =
        {
            ActionSpec.ScaleField(BodyField.FibrillationProgress, FibrillationFactor),
            ActionSpec.Note("mildronate.ot.1"),
        },
    };
}

/// <summary>
/// 曲马多：阿片 +30；1 秒延迟后 360 秒每秒耐力 +1（上限 100）；增益第 5 秒起每秒饱食 / 水分 -0.2。
/// v0.5 注释写「耐力恢复 +80%、每秒 +2」，代码实际没有恢复加成，每秒 +1。
/// </summary>
public static class TrimadolEffect
{
    public const float ActivationDelay = 1f;
    public const float BuffDuration = 360f;
    public const float StaminaPerSec = 1f;
    public const float OpiateDose = 30f;
    public const float SideEffectDelay = 5f;
    public const float FoodWaterDrainPerSec = 0.2f;

    public static EffectSpec Build() => new()
    {
        Id = "trimadol",
        ItemId = "trimadol",
        Stimulated = true,
        Display = new DisplayVariant
        {
            NameKey = "trimadol.buff",
            PositiveKeys = new[] { "trimadol.pos.0", "trimadol.pos.1" },
            NegativeKeys = new[] { "trimadol.neg.0" },
        },
        Phases =
        {
            new PhaseSpec { Id = "delay", Duration = ActivationDelay, CountdownGroup = "main" },
            new PhaseSpec
            {
                Id = "buff", Duration = BuffDuration, CountdownGroup = "main",
                Ops = { OpSpec.FieldRate(BodyField.Stamina, StaminaPerSec, max: 100f) },
            },
        },
        Windows =
        {
            new WindowSpec
            {
                Id = "drain", PhaseId = "buff", Start = SideEffectDelay, Duration = BuffDuration - SideEffectDelay,
                Ops =
                {
                    OpSpec.FieldTick(BodyField.Hunger, -FoodWaterDrainPerSec, min: 0f),
                    OpSpec.FieldTick(BodyField.Thirst, -FoodWaterDrainPerSec, min: 0f),
                },
            },
        },
        OnRefresh = { ActionSpec.Note("trimadol.ot.0") },
        OnApply = { ActionSpec.AddOpiate(OpiateDose), ActionSpec.Note("trimadol.ot.1") },
    };
}

/// <summary>
/// 2A2-(b-TG)：心情 +5（上限 100）；1 秒延迟后 1200 秒负重上限 +4；前 900 秒每秒水分 -0.1。
/// v0.5 注释写 +7u，代码是 +4。
/// </summary>
public static class TwoATwoBtgEffect
{
    public const float ActivationDelay = 1f;
    public const float BuffDuration = 1200f;
    public const float DrainDuration = 900f;
    public const float CarryWeightBonus = 4f;
    public const float MoodBoost = 5f;
    public const float WaterDrainPerSec = 0.1f;

    private static readonly string[] Positive = { "2a2btg.pos.0" };

    public static EffectSpec Build() => new()
    {
        Id = "2a2btg",
        ItemId = "2a2btg",
        Display = new DisplayVariant { NameKey = "2a2btg.buff", PositiveKeys = Positive },
        Phases =
        {
            new PhaseSpec { Id = "delay", Duration = ActivationDelay, CountdownGroup = "main" },
            new PhaseSpec
            {
                Id = "buff", Duration = BuffDuration, CountdownGroup = "main",
                Ops = { OpSpec.CarryWeightBonus(CarryWeightBonus) },
            },
        },
        Windows =
        {
            new WindowSpec
            {
                Id = "drain", PhaseId = "buff", Start = 0f, Duration = DrainDuration,
                Ops = { OpSpec.FieldTick(BodyField.Thirst, -WaterDrainPerSec, min: 0f) },
                Display = new DisplayVariant
                {
                    NameKey = "2a2btg.buff", PositiveKeys = Positive, NegativeKeys = new[] { "2a2btg.neg.0" },
                },
            },
        },
        OnRefresh = { ActionSpec.Note("2a2btg.ot.0") },
        OnApply =
        {
            ActionSpec.AddField(BodyField.Happiness, MoodBoost, max: 100f),
            ActionSpec.Note("2a2btg.ot.1", false, "5"),
        },
    };
}

/// <summary>
/// SJ12 TGLabs：患病 +4、体重 -6；1 秒延迟后 600 秒降温（每秒 -0.05，不低于注射时体温 -4）并每秒饱食 / 水分 +0.2（上限 105）；
/// 之后 120 秒升温（每秒 +0.15，不高于注射时体温 +4）。
/// v0.5 注释写副作用期每秒 +0.05，代码是 +0.15。保留 v0.5 的 Max/Min 语义（越界会被拉回界限）。
/// </summary>
public static class Sj12Effect
{
    public const float ActivationDelay = 1f;
    public const float BuffDuration = 600f;
    public const float DebuffDuration = 120f;
    public const float SicknessOnUse = 4f;
    public const float WeightLossOnUse = 6f;
    public const float BuffTempPerSec = -0.05f;
    public const float BuffTempOffset = -4f;
    public const float DebuffTempPerSec = 0.15f;
    public const float DebuffTempOffset = 4f;
    public const float RestorePerSec = 0.2f;
    public const float RestoreMax = 105f;

    private static readonly DisplayVariant Main = new()
    {
        NameKey = "sj12.buff",
        PositiveKeys = new[] { "sj12.pos.0", "sj12.pos.1" },
        NegativeKeys = new[] { "sj12.neg.0" },
    };

    public static EffectSpec Build() => new()
    {
        Id = "sj12",
        ItemId = "sj12",
        Display = Main,
        Phases =
        {
            new PhaseSpec { Id = "delay", Duration = ActivationDelay, CountdownGroup = "main" },
            new PhaseSpec
            {
                Id = "buff", Duration = BuffDuration, CountdownGroup = "main",
                Ops =
                {
                    OpSpec.TemperatureDrift(BuffTempPerSec, BuffTempOffset),
                    OpSpec.FieldTick(BodyField.Hunger, RestorePerSec, max: RestoreMax),
                    OpSpec.FieldTick(BodyField.Thirst, RestorePerSec, max: RestoreMax),
                },
            },
            // v0.5 副作用期倒计时单独从 120 开始。
            new PhaseSpec
            {
                Id = "debuff", Duration = DebuffDuration,
                Ops = { OpSpec.TemperatureDrift(DebuffTempPerSec, DebuffTempOffset) },
                Display = new DisplayVariant { NameKey = "sj12.buff_side", NegativeKeys = new[] { "sj12.neg.1" } },
            },
        },
        OnFirstApply = { ActionSpec.RecordTemperatureBaseline() },
        OnRefresh = { ActionSpec.Note("sj12.ot.0") },
        OnApply =
        {
            ActionSpec.AddSickness(SicknessOnUse),
            ActionSpec.AddField(BodyField.WeightOffset, -WeightLossOnUse),
            ActionSpec.Note("sj12.ot.1"),
            ActionSpec.Note("sj12.ot.2", negative: true),
        },
    };
}

/// <summary>SJ1 TGLabs：患病 +10、阿片 +5；1 秒延迟后 300 秒耐力上限 +10%、耐力恢复 +50%，每秒饱食 / 水分 -0.1。</summary>
public static class Sj1Effect
{
    public const float ActivationDelay = 1f;
    public const float BuffDuration = 300f;
    public const float StaminaCapBonus = 0.10f;
    public const float StaminaRecoveryBoost = 0.50f;
    public const float SicknessOnUse = 10f;
    public const float OpiateDose = 5f;
    public const float FoodWaterDrainPerSec = 0.1f;

    public static EffectSpec Build() => new()
    {
        Id = "sj1",
        ItemId = "sj1",
        Stimulated = true,
        Display = new DisplayVariant
        {
            NameKey = "sj1.buff",
            PositiveKeys = new[] { "sj1.pos.0", "sj1.pos.1" },
            NegativeKeys = new[] { "sj1.neg.0" },
        },
        Phases =
        {
            new PhaseSpec { Id = "delay", Duration = ActivationDelay, CountdownGroup = "main" },
            new PhaseSpec
            {
                Id = "buff", Duration = BuffDuration, CountdownGroup = "main",
                Ops =
                {
                    OpSpec.FieldTick(BodyField.Hunger, -FoodWaterDrainPerSec, min: 0f),
                    OpSpec.FieldTick(BodyField.Thirst, -FoodWaterDrainPerSec, min: 0f),
                    OpSpec.StaminaCapBonus(StaminaCapBonus),
                    OpSpec.StaminaRecoveryBonus(StaminaRecoveryBoost),
                },
            },
        },
        OnRefresh = { ActionSpec.Note("sj1.ot.0") },
        OnApply =
        {
            ActionSpec.AddSickness(SicknessOnUse),
            ActionSpec.Note("sj1.ot.1", negative: true),
            ActionSpec.AddOpiate(OpiateDose),
            ActionSpec.Note("sj1.ot.2"),
        },
    };
}

/// <summary>
/// PNB：1 秒延迟后指甲修复到 100；300 秒增益，前 120 秒每秒肢体肌肉 +0.2（上限 100）并修复指甲；
/// 增益结束时力量经验 -200，然后 60 秒颤抖。
/// v0.5 注释写「耐力恢复 +30%」与「永久 STR -1」，代码都没有；实际是经验 -200。
/// </summary>
public static class PnbEffect
{
    public const float ActivationDelay = 1f;
    public const float BuffDuration = 300f;
    public const float HealDuration = 120f;
    public const float TremorDuration = 60f;
    public const float HealPerSecond = 0.2f;
    public const float StrengthExpPenalty = 200f;
    public const float TremorIntensity = 4f;

    private static readonly string[] Positive = { "pnb.pos.0", "pnb.pos.1" };
    private static readonly string[] Negative = { "pnb.neg.0" };

    public static EffectSpec Build() => new()
    {
        Id = "pnb",
        ItemId = "pnb",
        Display = new DisplayVariant { NameKey = "pnb.buff", PositiveKeys = Positive, NegativeKeys = Negative },
        Phases =
        {
            // v0.5：延迟期倒计时 = 延迟剩余 + 300 + 60，增益期与副作用期各自单独倒数。分组倒计时只能连续累加，
            // 这里延迟期显示 延迟 + 300（少计副作用期 60 秒），只影响注射后第 1 秒的数字。
            new PhaseSpec { Id = "delay", Duration = ActivationDelay, CountdownGroup = "all" },
            new PhaseSpec
            {
                Id = "buff", Duration = BuffDuration, CountdownGroup = "all",
                OnEnter = { ActionSpec.AddField(BodyField.ClawHealth, 0f, min: 100f) },
                Display = new DisplayVariant { NameKey = "pnb.buff_alt2", PositiveKeys = Positive, NegativeKeys = Negative },
            },
            new PhaseSpec
            {
                Id = "side", Duration = TremorDuration,
                OnEnter =
                {
                    ActionSpec.ReduceExp(SkillStat.Strength, StrengthExpPenalty),
                    ActionSpec.Note("pnb.ot.1", true, "200"),
                },
                Ops = { OpSpec.Tremor(TremorIntensity) },
                Display = new DisplayVariant { NameKey = "pnb.buff_side", NegativeKeys = new[] { "pnb.neg.1" } },
            },
        },
        Windows =
        {
            new WindowSpec
            {
                // v0.5 判定是 elapsed <= 120；这里窗口为 [0, 120]，差一帧可以忽略。
                Id = "heal", PhaseId = "buff", Start = 0f, Duration = HealDuration,
                Ops =
                {
                    OpSpec.LimbFieldTick(LimbFilter.All, BodyField.LimbMuscleHealth, HealPerSecond, max: 100f),
                    OpSpec.FieldTick(BodyField.ClawHealth, 0f, min: 100f),
                },
                Display = new DisplayVariant { NameKey = "pnb.buff_alt", PositiveKeys = Positive, NegativeKeys = Negative },
            },
        },
        OnRefresh = { ActionSpec.Note("pnb.ot.0") },
    };
}

/// <summary>
/// Propital：阿片 +20、患病 +10；1 秒延迟后 900 秒每秒肢体肌肉 / 表皮 +0.2（上限 100）；
/// 增益第 180 秒韧性、力量经验各 -90；第 600 秒起 300 秒管视 + 颤抖。
/// v0.5 注释写每秒 +0.1、韧性 / 力量 -2，代码分别是 +0.2 和经验 -90。
/// </summary>
public static class PropitalEffect
{
    public const float ActivationDelay = 1f;
    public const float BuffDuration = 900f;
    public const float HealPerSecond = 0.2f;
    public const float OpiateDose = 20f;
    public const float SicknessPenalty = 10f;
    public const float StatPenaltyDelay = 180f;
    public const float ExpPenalty = 90f;
    public const float DebuffDelay = 600f;
    public const float DebuffDuration = 300f;
    public const float TremorIntensity = 4f;
    public const float TunnelVisionMin = 0f;
    public const float TunnelVisionMax = 0.25f;

    private static readonly string[] Positive = { "propital.pos.0" };

    public static EffectSpec Build() => new()
    {
        Id = "propital",
        ItemId = "propital",
        Display = new DisplayVariant { NameKey = "propital.buff", PositiveKeys = Positive },
        Phases =
        {
            new PhaseSpec { Id = "delay", Duration = ActivationDelay, CountdownGroup = "main" },
            new PhaseSpec
            {
                Id = "buff", Duration = BuffDuration, CountdownGroup = "main",
                Ops =
                {
                    OpSpec.LimbFieldTick(LimbFilter.All, BodyField.LimbMuscleHealth, HealPerSecond, max: 100f),
                    OpSpec.LimbFieldTick(LimbFilter.All, BodyField.LimbSkinHealth, HealPerSecond, max: 100f),
                },
            },
        },
        Windows =
        {
            new WindowSpec
            {
                Id = "penalty", PhaseId = "buff", Start = StatPenaltyDelay, Duration = BuffDuration - StatPenaltyDelay,
                OnOpen =
                {
                    ActionSpec.ReduceExp(SkillStat.Resilience, ExpPenalty),
                    ActionSpec.ReduceExp(SkillStat.Strength, ExpPenalty),
                    ActionSpec.Note("propital.ot.3", true, "90", "90"),
                },
            },
            new WindowSpec
            {
                Id = "side", PhaseId = "buff", Start = DebuffDelay, Duration = DebuffDuration,
                Ops = { OpSpec.TunnelVision(TunnelVisionMin, TunnelVisionMax), OpSpec.Tremor(TremorIntensity) },
                Display = new DisplayVariant
                {
                    NameKey = "propital.buff_side", PositiveKeys = Positive, NegativeKeys = new[] { "propital.neg.0" },
                },
            },
        },
        OnRefresh = { ActionSpec.Note("propital.ot.0") },
        OnApply =
        {
            ActionSpec.AddOpiate(OpiateDose),
            ActionSpec.Note("propital.ot.1"),
            ActionSpec.AddSickness(SicknessPenalty),
            ActionSpec.Note("propital.ot.2", true, "10"),
        },
    };
}

/// <summary>
/// P22：前 600 秒肌肉伤害降低 30%；第 60 秒起显示「耐力上限 -10%」。
/// v0.5 把 -0.10 登记给耐力上限管理器，但管理器拒绝负值，这个减益从未生效，这里只保留提示和描述。
/// </summary>
public static class P22Effect
{
    public const float TotalDuration = 660f;
    public const float DamageReductionDuration = 600f;
    public const float MuscleDamageReduction = 0.30f;
    public const float SideEffectDelay = 60f;
    public const float SideEffectDuration = 600f;

    public static EffectSpec Build() => new()
    {
        Id = "p22",
        ItemId = "p22",
        Stimulated = true,
        Display = new DisplayVariant { NameKey = "p22.buff", PositiveKeys = new[] { "p22.pos.0" } },
        Phases =
        {
            new PhaseSpec { Id = "main", Duration = TotalDuration },
        },
        Windows =
        {
            new WindowSpec
            {
                Id = "reduce", PhaseId = "main", Start = 0f, Duration = DamageReductionDuration,
                Ops = { OpSpec.MuscleDamageReduction(MuscleDamageReduction) },
            },
            new WindowSpec
            {
                Id = "side", PhaseId = "main", Start = SideEffectDelay, Duration = SideEffectDuration,
                OnOpen = { ActionSpec.Note("p22.ot.1", negative: true) },
                // v0.5 600 秒后正面描述传 null 被保留，所以整个窗口内正负两组都显示。
                Display = new DisplayVariant
                {
                    NameKey = "p22.buff", PositiveKeys = new[] { "p22.pos.0" }, NegativeKeys = new[] { "p22.neg.0" },
                },
            },
        },
        OnRefresh = { ActionSpec.Note("p22.ot.0") },
    };
}

/// <summary>
/// eTG-change：60 秒每秒肢体肌肉 +1（上限 100）、血容量每秒 +0.1L（游戏显示的升数，补到满为止）；
/// 之后胸口疼痛 +40、力量经验 -200，再 20 秒每秒饱食 / 水分 -1。
/// v0.5 注释写每秒 +2、胸口 +15，代码分别是 +1 和 +40。
/// 血容量原为内部刻度 +0.8/秒（bloodScale = 1 时约 0.02L/秒），2026-12-06 改为按升给药：
/// 角色 bloodScale 不同，同样的内部增量换算出的升数不同，固定内部增量对不同角色并不等量。
/// </summary>
public static class EtgCEffect
{
    public const float DurationSeconds = 60f;
    public const float HealPerSecondPerLimb = 1f;
    /// <summary>每秒回升的血量（升，游戏显示单位）。</summary>
    public const float BloodLitersPerSecond = 0.1f;
    /// <summary>内部刻度的满值（原版每秒朝 100 再生，100 = 满）。</summary>
    public const float TargetBloodVolume = 100f;
    public const float DebuffDurationSeconds = 20f;
    public const float DebuffDrain = 1f;
    public const float DebuffChestPain = 40f;
    public const float StrengthExpPenalty = 200f;

    public static EffectSpec Build() => new()
    {
        Id = "etg_c",
        ItemId = "etg_c",
        Display = new DisplayVariant { NameKey = "etg_c.buff", PositiveKeys = new[] { "etg_c.pos.0", "etg_c.pos.1" } },
        Phases =
        {
            new PhaseSpec
            {
                Id = "buff", Duration = DurationSeconds,
                Ops =
                {
                    OpSpec.LimbFieldTick(LimbFilter.All, BodyField.LimbMuscleHealth, HealPerSecondPerLimb, max: 100f),
                    OpSpec.BloodVolumeLiters(BloodLitersPerSecond, max: TargetBloodVolume, soft: true),
                },
            },
            new PhaseSpec
            {
                Id = "debuff", Duration = DebuffDurationSeconds,
                OnEnter =
                {
                    ActionSpec.AddFirstLimbField(LimbFilter.VitalNonHead, BodyField.LimbPain, DebuffChestPain,
                        ActionSpec.Note("etg_c.ot.1", true, "40")),
                    ActionSpec.ReduceExp(SkillStat.Strength, StrengthExpPenalty),
                    ActionSpec.Note("etg_c.ot.2", true, "200"),
                },
                Ops =
                {
                    OpSpec.FieldTick(BodyField.Hunger, -DebuffDrain, min: 0f),
                    OpSpec.FieldTick(BodyField.Thirst, -DebuffDrain, min: 0f),
                },
                Display = new DisplayVariant { NameKey = "etg_c.buff_side", NegativeKeys = new[] { "etg_c.neg.0" } },
            },
        },
        OnRefresh = { ActionSpec.Note("etg_c.ot.0") },
    };
}

/// <summary>
/// Zagustin：立即止住所有出血，血液黏度 +50；600 秒内阻断出血；前 120 秒每秒水分 -0.3（v0.5 实际扣 119 次）。
/// v0.5 头部注释写 180 秒，代码是 600 秒。
/// </summary>
public static class ZagustinEffect
{
    public const float DurationSeconds = 600f;
    public const float SideEffectDurationSeconds = 119f;
    public const float ThirstDrainPerSecond = 0.3f;
    public const float BloodViscosityIncrease = 50f;

    public static EffectSpec Build() => new()
    {
        Id = "zagustin",
        ItemId = "zagustin",
        Display = new DisplayVariant
        {
            NameKey = "zagustin.buff",
            PositiveKeys = new[] { "zagustin.pos.0" },
            NegativeKeys = new[] { "zagustin.neg.0" },
        },
        Phases =
        {
            new PhaseSpec { Id = "main", Duration = DurationSeconds, Ops = { OpSpec.BlockBleeding() } },
        },
        Windows =
        {
            new WindowSpec
            {
                // v0.5 剩余时间先减 1 再判断 > 0，所以 120 秒只扣 119 次；窗口长度取 119.5 复现。
                Id = "side", PhaseId = "main", Start = 0f, Duration = SideEffectDurationSeconds + 0.5f,
                Ops = { OpSpec.FieldTick(BodyField.Thirst, -ThirstDrainPerSecond, min: 0f) },
            },
        },
        OnRefresh = { ActionSpec.Note("zagustin.ot.0") },
        OnApply =
        {
            ActionSpec.StopAllBleeding(),
            ActionSpec.AddField(BodyField.BloodViscosity, BloodViscosityIncrease),
            ActionSpec.Note("zagustin.ot.1"),
            ActionSpec.Note("zagustin.ot.2"),
        },
    };
}

/// <summary>
/// 吗啡（cu_morphine）：阿片 +100，调用原版 Eat(-10) 与 Drink(-15)；buff 只显示 10 秒。
/// v0.5 注释写注入 35、300 秒压制颤抖，代码是 100，且没有任何压制逻辑。
/// </summary>
public static class MorphineEffect
{
    public const float DisplaySeconds = 10f;
    public const float OpiateDose = 100f;
    public const float HungerCostInstant = 10f;
    public const float ThirstCostInstant = 15f;

    public static EffectSpec Build() => new()
    {
        Id = "cu_morphine",
        ItemId = "cu_morphine",
        Display = new DisplayVariant { NameKey = "cu_morphine.buff", NegativeKeys = new[] { "cu_morphine.neg.0" } },
        Phases = { new PhaseSpec { Id = "display", Duration = DisplaySeconds } },
        OnRefresh = { ActionSpec.Note("cu_morphine.ot.0") },
        OnApply =
        {
            ActionSpec.AddOpiate(OpiateDose),
            ActionSpec.CallEat(-HungerCostInstant),
            ActionSpec.CallDrink(-ThirstCostInstant),
        },
    };
}

/// <summary>
/// M.U.L.E.：患病 +10；1 秒延迟后 2400 秒负重上限 +10、意识上限 90；前 1500 秒每秒肢体肌肉 -0.1。
/// v0.5 注释写每秒 -0.2、25 分钟后意识上限恢复，代码分别是 -0.1 和整段 40 分钟都限制。
/// </summary>
public static class MuleEffect
{
    public const float ActivationDelay = 1f;
    public const float BuffDuration = 2400f;
    public const float DebuffDuration = 1500f;
    public const float CarryWeightBonus = 10f;
    public const float MuscleDrainPerSecond = 0.1f;
    public const float SicknessOnUse = 10f;
    public const float ConsciousLimit = 90f;
    public const float ClampInterval = 0.5f;

    private static readonly string[] Positive = { "mule.pos.0", "mule.pos.1", "mule.pos.2" };

    public static EffectSpec Build() => new()
    {
        Id = "mule",
        ItemId = "mule",
        Display = new DisplayVariant { NameKey = "mule.buff", PositiveKeys = Positive, NegativeKeys = new[] { "mule.neg.1" } },
        Phases =
        {
            new PhaseSpec
            {
                Id = "delay", Duration = ActivationDelay, CountdownGroup = "main",
                Display = new DisplayVariant
                {
                    NameKey = "mule.buff", PositiveKeys = Positive, NegativeKeys = new[] { "mule.neg.0", "mule.neg.1" },
                },
            },
            new PhaseSpec
            {
                Id = "buff", Duration = BuffDuration, CountdownGroup = "main",
                Ops =
                {
                    OpSpec.CarryWeightBonus(CarryWeightBonus),
                    OpSpec.FieldCap(BodyField.Consciousness, ConsciousLimit, ClampInterval),
                },
            },
        },
        Windows =
        {
            new WindowSpec
            {
                Id = "debuff", PhaseId = "buff", Start = 0f, Duration = DebuffDuration,
                Ops = { OpSpec.LimbFieldTick(LimbFilter.All, BodyField.LimbMuscleHealth, -MuscleDrainPerSecond, min: 0f) },
                Display = new DisplayVariant
                {
                    NameKey = "mule.buff", PositiveKeys = Positive, NegativeKeys = new[] { "mule.neg.0", "mule.neg.1" },
                },
            },
        },
        OnRefresh = { ActionSpec.Note("mule.ot.0") },
        OnApply = { ActionSpec.AddSickness(SicknessOnUse), ActionSpec.Note("mule.ot.1", negative: true) },
    };
}

/// <summary>
/// R1E：心情 +15；前 180 秒脑健康 +30（线性）、创伤 -40、驱动原版 RNRS moodle；
/// 前 60 秒患病 -65、听力损失 -50；第 30–90 秒每秒饱食 -1、体重 -0.04；第 120 秒 20% 概率心脏纤颤 +10；
/// 整个 300 秒中风 -200（线性）。v0.5 注释写 30% 概率、+81，代码是 20%、+10。
/// </summary>
public static class R1eEffect
{
    public const float MainDuration = 180f;
    public const float StrokeHealDuration = 300f;
    public const float MoodBoost = 15f;
    public const float BrainHealTotal = 30f;
    public const float TraumaHealTotal = 40f;
    public const float SicknessHealTotal = 65f;
    public const float HearingHealTotal = 50f;
    public const float CleanseDuration = 60f;
    public const float StrokeHealTotal = 200f;
    public const float SideEffectDelay = 30f;
    public const float SideEffectDuration = 60f;
    public const float HungerDrainPerSec = 1f;
    public const float WeightDrainPerSec = 0.04f;
    public const float FibrillationDelay = 120f;
    public const float FibrillationChance = 0.20f;
    public const float FibrillationAdd = 10f;

    private static readonly DisplayVariant Base = new()
    {
        NameKey = "r1e.buff",
        PositiveKeys = new[] { "r1e.pos.brain_treatment", "r1e.pos.stroke", "r1e.pos.sickness", "r1e.pos.hearing" },
        Args = { ["r1e.pos.sickness"] = new[] { "65" }, ["r1e.pos.hearing"] = new[] { "50" } },
    };

    public static EffectSpec Build() => new()
    {
        Id = "r1e",
        ItemId = "r1e",
        Display = Base,
        Phases =
        {
            new PhaseSpec
            {
                Id = "main", Duration = MainDuration, CountdownGroup = "all",
                Ops =
                {
                    OpSpec.FieldRate(BodyField.StrokeAmount, -StrokeHealTotal / StrokeHealDuration),
                    OpSpec.FieldRate(BodyField.BrainHealth, BrainHealTotal / MainDuration),
                    OpSpec.FieldEqualsPhaseRemaining(BodyField.BrainGrowSickness),
                    OpSpec.FieldRate(BodyField.TraumaAmount, -TraumaHealTotal / MainDuration),
                },
            },
            new PhaseSpec
            {
                Id = "tail", Duration = StrokeHealDuration - MainDuration, CountdownGroup = "all",
                Ops = { OpSpec.FieldRate(BodyField.StrokeAmount, -StrokeHealTotal / StrokeHealDuration) },
            },
        },
        Windows =
        {
            new WindowSpec
            {
                Id = "cleanse", PhaseId = "main", Start = 0f, Duration = CleanseDuration,
                Ops =
                {
                    OpSpec.FieldRate(BodyField.SicknessAmount, -SicknessHealTotal / CleanseDuration),
                    OpSpec.FieldRate(BodyField.HearingLoss, -HearingHealTotal / CleanseDuration),
                },
            },
            new WindowSpec
            {
                Id = "side", PhaseId = "main", Start = SideEffectDelay, Duration = SideEffectDuration,
                Ops =
                {
                    OpSpec.FieldRate(BodyField.Hunger, -HungerDrainPerSec),
                    OpSpec.FieldRate(BodyField.WeightOffset, -WeightDrainPerSec),
                },
                Display = new DisplayVariant
                {
                    NameKey = "r1e.buff",
                    PositiveKeys = Base.PositiveKeys,
                    NegativeKeys = new[] { "r1e.neg.hunger", "r1e.neg.weight" },
                    Args =
                    {
                        ["r1e.pos.sickness"] = new[] { "65" }, ["r1e.pos.hearing"] = new[] { "50" },
                        ["r1e.neg.hunger"] = new[] { "1" }, ["r1e.neg.weight"] = new[] { "0.04" },
                    },
                },
            },
            new WindowSpec
            {
                Id = "fibrillation", PhaseId = "main", Start = FibrillationDelay, Duration = MainDuration - FibrillationDelay,
                OnOpen =
                {
                    ActionSpec.Chance(FibrillationChance,
                        ActionSpec.SetFlag(BodyField.FibrillationForced, true),
                        ActionSpec.AddField(BodyField.FibrillationProgress, FibrillationAdd)),
                },
            },
        },
        OnApply = { ActionSpec.AddField(BodyField.Happiness, MoodBoost, -100f, 100f) },
    };
}
