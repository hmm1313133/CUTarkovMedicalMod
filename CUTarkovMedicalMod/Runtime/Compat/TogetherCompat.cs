using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CUCoreLib.Networking;
using CUTarkovMedicalMod.Core;
using HarmonyLib;

namespace CUTarkovMedicalMod.Runtime.Compat;

/// <summary>
/// 唯一接触 Together 内部实现的地方。Together 不是编译期引用，这里全部走反射，
/// 启动时解析一次并缓存。任何一项解析失败都只降级对应功能并写进启动报告，不抛异常。
/// </summary>
internal static class TogetherCompat
{
    /// <summary>已核对过反编译源码的 Together 版本。</summary>
    public const string ExpectedVersion = "5.5.5";

    private static bool _initialized;
    private static Type? _scavPlayer;
    private static FieldInfo? _bodyToPlayer;
    private static MethodInfo? _getPersistentId;
    private static FieldInfo? _lastWoundItemUser;
    private static MethodInfo? _forceHealth;
    private static MethodInfo? _getNetBody;

    public static bool Available { get; private set; }
    public static string VersionText { get; private set; } = "unavailable";
    public static bool VersionMatches { get; private set; }
    public static bool PlayerLookupReady => _bodyToPlayer != null && _getPersistentId != null;
    public static bool HealerLookupReady => _lastWoundItemUser != null;
    public static bool HealthPushReady => _forceHealth != null && _getNetBody != null;

    /// <summary>
    /// Harmony 补丁目标（Together 的私有方法）。用 TargetMethod 返回 null 时 HarmonyX 会跳过该补丁类，
    /// 由 PatchAllIsolated 记录，不影响其他补丁。
    /// </summary>
    public static MethodBase? ServerRequestUseItem { get; private set; }
    public static MethodBase? ClientRequestUseItemRelay { get; private set; }

    public static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;

        Available = MultiplayerApi.IsAvailable;
        if (!Available) return;

        try
        {
            VersionText = MultiplayerApi.KrokMpVersion?.ToString() ?? "unknown";
            VersionMatches = VersionText.StartsWith(ExpectedVersion, StringComparison.Ordinal);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[TogetherCompat] version probe failed: {ex.Message}");
        }

        _scavPlayer = Resolve("Together.ScavPlayer");
        _bodyToPlayer = _scavPlayer?.GetField("BodyToPlayerDict", BindingFlags.Public | BindingFlags.Static);
        _getPersistentId = _scavPlayer?.GetMethod("GetPersistentId", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);

        var woundPatch = Resolve("Together.PlayerCamera_ApplyWoundItem_MultiplayerPatch");
        _lastWoundItemUser = woundPatch?.GetField("last_wounditem_user", BindingFlags.Public | BindingFlags.Static);

