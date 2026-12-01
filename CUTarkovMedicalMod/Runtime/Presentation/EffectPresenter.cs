using System;
using System.Collections.Generic;
using System.Text;
using CUCoreLib.Data;
using CUCoreLib.Helpers;
using CUCoreLib.Registries;
using CUTarkovMedicalMod.Core;
using CUTarkovMedicalMod.Core.Effects;
using CUTarkovMedicalMod.Framework;
using CUTarkovMedicalMod.Runtime.Replication;
using CUTarkovMedicalMod.Runtime.Simulation;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Runtime.Presentation;

/// <summary>
/// 每台机器只渲染本机 Body 的效果：右下角 buff（moodle）、管视、颤抖、「兴奋」状态栏。
/// 数据只来自 <see cref="MedicalBodyState"/>（主机/单机为本地状态，客户端为主机复制来的状态），
/// 因此不会出现别人的 buff 显示在自己屏幕上。
/// </summary>
internal static class EffectPresenter
{
    private static readonly StringBuilder Desc = new();
    private static bool _registered;
    private static bool _tunnelOwned;

    /// <summary>叠加型效果同时显示的最大实例数（每个实例一个 moodle 槽位）。</summary>
    internal const int StackingSlots = 8;

    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        foreach (var spec in EffectCatalog.All)
        {
            if (spec.Hidden) continue;
            var captured = spec;
            if (!spec.Stacking)
            {
                MoodleRegistry.RegisterBody<MedicalBodyState>((body, state) =>
                    state != null && state.Effects.TryGetValue(captured.Id, out var inst) ? BuildMoodle(inst, state) : null);
                continue;
            }
            for (int slot = 0; slot < StackingSlots; slot++)
            {
                var capturedSlot = slot;
                MoodleRegistry.RegisterBody<MedicalBodyState>((body, state) =>
                {
                    var inst = NthInstance(state, captured.Id, capturedSlot);
                    return inst != null ? BuildMoodle(inst, state) : null;
                });
            }
        }
    }

    /// <summary>叠加型效果的第 n 个实例（按实例 key 排序，顺序稳定）。</summary>
    private static EffectInstance? NthInstance(MedicalBodyState? state, string id, int n)
    {
        if (state == null || state.Effects.Count == 0) return null;
        var prefix = id + "#";
        var keys = new List<string>();
        foreach (var k in state.Effects.Keys)
            if (k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) keys.Add(k);
        if (n >= keys.Count) return null;
        keys.Sort(StringComparer.Ordinal);
        return state.Effects[keys[n]];
    }

    private static Body? LocalBody => PlayerCamera.main != null ? PlayerCamera.main.body : null;

    private static StatusMoodleDefinition? BuildMoodle(EffectInstance inst, MedicalBodyState state)
    {
        if (!EffectCatalog.TryResolve(inst, out var spec)) return null;
        try
        {
            if (inst.Completed && inst.Notes.Count == 0) return null;

            var display = EffectTimeline.DisplayFor(spec, inst.Phase, inst.Elapsed, inst.InjectionCount);
            var remaining = EffectTimeline.CountdownRemaining(spec, inst.Phase, inst.Elapsed);
            if (remaining <= 0f && inst.Notes.Count == 0) return null;
            var countdown = EffectTimeline.FormatCountdown(remaining);

            // 固定图标 key（见 MoodleIcons），不给 IconSprite，否则 key 随倒计时变化、moodle 每秒重播出现动画。
            var moodle = new StatusMoodleDefinition
            {
                Intensity = 1,
                Icon = MoodleIcons.KeyFor(spec),
                Critical = false,
                ChippedOnly = false,
                Important = true,
            };

            switch (BuffDisplayRules.Choose(BuffVisibility.Recognizable(spec.ItemId), BuffVisibility.EffectsHidden()))
            {
                case BuffDisplay.Unrecognized:
                    moodle.Name = $"{I18n.Tr("fw.unrecognized_name")} ({countdown})";
                    moodle.Description = I18n.Tr("fw.unrecognized_desc");
                    return moodle;
                case BuffDisplay.NameOnly:
                    moodle.Name = $"{I18n.Tr(display.NameKey)} ({countdown})";
                    moodle.Description = "";
                    return moodle;
            }

            Desc.Clear();
            foreach (var k in display.PositiveKeys)
                Desc.Append("<color=#4fc3f7>+ ").Append(Line(display, k)).Append("</color>\n");
            foreach (var k in display.NegativeKeys)
                Desc.Append("<color=#ff6666>- ").Append(Line(display, k)).Append("</color>\n");
            foreach (var n in inst.Notes)
            {
                var text = n.Args.Length > 0 ? I18n.TrFmt(n.Key, n.Args) : I18n.Tr(n.Key);
                Desc.Append("<color=#aaaaaa>").Append(I18n.Tr("fw.onetime_prefix"))
                    .Append(n.Negative ? I18n.Tr("fw.onetime_warn") : "").Append(' ').Append(text).Append("</color>\n");
            }
            if (Desc.Length > 0) Desc.Length -= 1;

            moodle.Name = $"{I18n.Tr(display.NameKey)} ({countdown})";
            moodle.Description = Desc.Length > 0 ? Desc.ToString() : I18n.TrFmt("fw.buff_default", Mathf.CeilToInt(remaining));
            return moodle;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogDebug($"[EffectPresenter] moodle '{spec.Id}' failed: {ex.Message}");
            return null;
        }
    }

    private static string Line(DisplayVariant display, string key) =>
        display.Args.TryGetValue(key, out var args) && args.Length > 0 ? I18n.TrFmt(key, args) : I18n.Tr(key);

    /// <summary>每帧：管视与颤抖（本机屏幕效果）。</summary>
    public static void Tick()
    {
        var body = LocalBody;
        var state = body != null ? StateReplicator.StateFor(body) : null;

        bool tunnel = false;
        float tunnelMin = 1f, tunnelMax = 1f, tremor = 0f, tremorOverride = 0f, hearing = 0f;
        if (state != null)
        {
            foreach (var inst in state.Effects.Values)
            {
                if (inst.Completed || !EffectCatalog.TryResolve(inst, out var spec)) continue;
                foreach (var op in EffectTimeline.ActiveOps(spec, inst.Phase, inst.Elapsed, inst.InjectionCount))
                {
                    switch (op.Value.Kind)
                    {
                        case OpKind.TunnelVision:
                            tunnel = true;
                            tunnelMin = Mathf.Min(tunnelMin, op.Value.A);
                            tunnelMax = Mathf.Min(tunnelMax, op.Value.B);
                            break;
                        case OpKind.Tremor:
                            tremor = Mathf.Max(tremor, op.Value.A);
                            break;
                        case OpKind.TremorOverride:
                            tremorOverride = Mathf.Max(tremorOverride, op.Value.A);
                            break;
                        case OpKind.HearingBoost:
                            hearing = Mathf.Max(hearing, op.Value.A);
                            break;
                    }
                }
            }
        }

        if (body != null)
        {
            if (tremorOverride > 0f)
            {
                FieldWrites.SetTremor(body, tremorOverride);
                _tremorOverrideOwned = true;
            }
            else if (_tremorOverrideOwned)
            {
                // v0.5：覆盖型颤抖结束时把 miscShakeIntensity 清零。
                FieldWrites.SetTremor(body, 0f);
                _tremorOverrideOwned = false;
            }
            if (tremor > 0f) FieldWrites.MaintainTremor(body, tremor);
        }
        HearingBoostDb = hearing;
        ApplyTunnel(body, tunnel, tunnelMin, tunnelMax);
    }

    /// <summary>当前本机听觉增强（dB），由 <see cref="EffectHearingPatch"/> 在原版写入混音器之后叠加。</summary>
    public static float HearingBoostDb { get; private set; }

    private static bool _tremorOverrideOwned;

    /// <summary>
    /// 只在本层确实开启过管视时才负责关闭，避免和尚未迁移的旧效果（它们直接控制同一个遮罩）互相覆盖。
    /// </summary>
    private static void ApplyTunnel(Body? body, bool active, float min, float max)
    {
        if (active)
        {
            SkillEffectHelper.SetTunnelVision(body, min, max);
            _tunnelOwned = true;
        }
        else if (_tunnelOwned)
        {
            SkillEffectHelper.ClearTunnelVision(body);
            _tunnelOwned = false;
        }
    }

    /// <summary>
    /// HandlePeriodicChecks 之后：效果存在期间显示「兴奋」状态栏。原版每 0.5 秒会重置这个标记。
    /// 主机对所有 Body 设置（随 HealthSync 下发）；客户端只需为本机 Body 设置，避免本地重置造成闪烁。
    /// </summary>
    public static void ApplyStimulatedFlag(Body body)
    {
        if (MedicalExecution.IsRunning && !MedicalExecution.IsAuthority && body != LocalBody) return;
        var state = StateReplicator.StateFor(body);
        if (state == null || state.Effects.Count == 0) return;
        foreach (var inst in state.Effects.Values)
        {
            if (inst.Completed || !EffectCatalog.TryResolve(inst, out var spec) || !spec.Stimulated) continue;
            FieldWrites.SetHardStimulants(body);
            return;
        }
    }
}

[HarmonyPatch(typeof(Body), nameof(Body.HandlePeriodicChecks))]
internal static class EffectStimulatedFlagPatch
{
    private static void Postfix(Body __instance)
    {
        if (__instance == null) return;
        try
        {
            // 读档后状态由 CUCoreLib 恢复，但推进组件不会随存档恢复：主机在这里补挂。
            if (MedicalExecution.IsAuthority && __instance.GetStatus<MedicalBodyState>().Effects.Count > 0 &&
                __instance.GetComponent<EffectRunner>() == null)
                EffectRunner.Ensure(__instance);

            EffectPresenter.ApplyStimulatedFlag(__instance);
        }
        catch (Exception ex) { Plugin.Log.LogDebug($"[EffectPresenter] periodic hook failed: {ex.Message}"); }
    }
}

/// <summary>新游戏 / 场景加载时刷新管视后处理（v0.5 挂在 StimBuffIndicator 的同一个补丁里）。</summary>
[HarmonyPatch(typeof(MoodleManager), nameof(MoodleManager.Awake))]
internal static class EffectTunnelRefreshPatch
{
    private static void Postfix()
    {
        if (TunnelVisionOverlay.Instance != null) TunnelVisionOverlay.Instance.RefreshVolume();
    }
}
