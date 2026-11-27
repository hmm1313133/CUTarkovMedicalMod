using System;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 医疗效果序列化/反序列化。
/// 被 CUCoreLibMode 的 MedicalEffectSaveProvider 调用，通过 CUCoreLib SaveCoordinator 持久化。
/// 多人模式下，Capture/Restore 接收 Body 参数，按各玩家身体独立保存/恢复效果。
/// </summary>
public static class Eff
{
    /// <summary>
    /// 序列化指定 Body 上的所有活跃医疗效果。
    /// 多人模式下使用传入的 body 参数，而非 PlayerCamera.main.body（本地玩家）。
    /// </summary>
    public static string Ser(Body? body = null)
    {
        // 优先使用传入的 body，回退到本地玩家 body（单机兼容）
        var b = body;
        if (b == null) try { b = PlayerCamera.main?.body; } catch { }
        if (b == null) return "";

        var l = new List<ESD>();
        foreach (var kv in Ctrl)
        {
            // 使用 GetComponents（复数）序列化同类型的所有活跃 controller（支持多次注射的 Obdolbos 叠加）
            var components = new List<Component>(b.gameObject.GetComponents(kv.Value));
            if (b.limbs != null)
                foreach (var limb in b.limbs)
                    if (limb != null) components.AddRange(limb.GetComponents(kv.Value));
            foreach (var c in components)
            {
                if (c == null || c is not MonoBehaviour mc) continue;
                if (!mc.enabled) continue;
                var d = new ESD { cn = kv.Value.FullName, r = RF(mc, "_remaining"), pt = RF(mc, "_phaseTimer"), br = RF(mc, "_buffRemaining"), dr = RF(mc, "_debuffRemaining"), el = RF(mc, "_elapsed"), sr = RF(mc, "_sideEffectRemaining") > 0f ? RF(mc, "_sideEffectRemaining") : RF(mc, "_sideEffectTimer"), it = RF(mc, "_initialTemp") };
                if (d.r <= 0f && d.pt <= 0f && d.br <= 0f) d.r = RF(mc, "_timer");
                var pf = kv.Value.GetField("_phase", BindingFlags.NonPublic | BindingFlags.Instance); if (pf != null) d.p = (int)(pf.GetValue(mc) ?? 0);
                // 控制器无 _phase 字段时，用 p 编码 _sideEffectStarted（SJ9/Blueblood）
                if (pf == null) { var ssf = kv.Value.GetField("_sideEffectStarted", BindingFlags.NonPublic | BindingFlags.Instance); if (ssf != null) d.p = (bool)(ssf.GetValue(mc) ?? false) ? 1 : 0; }
                // Obdolbos: 序列化 _outcome (enum->int) 和 _outcomeApplied (bool->int)
                d.o = RI(mc, "_outcome"); d.oa = RB(mc, "_outcomeApplied"); d.ik = RS(mc, "_instanceKey");
                d.state = MedicalEffectStateSchema.Capture(mc);
                var targetLimb = mc.GetComponent<Limb>();
                d.limb = targetLimb != null && b.limbs != null ? Array.IndexOf(b.limbs, targetLimb) : -1;
                // Obdolbos2: 序列化 _buffStarted, _sideEffectActive, _sideEffectCompleted, _injectionCount, _staminaCapBaseline
                d.bs = RB(mc, "_buffStarted"); d.sa = RB(mc, "_sideEffectActive"); d.sc = RB(mc, "_sideEffectCompleted");
                d.ic = RI(mc, "_injectionCount"); d.scb = RF(mc, "_staminaCapBaseline");
                // Obdolbos2 永久模式：_injectionCount >= 1 && _buffStarted 时即使所有定时器归零也需序列化
                var hasPermanent = kv.Key == "obdolbos2" && d.ic >= 1 && d.bs != 0;
                bool hasElapsedDuration = mc is P22EffectController && d.el < P22EffectController.TotalDuration ||
                    mc is ThreeBTGEffectController && d.el < ThreeBTGEffectController.TotalDuration;
                if (hasPermanent || hasElapsedDuration || mc is GoldenStarEffectController || d.r > 0f || d.pt > 0f || d.br > 0f || d.dr > 0f || d.sr > 0f) l.Add(d);
            }
        }
        return l.Count == 0 ? "" : JsonConvert.SerializeObject(l);
    }

