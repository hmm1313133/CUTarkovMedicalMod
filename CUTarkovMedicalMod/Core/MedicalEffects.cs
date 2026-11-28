using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CUCoreLib.Helpers;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CUTarkovMedicalMod.Core;

/// <summary>
/// 效果控制器注册表与统一激活门面。控制器类型由 [MedicalEffect] 特性发现，
/// 不再维护 Eff.Ctrl / MedicalEffectStateSchema.Fields 等手写表。
/// </summary>
public static class MedicalEffects
{
    private static readonly Dictionary<string, Type> _controllers =
        new(StringComparer.OrdinalIgnoreCase);

    static MedicalEffects()
    {
        foreach (var t in SafeTypes(typeof(MedicalEffects).Assembly))
        {
            var attr = t.GetCustomAttribute<MedicalEffectAttribute>();
            if (attr == null) continue;
            if (!typeof(MonoBehaviour).IsAssignableFrom(t) ||
                !typeof(IMedicalEffectController).IsAssignableFrom(t))
            {
                Plugin.Log.LogWarning($"[MedicalEffects] '{t.FullName}' is tagged [MedicalEffect] but is not an IMedicalEffectController MonoBehaviour.");
                continue;
            }
            _controllers[attr.Id] = t;
        }
    }

    public static IReadOnlyDictionary<string, Type> ControllerTypes => _controllers;
    public static IEnumerable<string> EffectIds => _controllers.Keys;

    public static Type? Find(string effectId) =>
        _controllers.TryGetValue(effectId ?? "", out var t) ? t : null;

    private static IEnumerable<Type> SafeTypes(Assembly asm)
    {
        Type[] types;
        try { types = asm.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray()!; }
        return types.Where(t => t != null);
    }

    /// <summary>在目标 Body 上激活（或刷新）一个效果，并确保运行时泵存在。</summary>
    public static bool Activate(Body body, string effectId)
    {
        if (body == null || string.IsNullOrEmpty(effectId)) return false;
        var type = Find(effectId);
        if (type == null)
        {
            Plugin.Log.LogWarning($"[MedicalEffects] unknown effect id '{effectId}'.");
            return false;
        }
        try
        {
            var existing = EnumerateControllers(body).FirstOrDefault(c => c.EffectId == effectId);
            if (existing is MonoBehaviour mb)
            {
                mb.enabled = true;
                existing.ActivateOrRefresh();
            }
            else
            {
                var created = body.gameObject.AddComponent(type) as MonoBehaviour;
                if (created == null) return false;
                created.enabled = true;
                (created as IMedicalEffectController)?.ActivateOrRefresh();
            }
            EnsureBridge(body);
            var status = body.GetStatus<MedicalEffectStatus>();
            CaptureInto(body, status);
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogError($"[MedicalEffects] Activate('{effectId}') failed: {ex}");
            return false;
        }
    }

    public static bool IsActive(Body body, string effectId) =>
        body != null && EnumerateControllers(body).Any(c => c.EffectId == effectId);

    public static float Remaining(Body body, string effectId)
    {
        var c = EnumerateControllers(body).FirstOrDefault(x => x.EffectId == effectId);
        return c == null ? 0f : 1f; // 具体剩余时间由控制器自行维护（状态内已序列化）
    }

    public static IEnumerable<IMedicalEffectController> EnumerateControllers(Body body)
    {
        if (body == null) yield break;
        foreach (var mb in body.gameObject.GetComponents<MonoBehaviour>())
            if (mb is IMedicalEffectController c) yield return c;
        if (body.limbs == null) yield break;
        foreach (var limb in body.limbs)
        {
            if (limb == null) continue;
            foreach (var mb in limb.gameObject.GetComponents<MonoBehaviour>())
                if (mb is IMedicalEffectController c) yield return c;
        }
    }

    /// <summary>把当前所有控制器状态写入 BodyStatus（主机/单机每 1s 调用一次）。</summary>
    public static void CaptureInto(Body body, MedicalEffectStatus status)
    {
        if (body == null || status == null) return;
        var next = new Dictionary<string, JObject>(StringComparer.Ordinal);
        foreach (var mb in body.gameObject.GetComponents<MonoBehaviour>())
            if (mb is IMedicalEffectController c) Add(next, -1, c, body);
        if (body.limbs != null)
            for (var i = 0; i < body.limbs.Length; i++)
            {
                var limb = body.limbs[i];
                if (limb == null) continue;
                foreach (var mb in limb.gameObject.GetComponents<MonoBehaviour>())
                    if (mb is IMedicalEffectController c) Add(next, i, c, body);
            }
        var signature = string.Join("|", next.OrderBy(k => k.Key)
            .Select(k => k.Key + "=" + k.Value.ToString(Newtonsoft.Json.Formatting.None)));
        if (signature == status.Signature && status.Revision != 0) return;
        status.Signature = signature;
        status.Controllers = next;
        status.Revision++;
    }

