using System;
using System.Collections.Generic;
using CUCoreLib.Networking;
using Newtonsoft.Json.Linq;

namespace CUTarkovMedicalMod.Core;

/// <summary>唯一的联机消息协议。所有请求/结果都走这一个通道，用 kind 区分。</summary>
public sealed class SyncEnvelope
{
    public const int CurrentVersion = 3;

    public int ver = CurrentVersion;
    public string session = MedicalExecution.SessionId;
    public long revision;
    public string pid = "";
    public string kind = "";
    public JObject payload = new();

    public JObject ToJson() => new()
    {
        ["ver"] = ver,
        ["session"] = session,
        ["revision"] = revision,
        ["pid"] = pid ?? "",
        ["kind"] = kind ?? "",
        ["payload"] = payload ?? new JObject(),
    };

    public static SyncEnvelope? From(JToken? token)
    {
        if (token is not JObject o) return null;
        var env = new SyncEnvelope
        {
            ver = o.Value<int?>("ver") ?? 0,
            session = o.Value<string>("session") ?? "",
            revision = o.Value<long?>("revision") ?? 0,
            pid = o.Value<string>("pid") ?? "",
            kind = o.Value<string>("kind") ?? "",
            payload = o["payload"] as JObject ?? new JObject(),
        };
        return env.ver == CurrentVersion ? env : null;
    }
}

/// <summary>
/// 单一联机通道 + 主机唯一权威。客户端只发「意图」，主机执行并广播「结果」；
/// 效果状态本身由 CUCoreLib StatusRegistry / MultiplayerPlayerStatusSync 自动同步，
/// 本类不再手写 30+ 健康字段 JSON、不再反射 ForceHealth / BodyToPlayerDict。
/// </summary>
public static class MedicalSync
{
    public const string Channel = "cutarkovmedical.sync.v3";

    private static readonly Dictionary<string, Func<JObject, JObject>> _serverHandlers = new();
    private static readonly Dictionary<string, Action<JObject>> _clientHandlers = new();
    private static long _revision;
    private static bool _installed;

    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        MultiplayerApi.RegisterServerHandler(Channel, OnServerMessage);
        MultiplayerApi.RegisterClientHandler(Channel, OnClientMessage);
        Plugin.Log?.LogInfo($"[MedicalSync] installed channel '{Channel}'.");
    }

    public static void RegisterKind(string kind,
        Func<JObject, JObject>? serverHandler = null,
        Action<JObject>? clientHandler = null)
    {
        if (serverHandler != null) _serverHandlers[kind] = serverHandler;
        if (clientHandler != null) _clientHandlers[kind] = clientHandler;
    }

    /// <summary>客户端 → 主机：发送一个意图。</summary>
    public static bool SendToServer(string kind, JObject payload, string pid = "")
    {
        if (!MedicalExecution.IsRunning || MedicalExecution.IsAuthority) return false;
        var env = NewEnvelope(kind, payload, pid);
        return MultiplayerApi.SendToServer(Channel, env.ToJson());
    }

    /// <summary>
    /// 统一提交入口：联机客户端发给主机；单机/主机直接本地执行服务端逻辑。
    /// 器官/手术/假肢/剂量请求都走这里，避免「主机侧请求发不出去」的旧问题。
    /// </summary>
    public static void Submit(string kind, JObject payload, string pid = "")
    {
        if (MedicalExecution.IsRunning && !MedicalExecution.IsAuthority)
        {
            if (SendToServer(kind, payload, pid)) return;
        }
        if (!_serverHandlers.TryGetValue(kind, out var handler))
        {
            Plugin.Log.LogWarning($"[MedicalSync] Submit: unknown kind '{kind}'.");
            return;
        }
        try { handler(payload); }
        catch (Exception ex)
        {
            Plugin.Log?.LogError($"[MedicalSync] local handler '{kind}' failed: {ex}");
        }
    }

    /// <summary>主机 → 全体客户端：广播结果（includeHost=false，主机已本地执行）。</summary>
    public static bool Broadcast(string kind, JObject payload, string pid = "")
    {
        if (!MedicalExecution.IsAuthority || !MedicalExecution.IsRunning) return false;
        var env = NewEnvelope(kind, payload, pid);
        return MultiplayerApi.Broadcast(Channel, env.ToJson(), includeHost: false);
    }

    private static SyncEnvelope NewEnvelope(string kind, JObject payload, string pid) => new()
    {
        revision = ++_revision,
        pid = pid,
        kind = kind,
        payload = payload,
    };

    private static JToken OnServerMessage(JToken token)
    {
        var env = SyncEnvelope.From(token);
        if (env == null)
        {
            Plugin.Log.LogWarning("[MedicalSync] dropped incompatible envelope (version mismatch).");
            return new JObject();
        }
        if (!MedicalExecution.IsAuthority) return new JObject();
        if (!_serverHandlers.TryGetValue(env.kind, out var handler))
        {
            Plugin.Log.LogWarning($"[MedicalSync] unknown server kind '{env.kind}'.");
            return new JObject();
        }
        try { return handler(env.payload) ?? new JObject(); }
        catch (Exception ex)
        {
            Plugin.Log?.LogError($"[MedicalSync] server handler '{env.kind}' failed: {ex}");
            return new JObject { ["ok"] = false, ["error"] = ex.Message };
        }
    }

    private static void OnClientMessage(JToken token)
    {
        var env = SyncEnvelope.From(token);
        if (env == null) return;
        if (!_clientHandlers.TryGetValue(env.kind, out var handler))
        {
            Plugin.Log.LogWarning($"[MedicalSync] unknown client kind '{env.kind}'.");
            return;
        }
        try { handler(env.payload); }
        catch (Exception ex)
        {
            Plugin.Log?.LogError($"[MedicalSync] client handler '{env.kind}' failed: {ex}");
        }
    }
}
