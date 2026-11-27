using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CUCoreLib.Networking;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

internal static class MedicalAuthorityService
{
    private const string ViewChannel = "cutarkovmedical.view.v2";
    private static float _nextTick;
    private static bool _installed;
    private static long _revision;
    private static long _lastRevision = -1;
    private static string _lastSession = "";
    private static readonly string Session = Guid.NewGuid().ToString("N");
    private static MethodInfo? _getNetBody;
    private static MethodInfo? _forceHealth;
    [ThreadStatic] internal static Body? ContextBody;
    private static readonly Dictionary<Body, Vector2> TunnelViews = new();

    internal static void SetTunnel(Body body, float min, float max) => TunnelViews[body] = new Vector2(min, max);
    internal static void ClearTunnel(Body body) => TunnelViews.Remove(body);

    internal static bool Ready { get; private set; }
    private static bool _wasMultiplayer;
    internal static bool IsAuthority => !KrokMpHelper.IsMultiplayer || KrokMpHelper.IsHost || KrokMpHelper.IsServer;

    internal static void Install()
    {
        if (_installed) return;
        MultiplayerApi.RegisterClientHandler(ViewChannel, ApplyView);
        var extensions = AccessTools.TypeByName("Together.Util_MPExtensions");
        _getNetBody = extensions == null ? null : AccessTools.Method(extensions, "GetNetBody", new[] { typeof(Body) });
        var medicalSync = AccessTools.TypeByName("Together.MedicalSync");
        var netBody = AccessTools.TypeByName("Together.NetBody");
        _forceHealth = medicalSync == null || netBody == null ? null : AccessTools.Method(medicalSync, "ForceHealth", new[] { netBody });
        Ready = _getNetBody != null && _forceHealth != null;
        if (KrokMpHelper.IsTogetherInstalled && !Ready)
            Plugin.Log.LogError("[MedicalAuthority] Required Together health API unavailable; custom multiplayer effects disabled.");
        _installed = true;
    }

    internal static void Tick()
    {
        bool multiplayer = KrokMpHelper.IsMultiplayer;
        if (!multiplayer)
        {
            if (_wasMultiplayer)
            {
                TunnelViews.Clear();
                CUTarkovMedicalMod.Integration.AuthoritativeMedicalSaveProvider.Pending.Clear();
                StimBuffIndicator.ClearAllBuffs();
                _lastRevision = -1;
                _lastSession = "";
            }
            _wasMultiplayer = false;
            return;
        }
        _wasMultiplayer = true;
        if (!Ready || !IsAuthority || Time.unscaledTime < _nextTick) return;
        _nextTick = Time.unscaledTime + 1f;
        var players = EffectBackup.GetBodyToPlayerDict();
        if (players == null) return;
        foreach (var entry in players)
        {
            var body = entry.Key;
            if (body == null) continue;
            var pid = EffectBackup.InvokeGetPersistentId(entry.Value);
            if (string.IsNullOrEmpty(pid)) continue;
            if (CUTarkovMedicalMod.Integration.AuthoritativeMedicalSaveProvider.Pending.TryGetValue(pid!, out var restored))
            {
                if (body.skills == null || body.limbs == null) continue;
                Eff.Res(restored["effects"]?.Value<string>() ?? "", body);
                if (restored["bonuses"] is JArray bonuses) MedicalBonusLedger.Restore(body, bonuses);
                if (restored["organs"] is JObject organs) OrganFunctionState.Get(body).Restore(organs);
                CUTarkovMedicalMod.Integration.AuthoritativeMedicalSaveProvider.Pending.Remove(pid!);
            }
            var view = StimBuffIndicator.CaptureView(body);
            var envelope = new JObject
            {
                ["schema"] = 2, ["session"] = Session, ["revision"] = ++_revision,
                ["pid"] = pid, ["buffs"] = view,
                ["tremor"] = body.miscShakeIntensity,
                ["organs"] = OrganFunctionState.Get(body).Capture()
            };
            if (TunnelViews.TryGetValue(body, out var tunnel))
                envelope["tunnel"] = new JArray(tunnel.x, tunnel.y);
            MultiplayerApi.Broadcast(ViewChannel, envelope, false);
            if (_getNetBody != null && _forceHealth != null && body.GetComponents<MonoBehaviour>().Any(c => c != null && c.enabled && Eff.ControllerTypes.Values.Contains(c.GetType())))
            {
                try
                {
                    var nb = _getNetBody.Invoke(null, new object[] { body });
                    if (nb != null) _forceHealth.Invoke(null, new[] { nb });
                }
                catch (Exception ex) { Plugin.Log.LogWarning($"[MedicalAuthority] health publish failed: {ex.GetBaseException().Message}"); }
            }
        }
        foreach (var body in TunnelViews.Keys.Where(b => b == null).ToArray()) TunnelViews.Remove(body);
        StimBuffIndicator.PruneViews();
    }

