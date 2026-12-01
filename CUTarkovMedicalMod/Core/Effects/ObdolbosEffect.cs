namespace CUTarkovMedicalMod.Core.Effects;

/// <summary>
/// Obdolbos：注射时（主机）按权重抽一个结果，5 秒后生效。每次注射是独立实例，可叠加。
/// 所有 Body 共用 1 秒使用冷却。数值逐项照搬 v0.5 ObdolbosItemSystem（以代码为准）：
/// 总权重 121（注释写 115），各结果权重见 <see cref="Weights"/>。
/// </summary>
public static class ObdolbosEffect
{
    public const float ActivationDelay = 5f;
    public const float UseCooldown = 1f;

    public const float GodModeDuration = 630f;
    public const float PhysRecoveryDuration = 600f;
    public const float MetabolicDuration = 30f;
    public const float CombatStimDuration = 1200f;
    /// <summary>v0.5 让只有一次性效果的结果也显示 10 秒，用来展示提示。</summary>
    public const float NoteOnlyDuration = 10f;

    /// <summary>GodMode, MindWipe, PhysRecovery, BrainDamage, InstantDeath, MetabolicChaos, CombatStim, Radioactive。</summary>
    public static readonly int[] Weights = { 7, 16, 13, 16, 15, 19, 15, 20 };

    public static EffectSpec Build() => new()
    {
        Id = "obdolbos",
        ItemId = "obdolbos",
        Stacking = true,
        UseCooldown = UseCooldown,
        Display = new DisplayVariant { NameKey = "obdolbos.buff" },
        // v0.5 在注射时记录体温（代谢紊乱的升温上限 = 注射时体温 + 3），不是结果开始时。
        OnApply = { ActionSpec.RecordTemperatureBaseline() },
        Phases =
        {
            new PhaseSpec { Id = "delay", Duration = ActivationDelay },
        },
        Outcomes =
        {
            GodMode(),
            MindWipe(),
            PhysRecovery(),
            BrainDamage(),
            InstantDeath(),
            MetabolicChaos(),
            CombatStim(),
            Radioactive(),
        },
    };

