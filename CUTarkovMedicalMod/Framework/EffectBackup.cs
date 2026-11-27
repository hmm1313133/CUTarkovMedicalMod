using System.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using CUCoreLib.Networking;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 医疗效果定期备份与跨端恢复。
///
/// EffectBackup 有两个职责：
/// 1. 定期备份效果（每3秒），用于换层（RegenerateWorld 非回档）时恢复
/// 2. 客户端 Body 变化时恢复效果
///
/// 回档时的效果恢复由 KrokMpStateBridge（主机端）+ EffectSyncNetwork（网络同步）处理，
/// EffectBackup 在回档时被清空（由 MultiPlayerStateSaveProvider.Restore 调用 ClearAllBackups）。
/// </summary>
public static class EffectBackup
{
    private static readonly Dictionary<string, string> _backups = new();
    private static float _lastSaveTime;
    private static Body? _lastClientBody;
    private static bool _hadClientBody;
    private static bool _firstTickLogged;
    private const float SaveInterval = 30f;
    private static readonly Dictionary<string, string> LastSavedJson = new();

    public static void Tick()
    {
        if (!KrokMpHelper.IsMultiplayer) return;

        if (!_firstTickLogged)
        {
            _firstTickLogged = true;
            Plugin.Log.LogInfo($"[EffectBackup] Tick running. IsHost={KrokMpHelper.IsHost}, IsClient={KrokMpHelper.IsClient}");
        }

        MedicalUseActionRepair.Tick();
        KrokMpLiquidSyncPatch.TryRegisterCustomLiquids();

        if (!KrokMpHelper.IsHost && !KrokMpHelper.IsServer)
        {
            TryClientRestore();
            EffectSyncNetwork.PushClientState();
        }

        if (Time.time - _lastSaveTime >= SaveInterval)
        {
            _lastSaveTime = Time.time;
            EffectSyncNetwork.Install();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            SaveEffects();
            sw.Stop();
            if (sw.ElapsedMilliseconds >= 30)
                Plugin.Log.LogWarning($"[Perf] EffectBackup.SaveEffects took {sw.ElapsedMilliseconds}ms.");
        }
    }

    private static void SaveEffects()
    {
        try
        {
            if (KrokMpHelper.IsHost || KrokMpHelper.IsServer)
            {
                var dict = GetBodyToPlayerDict();
                if (dict == null) return;
                var localBody = PlayerCamera.main?.body;
                foreach (var entry in dict)
                {
                    var body = entry.Key;
                    var plr = entry.Value;
                    if (body == null || plr == null) continue;
                    if (body == localBody) continue;
                    var pid = InvokeGetPersistentId(plr);
                    if (string.IsNullOrEmpty(pid)) continue;
                    var json = EffectSyncNetwork.CapturePlayerEffects(body, pid!);
                    _backups[pid!] = json ?? "";
                }
            }
            else
            {
                var body = PlayerCamera.main?.body;
                if (body == null) return;
                var json = Eff.Ser(body);
                _backups["local"] = json ?? "";
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[EffectBackup] SaveEffects failed: {ex.Message}");
        }
    }

    private static void TryClientRestore()
    {
        var body = PlayerCamera.main?.body;
        if (body == null) return;

        if (_lastClientBody == body) return;

        var hadPreviousBody = _hadClientBody;
        _lastClientBody = body;
        _hadClientBody = true;

        Plugin.Log.LogInfo($"[EffectBackup] Client body changed (hadPrevious={hadPreviousBody}).");

        if (!hadPreviousBody) return;

        // 不再用 EffectBackup 备份恢复。
        // 完全依赖主机的 Broadcast（立即 + 延迟3秒）+ ClientRequestState 兜底来恢复效果+健康+技能。
        // 备份会在主机广播到达后被更新或清空。

        // Body 变化时清除去重缓存，防止新 Body 收到相同效果 JSON 时被误判为重复
        EffectSyncNetwork.ClearLastRestored();

        // 兜底：主动向主机请求状态（解决回档时客户端重连晚于广播的问题）
        EffectSyncNetwork.ClientRequestState();
    }

    public static string? TryGetBackup(string pid)
    {
        return _backups.TryGetValue(pid, out var json) ? json : null;
    }

    public static bool HasBackups => _backups.Count > 0;

    /// <summary>
    /// 清空所有备份（在存档加载时调用，防止回档前备份覆盖存档效果）。
    /// 同时重置客户端 Body 标志。
    /// </summary>
    public static void ClearAllBackups()
    {
        _backups.Clear();
        EffectSyncNetwork.ClearClientSnapshots();
        _hadClientBody = false;
        _lastClientBody = null;
        Plugin.Log.LogInfo("[EffectBackup] All backups cleared.");
    }

    /// <summary>
    /// 更新本地备份（客户端从主机收到存档效果后调用，防止 EffectBackup 用旧备份覆盖）。
    /// </summary>
    public static void UpdateLocalBackup(string json)
    {
        _backups["local"] = json;
        _hadClientBody = true;
        _lastClientBody = PlayerCamera.main?.body;
    }

    /// <summary>
    /// 清除指定玩家的备份（新游戏时调用，防止旧效果残留）。
    /// </summary>
    public static void ClearBackupForPid(string pid)
    {
        _backups.Remove(pid);
    }

    // ===== 反射辅助 =====

    internal static Type? _netPlayerType;
    internal static Type? _krokNetPlayerType;
    internal static FieldInfo? _dictField;

    internal static IDictionary<Body, object>? GetBodyToPlayerDict()
    {
        try
        {
            if (KrokMpHelper.IsTogetherInstalled)
            {
                _netPlayerType ??= AccessTools.TypeByName("Together.ScavPlayer");
            }
            else
            {
                _krokNetPlayerType ??= AccessTools.TypeByName("KrokoshaCasualtiesMP.NetPlayer");
                _netPlayerType = _krokNetPlayerType;
            }
            if (_netPlayerType == null) return null;
            if (_dictField == null || _dictField.DeclaringType != _netPlayerType)
                _dictField = AccessTools.Field(_netPlayerType, "BodyToPlayerDict");
            if (_dictField == null) return null;

            var dict = _dictField.GetValue(null);
            if (dict is IDictionary<Body, object> typed) return typed;

            if (dict is System.Collections.IDictionary raw)
            {
                var result = new Dictionary<Body, object>();
                foreach (System.Collections.DictionaryEntry e in raw)
                {
                    if (e.Key is Body b && e.Value != null)
                        result[b] = e.Value;
                }
                return result;
            }
            return null;
        }
        catch { return null; }
    }

    internal static string? InvokeGetPersistentId(object plr)
    {
        var m = AccessTools.Method(plr.GetType(), "GetPersistentId");
        return m?.Invoke(plr, null) as string;
    }
}

/// <summary>
/// 通过 CUCoreLib MultiplayerApi 在主机和客户端之间同步医疗效果、健康状态和技能。
///
/// 回档时主机端从存档恢复到客户端远程 Body，但客户端本地 Body 不包含这些数据。
/// 主机通过 Broadcast 发送完整状态（效果+健康+技能）到客户端。
/// 客户端 Body 变化时主动向主机请求状态（解决回档时客户端重连晚于广播的问题）。
/// </summary>
public static class EffectSyncNetwork
{
    private const string Channel = "cutarkov.effects.sync";
    private const string RequestChannel = "cutarkov.effects.request";
    private const string PushChannel = "cutarkov.effects.push";
    private static float _lastPushTime;
    private static float _lastPushAttemptTime = -1f;
    private static string _lastPushStateKey = "";
    private static int _pushCount;
    private static readonly Dictionary<string, string> _lastEffectKeys = new();

