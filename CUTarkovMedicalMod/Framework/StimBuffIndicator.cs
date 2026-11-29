using System;
using System.Collections.Generic;
using System.Text;
using CUTarkovMedicalMod.Core;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 针剂 buff 指示器（v0.5 重构）。
/// 状态仍由本类维护（悬停描述 / 一次性提示 / 倒计时），但**显示**改为
/// CUCoreLib 官方 <see cref="MedicalMoodles"/>（MoodleRegistry）：
/// 不再反射 MoodleManager.icons / backgroundIcons / moodles / img2 / AddMoodle，
/// 不再靠唯一 intensity 或 GetChild(最后一个) 去重，图标由单一物品表派生。
/// </summary>
public static class StimBuffIndicator
{
    private static readonly Dictionary<string, BuffEntry> LocalBuffs = new();
    private static readonly Dictionary<Body, Dictionary<string, BuffEntry>> BodyBuffs = new();
    private static readonly StringBuilder _descBuilder = new();

    private static Dictionary<string, BuffEntry> _activeBuffs
    {
        get
        {
            var body = MedicalAuthorityService.ContextBody;
            if (body == null || body == PlayerCamera.main?.body) return LocalBuffs;
            if (!BodyBuffs.TryGetValue(body, out var buffs)) BodyBuffs[body] = buffs = new();
            return buffs;
        }
    }

    public static void ShowBuff(
        string key, string displayName, Sprite? icon,
        float remainingSeconds, float totalSeconds, Color tintColor,
        IReadOnlyList<string>? positiveDescs = null,
        IReadOnlyList<string>? negativeDescs = null)
    {
        if (!_activeBuffs.TryGetValue(key, out var entry))
        {
            entry = new BuffEntry { Key = key };
            _activeBuffs[key] = entry;
        }
        entry.DisplayName = displayName;
        if (icon != null) entry.Icon = icon;
        entry.TintColor = tintColor;
        entry.IsOneTimeOnly = false;
        entry.Remaining = remainingSeconds;
        entry.Total = totalSeconds;
        entry.IsActive = true;
        entry.PositiveEffects = positiveDescs ?? entry.PositiveEffects;
        entry.NegativeEffects = negativeDescs ?? entry.NegativeEffects;
    }

    public static void HideBuff(string key) => _activeBuffs.Remove(key);

    public static void ShowOneTimeEffect(string key, string effect, bool isNegative = false)
    {
        if (!_activeBuffs.TryGetValue(key, out var entry))
        {
            entry = new BuffEntry
            {
                Key = key, DisplayName = key, IsActive = true,
                Remaining = 10f, Total = 10f, IsOneTimeOnly = true,
            };
            _activeBuffs[key] = entry;
        }
        entry.OneTimeEffects.Add(new OneTimeEffectEntry
        {
            Text = $"{I18n.Tr("fw.onetime_prefix")}{(isNegative ? I18n.Tr("fw.onetime_warn") : "")} {effect}",
            IsNegative = isNegative,
            ExpireTime = Time.time + 10f,
        });
    }

    public static bool HasActiveBuff(string key) =>
        _activeBuffs.TryGetValue(key, out var e) && e.IsActive && e.Remaining > 0f;

    public static void ClearAllBuffs()
    {
        LocalBuffs.Clear();
        BodyBuffs.Clear();
    }

    /// <summary>兼容旧调用：图标不再需要注入，保留空实现。</summary>
    public static void EnsureRemoteIconAlias(string key, string sourceKey) { }

    public static void EnsureIconsInjected() { }

    internal static void PruneViews()
    {
        var dead = new List<Body>();
        foreach (var b in BodyBuffs.Keys) if (b == null) dead.Add(b!);
        foreach (var b in dead) BodyBuffs.Remove(b);
    }

    internal static Newtonsoft.Json.Linq.JArray CaptureView(Body body) => new();
    internal static void ApplyView(Newtonsoft.Json.Linq.JArray payload) { }

