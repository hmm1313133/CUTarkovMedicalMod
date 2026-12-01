using System;
using System.Collections.Generic;
using CUTarkovMedicalMod.Core;
using CUTarkovMedicalMod.Core.Effects;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Runtime.Presentation;

/// <summary>
/// buff 图标用固定的 key 注册进 MoodleManager.icons。
///
/// 原因：CUCoreLib 对带 IconSprite 的状态 moodle 用「sprite 名 | moodle 名称」生成图标 key，
/// 名称里带倒计时 (m:ss)，每秒都变；原版 MoodleManager 以「图标 key + 强度」判断是不是新 moodle，
/// 不认识的就播放一次放大落下的出现动画，于是 buff 每秒闪一次（v0.6 实机反馈）。
/// 这里每个效果一个固定 key，moodle 定义只给 Icon、不给 IconSprite。
/// </summary>
internal static class MoodleIcons
{
    /// <summary>与原版 moodle 图标一致的 UI PPU（CUCoreLib NormalizeIconSprite 用的同一个值）。</summary>
    private const float UiPpu = 33.33f;

    private static readonly Dictionary<int, Sprite> UiSprites = new();

    public static string KeyFor(EffectSpec spec) => "cutarkovmedical.buff." + spec.Id;

    /// <summary>MoodleManager 每次重建 moodle 之前补齐图标（Awake 会新建 icons 字典）。</summary>
    public static void EnsureAll(MoodleManager manager)
    {
        if (manager == null || manager.icons == null) return;
        foreach (var spec in EffectCatalog.All)
        {
            if (spec.Hidden) continue;
            var key = KeyFor(spec);
            if (manager.icons.ContainsKey(key)) continue;
            if (!MedicalItems.TryGet(spec.ItemId, out var item)) continue;
            var world = MedicalAssets.GetIcon(item.IconFile);
            if (world != null) manager.icons[key] = ToUi(world);
        }
    }

    private static Sprite ToUi(Sprite world)
    {
        int id = world.GetInstanceID();
        if (UiSprites.TryGetValue(id, out var cached) && cached != null) return cached;
        var rect = world.rect;
        var ui = Sprite.Create(world.texture, rect, world.pivot / rect.size, UiPpu, 0u, SpriteMeshType.FullRect, world.border);
        ui.name = world.name + "-moodle";
        UiSprites[id] = ui;
        return ui;
    }
}

[HarmonyPatch(typeof(MoodleManager), nameof(MoodleManager.UpdateMoodles))]
internal static class MoodleIconsPatch
{
    private static void Prefix(MoodleManager __instance)
    {
        try { MoodleIcons.EnsureAll(__instance); }
        catch (Exception ex) { Plugin.Log.LogDebug($"[MoodleIcons] ensure failed: {ex.Message}"); }
    }
}

/// <summary>本机玩家能不能看到 buff 的真实信息（v0.4 StimBuffIndicator 的识别与层级判定）。</summary>
internal static class BuffVisibility
{
    /// <summary>智力是否达到物品的识别要求（原版 Recognition.recognizable，读本机玩家的智力）。</summary>
    public static bool Recognizable(string itemId)
    {
        try
        {
            if (PlayerCamera.main == null || PlayerCamera.main.body == null) return true;
            return !Item.GlobalItems.TryGetValue(itemId, out var info) || info?.rec == null || info.rec.recognizable;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogDebug($"[BuffVisibility] recognition check for '{itemId}' failed: {ex.Message}");
            return true;
        }
    }

    /// <summary>当前层有太阳耀斑（IonizedModifier）或无芯片（UnchippedModifier）时只显示名称。</summary>
    public static bool EffectsHidden()
    {
        try
        {
            var modifiers = LayerModifier.availableModifiers;
            if (modifiers == null) return false;
            foreach (var mod in modifiers)
                if (mod != null && mod.active && (mod is IonizedModifier || mod is UnchippedModifier)) return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogDebug($"[BuffVisibility] layer modifier check failed: {ex.Message}");
        }
        return false;
    }
}
