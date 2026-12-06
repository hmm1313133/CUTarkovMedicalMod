using System.Collections.Generic;
using CUCoreLib.Data;
using CUCoreLib.Registries;
using CUTarkovMedicalMod.Core.Effects;
using CUTarkovMedicalMod.Runtime.Simulation;
using UnityEngine;
using LoadStage = CUTarkovMedicalMod.Core.Effects.LoadStage;
using OrganStage = CUTarkovMedicalMod.Core.Effects.OrganStage;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 状态栏（moodle 图标）提示肝肾所处阶段：肝负担、肾负担、肝完好度、肾完好度各一个条目。
///
/// 走 CUCoreLib 的 <see cref="MoodleRegistry"/>（与右下角 buff 同一个入口），不再自己给 MoodleManager 打补丁。
/// 原因：原版 AddAllMoodles() 中途会无条件执行 sideMoodles = true，此后的 moodle 全部带 isSide，
/// 由 Moodle.Update 按 MoodleManager.showSideMoodles 控制显隐——只有鼠标靠近屏幕底部 100 UI 像素、
/// 或打开健康面板时才显示。v0.6 之前本文件在 UpdateMoodles 的 Postfix 里直接 AddMoodle，
/// 落在侧栏组里，于是肝肾状态必须把鼠标挪到状态栏附近才看得到。
/// CUCoreLib 在 AddAllMoodles 的 Prefix（此时 sideMoodles 仍为 false）调用 body contributor，
/// Important = true 的定义进入主组、常驻显示。
/// </summary>
internal static class OrganMoodleIndicator
{
    /// <summary>CUCoreLib 归一化 UI 图标用的 PPU；量不到原版参考图标时的兜底值。</summary>
    private const float UiPpu = 33.33f;

    /// <summary>用来量原版 moodle 图标显示宽度的参考图标。</summary>
    private static readonly string[] ReferenceIcons = { "trauma", "hunger" };

    private static readonly Dictionary<int, Sprite> UiSprites = new();
    private static bool _registered;

    /// <summary>注册 5 个状态栏条目（Plugin.Awake 调用一次）。</summary>
    internal static void Register()
    {
        if (_registered) return;
        _registered = true;
        MoodleRegistry.RegisterBody<MedicalBodyState>((body, _) => Build(body, liver: true, load: true));
        MoodleRegistry.RegisterBody<MedicalBodyState>((body, _) => Build(body, liver: false, load: true));
        MoodleRegistry.RegisterBody<MedicalBodyState>((body, _) => Build(body, liver: true, load: false));
        MoodleRegistry.RegisterBody<MedicalBodyState>((body, _) => Build(body, liver: false, load: false));
        MoodleRegistry.RegisterBody<MedicalBodyState>((body, _) => BuildWeakness(body));
    }

    /// <summary>
    /// 术后虚弱：每次器官手术后耐力上限下降，剩余时间在描述里给出。
    /// 图标用原版的耐力耗尽图标（Resources/Moodles/exertion），不额外带图。
    /// </summary>
    private static StatusMoodleDefinition? BuildWeakness(Body body)
    {
        if (body == null || !body.alive) return null;
        var state = OrganFunctionState.Read(body);
        if (state == null || state.StaminaPenalty <= 0f) return null;

        int percent = Mathf.RoundToInt(OrganMath.PostRepairStaminaPenalty * 100f);
        int seconds = Mathf.CeilToInt(state.StaminaPenalty);
        return new StatusMoodleDefinition
        {
            Intensity = 2,
            Icon = WeaknessIcon(),
            Name = I18n.Tr("organ.moodle.weakness"),
            Description = I18n.TrFmt("organ.moodle.weakness.desc", percent, seconds),
            Critical = false,
            ChippedOnly = false,
            Important = true,
        };
    }

    /// <summary>
    /// 读复制来的只读状态（客户端也能看到主机结算的器官阶段）；复制尚未到达时返回 null，不显示。
    /// CUCoreLib 只为本机显示的 Body 调用 contributor，所以这里读到的就是状态栏所属玩家的器官。
    /// </summary>
    private static StatusMoodleDefinition? Build(Body body, bool liver, bool load)
    {
        if (body == null || !body.alive) return null;
        var state = OrganFunctionState.Read(body);
        if (state == null) return null;
        return load ? BuildLoad(state, liver) : BuildIntegrity(state, liver);
    }

    /// <summary>负担状态栏：肝脏负担 / 肾脏负担。</summary>
    private static StatusMoodleDefinition? BuildLoad(OrganData state, bool liver)
    {
        float load = liver ? state.LiverLoad : state.KidneyLoad;
        var stage = OrganFunctionState.LoadStageOf(load);
        if (stage == LoadStage.Clear) return null;

        string organ = I18n.Tr(liver ? "organ.liver" : "organ.kidney");
        return new StatusMoodleDefinition
        {
            Intensity = stage switch
            {
                LoadStage.Overdrawn => 3,
                LoadStage.Severe => 2,
                LoadStage.Moderate => 1,
                _ => 0,
            },
            IconSprite = ToUi(liver ? OrganPanelIcons.Liver : OrganPanelIcons.Kidney),
            Name = I18n.TrFmt(LoadKey(stage), organ),
            Description = I18n.TrFmt("organ.moodle.desc",
                liver ? state.LiverIntegrity : state.KidneyIntegrity, load, I18n.Tr(LoadEffectKey(stage))),
            Critical = false,
            ChippedOnly = false,
            // 主组：常驻显示，不受「鼠标靠近状态栏」影响（见类注释）。
            Important = true,
        };
    }

