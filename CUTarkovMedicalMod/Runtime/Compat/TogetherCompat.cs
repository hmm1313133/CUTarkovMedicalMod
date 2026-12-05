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
    /// <summary>
    /// 最低支持的 Together 版本。5.5.5 是 v0.6 的开发基线；5.5.6 已核对（mod 依赖的 25 个反射成员
    /// 全部存在，<c>TwoWayDictionary</c> 的 <c>_forward</c> / <c>TryGet</c> / <c>Add</c> 结构未变）。
    ///
    /// 判定规则是「不低于此版本即视为兼容」而不是逐版本白名单：Together 的小版本升级只加功能，
    /// 不改我们反射的那几个内部成员；真正会破坏形状的大改由 <see cref="RegisterMinigameTypes"/>
    /// 里的逐项形状检查兜底（拿不到 <c>_forward</c> / <c>TryGet</c> / <c>Add</c> 就跳过并记日志）。
    /// 低于此版本仍跳过，因为那些版本的成员名不同。
    /// </summary>
    public const string MinVersion = "5.5.5";

    /// <summary>旧常量名保留给引用它的测试与文档。</summary>
    public const string ExpectedVersion = MinVersion;

    private static bool _initialized;
    private static Type? _scavPlayer;
    private static FieldInfo? _bodyToPlayer;
    private static MethodInfo? _getPersistentId;
    private static FieldInfo? _lastWoundItemUser;
    private static FieldInfo? _applyingOnLimb;
    private static FieldInfo? _applyingItem;
    private static MethodInfo? _forceHealth;
    private static MethodInfo? _getNetBody;

    public static bool Available { get; private set; }
    public static string VersionText { get; private set; } = "unavailable";
    public static bool VersionMatches { get; private set; }
    public static bool PlayerLookupReady => _bodyToPlayer != null && _getPersistentId != null;
    public static bool HealerLookupReady => _lastWoundItemUser != null;
    public static bool HealthPushReady => _forceHealth != null && _getNetBody != null;

    /// <summary>
    /// 版本号比较：actual 是否不低于 minimum。
    /// 按 major.minor.patch 逐段比较（缺省段按 0 算，带后缀时忽略后缀），
    /// 解析失败一律返回 false —— 宁可跳过小游戏注册，也不要在未知版本上乱注册。
    /// </summary>
    internal static bool IsAtLeast(string actual, string minimum)
    {
        if (string.IsNullOrWhiteSpace(actual) || string.IsNullOrWhiteSpace(minimum)) return false;
        var a = ParseVersion(actual);
        var b = ParseVersion(minimum);
        if (a == null || b == null) return false;
        for (int i = 0; i < 3; i++)
        {
            if (a[i] != b[i]) return a[i] > b[i];
        }
        return true;
    }

    /// <summary>取版本号的三段数字（major、minor、patch）；无法解析返回 null。</summary>
    private static int[]? ParseVersion(string text)
    {
        var parts = text.Trim().Split('.');
        if (parts.Length < 2) return null;
        if (!TryParseLeadingInt(parts[0], out int major)) return null;
        if (!TryParseLeadingInt(parts[1], out int minor)) return null;
        // 第三段可能缺失（"5.6"）或带后缀（"5.5.6-beta"）；缺失按 0 算。
        int patch = 0;
        if (parts.Length >= 3 && !TryParseLeadingInt(parts[2], out patch)) return null;
        return new[] { major, minor, patch };
    }

    /// <summary>解析形如 "6" 或 "6-beta" 的段：取开头的数字，解析不了返回 false。</summary>
    private static bool TryParseLeadingInt(string segment, out int value)
    {
        value = 0;
        int end = 0;
        while (end < segment.Length && char.IsDigit(segment[end])) end++;
        return end > 0 && int.TryParse(segment.Substring(0, end), out value);
    }

    /// <summary>
    /// Harmony 补丁目标（Together 的私有方法）。用 TargetMethod 返回 null 时 HarmonyX 会跳过该补丁类，
    /// 由 PatchAllIsolated 记录，不影响其他补丁。
    /// </summary>
    public static MethodBase? ServerRequestUseItem { get; private set; }
    public static MethodBase? ClientRequestUseItemRelay { get; private set; }

    /// <summary>ScavPlayer.OnDestroy：主机在这里把断线玩家的生命值存进内存（重连恢复用）。</summary>
    public static MethodBase? ScavPlayerOnDestroy { get; private set; }

    private static FieldInfo? _scavPlayerBody;
    private static FieldInfo? _lastPlayerStates;
    private static FieldInfo? _preserveSave;
    private static FieldInfo? _rules;
    private static FieldInfo? _rulesSavePlayerState;
    private static PropertyInfo? _rulesDisconnectShouldSave;
    private static PropertyInfo? _netBodyPlr;
    private static PropertyInfo? _netBodyIsPlayer;
    private static Type? _netBodyType;

    /// <summary>物品网络身份：ItemSync.TryGetItemSyncInfo(Item, out SyncInfo) 与按 id 反查。</summary>
    private static MethodInfo? _tryGetItemSyncInfoByItem;
    private static MethodInfo? _tryGetItemSyncInfoById;
    private static PropertyInfo? _syncInfoItem;
    private static PropertyInfo? _syncInfoSyncId;
    private static Type? _knetidType;

    /// <summary>
    /// MoveCommit 的提交状态字段（诊断用，只读）。
    /// SubmitLive 会在这些条件下**静默不提交**：
    /// <c>Busy()</c>（_throwing &gt; 0 或 _applying 或 _commit &gt; 0）、<c>_fromNet &gt; 0</c>、
    /// <c>_depth &gt; 0</c>（改为累积到手势）、<c>TryDescribe</c> 失败、<c>Guarded</c>、<c>Latched</c>。
    /// </summary>
    private static FieldInfo? _mcThrowing;
    private static FieldInfo? _mcApplying;
    private static FieldInfo? _mcCommit;
    private static FieldInfo? _mcFromNet;
    private static FieldInfo? _mcDepth;
    private static FieldInfo? _mcGuardFrame;
    private static MethodInfo? _mcHeldByItem;
    private static MethodInfo? _mcBusyByItem;

    public static bool ReconnectReady =>
        ScavPlayerOnDestroy != null && _scavPlayerBody != null && _lastPlayerStates != null &&
        _rulesDisconnectShouldSave != null && _netBodyPlr != null && _netBodyIsPlayer != null && _netBodyType != null;

    /// <summary>物品网络身份反射是否可用（手术包耐久按网络 id 同步依赖它）。</summary>
    public static bool ItemSyncReady =>
        _tryGetItemSyncInfoByItem != null && _tryGetItemSyncInfoById != null &&
        _syncInfoItem != null && _syncInfoSyncId != null && _knetidType != null;

    public static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;

        Available = MultiplayerApi.IsAvailable;
        if (!Available) return;

        try
        {
            VersionText = MultiplayerApi.KrokMpVersion?.ToString() ?? "unknown";
            // 向后兼容：不低于 MinVersion 即视为兼容，不再逐版本白名单。
            // 之前是 StartsWith(ExpectedVersion) 的单版本硬校验，Together 升到 5.5.6 后
            // 小游戏类型表整段被跳过，两端 StartMinigame 的 Postfix 抛 KeyNotFoundException
            // （实机日志 20+ 次），SERVER_MinigameStart 因此发不出去。
            VersionMatches = IsAtLeast(VersionText, MinVersion);
            if (!VersionMatches)
            {
                Plugin.Log.LogWarning($"[TogetherCompat] Together {VersionText} is older than the minimum " +
                                      $"supported {MinVersion}; minigame type registration will be skipped.");
            }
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
        _applyingOnLimb = woundPatch?.GetField("applying_on_limb", BindingFlags.Public | BindingFlags.Static);
        _applyingItem = woundPatch?.GetField("applying_item", BindingFlags.Public | BindingFlags.Static);

        var netBody = Resolve("Together.NetBody");
        var medicalSync = Resolve("Together.MedicalSync");
        if (netBody != null)
            _forceHealth = medicalSync?.GetMethod("ForceHealth", BindingFlags.Public | BindingFlags.Static, null, new[] { netBody }, null);
        _getNetBody = Resolve("Together.Util_MPExtensions")
            ?.GetMethod("GetNetBody", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Body) }, null);

        var useItemPatch = Resolve("Together.Body_UseItem_MultiplayerPatch");
        ServerRequestUseItem = useItemPatch != null ? AccessTools.Method(useItemPatch, "Server_RequestUseItem") : null;
        ClientRequestUseItemRelay = useItemPatch != null ? AccessTools.Method(useItemPatch, "Client_RequestUseItemRelay") : null;

        // 断线重连（ScavPlayer.OnDestroy → ServerMain.Server_LastPlayerStates → Body_Start_MultiplayerPatch）。
        ScavPlayerOnDestroy = _scavPlayer != null ? AccessTools.Method(_scavPlayer, "OnDestroy") : null;
        _scavPlayerBody = _scavPlayer?.GetField("body", BindingFlags.Public | BindingFlags.Instance);
        _lastPlayerStates = Resolve("Together.ServerMain")?.GetField("Server_LastPlayerStates", BindingFlags.Public | BindingFlags.Static);
        _preserveSave = Resolve("Together.SavesystemPatch")?.GetField("PreserveSave", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
        var multiplayer = Resolve("Together.Multiplayer");
        _rules = multiplayer?.GetField("rules", BindingFlags.Public | BindingFlags.Static);
        var rulesType = Resolve("Together.MultiplayerGameRules");
        _rulesSavePlayerState = rulesType?.GetField("SavePlayerState", BindingFlags.Public | BindingFlags.Instance);
        _rulesDisconnectShouldSave = rulesType?.GetProperty("DisconnectShouldSaveAnything", BindingFlags.Public | BindingFlags.Instance);
        _netBodyType = netBody;
        _netBodyPlr = netBody?.GetProperty("plr", BindingFlags.Public | BindingFlags.Instance);
        _netBodyIsPlayer = netBody?.GetProperty("IsPlayer", BindingFlags.Public | BindingFlags.Instance);

        // 物品网络身份（手术包耐久必须让主机按网络 id 扣自己那份物品）。
        var itemSync = Resolve("Together.ItemSync");
        var syncInfo = Resolve("Together.SyncInfo");
        _knetidType = Resolve("Together.knetid");
        if (itemSync != null && syncInfo != null && _knetidType != null)
        {
            _tryGetItemSyncInfoByItem = itemSync.GetMethod("TryGetItemSyncInfo",
                BindingFlags.Public | BindingFlags.Static, null,
                new[] { typeof(Item), syncInfo.MakeByRefType() }, null);
            _tryGetItemSyncInfoById = itemSync.GetMethod("TryGetItemSyncInfo",
                BindingFlags.Public | BindingFlags.Static, null,
                new[] { _knetidType, syncInfo.MakeByRefType() }, null);
            _syncInfoItem = syncInfo.GetProperty("item", BindingFlags.Public | BindingFlags.Instance);
            _syncInfoSyncId = syncInfo.GetProperty("syncId", BindingFlags.Public | BindingFlags.Instance);
        }

        // MoveCommit 提交状态（诊断用，只读；不调用任何会改变状态的方法）。
        var moveCommit = Resolve("Together.MoveCommit");
        if (moveCommit != null)
        {
            const BindingFlags sf = BindingFlags.NonPublic | BindingFlags.Static;
            _mcThrowing = moveCommit.GetField("_throwing", sf);
            _mcApplying = moveCommit.GetField("_applying", sf);
            _mcCommit = moveCommit.GetField("_commit", sf);
            _mcFromNet = moveCommit.GetField("_fromNet", sf);
            _mcDepth = moveCommit.GetField("_depth", sf);
            _mcGuardFrame = moveCommit.GetField("_guardFrame", sf);
            _mcHeldByItem = moveCommit.GetMethod("Held",
                BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(Item) }, null);
            _mcBusyByItem = moveCommit.GetMethod("Busy",
                BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(Item) }, null);
        }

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
            MinigameRegistration = $"skipped: Together {VersionText} is older than minimum {MinVersion}";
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
        yield return $"together    : version={VersionText} min={MinVersion} match={VersionMatches}";
        yield return $"together api: players={PlayerLookupReady} healer={HealerLookupReady} healthPush={HealthPushReady} " +
                     $"useItemHook={ServerRequestUseItem != null} relayHook={ClientRequestUseItemRelay != null} " +
                     $"reconnect={ReconnectReady}";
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

    /// <summary>
    /// 在代码里启动带 limb 字段的原版小游戏（例如器官手术的注射环节用的 SyringeMinigame）时调用。
    ///
    /// Together 的 StartMinigame Prefix 对「有目标肢体」的小游戏要求本次来自伤口用物品
    /// （PlayerCamera_ApplyWoundItem_MultiplayerPatch.applying_on_limb 非空），否则直接拦截
    /// （MinigameBase_StartMinigame_MultiplayerPatch.cs:72-82）。从手术菜单接着打开的注射不经过 ApplyWoundItem，
    /// 于是被拦截、currentMinigame 一直为空，注射环节「直接退出」（v0.6 双端日志：injection exited before any dose）。
    /// 这里在 StartMinigame 前后临时写入并还原这两个字段，效果与玩家把物品拖到伤口上相同。
    /// </summary>
    public static void StartLimbMinigame(Minigame minigame, Limb limb, Item? item)
    {
        if (MinigameBase.main == null) return;
        if (!MedicalExecution.IsRunning || _applyingOnLimb == null)
        {
            MinigameBase.main.StartMinigame(minigame, item);
            return;
        }
        object? prevLimb = null, prevItem = null;
        try
        {
            prevLimb = _applyingOnLimb.GetValue(null);
            prevItem = _applyingItem?.GetValue(null);
            _applyingOnLimb.SetValue(null, limb);
            _applyingItem?.SetValue(null, item);
            MinigameBase.main.StartMinigame(minigame, item);
        }
        finally
        {
            try
            {
                _applyingOnLimb.SetValue(null, prevLimb);
                _applyingItem?.SetValue(null, prevItem);
            }
            catch (Exception ex) { Plugin.Log.LogWarning($"[TogetherCompat] restore wound-item scope failed: {ex.Message}"); }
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

    /// <summary>
    /// ScavPlayer.OnDestroy 的 Prefix 用：与 Together 的判断一致（世界中、body 非空、规则允许断线保存），
    /// 返回这个玩家的 Body 与持久 id。
    /// </summary>
    public static bool TryGetDisconnectingPlayer(object scavPlayer, out Body? body, out string? pid)
    {
        body = null;
        pid = null;
        if (!ReconnectReady || scavPlayer == null || IsPreserveSave()) return false;
        try
        {
            var rules = _rules?.GetValue(null);
            if (rules == null || !(bool)_rulesDisconnectShouldSave!.GetValue(rules)!) return false;
            body = _scavPlayerBody!.GetValue(scavPlayer) as Body;
            if (body == null) return false;
            pid = _getPersistentId?.Invoke(scavPlayer, null) as string;
            return !string.IsNullOrEmpty(pid);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogDebug($"[TogetherCompat] disconnect probe failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Body.Start 的 Prefix 用：Together 的 Body_Start_MultiplayerPatch 是否会用内存状态恢复这个玩家
    /// （是玩家、规则保存生命值、不是 PreserveSave、Server_LastPlayerStates 里有它的 pid）。
    /// 跨层的读档分支（TryLoadBodyOnly）走 CUCoreLib 存档，不需要这里处理，但也一并返回 true：
    /// 那条路径读档会覆盖我们写回的状态，结果仍以存档为准。
    /// </summary>
    public static bool WillRestoreSavedPlayer(Body body, out string? pid)
    {
        pid = null;
        if (!ReconnectReady || body == null || IsPreserveSave()) return false;
        try
        {
            var rules = _rules?.GetValue(null);
            if (rules == null || _rulesSavePlayerState == null || !(bool)_rulesSavePlayerState.GetValue(rules)!) return false;
            var nb = body.GetComponent(_netBodyType!);
            if (nb == null || !(bool)_netBodyIsPlayer!.GetValue(nb)!) return false;
            var plr = _netBodyPlr!.GetValue(nb);
            if (plr == null) return false;
            pid = _getPersistentId?.Invoke(plr, null) as string;
            if (string.IsNullOrEmpty(pid)) return false;
            return _lastPlayerStates!.GetValue(null) is IDictionary states && states.Contains(pid!);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogDebug($"[TogetherCompat] restore probe failed: {ex.Message}");
            return false;
        }
    }

    private static bool IsPreserveSave()
    {
        try { return _preserveSave != null && (bool)_preserveSave.GetValue(null)!; }
        catch (Exception ex)
        {
            Plugin.Log.LogDebug($"[TogetherCompat] PreserveSave read failed: {ex.Message}");
            return false;
        }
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

    /// <summary>
    /// 物品的 Together 网络 id（ushort，0 表示拿不到）。
    /// 客机扣手术包耐久时必须用它让主机定位自己那份物品实例：两端物品是两个对象，
    /// 按本地引用无法对应。
    /// </summary>
    public static ushort ItemSyncIdOf(Item item)
    {
        if (item == null || !ItemSyncReady) return 0;
        try
        {
            var args = new object?[] { item, null };
            if (!(bool)_tryGetItemSyncInfoByItem!.Invoke(null, args)!) return 0;
            if (args[1] == null) return 0;
            var id = _syncInfoSyncId!.GetValue(args[1]);
            // knetid 是 ushort 的包装结构，取其 id 字段。
            if (id == null) return 0;
            var field = _knetidType!.GetField("id", BindingFlags.Public | BindingFlags.Instance);
            if (field == null) return 0;
            var raw = field.GetValue(id);
            return raw is ushort u ? u : (ushort)0;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogDebug($"[TogetherCompat] ItemSyncIdOf failed: {ex.Message}");
            return 0;
        }
    }

    /// <summary>按网络 id 取本机的物品实例（主机扣耐久时用）。</summary>
    public static Item? ItemOfSyncId(long syncId)
    {
        if (syncId <= 0 || syncId > ushort.MaxValue || !ItemSyncReady) return null;
        try
        {
            var knetid = Activator.CreateInstance(_knetidType!, (ushort)syncId);
            var args = new object?[] { knetid, null };
            if (!(bool)_tryGetItemSyncInfoById!.Invoke(null, args)!) return null;
            return args[1] == null ? null : _syncInfoItem!.GetValue(args[1]) as Item;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogDebug($"[TogetherCompat] ItemOfSyncId failed: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// MoveCommit 当前的提交状态描述（纯只读诊断）。
    /// 用来判断一次丢弃 / 拾取为什么没有提交给主机：SubmitLive 在
    /// Busy() / _fromNet &gt; 0 / _depth &gt; 0 / TryDescribe 失败 / Guarded / Latched 时都会静默退出。
    /// </summary>
    public static string DescribeMoveCommitState(Item? item)
    {
        try
        {
            int throwing = _mcThrowing?.GetValue(null) is int t ? t : -1;
            bool applying = _mcApplying?.GetValue(null) is bool a && a;
            int commit = _mcCommit?.GetValue(null) is int c ? c : -1;
            int fromNet = _mcFromNet?.GetValue(null) is int f ? f : -1;
            int depth = _mcDepth?.GetValue(null) is int d ? d : -1;
            int guardFrame = _mcGuardFrame?.GetValue(null) is int g ? g : -1;

            // Busy() 的判定：_throwing > 0 || _applying || _commit > 0
            bool busy = throwing > 0 || applying || commit > 0;

            string itemPart = "item=null";
            if (item != null)
            {
                bool held = _mcHeldByItem?.Invoke(null, new object?[] { item }) is bool h && h;
                bool busyItem = _mcBusyByItem?.Invoke(null, new object?[] { item }) is bool b && b;
                itemPart = $"held={held} busyItem={busyItem} syncId={ItemSyncIdOf(item)}";
            }

            return $"busy={busy}(throwing={throwing},applying={applying},commit={commit}) " +
                   $"fromNet={fromNet} depth={depth} guardFrame={guardFrame} frame={UnityEngine.Time.frameCount} {itemPart}";
        }
        catch (Exception ex)
        {
            return $"probe failed: {ex.Message}";
        }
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