    /// <summary>
    /// 反序列化医疗效果并恢复到指定 Body。
    /// 多人模式下使用传入的 body 参数，而非 PlayerCamera.main.body（本地玩家）。
    /// </summary>
    public static void Res(string json, Body? body = null)
    {
        if (string.IsNullOrEmpty(json)) return;
        var l = JsonConvert.DeserializeObject<List<ESD>>(json); if (l == null || l.Count == 0) return;

        // 优先使用传入的 body，回退到本地玩家 body（单机兼容）
        var b = body;
        if (b == null) try { b = PlayerCamera.main?.body; } catch { }
        if (b == null) return;

        int n = 0;
        var cleanedTypes = new HashSet<Type>();
        foreach (var d in l)
        {
            try
            {
                var t = Find(d.cn); if (t == null) continue;
                // 仅在首次遇到该类型时清除旧控制器（防止多条同类记录互相销毁）
                if (!cleanedTypes.Contains(t))
                {
                    cleanedTypes.Add(t);
                    var existing = new List<Component>(b.GetComponents(t));
                    if (b.limbs != null)
                        foreach (var limb in b.limbs)
                            if (limb != null) existing.AddRange(limb.GetComponents(t));
                    foreach (var ex in existing)
                    {
                        if (ex is MonoBehaviour mb) mb.enabled = false;
                        try { UnityEngine.Object.Destroy(ex); } catch { }
                    }
                }

                Limb? targetLimb = d.limb >= 0 && b.limbs != null && d.limb < b.limbs.Length ? b.limbs[d.limb] : null;
                if (d.limb >= 0 && targetLimb == null) continue;
                var mc = (targetLimb != null ? targetLimb.gameObject : b.gameObject).AddComponent(t) as MonoBehaviour;
                if (mc == null) continue;
                if (targetLimb != null) t.GetField("_limb", BindingFlags.NonPublic | BindingFlags.Instance)?.SetValue(mc, targetLimb);
                WF(mc, "_remaining", d.r); WF(mc, "_timer", d.r); WF(mc, "_phaseTimer", d.pt); WF(mc, "_buffRemaining", d.br); WF(mc, "_debuffRemaining", d.dr); WF(mc, "_elapsed", d.el); WF(mc, "_sideEffectRemaining", d.sr); WF(mc, "_sideEffectTimer", d.sr); WF(mc, "_initialTemp", d.it);
                var pf = t.GetField("_phase", BindingFlags.NonPublic | BindingFlags.Instance); if (pf != null) pf.SetValue(mc, d.p);
                // 控制器无 _phase 字段时，从 p 恢复 _sideEffectStarted（SJ9/Blueblood）
                if (pf == null) { var ssf = t.GetField("_sideEffectStarted", BindingFlags.NonPublic | BindingFlags.Instance); if (ssf != null) ssf.SetValue(mc, d.p != 0); }
                // Obdolbos: 恢复 _outcome, _outcomeApplied
                WI(mc, "_outcome", d.o); WB(mc, "_outcomeApplied", d.oa);
                // Obdolbos2: 恢复 _buffStarted, _sideEffectActive, _sideEffectCompleted, _injectionCount, _staminaCapBaseline
                WB(mc, "_buffStarted", d.bs); WB(mc, "_sideEffectActive", d.sa); WB(mc, "_sideEffectCompleted", d.sc);
                WI(mc, "_injectionCount", d.ic); WF(mc, "_staminaCapBaseline", d.scb);
                var keyField = t.GetField("_instanceKey", BindingFlags.NonPublic | BindingFlags.Instance);
                if (keyField != null) keyField.SetValue(mc, string.IsNullOrEmpty(d.ik) ? "restored_" + Guid.NewGuid().ToString("N") : d.ik);
                if (mc is ObdolbosEffectController)
                {
                    if (d.state?["schema"] == null) RestoreObdolbosState(mc, b, d.state);
                    if (d.state == null && d.o == 1 && d.oa != 0)
                        WF(mc, "_godModeElapsed", Mathf.Max(0f, 630f - d.r));
                }
                MedicalEffectStateSchema.Restore(mc, d.state);
                var rf = t.GetField("_replicated", BindingFlags.NonPublic | BindingFlags.Instance);
                if (rf != null) rf.SetValue(mc, !MedicalAuthorityService.IsAuthority);
                var bf = t.GetField("_body", BindingFlags.NonPublic | BindingFlags.Instance); if (bf != null) bf.SetValue(mc, b);
                var af = t.GetField("_active", BindingFlags.NonPublic | BindingFlags.Instance); if (af != null) af.SetValue(mc, true);
                if (mc is ObdolbosEffectController && d.o == 1 && d.oa != 0)
                {
                    float immunityTime = 300f - RF(mc, "_godModeElapsed");
                    if (immunityTime > 0f) ImmunityBonusManager.AddBonus(b, 100f, immunityTime, RS(mc, "_instanceKey"));
                }
                if (mc is ObdolbosEffectController obdolbos) obdolbos.RestorePersistentBonuses();
                mc.enabled = true; n++;
            }
            catch { }
        }
    }