    private static void Add(Dictionary<string, JObject> target, int slot,
        IMedicalEffectController c, Body body)
    {
        if (c is not MonoBehaviour mb || !mb.enabled) return;
        target[$"{slot}:{c.EffectId}"] = new JObject
        {
            ["effect"] = c.EffectId,
            ["slot"] = slot,
            ["state"] = c.CaptureState(),
        };
    }

    /// <summary>由 BodyStatus 快照重建控制器（客户端收到主机快照时调用）。</summary>
    public static void RestoreFrom(Body body, MedicalEffectStatus status)
    {
        if (body == null || status == null) return;
        foreach (var mb in body.gameObject.GetComponents<MonoBehaviour>())
            if (mb is IMedicalEffectController) { mb.enabled = false; UnityEngine.Object.Destroy(mb); }
        if (body.limbs != null)
            foreach (var limb in body.limbs)
            {
                if (limb == null) continue;
                foreach (var mb in limb.gameObject.GetComponents<MonoBehaviour>())
                    if (mb is IMedicalEffectController) { mb.enabled = false; UnityEngine.Object.Destroy(mb); }
            }

        foreach (var kv in status.Controllers)
        {
            try
            {
                var effect = kv.Value.Value<string>("effect");
                var slot = kv.Value.Value<int>("slot");
                var state = kv.Value["state"] as JObject ?? new JObject();
                var type = Find(effect ?? "");
                if (type == null) continue;
                GameObject host = body.gameObject;
                if (slot >= 0 && body.limbs != null && slot < body.limbs.Length && body.limbs[slot] != null)
                    host = body.limbs[slot]!.gameObject;
                var mb = host.AddComponent(type) as MonoBehaviour;
                if (mb is not IMedicalEffectController c) continue;
                mb.enabled = false;
                c.RestoreState(state);
                // Unity 对象引用不进序列化（MedicalStateSerializer 会跳过），
                // 恢复时由宿主 GameObject 重新注入这些运行时引用。
                RestoreRuntimeReferences(mb, type, body, host, slot);
                mb.enabled = true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[MedicalEffects] restore '{kv.Key}' failed: {ex.Message}");
            }
        }
        EnsureBridge(body);
    }

    private static void RestoreRuntimeReferences(MonoBehaviour mb, Type type, Body body,
        GameObject host, int slot)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        void Set(string name, object? value)
        {
            if (value == null) return;
            var f = type.GetField(name, flags) ?? FindFieldInBase(type, name, flags);
            if (f != null && f.FieldType.IsInstanceOfType(value)) f.SetValue(mb, value);
        }
        Set("_body", body);
        if (slot >= 0 && body.limbs != null && slot < body.limbs.Length)
            Set("_limb", body.limbs[slot]);
        var activeField = type.GetField("_active", flags) ?? FindFieldInBase(type, "_active", flags);
        if (activeField != null && activeField.FieldType == typeof(bool)) activeField.SetValue(mb, true);
    }

    private static FieldInfo? FindFieldInBase(Type type, string name, BindingFlags flags)
    {
        for (var t = type.BaseType; t != null && t != typeof(MonoBehaviour); t = t.BaseType)
        {
            var f = t.GetField(name, flags | BindingFlags.DeclaredOnly);
            if (f != null) return f;
        }
        return null;
    }

    public static void EnsureBridge(Body body)
    {
        if (body == null) return;
        if (body.gameObject.GetComponent<MedicalEffectBridge>() == null)
            body.gameObject.AddComponent<MedicalEffectBridge>();
    }

    public static void SelfCheck()
    {
        var missing = MedicalItems.All
            .Where(s => s.EffectId != null && Find(s.EffectId) == null)
            .Select(s => s.EffectId!)
            .Distinct()
            .ToList();
        if (missing.Count > 0)
            Plugin.Log.LogWarning($"[MedicalEffects] effects without controller: {string.Join(", ", missing)}");
        else
            Plugin.Log?.LogInfo($"[MedicalEffects] {_controllers.Count} effect controllers registered.");
    }
}