    private static OutcomeSpec GodMode() => new()
    {
        Id = "godmode",
        Weight = Weights[0],
        Phases =
        {
            new PhaseSpec
            {
                Id = "godmode", Duration = GodModeDuration,
                Display = new DisplayVariant { NameKey = "obdolbos.outcome.0", PositiveKeys = new[] { "obdolbos.outcome_pos.0" } },
                OnEnter =
                {
                    // v0.5：已猝死或已死亡时整体跳过（buff 仍显示 630 秒）。
                    ActionSpec.IfAlive(
                        ActionSpec.AddLimbsField(LimbFilter.All, BodyField.LimbMuscleHealth, 70f, max: 100f),
                        ActionSpec.AddLimbsField(LimbFilter.All, BodyField.LimbSkinHealth, 70f, max: 100f),
                        ActionSpec.AddExp(SkillStat.Strength, 600f),
                        ActionSpec.AddExp(SkillStat.Intelligence, 600f),
                        ActionSpec.AddExp(SkillStat.Resilience, 600f),
                        ActionSpec.AddField(BodyField.Happiness, 20f, max: 100f),
                        ActionSpec.AddOpiate(25f),
                        ActionSpec.SetField(BodyField.BloodOxygen, 100f),
                        ActionSpec.SetField(BodyField.BloodViscosity, 0f),
                        ActionSpec.AddImmunityBonus(100f, 300f),
                        ActionSpec.Note("obdolbos.ot.0"),
                        ActionSpec.Note("obdolbos.ot.1")),
                },
                Ops =
                {
                    OpSpec.Pacemaker(72f).AliveOnly(),
                },
            },
        },
        Windows =
        {
            // 0–10 秒：血胸、内出血、肢体出血从初始值线性降到 20%。
            new WindowSpec
            {
                Id = "gm_bleed", PhaseId = "godmode", Start = 0f, Duration = 10f,
                Ops =
                {
                    OpSpec.FieldScaleFromSnapshot(BodyField.Hemothorax, 0.2f).AliveOnly(),
                    OpSpec.FieldScaleFromSnapshot(BodyField.InternalBleeding, 0.2f).AliveOnly(),
                    OpSpec.LimbFieldScaleFromSnapshot(LimbFilter.All, BodyField.LimbBleedAmount, 0.2f).AliveOnly(),
                },
            },
            // 0–20 秒：每秒体重 -0.3。
            new WindowSpec
            {
                Id = "gm_weight", PhaseId = "godmode", Start = 0f, Duration = 20f,
                Ops = { OpSpec.FieldTick(BodyField.WeightOffset, -0.3f).AliveOnly() },
            },
            // 0–30 秒：每秒血容量 +4（上限 100）、脑 +50/30 每秒、饱食 / 水分每秒 +2（上限 120）。
            new WindowSpec
            {
                Id = "gm_restore", PhaseId = "godmode", Start = 0f, Duration = 30f,
                Ops =
                {
                    OpSpec.FieldTick(BodyField.BloodVolume, 4f, max: 100f).AliveOnly(),
                    OpSpec.FieldRate(BodyField.BrainHealth, 50f / 30f, max: 100f).AliveOnly(),
                    OpSpec.FieldRate(BodyField.Hunger, 2f, max: 120f).AliveOnly(),
                    OpSpec.FieldRate(BodyField.Thirst, 2f, max: 120f).AliveOnly(),
                },
            },
            // 0–60 秒：负面状态从初始值线性降到 0，并清除强制纤颤。
            new WindowSpec
            {
                Id = "gm_clear", PhaseId = "godmode", Start = 0f, Duration = 60f,
                Ops =
                {
                    OpSpec.FieldScaleFromSnapshot(BodyField.StrokeAmount, 0f).AliveOnly(),
                    OpSpec.FieldScaleFromSnapshot(BodyField.FibrillationProgress, 0f).AliveOnly(),
                    OpSpec.ClearForcedFibrillation().AliveOnly(),
                    OpSpec.FieldScaleFromSnapshot(BodyField.RadiationSickness, 0f).AliveOnly(),
                    OpSpec.FieldScaleFromSnapshot(BodyField.VenomTotal, 0f).AliveOnly(),
                    OpSpec.FieldScaleFromSnapshot(BodyField.HearingLoss, 0f).AliveOnly(),
                    OpSpec.FieldScaleFromSnapshot(BodyField.SicknessAmount, 0f).AliveOnly(),
                    OpSpec.FieldScaleFromSnapshot(BodyField.SepticShock, 0f).AliveOnly(),
                    OpSpec.LimbFieldScaleFromSnapshot(LimbFilter.All, BodyField.LimbInfectionAmount, 0f).AliveOnly(),
                },
            },
            // 0–180 秒：体温每秒 0.2 趋近 37℃。
            new WindowSpec
            {
                Id = "gm_temp", PhaseId = "godmode", Start = 0f, Duration = 180f,
                Ops = { OpSpec.FieldTowards(BodyField.Temperature, 0.2f, 37f).AliveOnly() },
            },
            // 600–630 秒：耐力从开始时的值线性降到 0（昏迷）。
            new WindowSpec
            {
                Id = "gm_coma", PhaseId = "godmode", Start = 600f, Duration = 30f,
                Ops = { OpSpec.FieldLerpFromSnapshot(BodyField.Stamina, 0f).AliveOnly() },
            },
        },
    };

    private static OutcomeSpec MindWipe() => new()
    {
        Id = "mindwipe",
        Weight = Weights[1],
        Phases =
        {
            new PhaseSpec
            {
                Id = "mindwipe", Duration = NoteOnlyDuration,
                Display = new DisplayVariant { NameKey = "obdolbos.outcome.1" },
                OnEnter =
                {
                    ActionSpec.DrinkLiquid("mindwipe", 1f, ensureMindwipe: true),
                    ActionSpec.Note("obdolbos.ot.2", negative: true),
                    // 隐藏减益：头部与要害肢体疼痛 +70。
                    ActionSpec.AddLimbsField(LimbFilter.HeadOrVital, BodyField.LimbPain, 70f),
                },
            },
        },
    };

