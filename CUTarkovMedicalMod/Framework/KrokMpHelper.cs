using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Bootstrap;
using CUCoreLib.Networking;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 多人模式状态封装。优先使用 Together 5.x，旧版 KrokMP 通过 CUCoreLib 回退。
/// 保留原类名以避免影响医疗与武器模组的现有调用方。
/// </summary>
public static class KrokMpHelper
{
    private const string KrokMpGuid = "KrokoshaCasualtiesMP";
    private const string TogetherGuid = "CasualtiesMP";
    private static readonly Dictionary<string, PropertyInfo> TogetherProperties = new();
    private static Type? _togetherNetType;
    private static bool _isKrokMpInstalledCache;
    private static bool _isKrokMpInstalledChecked;

    private static float _shouldSpawnLootCacheTime = -999f;
    private static bool _shouldSpawnLootCache = true;
    private const float ShouldSpawnLootCacheInterval = 2f;

    private static Type? TogetherNetType
    {
        get
        {
            if (_togetherNetType == null)
                _togetherNetType = AccessTools.TypeByName("Together.Net");
            return _togetherNetType;
        }
    }

    /// <summary>Together 是否已安装。其 BepInEx GUID 为 CasualtiesMP。</summary>
    public static bool IsTogetherInstalled =>
        Chainloader.PluginInfos.ContainsKey(TogetherGuid) && TogetherNetType != null;

    private static bool TryGetTogetherState(string propertyName, out bool value)
    {
        value = false;
        var type = TogetherNetType;
        if (type == null) return false;
        try
        {
            if (!TogetherProperties.TryGetValue(propertyName, out var property))
            {
                property = AccessTools.Property(type, propertyName);
                TogetherProperties[propertyName] = property;
            }
            if (property == null) return false;
            value = (bool)property.GetValue(null, null);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>兼容旧调用方：Together 或旧版 KrokMP 任一已安装即返回 true。</summary>
    public static bool IsKrokMpInstalled
    {
        get
        {
            if (IsTogetherInstalled) return true;
            if (!_isKrokMpInstalledChecked)
            {
                _isKrokMpInstalledChecked = true;
                _isKrokMpInstalledCache = Chainloader.PluginInfos.ContainsKey(KrokMpGuid);
            }
            return _isKrokMpInstalledCache;
        }
    }

    /// <summary>多人模式是否正在运行。</summary>
    public static bool IsMultiplayer
    {
        get
        {
            if (IsTogetherInstalled)
                return TryGetTogetherState("IsRunning", out var running) && running;
            return MultiplayerApi.IsRunning;
        }
    }

    /// <summary>当前是否为 Together 主机，或旧版 KrokMP 主机。</summary>
    public static bool IsHost
    {
        get
        {
            if (IsTogetherInstalled)
                return IsMultiplayer && TryGetTogetherState("IsHost", out var host) && host;
            return MultiplayerApi.IsHost;
        }
    }

    /// <summary>当前是否为服务器（包括 Together 专用服务器）。</summary>
    public static bool IsServer
    {
        get
        {
            if (IsTogetherInstalled)
                return IsMultiplayer && TryGetTogetherState("IsServer", out var server) && server;
            return MultiplayerApi.IsServer;
        }
    }

    /// <summary>当前是否为非主机客户端。</summary>
    public static bool IsClient
    {
        get
        {
            if (IsTogetherInstalled)
                return IsMultiplayer && TryGetTogetherState("IsClient", out var client) && client;
            return MultiplayerApi.IsClient;
        }
    }

    /// <summary>当前是否已连接到多人游戏。</summary>
    public static bool IsConnected
    {
        get
        {
            if (IsTogetherInstalled)
                return IsMultiplayer && TryGetTogetherState("IsConnected", out var connected) && connected;
            return MultiplayerApi.IsClient || MultiplayerApi.IsHost;
        }
    }

    /// <summary>
    /// 是否应该执行 useAction 效果。
    /// 单机模式：始终返回 true。
    /// 多人模式：仅当 body 是本地玩家身体 AND 物品在本地 inventory 中才返回 true。
    /// 用于过滤 Together/KrokMP 同步的 phantom UseItem 调用。
    /// </summary>
    public static bool ForceAuthoritativeUse;

    public static bool ShouldApplyUseEffect(Body body, Item item)
    {
        if (ForceAuthoritativeUse) return true;
        if (!IsKrokMpInstalled || !IsMultiplayer) return true;
        if (IsTogetherInstalled) return MedicalAuthorityService.Ready && (IsHost || IsServer);

        // 旧 KrokMP 主机必须执行所有经原生通道转发的权威 UseItem，包括远程玩家身体。
        // 其他客机只预测自己的使用；Together 保持其原有本地身体权威策略。
        if (!IsTogetherInstalled && (KrokMpHelper.IsHost || KrokMpHelper.IsServer)) return true;
        var localBody = PlayerCamera.main?.body;
        if (body != localBody) return false;

        if (body?.slots == null || item == null) return false;

        // 地面物品不在背包槽位里，但通过径向菜单拖拽使用时仍应对本地玩家生效。
        if (PlayerCamera.main != null && PlayerCamera.main.dragItem == item) return true;

        // 检查物品是否在 body.slots 或 Container 子级中
        var itemTransform = item.transform;
        for (int i = 0; i < body.slots.Length; i++)
        {
            if (!body.HoldingItem(i)) continue;
            var slotItem = body.GetItem(i);
            if (slotItem == item) return true;

            // 检查 Container 子级
            var slotTransform = slotItem?.transform;
            if (slotTransform != null)
            {
                for (int j = 0; j < slotTransform.childCount; j++)
                {
                    if (slotTransform.GetChild(j) == itemTransform) return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// 是否应该执行世界掉落生成。
    /// 单机模式：始终返回 true。
    /// 多人模式：仅服务器返回 true（服务器负责世界生成和物品掉落，联机模组同步给客户端）。
    /// </summary>
    public static bool ShouldSpawnLoot
    {
        get
        {
            // 性能优化：缓存 2 秒，避免每帧对每个 BuildingEntity 重复检查
            var now = Time.time;
            if (now - _shouldSpawnLootCacheTime < ShouldSpawnLootCacheInterval)
                return _shouldSpawnLootCache;
            _shouldSpawnLootCacheTime = now;

            if (!IsKrokMpInstalled) { _shouldSpawnLootCache = true; return true; }
            if (!IsMultiplayer) { _shouldSpawnLootCache = true; return true; }
            _shouldSpawnLootCache = IsHost || IsServer;
            return _shouldSpawnLootCache;
        }
    }

}