    /// <summary>
    /// 由 MoodleManager.UpdateMoodles 的 Postfix 调用：把活跃 buff 交给官方
    /// MoodleRegistry.AddMoodle（key 去重 + holdSeconds 自动过期）。
    /// </summary>
    public static void AddBuffs()
    {
        try
        {
            // 只渲染本地玩家的 buff。远程 body 的桶永远不进 UI，
            // 否则联机下主机会把客机的针剂 buff 显示在自己右下角。
            foreach (var buff in EntriesFor(PlayerCamera.main?.body))
            {
                if (!buff.IsActive || buff.Remaining <= 0f) continue;
                buff.OneTimeEffects.RemoveAll(ot => Time.time >= ot.ExpireTime);

                var mins = Mathf.Max(0, Mathf.FloorToInt(buff.Remaining / 60f));
                var secs = Mathf.Max(0, Mathf.FloorToInt(buff.Remaining % 60f));
                var name = $"{buff.DisplayName} ({mins}:{secs:D2})";

                _descBuilder.Clear();
                foreach (var e in buff.PositiveEffects)
                    _descBuilder.Append("<color=#4fc3f7>+ ").Append(e).Append("</color>\n");
                foreach (var e in buff.NegativeEffects)
                    _descBuilder.Append("<color=#ff6666>- ").Append(e).Append("</color>\n");
                foreach (var ot in buff.OneTimeEffects)
                    _descBuilder.Append("<color=#aaaaaa>").Append(ot.Text).Append("</color>\n");
                var desc = _descBuilder.Length > 0
                    ? _descBuilder.ToString(0, _descBuilder.Length - 1)
                    : I18n.TrFmt("fw.buff_default", Mathf.CeilToInt(buff.Remaining));

                var icon = buff.Icon ?? ResolveIcon(buff.Key);
                if (icon != null)
                    MedicalMoodles.Show(buff.Key, name, desc, icon, holdSeconds: 1.5f);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[StimBuff] AddBuffs failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 本地玩家可见的条目 = 无上下文写入的 LocalBuffs（单机 / 纯 UI 提示）
    /// + 按 body 分桶里属于本地 Body 的那一份。同名 key 去重，避免重复 AddMoodle。
    /// </summary>
    private static IEnumerable<BuffEntry> EntriesFor(Body? localBody)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var buff in LocalBuffs.Values)
            if (seen.Add(buff.Key)) yield return buff;
        if (localBody != null && BodyBuffs.TryGetValue(localBody, out var perBody))
            foreach (var buff in perBody.Values)
                if (seen.Add(buff.Key)) yield return buff;
    }

    private static Sprite? ResolveIcon(string key)
    {
        if (MedicalItems.TryGet(key, out var spec))
            return MedicalAssets.GetIcon(spec.IconFile);
        var trimmed = key.StartsWith("stim_", StringComparison.OrdinalIgnoreCase)
            ? key.Substring(5) : key;
        if (MedicalItems.TryGet(trimmed, out spec))
            return MedicalAssets.GetIcon(spec.IconFile);
        foreach (var s in MedicalItems.All)
            if (!string.IsNullOrEmpty(s.IconFile) &&
                trimmed.StartsWith(s.Id, StringComparison.OrdinalIgnoreCase))
                return MedicalAssets.GetIcon(s.IconFile);
        return null;
    }

    internal sealed class BuffEntry
    {
        public string Key = "";
        public string DisplayName = "";
        public Sprite? Icon;
        public Color TintColor = Color.white;
        public float Remaining;
        public float Total;
        public bool IsActive;
        public bool IsOneTimeOnly;
        public IReadOnlyList<string> PositiveEffects = Array.Empty<string>();
        public IReadOnlyList<string> NegativeEffects = Array.Empty<string>();
        public List<OneTimeEffectEntry> OneTimeEffects = new();
    }

    internal sealed class OneTimeEffectEntry
    {
        public string Text = "";
        public bool IsNegative;
        public float ExpireTime;
    }
}

/// <summary>在原生 moodle 之后追加针剂 buff（官方 MoodleRegistry 负责真实渲染）。</summary>
[HarmonyPatch(typeof(MoodleManager), nameof(MoodleManager.UpdateMoodles))]
public static class StimBuffPatch_UpdateMoodles
{
    [HarmonyPostfix]
    public static void Postfix() => StimBuffIndicator.AddBuffs();
}

/// <summary>新游戏/场景加载时清除旧 buff 状态并刷新管视后处理。</summary>
[HarmonyPatch(typeof(MoodleManager), nameof(MoodleManager.Awake))]
public static class StimBuffPatch_MoodleManagerAwake
{
    [HarmonyPostfix]
    public static void Postfix()
    {
        StimBuffIndicator.ClearAllBuffs();
        if (TunnelVisionOverlay.Instance != null)
            TunnelVisionOverlay.Instance.RefreshVolume();
    }
}