    /// <summary>完好度状态栏：肝脏受损/衰竭、肾脏受损/衰竭。</summary>
    private static StatusMoodleDefinition? BuildIntegrity(OrganData state, bool liver)
    {
        float integrity = liver ? state.LiverIntegrity : state.KidneyIntegrity;
        var stage = OrganFunctionState.StageOf(liver, integrity);
        if (stage == OrganStage.Normal) return null;

        bool failure = stage == OrganStage.Failure;
        string organ = I18n.Tr(liver ? "organ.liver" : "organ.kidney");
        string effectKey = failure
            ? (liver ? "organ.moodle.effect.failure.liver" : "organ.moodle.effect.failure.kidney")
            : (liver ? "organ.moodle.effect.damaged.liver" : "organ.moodle.effect.damaged.kidney");

        // 受损用 damaged 图、衰竭用 shutdown 图；文件缺失时退回正常器官图。
        Sprite? icon = failure
            ? (liver ? OrganPanelIcons.LiverFailure : OrganPanelIcons.KidneyFailure)
            : (liver ? OrganPanelIcons.LiverDamaged : OrganPanelIcons.KidneyDamaged);
        icon ??= liver ? OrganPanelIcons.Liver : OrganPanelIcons.Kidney;

        return new StatusMoodleDefinition
        {
            Intensity = failure ? 3 : 1,
            IconSprite = ToUi(icon),
            Name = I18n.TrFmt(failure ? "organ.moodle.failure" : "organ.moodle.damaged", organ),
            Description = I18n.TrFmt("organ.moodle.desc", integrity,
                liver ? state.LiverLoad : state.KidneyLoad, I18n.Tr(effectKey)),
            // 衰竭图标带原版的红框闪烁（AddMoodle 在 critical 时额外挂 Flash 子对象）。
            Critical = failure,
            ChippedOnly = false,
            Important = true,
        };
    }

    /// <summary>
    /// 术后虚弱用的原版图标：优先「耐力耗尽」（exertion），没有就退到「疲劳」（tired）。
    /// 两个都拿不到时仍返回 exertion，让 CUCoreLib 跳过而不是崩。
    /// </summary>
    private static string WeaknessIcon()
    {
        var icons = MoodleManager.main?.icons;
        if (icons == null) return "exertion";
        if (icons.ContainsKey("exertion")) return "exertion";
        if (icons.ContainsKey("tired")) return "tired";
        return "exertion";
    }

    /// <summary>
    /// 把 16px 器官像素图转成与原版 moodle 图标同样显示宽度的 UI 图标（按源图实例缓存）。
    /// 图标本身由 CUCoreLib 写进 MoodleManager.icons（key = sprite 名 | moodle 名），
    /// 名称只在跨档位时变化，不会像带倒计时的 buff 那样每秒换 key。
    /// </summary>
    private static Sprite? ToUi(Sprite? source)
    {
        if (source == null) return null;
        int id = source.GetInstanceID();
        if (UiSprites.TryGetValue(id, out var cached) && cached != null) return cached;

        float target = ReferenceWidth();
        float ppu = target > 0f ? source.rect.width / target : UiPpu;
        var ui = Sprite.Create(source.texture,
            new Rect(0f, 0f, source.texture.width, source.texture.height),
            new Vector2(0.5f, 0.5f), ppu);
        ui.name = source.name;
        UiSprites[id] = ui;
        return ui;
    }

    /// <summary>原版 moodle 图标的显示宽度（UI 单位）。量不到参考图标时返回 0，由调用方退回 UiPpu。</summary>
    private static float ReferenceWidth()
    {
        var icons = MoodleManager.main?.icons;
        if (icons == null) return 0f;
        foreach (var key in ReferenceIcons)
            if (icons.TryGetValue(key, out var sprite) && sprite != null &&
                sprite.rect.width > 0f && sprite.pixelsPerUnit > 0f)
                return sprite.rect.width / sprite.pixelsPerUnit;
        return 0f;
    }

    private static string LoadKey(LoadStage stage) => stage switch
    {
        LoadStage.Overdrawn => "organ.moodle.overdrawn",
        LoadStage.Severe => "organ.moodle.severe",
        LoadStage.Moderate => "organ.moodle.moderate",
        _ => "organ.moodle.mild"
    };

    private static string LoadEffectKey(LoadStage stage) => stage switch
    {
        LoadStage.Overdrawn => "organ.moodle.effect.overdrawn",
        LoadStage.Severe => "organ.moodle.effect.severe",
        LoadStage.Moderate => "organ.moodle.effect.moderate",
        _ => "organ.moodle.effect.mild"
    };
}