    internal static string CapturePlayerEffects(Body body, string pid)
    {
        if (KrokMpHelper.IsTogetherInstalled && body != PlayerCamera.main?.body &&
            _lastEffectKeys.TryGetValue(pid, out var snapshot))
            return snapshot;
        return Eff.Ser(body) ?? "";
    }

    internal static void RestorePlayerEffects(Body body, string pid, string json)
    {
        if (KrokMpHelper.IsTogetherInstalled && body != PlayerCamera.main?.body)
        {
            _lastEffectKeys[pid] = json;
            return;
        }
        Eff.Res(json, body);
    }

    internal static void ClearClientSnapshots() => _lastEffectKeys.Clear();
    private static readonly Dictionary<string, string> _lastClientSkillSig = new();
    private static readonly Dictionary<string, string> _lastClientHealthSig = new();
    private static readonly Dictionary<string, string> _lastHostSkillSig = new();
    private static float _lastHostSkillTick;

    internal static void TickHostSkills()
    {
        if (!_installed || (!KrokMpHelper.IsHost && !KrokMpHelper.IsServer)) return;
        if (Time.time - _lastHostSkillTick < 1f) return;
        _lastHostSkillTick = Time.time;

        try
        {
            var dict = EffectBackup.GetBodyToPlayerDict();
            if (dict == null) return;
            foreach (var entry in dict)
            {
                var body = entry.Key;
                var plr = entry.Value;
                if (body?.skills == null || plr == null) continue;
                var pid = EffectBackup.InvokeGetPersistentId(plr);
                if (string.IsNullOrEmpty(pid)) continue;

                var s = body.skills;
                var sig = $"{s.STR},{s.RES},{s.INT},{s.expSTR:F2},{s.expRES:F2},{s.expINT:F2}";
                if (_lastHostSkillSig.TryGetValue(pid!, out var old) && old == sig) continue;
                _lastHostSkillSig[pid!] = sig;

                BroadcastEffects(pid!, ""); // 只同步技能，不重建客机效果控制器
                Plugin.Log.LogInfo($"[EffectSync] host skill broadcast pid={pid} STR={s.STR} RES={s.RES} INT={s.INT}");
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[EffectSync] TickHostSkills failed: {ex.Message}");
        }
    }
    private static bool _hasServerSkills;
    private static int _srvStr, _srvRes, _srvInt;
    private static float _srvExpStr, _srvExpRes, _srvExpInt;

    internal static bool LocalSkillsDiffer(Body body)
    {
        if (body?.skills == null) return false;
        if (!_hasServerSkills) return true;
        return body.skills.STR != _srvStr || body.skills.RES != _srvRes || body.skills.INT != _srvInt
            || Math.Abs(body.skills.expSTR - _srvExpStr) > 0.01f
            || Math.Abs(body.skills.expRES - _srvExpRes) > 0.01f
            || Math.Abs(body.skills.expINT - _srvExpInt) > 0.01f;
    }

    internal static void GetSkillDelta(Body body, out int dStr, out int dRes, out int dInt,
        out float dExpStr, out float dExpRes, out float dExpInt)
    {
        dStr = dRes = dInt = 0; dExpStr = dExpRes = dExpInt = 0f;
        if (body?.skills == null || !_hasServerSkills) return;
        dStr = body.skills.STR - _srvStr;
        dRes = body.skills.RES - _srvRes;
        dInt = body.skills.INT - _srvInt;
        dExpStr = body.skills.expSTR - _srvExpStr;
        dExpRes = body.skills.expRES - _srvExpRes;
        dExpInt = body.skills.expINT - _srvExpInt;
    }

    internal static void ApplySkillDelta(Body body, int dStr, int dRes, int dInt,
        float dExpStr, float dExpRes, float dExpInt)
    {
        if (body?.skills == null) return;
        body.skills.STR += dStr; body.skills.RES += dRes; body.skills.INT += dInt;
        body.skills.expSTR += dExpStr; body.skills.expRES += dExpRes; body.skills.expINT += dExpInt;
    }

    internal static void RecordServerSkills(Body body)
    {
        if (body?.skills == null) return;
        _hasServerSkills = true;
        _srvStr = body.skills.STR; _srvRes = body.skills.RES; _srvInt = body.skills.INT;
        _srvExpStr = body.skills.expSTR; _srvExpRes = body.skills.expRES; _srvExpInt = body.skills.expINT;
    }
    private static bool _installed;
    private static float _lastRequestTime;

    public static void Install()
    {
        if (!_installed)
            Plugin.Log.LogInfo($"[EffectSync] Install called together={KrokMpHelper.IsTogetherInstalled}");
        if (_installed) return;
        if (!KrokMpHelper.IsKrokMpInstalled) return;

        try
        {

            MultiplayerApi.RegisterClientHandler(Channel, OnReceiveState);
            MultiplayerApi.RegisterServerHandler(RequestChannel, OnClientRequestState);
            MultiplayerApi.RegisterServerHandler(PushChannel, OnClientStatePush);
            MedicalUseRequestSync.Install();
            OrganDoseSync.Install();
            LimbProcedureSync.Install();
            _installed = true;
            Plugin.Log.LogInfo("[EffectSyncNetwork] Installed handlers for state sync via MultiplayerApi.");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[EffectSyncNetwork] Install failed: {ex.Message}");
        }
    }

    /// <summary>客户端把本地健康/效果推给主机，主机应用到客户端 Body 后再同步给其他人。</summary>
    internal static void PushClientState()
    {
        if (!_installed) return;
        if (KrokMpHelper.IsHost || KrokMpHelper.IsServer) return;
        if (Time.time - _lastPushAttemptTime < 1f) return;
        _lastPushAttemptTime = Time.time;

        try
        {
            var body = PlayerCamera.main?.body;
            if (body == null) return;

            // 先构造轻量状态签名；没有变化时最多 5 秒心跳一次，避免每 1 秒全量序列化。
            var sb = new System.Text.StringBuilder(256);
            sb.Append(body.bloodVolume.ToString("F2")).Append('|')
              .Append(body.hunger.ToString("F2")).Append('|')
              .Append(body.thirst.ToString("F2")).Append('|')
              .Append(body.temperature.ToString("F2")).Append('|')
              .Append(body.brainHealth.ToString("F2")).Append('|')
              .Append(body.bloodOxygen.ToString("F2")).Append('|')
              .Append(body.heartRate.ToString("F2")).Append('|')
              .Append(body.radiationSickness.ToString("F2")).Append('|')
              .Append(body.stamina.ToString("F2")).Append('|')
              .Append(body.consciousness.ToString("F2")).Append('|')
              .Append(body.energy.ToString("F2")).Append('|')
              .Append(body.hearingLoss.ToString("F2")).Append('|')
              .Append(body.sleeping ? '1' : '0').Append('|')
              .Append(body.strokeAmount.ToString("F2")).Append('|')
              .Append(body.immunity.ToString("F2")).Append('|')
              .Append(body.antibioticImmunityTime.ToString("F2")).Append('|')
              .Append(body.sicknessAmount.ToString("F2")).Append('|')
              .Append(body.happiness.ToString("F2")).Append('|')
              .Append(body.dirtyness.ToString("F2")).Append('|')
              .Append(body.clawHealth.ToString("F2")).Append('|')
              .Append(body.hemothorax.ToString("F2")).Append('|')
              .Append(body.internalBleeding.ToString("F2")).Append('|')
              .Append(body.miscShakeIntensity.ToString("F2")).Append('|')
              .Append(body.fibrillationForced ? '1' : '0').Append('|')
              .Append(body.fibrillationProgress.ToString("F2")).Append('|')
              .Append(body.stimulantMultiplier.ToString("F2")).Append('|')
              .Append(body.jumpSpeed.ToString("F2")).Append('|');

            if (body.skills != null)
                sb.Append(body.skills.STR).Append(',').Append(body.skills.RES).Append(',').Append(body.skills.INT).Append('|')
                  .Append(body.skills.expSTR.ToString("F2")).Append(',').Append(body.skills.expRES.ToString("F2")).Append(',').Append(body.skills.expINT.ToString("F2")).Append('|');

            for (int i = 0; i < body.limbs.Length; i++)
            {
                var l = body.limbs[i];
                if (l == null) continue;
                sb.Append(i).Append(':').Append(l.bleedAmount.ToString("F2")).Append(',')
                  .Append(l.pain.ToString("F2")).Append(',').Append(l.skinHealth.ToString("F2")).Append(',')
                  .Append(l.muscleHealth.ToString("F2")).Append('|');
            }

            var stateKey = sb.ToString();
            bool changed = stateKey != _lastPushStateKey;
            if (!changed && Time.time - _lastPushTime < 5f) return;

            var limbs = new JArray();
            for (int i = 0; i < body.limbs.Length; i++)
            {
                var limb = body.limbs[i];
                if (limb == null) continue;
                limbs.Add(new JObject
                {
                    ["i"] = i,
                    ["bl"] = limb.bleedAmount,
                    ["pa"] = limb.pain,
                    ["sk"] = limb.skinHealth,
                    ["mu"] = limb.muscleHealth
                });
            }

            var payload = new JObject
            {
                ["pid"] = GetLocalPlayerPid() ?? "",
                ["effects"] = Eff.Ser(body) ?? "",
                ["health"] = new JObject
                {
                    ["bloodVolume"] = body.bloodVolume,
                    ["hunger"] = body.hunger,
                    ["thirst"] = body.thirst,
                    ["temperature"] = body.temperature,
                    ["brainHealth"] = body.brainHealth,
                    ["bloodOxygen"] = body.bloodOxygen,
                    ["heartRate"] = body.heartRate,
                    ["radiationSickness"] = body.radiationSickness,
                    ["stamina"] = body.stamina,
                    ["consciousness"] = body.consciousness,
                    ["energy"] = body.energy,
                    ["hearingLoss"] = body.hearingLoss,
                    ["sleeping"] = body.sleeping,
                    ["strokeAmount"] = body.strokeAmount,
                    ["immunity"] = body.immunity,
                    ["antibioticImmunityTime"] = body.antibioticImmunityTime,
                    ["sicknessAmount"] = body.sicknessAmount,
                    ["happiness"] = body.happiness,
                    ["dirtyness"] = body.dirtyness,
                    ["clawHealth"] = body.clawHealth,
                    ["hemothorax"] = body.hemothorax,
                    ["internalBleeding"] = body.internalBleeding,
                    ["miscShakeIntensity"] = body.miscShakeIntensity,
                    ["fibrillationForced"] = body.fibrillationForced,
                    ["fibrillationProgress"] = body.fibrillationProgress,
                    ["stimulantMultiplier"] = body.stimulantMultiplier,
                    ["jumpSpeed"] = body.jumpSpeed,
                    ["opiateAmount"] = body.GetComponent<Painkillers>()?.opiateAmount ?? 0f
                },
                ["skills"] = body.skills == null ? null : new JObject
                {
                    ["STR"] = body.skills.STR,
                    ["RES"] = body.skills.RES,
                    ["INT"] = body.skills.INT,
                    ["expSTR"] = body.skills.expSTR,
                    ["expRES"] = body.skills.expRES,
                    ["expINT"] = body.skills.expINT
                },
                ["limbs"] = limbs
            };

            if (MultiplayerApi.SendToServer(PushChannel, payload))
            {
                _lastPushTime = Time.time;
                _lastPushStateKey = stateKey;
                if (++_pushCount % 20 == 0)
                    Plugin.Log.LogInfo($"[EffectSync] push pid={payload["pid"]} (throttled log)");
            }
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[EffectSyncNetwork] PushClientState failed: {ex.Message}");
        }
    }


    private static object? ResolveNetBody(Body body)
    {
        var ext = AccessTools.TypeByName("Together.Util_MPExtensions")
                  ?? AccessTools.TypeByName("CasualtiesTogetherUtils.Util_BodyExtensions");
        var nbType = AccessTools.TypeByName("Together.NetBody");
        if (ext == null || nbType == null) return null;

        var tryMethod = AccessTools.Method(ext, "TryGetNetBody", new[] { typeof(Body), nbType.MakeByRefType() });
        if (tryMethod != null)
        {
            var args = new object?[] { body, null };
            if (tryMethod.Invoke(null, args) is bool ok && ok) return args[1];
        }

        var getMethod = AccessTools.Method(ext, "GetNetBody", new[] { typeof(Body) });
        return getMethod?.Invoke(null, new object[] { body });
    }

    private static void OnTogetherClientStatePush(JToken payload) => OnClientStatePush(payload);

    private static JToken? OnClientStatePush(JToken payload)
    {
        try
        {
            var pid = payload["pid"]?.ToString() ?? "";
            var body = FindBodyByPid(pid);
            if (body == null)
            {
                Plugin.Log.LogWarning($"[EffectSync] push rejected: body not found pid={pid}.");
                return null;
            }
            if (!_lastClientHealthSig.ContainsKey(pid))
                Plugin.Log.LogInfo($"[EffectSync] first health received pid={pid}, brain={payload["health"]?["brainHealth"]}, happiness={payload["health"]?["happiness"]}.");
            if (payload["effects"]?.Type == JTokenType.String)
                _lastEffectKeys[pid] = payload["effects"]!.Value<string>() ?? "";

            var health = payload["health"] as JObject;
            if (health != null)
            {
                body.bloodVolume = health["bloodVolume"]?.Value<float>() ?? body.bloodVolume;
                body.hunger = health["hunger"]?.Value<float>() ?? body.hunger;
                body.thirst = health["thirst"]?.Value<float>() ?? body.thirst;
                body.temperature = health["temperature"]?.Value<float>() ?? body.temperature;
                body.brainHealth = health["brainHealth"]?.Value<float>() ?? body.brainHealth;
                body.bloodOxygen = health["bloodOxygen"]?.Value<float>() ?? body.bloodOxygen;
                body.heartRate = health["heartRate"]?.Value<float>() ?? body.heartRate;
                body.radiationSickness = health["radiationSickness"]?.Value<float>() ?? body.radiationSickness;
                body.jumpSpeed = health["jumpSpeed"]?.Value<float>() ?? body.jumpSpeed;
                var pkApply = body.GetComponent<Painkillers>();
                if (pkApply != null) pkApply.opiateAmount = health["opiateAmount"]?.Value<float>() ?? pkApply.opiateAmount;
                body.stimulantMultiplier = health["stimulantMultiplier"]?.Value<float>() ?? body.stimulantMultiplier;
                body.stamina = health["stamina"]?.Value<float>() ?? body.stamina;
                body.consciousness = health["consciousness"]?.Value<float>() ?? body.consciousness;
                body.energy = health["energy"]?.Value<float>() ?? body.energy;
                body.hearingLoss = health["hearingLoss"]?.Value<float>() ?? body.hearingLoss;
                body.sleeping = health["sleeping"]?.Value<bool>() ?? body.sleeping;
                body.strokeAmount = health["strokeAmount"]?.Value<float>() ?? body.strokeAmount;
                body.immunity = health["immunity"]?.Value<float>() ?? body.immunity;
                body.antibioticImmunityTime = health["antibioticImmunityTime"]?.Value<float>() ?? body.antibioticImmunityTime;
                body.sicknessAmount = health["sicknessAmount"]?.Value<float>() ?? body.sicknessAmount;
                body.happiness = health["happiness"]?.Value<float>() ?? body.happiness;
                body.dirtyness = health["dirtyness"]?.Value<float>() ?? body.dirtyness;
                body.clawHealth = health["clawHealth"]?.Value<float>() ?? body.clawHealth;
                body.hemothorax = health["hemothorax"]?.Value<float>() ?? body.hemothorax;
                body.internalBleeding = health["internalBleeding"]?.Value<float>() ?? body.internalBleeding;
                body.miscShakeIntensity = health["miscShakeIntensity"]?.Value<float>() ?? body.miscShakeIntensity;
                body.fibrillationForced = health["fibrillationForced"]?.Value<bool>() ?? body.fibrillationForced;
                body.fibrillationProgress = health["fibrillationProgress"]?.Value<float>() ?? body.fibrillationProgress;
                body.stimulantMultiplier = health["stimulantMultiplier"]?.Value<float>() ?? body.stimulantMultiplier;
                body.jumpSpeed = health["jumpSpeed"]?.Value<float>() ?? body.jumpSpeed;
            }

            bool skillChanged = false;
            var skills = payload["skills"] as JObject;
            if (skills != null && body.skills != null)
            {
                var sig = $"{skills["STR"]},{skills["RES"]},{skills["INT"]},{skills["expSTR"]},{skills["expRES"]},{skills["expINT"]}";
                if (!_lastClientSkillSig.TryGetValue(pid, out var oldSig) || oldSig != sig)
                {
                    _lastClientSkillSig[pid] = sig;
                    body.skills.STR = skills["STR"]?.Value<int>() ?? body.skills.STR;
                    body.skills.RES = skills["RES"]?.Value<int>() ?? body.skills.RES;
                    body.skills.INT = skills["INT"]?.Value<int>() ?? body.skills.INT;
                    body.skills.expSTR = skills["expSTR"]?.Value<float>() ?? body.skills.expSTR;
                    body.skills.expRES = skills["expRES"]?.Value<float>() ?? body.skills.expRES;
                    body.skills.expINT = skills["expINT"]?.Value<float>() ?? body.skills.expINT;
                    body.skills.UpdateExpBoundaries();
                    skillChanged = true;
                }
            }

            if (payload["limbs"] is JArray limbs)
            {
                foreach (var item in limbs)
                {
                    int idx = item["i"]?.Value<int>() ?? -1;
                    if (idx < 0 || idx >= body.limbs.Length) continue;
                    var limb = body.limbs[idx];
                    if (limb == null) continue;
                    limb.bleedAmount = item["bl"]?.Value<float>() ?? limb.bleedAmount;
                    limb.pain = item["pa"]?.Value<float>() ?? limb.pain;
                    limb.skinHealth = item["sk"]?.Value<float>() ?? limb.skinHealth;
                    limb.muscleHealth = item["mu"]?.Value<float>() ?? limb.muscleHealth;
                }
            }

            // 健康/肢体/技能任一真正变化时才广播；避免每次 push 都广播，同时保证脑组织等健康变化能刷新主机 UI。
            bool healthChanged = false;
            try
            {
                var healthSig = (payload["health"]?.ToString(Newtonsoft.Json.Formatting.None) ?? "") + "|" +
                                (payload["limbs"]?.ToString(Newtonsoft.Json.Formatting.None) ?? "") + "|" +
                                (payload["skills"]?.ToString(Newtonsoft.Json.Formatting.None) ?? "");
                if (!_lastClientHealthSig.TryGetValue(pid, out var oldHealthSig) || oldHealthSig != healthSig)
                {
                    _lastClientHealthSig[pid] = healthSig;
                    healthChanged = true;
                }
            }
            catch { healthChanged = true; }

            if (!skillChanged && !healthChanged) return null;

            try
            {
                var nb = ResolveNetBody(body);
                var medicalSync = AccessTools.TypeByName("Together.MedicalSync");
                var queue = nb != null && medicalSync != null
                    ? AccessTools.Method(medicalSync, "Server_QueueSendCharacterHealth", new[] { nb.GetType(), typeof(bool) })
                    : null;
                if (queue == null)
                    Plugin.Log?.LogWarning("[EffectSync] Server_QueueSendCharacterHealth not resolved.");
                else
                    queue.Invoke(null, new object[] { nb!, true });
            }
            catch (Exception qex) { Plugin.Log?.LogWarning($"[EffectSync] queue health failed: {qex.Message}"); }


            
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[EffectSyncNetwork] OnClientStatePush failed: {ex.Message}");
        }
        return null;
    }

    private static void OnTogetherClientRequestState(JToken payload)
    {
        var states = OnClientRequestState(payload);
        if (states != null) TogetherMpTransport.Broadcast(Channel, states);
    }

    private static void OnTogetherReceiveState(JToken payload)
    {
        if (payload is JArray states && states.Count == 0)
        {
            EffectBackup.ClearAllBackups();
            return;
        }
        OnReceiveState(payload);
    }

    /// <summary>
    /// 主机端：广播完整状态（效果+健康+技能）到所有客户端。
    /// 在 KrokMpStateBridge.RestoreEffectsForPlayer 恢复存档后调用。
    /// </summary>
    public static void BroadcastEffects(string pid, string effectsJson)
    {
        if (!_installed) return;

        try
        {
            var body = FindBodyByPid(pid);
            var payload = new JObject { ["pid"] = pid, ["effects"] = effectsJson ?? "" };

            if (body != null)
            {
                payload["health"] = new JObject
                {
                    ["brainHealth"] = body.brainHealth,
                    ["heartRate"] = body.heartRate,
                    ["bloodOxygen"] = body.bloodOxygen,
                    ["temperature"] = body.temperature,
                    ["radiationSickness"] = body.radiationSickness,
                    ["jumpSpeed"] = body.jumpSpeed,
                    ["stimulantMultiplier"] = body.stimulantMultiplier,
                    ["stamina"] = body.stamina,
                    ["consciousness"] = body.consciousness,
                };
                if (body.skills != null)
                {
                    payload["skills"] = new JObject
                    {
                        ["STR"] = (int)body.skills.STR,
                        ["RES"] = (int)body.skills.RES,
                        ["INT"] = (int)body.skills.INT,
                        ["expSTR"] = body.skills.expSTR,
                        ["expRES"] = body.skills.expRES,
                        ["expINT"] = body.skills.expINT,
                    };
                }
            }

            // 立即广播一次；统一走 MultiplayerApi，TogetherMpTransport 在 Together 下注册不稳定。
            MultiplayerApi.Broadcast(Channel, payload, includeHost: false, reliable: true);
            Plugin.Log.LogInfo($"[EffectSyncNetwork] Broadcast state for player {pid} (effects len={effectsJson?.Length ?? 0}).");

            // 延迟3秒再广播一次，确保客户端已重连
            CoroutineRunner.Run(DelayedBroadcast(payload, pid));
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[EffectSyncNetwork] BroadcastEffects failed: {ex.Message}");
        }
    }

    private static IEnumerator DelayedBroadcast(JObject payload, string pid)
    {
        yield return new WaitForSeconds(3f);
        try
        {
            MultiplayerApi.Broadcast(Channel, payload, includeHost: false, reliable: true);
            Plugin.Log.LogInfo($"[EffectSyncNetwork] Delayed broadcast state for player {pid} (3s after restore).");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[EffectSyncNetwork] DelayedBroadcast failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 客户端：Body 变化时主动向主机请求完整状态。
    /// 解决回档时客户端重连晚于主机广播的问题。
    /// </summary>
    public static void ClientRequestState()
    {
        if (!_installed) return;
        if (KrokMpHelper.IsHost || KrokMpHelper.IsServer) return;

        // 限制请求频率（每5秒最多一次）
        if (Time.time - _lastRequestTime < 5f) return;
        _lastRequestTime = Time.time;

        try
        {
            MultiplayerApi.RequestServer(RequestChannel, null, OnResponseState, reliable: true);
            Plugin.Log.LogInfo("[EffectSyncNetwork] Requested state from host.");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[EffectSyncNetwork] ClientRequestState failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 客户端：接收主机响应的状态数据。
    /// </summary>
    private static void OnResponseState(JToken response)
    {
        try
        {
            if (response == null || (response is JArray arr && arr.Count == 0))
            {
                Plugin.Log.LogInfo("[EffectSyncNetwork] Host response was null/empty (new game). Clearing local backups.");
                EffectBackup.ClearAllBackups();
                return;
            }

            // 响应格式与 OnReceiveState 相同，复用处理逻辑
            OnReceiveState(response);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[EffectSyncNetwork] OnResponseState failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 主机端：响应客户端的状态请求，发送所有在线玩家的状态。
    /// </summary>
    private static JToken OnClientRequestState(JToken _)
    {
        try
        {
            // 返回所有非主机玩家的状态，客户端会匹配自己的 pid
            var dict = EffectBackup.GetBodyToPlayerDict();
            if (dict == null || dict.Count == 0) return new JArray();

            var localBody = PlayerCamera.main?.body;
            var playersArray = new JArray();

            foreach (var entry in dict)
            {
                var body = entry.Key;
                var plr = entry.Value;
                if (body == null || plr == null) continue;
                if (body == localBody) continue;

                var pid = EffectBackup.InvokeGetPersistentId(plr);
                if (string.IsNullOrEmpty(pid)) continue;

                var effectsJson = CapturePlayerEffects(body, pid!);
                var playerData = new JObject
                {
                    ["pid"] = pid!,
                    ["effects"] = effectsJson ?? "",
                    ["health"] = new JObject
                    {
                        ["brainHealth"] = body.brainHealth,
                        ["heartRate"] = body.heartRate,
                        ["bloodOxygen"] = body.bloodOxygen,
                        ["temperature"] = body.temperature,
                        ["radiationSickness"] = body.radiationSickness,
                    },
                };
                if (body.skills != null)
                {
                    playerData["skills"] = new JObject
                    {
                        ["STR"] = (int)body.skills.STR,
                        ["RES"] = (int)body.skills.RES,
                        ["INT"] = (int)body.skills.INT,
                        ["expSTR"] = body.skills.expSTR,
                        ["expRES"] = body.skills.expRES,
                        ["expINT"] = body.skills.expINT,
                    };
                }
                playersArray.Add(playerData);
            }

            Plugin.Log.LogInfo($"[EffectSyncNetwork] Responded to client state request ({playersArray.Count} players).");
            return playersArray;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[EffectSyncNetwork] OnClientRequestState failed: {ex.Message}");
            return new JArray();
        }
    }

    /// <summary>
    /// 客户端：接收主机发送的状态，恢复到本地 Body。
    /// </summary>
    private static string? _lastRestoredEffectsJson;

    /// <summary>
    /// 清除去重缓存，使下次接收的状态不会被跳过。
    /// 在 Body 变化（换层/重连）时调用。
    /// </summary>
    public static void ClearLastRestored()
    {
        _lastRestoredEffectsJson = null;
    }

    private static void OnReceiveState(JToken payload)
    {
        try
        {
            var body = PlayerCamera.main?.body;
            if (body == null) return;

            // payload 可能是单个玩家状态（Broadcast）或数组（请求响应）
            JToken? myData = null;
            var myPid = GetLocalPlayerPid();

            if (payload is JArray arr)
            {
                // 请求响应：数组中找自己的 pid
                foreach (var item in arr)
                {
                    if (item["pid"]?.ToString() == myPid)
                    {
                        myData = item;
                        break;
                    }
                }
            }
            else if (payload is JObject obj)
            {
                // Broadcast：单个玩家状态
                var dataPid = obj["pid"]?.ToString();
                if (!string.IsNullOrEmpty(myPid) && dataPid == myPid)
                    myData = obj;
            }

            if (myData == null) return;

            var effectsJson = myData["effects"]?.ToString();
            var health = myData["health"] as JObject;
            var skills = myData["skills"] as JObject;

            // 跳过重复的效果恢复（延迟广播会发送相同数据，不需要重复处理）
            if (effectsJson == _lastRestoredEffectsJson)
            {
                Plugin.Log.LogInfo("[EffectSyncNetwork] Skipping duplicate state (same effects JSON).");
                return;
            }
            _lastRestoredEffectsJson = effectsJson;

            Plugin.Log.LogInfo($"[EffectSyncNetwork] Received state: effects len={effectsJson?.Length ?? 0}, hasHealth={health != null}, hasSkills={skills != null}.");

            // 延迟恢复确保 Body 完全初始化
            CoroutineRunner.Run(DelayedRestoreFromSave(body, effectsJson, health, skills));
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[EffectSyncNetwork] OnReceiveState failed: {ex.Message}");
        }
    }

    private static IEnumerator DelayedRestoreFromSave(Body body, string? effectsJson, JObject? health, JObject? skills)
    {
        for (int i = 0; i < 5; i++) yield return null;
        if (body == null) yield break;
        try
        {
            // 恢复效果
            if (!string.IsNullOrEmpty(effectsJson))
            {
                // 不调用 ClearAllBuffs() - Eff.Res 会销毁旧控制器并创建新的，
                // 新控制器的 Update() 会自动调用 ShowBuff 添加 buff 条目。
                // ClearAllBuffs 会导致几帧内状态栏为空（延迟广播重复触发时更明显）。
                Eff.Res(effectsJson!, body);
                Plugin.Log.LogInfo($"[EffectSyncNetwork] Restored effects from host (len={effectsJson!.Length}).");
                EffectBackup.UpdateLocalBackup(effectsJson!);
            }

            // 恢复健康状态
            if (health != null)
            {
                if (!KrokMpHealthSyncPatch.HasLocalBrainAuthority(body))
                    body.brainHealth = health["brainHealth"]?.Value<float>() ?? body.brainHealth;
                body.heartRate = health["heartRate"]?.Value<float>() ?? body.heartRate;
                body.bloodOxygen = health["bloodOxygen"]?.Value<float>() ?? body.bloodOxygen;
                body.temperature = health["temperature"]?.Value<float>() ?? body.temperature;
                body.radiationSickness = health["radiationSickness"]?.Value<float>() ?? body.radiationSickness;
                Plugin.Log.LogInfo($"[EffectSyncNetwork] Restored health from host: brain={body.brainHealth:F1}, heart={body.heartRate:F1}, o2={body.bloodOxygen:F1}.");
            }

            // 恢复技能
            // 客户端技能以本地为准（自然经验/药剂经验），不再应用主机技能包，避免被旧值覆盖。
            if (skills != null && !KrokMpHelper.IsClient)
            {
                SkillEffectHelper.SetLevel(body, SkillEffectHelper.StatSTR, skills["STR"]?.Value<int>() ?? body.skills.STR);
                SkillEffectHelper.SetLevel(body, SkillEffectHelper.StatRES, skills["RES"]?.Value<int>() ?? body.skills.RES);
                SkillEffectHelper.SetLevel(body, SkillEffectHelper.StatINT, skills["INT"]?.Value<int>() ?? body.skills.INT);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[EffectSyncNetwork] DelayedRestore failed: {ex.Message}");
        }
    }

    internal static Body? FindBodyByPid(string pid)
    {
        var dict = EffectBackup.GetBodyToPlayerDict();
        if (dict == null) return null;
        foreach (var entry in dict)
        {
            var p = EffectBackup.InvokeGetPersistentId(entry.Value);
            if (p == pid) return entry.Key;
        }
        return null;
    }

    internal static string? GetLocalPlayerPidPublic() => GetLocalPlayerPid();

    private static string? GetLocalPlayerPid()
    {
        try
        {
            var body = PlayerCamera.main?.body;
            if (body == null) return null;
            var dict = EffectBackup.GetBodyToPlayerDict();
            if (dict == null) return null;
            if (dict.TryGetValue(body, out var plr))
                return EffectBackup.InvokeGetPersistentId(plr);
        }
        catch { }
        return null;
    }
}