        var netBody = Resolve("Together.NetBody");
        var medicalSync = Resolve("Together.MedicalSync");
        if (netBody != null)
            _forceHealth = medicalSync?.GetMethod("ForceHealth", BindingFlags.Public | BindingFlags.Static, null, new[] { netBody }, null);
        _getNetBody = Resolve("Together.Util_MPExtensions")
            ?.GetMethod("GetNetBody", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Body) }, null);

        var useItemPatch = Resolve("Together.Body_UseItem_MultiplayerPatch");
        ServerRequestUseItem = useItemPatch != null ? AccessTools.Method(useItemPatch, "Server_RequestUseItem") : null;
        ClientRequestUseItemRelay = useItemPatch != null ? AccessTools.Method(useItemPatch, "Client_RequestUseItemRelay") : null;

        RegisterMinigameTypes();
    }

    /// <summary>本 mod 注册进 Together 小游戏类型表的类型数（启动报告用）。</summary>
    public static int RegisteredMinigames { get; private set; }

    /// <summary>注册失败或跳过的原因；为空表示成功。</summary>
    public static string MinigameRegistration { get; private set; } = "not attempted";

    /// <summary>
    /// Together 在自己的 Awake 里扫描「当时已加载的程序集」，为所有非抽象 Minigame 子类按类名排序分配 byte 编号
    /// （MinigameMPManager.minigame_ids）。BepInEx 的加载顺序是 Together → CUCoreLib → 本 mod，
    /// 本 mod 的小游戏不在表里，Together 的 StartMinigame Postfix 调用 GetMinigameTypeId 时抛 KeyNotFoundException，
    /// Postfix 后半段（记录当前小游戏、通知服务器）被跳过。
    ///
    /// 这里把本程序集里的 Minigame 子类按完整类名排序，从「现有最大编号 + 1」开始追加。
    /// 两端安装相同的 mod 集合时编号一致；已在表里的类型不重复添加。版本不匹配时跳过。
    /// </summary>
    private static void RegisterMinigameTypes()
    {
        if (!VersionMatches)
        {
            MinigameRegistration = $"skipped: Together {VersionText} != {ExpectedVersion}";
            return;
        }
        try
        {
            var manager = Resolve("Together.MinigameMPManager");
            var field = manager?.GetField("minigame_ids", BindingFlags.NonPublic | BindingFlags.Static);
            var table = field?.GetValue(null);
            if (table == null)
            {
                MinigameRegistration = "skipped: minigame_ids not initialized";
                return;
            }

            var tableType = table.GetType();
            var tryGet = tableType.GetMethods().FirstOrDefault(m =>
                m.Name == "TryGet" && m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType == typeof(Type));
            var add = tableType.GetMethod("Add", new[] { typeof(Type), typeof(byte) });
            var forward = tableType.GetField("_forward", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(table) as IDictionary;
            if (tryGet == null || add == null || forward == null)
            {
                MinigameRegistration = "skipped: unexpected TwoWayDictionary shape";
                return;
            }

            int next = 0;
            foreach (DictionaryEntry e in forward)
                if (e.Value is byte b && b + 1 > next) next = b + 1;

            var ours = typeof(TogetherCompat).Assembly.GetTypes()
                .Where(t => t.IsClass && !t.IsAbstract && typeof(Minigame).IsAssignableFrom(t))
                .OrderBy(t => t.FullName, StringComparer.Ordinal)
                .ToList();

            foreach (var type in ours)
            {
                var args = new object?[] { type, null };
                if ((bool)tryGet.Invoke(table, args)!) continue;
                // 255 是 Together 的「无小游戏」哨兵值（ScavPlayer.minigame_current_type == byte.MaxValue）。
                if (next >= byte.MaxValue)
                {
                    MinigameRegistration = $"partial: id space exhausted at {type.Name}";
                    return;
                }
                add.Invoke(table, new object[] { type, (byte)next });
                Plugin.Log.LogInfo($"[TogetherCompat] registered minigame '{type.Name}' as id {next}.");
                next++;
                RegisteredMinigames++;
            }
            MinigameRegistration = "";
        }
        catch (Exception ex)
        {
            MinigameRegistration = "failed: " + ex.Message;
            Plugin.Log.LogWarning($"[TogetherCompat] minigame registration failed: {ex}");
        }
    }

    public static IEnumerable<string> DescribeForReport()
    {
        if (!Available)
        {
            yield return "together    : not installed (solo only)";
            yield break;
        }
        yield return $"together    : version={VersionText} expected={ExpectedVersion} match={VersionMatches}";
        yield return $"together api: players={PlayerLookupReady} healer={HealerLookupReady} healthPush={HealthPushReady} " +
                     $"useItemHook={ServerRequestUseItem != null} relayHook={ClientRequestUseItemRelay != null}";
        yield return $"together minigames: registered={RegisteredMinigames} " +
                     (string.IsNullOrEmpty(MinigameRegistration) ? "ok" : MinigameRegistration);
    }

    /// <summary>最近一次肢体用物品的施救者（Together 在主机执行 ForceApplyWoundItem 前写入）。</summary>
    public static Body? LastWoundItemUser
    {
        get
        {
            try { return _lastWoundItemUser?.GetValue(null) as Body; }
            catch (Exception ex)
            {
                Plugin.Log.LogDebug($"[TogetherCompat] last_wounditem_user read failed: {ex.Message}");
                return null;
            }
        }
    }

    /// <summary>主机修改了 HealthSync 覆盖的字段后立即下发，不等约 0.91 秒的周期包。</summary>
    public static void PushHealth(Body body)
    {
        if (body == null || !HealthPushReady || !MedicalExecution.IsRunning || !MedicalExecution.IsAuthority) return;
        try
        {
            var nb = _getNetBody!.Invoke(null, new object[] { body });
            if (nb != null) _forceHealth!.Invoke(null, new[] { nb });
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[TogetherCompat] ForceHealth failed: {ex.Message}");
        }
    }

    /// <summary>当前在线玩家的 (持久 id, Body)。持久 id 与 Together 每玩家存档目录名一致。</summary>
    public static List<KeyValuePair<string, Body>> Players()
    {
        var result = new List<KeyValuePair<string, Body>>();
        if (!PlayerLookupReady) return result;
        try
        {
            if (_bodyToPlayer!.GetValue(null) is not IDictionary dict) return result;
            foreach (DictionaryEntry e in dict)
            {
                if (e.Key is not Body body || body == null || e.Value == null) continue;
                var pid = _getPersistentId!.Invoke(e.Value, null) as string;
                if (!string.IsNullOrEmpty(pid)) result.Add(new KeyValuePair<string, Body>(pid!, body));
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[TogetherCompat] enumerate players failed: {ex.Message}");
        }
        return result;
    }

    public static string? PidOf(Body body)
    {
        if (body == null) return null;
        foreach (var kv in Players())
            if (kv.Value == body) return kv.Key;
        return null;
    }

    public static Body? BodyOf(string pid)
    {
        if (string.IsNullOrEmpty(pid)) return null;
        foreach (var kv in Players())
            if (string.Equals(kv.Key, pid, StringComparison.Ordinal)) return kv.Value;
        return null;
    }

    private static Type? Resolve(string fullName)
    {
        try
        {
            var type = MultiplayerApi.KrokMpAssembly?.GetType(fullName, throwOnError: false);
            return type ?? AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType(fullName, throwOnError: false))
                .FirstOrDefault(t => t != null);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[TogetherCompat] resolve '{fullName}' failed: {ex.Message}");
            return null;
        }
    }
}