    private static void ApplyView(JToken payload)
    {
        if (IsAuthority) return;
        var localPid = EffectSyncNetwork.GetLocalPlayerPidPublic();
        string pid = payload["pid"]?.Value<string>() ?? "";
        var session = payload["session"]?.Value<string>() ?? "";
        long revision = payload["revision"]?.Value<long>() ?? -1;
        if (session == _lastSession && revision <= _lastRevision) return;
        _lastSession = session;
        _lastRevision = revision;
        var viewedBody = EffectSyncNetwork.FindBodyByPid(pid);
        if (viewedBody != null && payload["organs"] is JObject organs)
            OrganFunctionState.Get(viewedBody).Restore(organs);
        if (string.IsNullOrEmpty(localPid) || pid != localPid) return;
        if (payload["buffs"] is JArray buffs) StimBuffIndicator.ApplyView(buffs);
        var body = PlayerCamera.main?.body;
        if (body != null)
        {
            body.miscShakeIntensity = payload["tremor"]?.Value<float>() ?? body.miscShakeIntensity;
            if (payload["tunnel"] is JArray tunnel && tunnel.Count == 2)
                SkillEffectHelper.SetTunnelVision(body, tunnel[0].Value<float>(), tunnel[1].Value<float>());
            else SkillEffectHelper.ClearTunnelVision(body);
        }
    }
}

[HarmonyPatch]
internal static class MedicalEffectExecutionScope
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (var type in Eff.ControllerTypes.Values.Distinct())
            foreach (var method in type.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                if (!method.IsAbstract && !method.ContainsGenericParameters && method.GetMethodBody() != null &&
                    (method.IsPublic || method.Name == "Update" || method.Name == "OnDisable" || method.Name == "OnDestroy" || method.Name == "Start"))
                    yield return method;
        yield return AccessTools.Method(typeof(Body), nameof(Body.UseItem));
        var itemSync = AccessTools.TypeByName("Together.ItemSync");
        if (itemSync != null)
        {
            var use = AccessTools.Method(itemSync, "BetterUseItem", new[] { typeof(Body), typeof(Item) });
            if (use != null) yield return use;
        }
    }

    private static readonly Dictionary<Type, FieldInfo?> BodyFields = new();

    private static void Prefix(object? __instance, object[] __args, out Body? __state)
    {
        __state = MedicalAuthorityService.ContextBody;
        Body? body = __instance as Body ?? __args.OfType<Body>().FirstOrDefault();
        if (body == null && __instance != null)
        {
            var type = __instance.GetType();
            if (!BodyFields.TryGetValue(type, out var field))
                BodyFields[type] = field = AccessTools.Field(type, "_body");
            body = field?.GetValue(__instance) as Body;
        }
        if (body != null) MedicalAuthorityService.ContextBody = body;
    }

    private static void Finalizer(Body? __state) => MedicalAuthorityService.ContextBody = __state;
}