    private static OutcomeSpec PhysRecovery() => new()
    {
        Id = "physrecovery",
        Weight = Weights[2],
        Phases =
        {
            new PhaseSpec
            {
                Id = "physrecovery", Duration = PhysRecoveryDuration,
                Display = new DisplayVariant { NameKey = "obdolbos.outcome.2", PositiveKeys = new[] { "obdolbos.outcome_pos.2" } },
                OnEnter =
                {
                    ActionSpec.SetField(BodyField.Hunger, 110f),
                    ActionSpec.SetField(BodyField.Thirst, 110f),
                    ActionSpec.AddField(BodyField.Happiness, 20f, max: 100f),
                    ActionSpec.Note("obdolbos.ot.3"),
                },
            },
        },
    };

    private static OutcomeSpec BrainDamage() => new()
    {
        Id = "braindamage",
        Weight = Weights[3],
        Phases =
        {
            new PhaseSpec
            {
                Id = "braindamage", Duration = NoteOnlyDuration,
                Display = new DisplayVariant { NameKey = "obdolbos.outcome.3" },
                OnEnter =
                {
                    ActionSpec.AddField(BodyField.BrainHealth, -25f, min: 0f),
                    ActionSpec.Note("obdolbos.ot.4", negative: true),
                },
            },
        },
    };

    private static OutcomeSpec InstantDeath() => new()
    {
        Id = "instantdeath",
        Weight = Weights[4],
        Phases =
        {
            new PhaseSpec
            {
                Id = "instantdeath", Duration = NoteOnlyDuration,
                Display = new DisplayVariant { NameKey = "obdolbos.outcome.4" },
                OnEnter =
                {
                    ActionSpec.SetField(BodyField.BrainHealth, 0f),
                    ActionSpec.Note("obdolbos.ot.5", negative: true),
                },
            },
        },
    };

    private static OutcomeSpec MetabolicChaos() => new()
    {
        Id = "metabolic",
        Weight = Weights[5],
        Phases =
        {
            new PhaseSpec
            {
                Id = "metabolic", Duration = MetabolicDuration,
                Display = new DisplayVariant
                {
                    NameKey = "obdolbos.outcome.5",
                    NegativeKeys = new[]
                    {
                        "obdolbos.outcome_neg.5.0", "obdolbos.outcome_neg.5.1",
                        "obdolbos.outcome_neg.5.2", "obdolbos.outcome_neg.5.3",
                    },
                },
                Ops =
                {
                    OpSpec.FieldTick(BodyField.Hunger, -1f, min: 0f),
                    OpSpec.FieldTick(BodyField.Thirst, -1f, min: 0f),
                    OpSpec.FieldTick(BodyField.WeightOffset, -0.3f),
                    // v0.5 上限 = 注射时体温 +3，每秒 +0.05；30 秒最多 +1.5（描述写 +3℃）。
                    OpSpec.TemperatureDrift(0.05f, 3f),
                },
            },
        },
    };

    private static OutcomeSpec CombatStim() => new()
    {
        Id = "combatstim",
        Weight = Weights[6],
        Phases =
        {
            new PhaseSpec
            {
                Id = "combatstim", Duration = CombatStimDuration,
                Display = new DisplayVariant { NameKey = "obdolbos.outcome.6", PositiveKeys = new[] { "obdolbos.outcome_pos.6" } },
                OnEnter = { ActionSpec.Note("obdolbos.ot.6") },
                Ops = { OpSpec.StackingSpeedBoost(0.20f, 0.20f) },
            },
        },
    };

    private static OutcomeSpec Radioactive() => new()
    {
        Id = "radioactive",
        Weight = Weights[7],
        Phases =
        {
            new PhaseSpec
            {
                Id = "radioactive", Duration = NoteOnlyDuration,
                Display = new DisplayVariant { NameKey = "obdolbos.outcome.7" },
                OnEnter =
                {
                    ActionSpec.AddField(BodyField.RadiationSickness, 33f),
                    ActionSpec.AddSickness(30f),
                    ActionSpec.AddExp(SkillStat.Intelligence, 600f),
                    ActionSpec.Note("obdolbos.ot.7", negative: true),
                    ActionSpec.Note("obdolbos.ot.8"),
                },
            },
        },
    };
}