    /// <summary>
    /// 所有已注册的医疗效果控制器类型（公开访问，供 KrokMpHealthSyncPatch 检查活跃效果）。
    /// </summary>
    public static IReadOnlyDictionary<string, Type> ControllerTypes => Ctrl;

    /// <summary>
    /// 启动自检：列出所有 `*EffectController` 中**未登记**到序列化表的类型。
    /// 漏登记的类型在存档/联机恢复时会直接丢失（P22 / 3B-TG 就是这样丢失的）。
    /// </summary>
    public static void SelfCheck()
    {
        try
        {
            var registered = new HashSet<Type>(Ctrl.Values);
            var missing = new List<string>();

            foreach (var t in typeof(Eff).Assembly.GetTypes())
            {
                if (!t.Name.EndsWith("EffectController", StringComparison.Ordinal)) continue;
                if (registered.Contains(t)) continue;
                missing.Add(t.Name);
            }

            if (missing.Count > 0)
            {
                Plugin.Log.LogWarning(
                    $"[Eff] {missing.Count} effect controller(s) missing from save table " +
                    $"(effects will be lost on save/load): {string.Join(", ", missing)}");
            }
            else
            {
                Plugin.Log.LogInfo($"[Eff] Save table OK: {Ctrl.Count} effect controllers registered.");
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[Eff] SelfCheck failed: {ex.Message}");
        }
    }

    private static Newtonsoft.Json.Linq.JObject CaptureObdolbosState(MonoBehaviour controller, Body body)
    {
        var state = new Newtonsoft.Json.Linq.JObject();
        foreach (var field in controller.GetType().GetFields(BindingFlags.NonPublic | BindingFlags.Instance))
        {
            if (field.FieldType == typeof(float) || field.FieldType == typeof(bool))
                state[field.Name] = Newtonsoft.Json.Linq.JToken.FromObject(field.GetValue(controller)!);
            else if (field.GetValue(controller) is Dictionary<Limb, float> values && body.limbs != null)
            {
                var entries = new Newtonsoft.Json.Linq.JObject();
                for (int i = 0; i < body.limbs.Length; i++)
                    if (body.limbs[i] != null && values.TryGetValue(body.limbs[i], out var value))
                        entries[i.ToString()] = value;
                state[field.Name] = entries;
            }
        }
        return state;
    }

    private static void RestoreObdolbosState(MonoBehaviour controller, Body body, Newtonsoft.Json.Linq.JObject? state)
    {
        if (state == null) return;
        foreach (var field in controller.GetType().GetFields(BindingFlags.NonPublic | BindingFlags.Instance))
        {
            var token = state[field.Name];
            if (token == null || field.Name == "_replicated") continue;
            if (field.FieldType == typeof(float) || field.FieldType == typeof(bool))
                field.SetValue(controller, token.ToObject(field.FieldType));
            else if (field.FieldType == typeof(Dictionary<Limb, float>) && token is Newtonsoft.Json.Linq.JObject entries && body.limbs != null)
            {
                var values = new Dictionary<Limb, float>();
                foreach (var entry in entries.Properties())
                    if (int.TryParse(entry.Name, out var index) && index >= 0 && index < body.limbs.Length && body.limbs[index] != null)
                        values[body.limbs[index]] = entry.Value.ToObject<float>();
                field.SetValue(controller, values);
            }
        }
    }

    static float RF(MonoBehaviour mc, string n) { var f = mc.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance); return f != null ? (float)(f.GetValue(mc) ?? 0f) : 0f; }
    static void WF(MonoBehaviour mc, string n, float v) { var f = mc.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance); if (f != null) f.SetValue(mc, v); }
    static string RS(MonoBehaviour mc, string n) { var f = mc.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance); return f != null ? (f.GetValue(mc) as string ?? "") : ""; }
    static int RI(MonoBehaviour mc, string n) { var f = mc.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance); return f != null ? Convert.ToInt32(f.GetValue(mc) ?? 0) : 0; }
    static void WI(MonoBehaviour mc, string n, int v) { var f = mc.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance); if (f != null) f.SetValue(mc, v); }
    static int RB(MonoBehaviour mc, string n) { var f = mc.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance); return f != null && (bool)(f.GetValue(mc) ?? false) ? 1 : 0; }
    static void WB(MonoBehaviour mc, string n, int v) { var f = mc.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance); if (f != null) f.SetValue(mc, v != 0); }
    static void ShowRemoteEffect(ESD d, Type controllerType, int index)
    {
        try
        {
            string baseKey = "";
            foreach (var kv in Ctrl)
            {
                if (kv.Value == controllerType) { baseKey = kv.Key; break; }
            }
            if (string.IsNullOrEmpty(baseKey)) return;

            float duration = Mathf.Max(d.r, Mathf.Max(d.pt, Mathf.Max(d.br, Mathf.Max(d.dr, d.sr))));
            if (duration <= 0f) return;

            string key = "remote_" + baseKey + "_" + index;
            StimBuffIndicator.EnsureRemoteIconAlias(key, baseKey);
            if (StimBuffIndicator.HasActiveBuff(key)) return;

            var name = I18n.Tr(baseKey + ".buff");
            if (string.IsNullOrEmpty(name) || name == baseKey + ".buff") name = baseKey;
            StimBuffIndicator.ShowBuff(key, name, null, duration, duration,
                new UnityEngine.Color(0.55f, 0.85f, 1f), null, null);
            Plugin.Log.LogInfo($"[Eff] remote buff shown: {baseKey} duration={duration:F0}.");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[Eff] remote buff failed: {ex.Message}");
        }
    }

    static void ShowRemoteObdolbosBuff(ESD d, string key)
    {
        try
        {
            float duration = 630f;
            var outcomeType = typeof(ObdolbosEffectController).GetNestedType("Outcome", BindingFlags.NonPublic);
            var outcome = outcomeType != null ? Enum.ToObject(outcomeType, d.o) : null;

            var durMethod = typeof(ObdolbosEffectController).GetMethod("GetOutcomeDuration", BindingFlags.NonPublic | BindingFlags.Static);
            if (durMethod != null && outcome != null)
                duration = Convert.ToSingle(durMethod.Invoke(null, new[] { outcome }) ?? 630f);

            var iconMethod = typeof(ObdolbosEffectController).GetMethod("TryGetObdolbosIcon", BindingFlags.NonPublic | BindingFlags.Static);
            var icon = iconMethod?.Invoke(null, null) as UnityEngine.Sprite;
            if (!StimBuffIndicator.HasActiveBuff(key))
            {
                StimBuffIndicator.EnsureRemoteIconAlias(key, "obdolbos");
                StimBuffIndicator.ShowBuff(key, I18n.Tr("obdolbos.buff"), icon, duration, duration,
                    new UnityEngine.Color(1f, 0.55f, 0f), null, null);
            }
            Plugin.Log.LogInfo($"[Obdolbos] remote buff shown on client (outcome={d.o}, duration={duration:F0}).");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[Obdolbos] remote buff failed: {ex.Message}");
        }
    }

    static Type? Find(string n) { foreach (var kv in Ctrl) if (kv.Value.FullName == n) return kv.Value; return null; }
    static readonly Dictionary<string, Type> Ctrl = new() { ["etg_c"]=typeof(EtgStimEffectController),["zagustin"]=typeof(ZagustinEffectController),["cu_morphine"]=typeof(MorphineEffectController),["sj12"]=typeof(SJ12EffectController),["mule"]=typeof(MuleEffectController),["propital"]=typeof(PropitalEffectController),["sj6"]=typeof(SJ6EffectController),["sj1"]=typeof(Sj1EffectController),["pnb"]=typeof(PnbEffectController),["sj9"]=typeof(Sj9EffectController),["blueblood"]=typeof(BluebloodEffectController),["xtg12"]=typeof(Xtg12EffectController),["mildronate"]=typeof(MildronateEffectController),["2a2btg"]=typeof(TwoATwoBTGEffectController),["ibuprofen"]=typeof(IbuprofenEffectController),["obdolbos"]=typeof(ObdolbosEffectController),["obdolbos2"]=typeof(Obdolbos2EffectController),["r1e"]=typeof(R1EEffectController),["trimadol"]=typeof(TrimadolEffectController),["libatine"]=typeof(LibatineEffectController),["goldenstar"]=typeof(GoldenStarEffectController),["p22"]=typeof(P22EffectController),["3btg"]=typeof(ThreeBTGEffectController), };
    [Serializable] class ESD { public string cn = ""; public string ik = ""; public int limb = -1; public float r, pt, br, dr, el, sr, it, scb; public int p, o, oa, bs, sa, sc, ic; public Newtonsoft.Json.Linq.JObject? state; }
}
