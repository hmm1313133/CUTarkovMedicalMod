namespace CUTarkovMedicalMod.Core.Effects;

/// <summary>
/// SJ6 TGLabs 战斗兴奋剂。数值逐项照搬 v0.5 的 SJ6EffectController：
/// 1 秒生效延迟 → 900 秒增益（移速 +20%、跳跃 +20%、耐力上限 +20%）；
/// 增益第 600 秒起 300 秒管视 + 颤抖；每次注射患病 +25；
/// 增益自然结束时力量 / 韧性经验各 -90（永久）。
/// </summary>
public static class Sj6Effect
{
    public const string Id = "sj6";

    public const float ActivationDelay = 1f;
    public const float BuffDuration = 900f;
    public const float SpeedBoost = 0.20f;
    public const float JumpBoost = 0.20f;
    public const float StaminaCapBonus = 0.20f;
    public const float SicknessOnUse = 25f;
    public const float DebuffDelay = 600f;
    public const float DebuffDuration = 300f;
    public const float TremorIntensity = 4f;
    public const float TunnelVisionMin = 0f;
    public const float TunnelVisionMax = 0.25f;
    public const float StrengthExpPenalty = 90f;
    public const float ResilienceExpPenalty = 90f;

    private static readonly string[] Positive = { "sj6.pos.0", "sj6.pos.1" };

    public static EffectSpec Build() => new()
    {
        Id = Id,
        ItemId = "sj6",
        Stimulated = true,
        Display = new DisplayVariant { NameKey = "sj6.buff", PositiveKeys = Positive },
        Phases =
        {
            new PhaseSpec { Id = "delay", Duration = ActivationDelay, CountdownGroup = "main" },
            new PhaseSpec
            {
                Id = "buff",
                Duration = BuffDuration,
                CountdownGroup = "main",
                Ops =
                {
                    OpSpec.StimulantMultiplier(SpeedBoost),
                    OpSpec.JumpScale(JumpBoost),
                    OpSpec.StaminaCapBonus(StaminaCapBonus),
                },
            },
        },
        Windows =
        {
            new WindowSpec
            {
                Id = "side",
                PhaseId = "buff",
                Start = DebuffDelay,
                Duration = DebuffDuration,
                Ops =
                {
                    OpSpec.TunnelVision(TunnelVisionMin, TunnelVisionMax),
                    OpSpec.Tremor(TremorIntensity),
                },
                // v0.5 副作用期传入 positiveDescs: null，ShowBuff 会保留之前的正面描述，
                // 因此副作用期实际同时显示正面和负面两组描述。
                Display = new DisplayVariant
                {
                    NameKey = "sj6.buff_side",
                    PositiveKeys = Positive,
                    NegativeKeys = new[] { "sj6.neg.0", "sj6.neg.1" },
                },
            },
        },
        OnApply =
        {
            ActionSpec.AddSickness(SicknessOnUse),
            ActionSpec.Note("sj6.ot.1", negative: true),
        },
        OnRefresh =
        {
            ActionSpec.Note("sj6.ot.0"),
        },
        // v0.5 在增益结束时也追加过一条「经验 -90」提示，但紧接着隐藏 buff，玩家从未看到；
        // 这里不再保留这条不可见的提示，只保留数值效果。
        OnComplete =
        {
            ActionSpec.ReduceExp(SkillStat.Strength, StrengthExpPenalty),
            ActionSpec.ReduceExp(SkillStat.Resilience, ResilienceExpPenalty),
        },
    };
}
