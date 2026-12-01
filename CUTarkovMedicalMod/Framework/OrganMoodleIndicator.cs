using System;
using System.Collections;
using System.Reflection;
using CUTarkovMedicalMod.Core.Effects;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 状态栏（moodle 图标）提示肝肾所处阶段。
/// 负担与完好度分成两组图标显示：肝负担、肾负担、肝完好度、肾完好度。
/// 挂在 MoodleManager.UpdateMoodles 的 Postfix：该方法每 0.5 秒清空并重建全部 moodle，
/// 在它之后追加即可稳定跟随阶段变化。
/// </summary>
[HarmonyPatch(typeof(MoodleManager), "UpdateMoodles")]
internal static class OrganMoodlePatch
{
    private static void Postfix(MoodleManager __instance)
    {
        try { OrganMoodleIndicator.Add(__instance); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[OrganMoodle] {ex.Message}"); }
    }
}

internal static class OrganMoodleIndicator
{
    private const string LiverLoadIcon = "organ_liver_load";
    private const string KidneyLoadIcon = "organ_kidney_load";
    private const string LiverIntegrityIcon = "organ_liver_integrity";
    private const string KidneyIntegrityIcon = "organ_kidney_integrity";
    private const string LiverDamagedIcon = "organ_liver_damaged";
    private const string KidneyDamagedIcon = "organ_kidney_damaged";
    private const string LiverFailureIcon = "organ_liver_failure";
    private const string KidneyFailureIcon = "organ_kidney_failure";

    private static readonly FieldInfo? IconsField = typeof(MoodleManager).GetField(
        "icons", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

    internal static void Add(MoodleManager manager)
    {
        if (manager == null || IconsField == null) return;

        Body? body = null;
        try { body = PlayerCamera.main != null ? PlayerCamera.main.body : null; } catch (System.Exception ex) { Plugin.Log.LogWarning($"[Medical] ignored: {ex.Message}"); }
        if (body == null || !body.alive) return;

        // v0.6：读复制来的只读状态（客户端也能看到主机结算的器官阶段）；复制尚未到达时不显示。
        var state = OrganFunctionState.Read(body);
        if (state == null) return;

        if (IconsField.GetValue(manager) is not IDictionary icons) return;
        EnsureIcons(icons);

        AddLoad(manager, state, true);
        AddLoad(manager, state, false);
        AddIntegrity(manager, state, true);
        AddIntegrity(manager, state, false);
    }

    /// <summary>把插件自带的肝/肾像素图注入 MoodleManager.icons，并缩放到与原版图标一致。</summary>
    private static void EnsureIcons(IDictionary icons)
    {
        if (icons.Contains(LiverLoadIcon) && icons.Contains(KidneyLoadIcon) &&
            icons.Contains(LiverIntegrityIcon) && icons.Contains(KidneyIntegrityIcon) &&
            icons.Contains(LiverDamagedIcon) && icons.Contains(KidneyDamagedIcon) &&
            icons.Contains(LiverFailureIcon) && icons.Contains(KidneyFailureIcon)) return;

        var liver = OrganPanelIcons.Liver;
        var kidney = OrganPanelIcons.Kidney;
        if (liver == null || kidney == null) return;

        // 参考原版图标的显示尺寸（rect / pixelsPerUnit），让 16px 器官图与状态栏图标大小一致。
        Sprite? reference = icons.Contains("trauma") ? icons["trauma"] as Sprite : null;
        if (reference == null && icons.Contains("hunger")) reference = icons["hunger"] as Sprite;
        float ppu = liver.pixelsPerUnit;
        if (reference != null && reference.rect.width > 0f && reference.pixelsPerUnit > 0f)
        {
            float targetWidth = reference.rect.width / reference.pixelsPerUnit;
            if (targetWidth > 0f) ppu = liver.rect.width / targetWidth;
        }

        icons[LiverLoadIcon] = Scale(liver, ppu);
        icons[LiverIntegrityIcon] = Scale(liver, ppu);
        icons[KidneyLoadIcon] = Scale(kidney, ppu);
        icons[KidneyIntegrityIcon] = Scale(kidney, ppu);
        // 受损用 damaged 图、衰竭用 shutdown 图；文件缺失时退回正常器官图。
        icons[LiverDamagedIcon] = Scale(OrganPanelIcons.LiverDamaged ?? liver, ppu);
        icons[KidneyDamagedIcon] = Scale(OrganPanelIcons.KidneyDamaged ?? kidney, ppu);
        icons[LiverFailureIcon] = Scale(OrganPanelIcons.LiverFailure ?? liver, ppu);
        icons[KidneyFailureIcon] = Scale(OrganPanelIcons.KidneyFailure ?? kidney, ppu);
    }

    private static Sprite Scale(Sprite source, float ppu)
        => Sprite.Create(source.texture, new Rect(0f, 0f, source.texture.width, source.texture.height),
            new Vector2(0.5f, 0.5f), ppu);

    /// <summary>负担状态栏：肝脏负担 / 肾脏负担。</summary>
    private static void AddLoad(MoodleManager manager, OrganData state, bool liver)
    {
        float load = liver ? state.LiverLoad : state.KidneyLoad;
        var stage = OrganFunctionState.LoadStageOf(load);
        if (stage == LoadStage.Clear) return;

        string organ = I18n.Tr(liver ? "organ.liver" : "organ.kidney");
        string name = I18n.TrFmt(LoadKey(stage), organ);
        string desc = I18n.TrFmt("organ.moodle.desc",
            liver ? state.LiverIntegrity : state.KidneyIntegrity, load, I18n.Tr(LoadEffectKey(stage)));

        int intensity = stage switch
        {
            LoadStage.Overdrawn => 3,
            LoadStage.Severe => 2,
            LoadStage.Moderate => 1,
            _ => 0
        };
        manager.AddMoodle(intensity, liver ? LiverLoadIcon : KidneyLoadIcon, name, desc);
    }

    /// <summary>完好度状态栏：肝脏受损/衰竭、肾脏受损/衰竭。</summary>
    private static void AddIntegrity(MoodleManager manager, OrganData state, bool liver)
    {
        float integrity = liver ? state.LiverIntegrity : state.KidneyIntegrity;
        var stage = OrganFunctionState.StageOf(liver, integrity);
        if (stage == OrganStage.Normal) return;

        bool failure = stage == OrganStage.Failure;
        string organ = I18n.Tr(liver ? "organ.liver" : "organ.kidney");
        string name = I18n.TrFmt(failure ? "organ.moodle.failure" : "organ.moodle.damaged", organ);
        string effectKey = failure
            ? (liver ? "organ.moodle.effect.failure.liver" : "organ.moodle.effect.failure.kidney")
            : (liver ? "organ.moodle.effect.damaged.liver" : "organ.moodle.effect.damaged.kidney");
        string desc = I18n.TrFmt("organ.moodle.desc", integrity,
            liver ? state.LiverLoad : state.KidneyLoad, I18n.Tr(effectKey));

        string icon = stage switch
        {
            OrganStage.Failure => liver ? LiverFailureIcon : KidneyFailureIcon,
            OrganStage.Damaged => liver ? LiverDamagedIcon : KidneyDamagedIcon,
            _ => liver ? LiverIntegrityIcon : KidneyIntegrityIcon
        };
        manager.AddMoodle(failure ? 3 : 1, icon, name, desc, failure);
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
