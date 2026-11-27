using System;
using System.Collections.Generic;
using CUCoreLib.Networking;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 客机本地执行医疗效果；主机按网络实例消耗物品，健康由独立通道回传。
/// </summary>
internal static class MedicalUseRequestSync
{
    internal const bool Enabled = true;
    private const string Channel = "cutarkov.medical.use";
    private static readonly Dictionary<string, float> LastRequest = new(StringComparer.OrdinalIgnoreCase);

    internal static void Install()
    {
        try
        {
            MultiplayerApi.RegisterServerHandler(Channel, OnServerRequest);
            Plugin.Log.LogInfo("[MedicalUseSync] Installed server handler.");
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[MedicalUseSync] install failed: {ex.Message}"); }
    }

    internal static class UseItemPatch
    {
        private static bool Prefix(Body __instance, Item item)
        {
            try
            {
                if (!KrokMpHelper.IsMultiplayer) return true;
                if (KrokMpHelper.IsHost || KrokMpHelper.IsServer) return true;
                if (item == null || !ConsoleSpawnPatch.IsCustomMedicalItem(item.id)) return true;
                if (!KrokMpHelper.ShouldApplyUseEffect(__instance, item)) return true;
                if (item.condition <= 0f) return true;

                if (!LastRequest.TryGetValue(item.id, out var last) || Time.unscaledTime - last > 1f)
                {
                    LastRequest[item.id] = Time.unscaledTime;
                    var pid = EffectSyncNetwork.GetLocalPlayerPidPublic();
                    if (!string.IsNullOrEmpty(pid))
                    {
                        MultiplayerApi.SendToServer(Channel, new JObject
                        {
                            ["pid"] = pid,
                            ["item"] = item.id,
                            ["sid"] = GetSyncId(item) ?? ""
                        });
                        Plugin.Log.LogInfo($"[MedicalUseSync] requested use '{item.id}'.");
                    }
                }
                return true; // 客机本地执行效果；服务器只负责消耗物品/记录
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[MedicalUseSync] client request failed: {ex.Message}");
                return true;
            }
        }
    }

    internal static void OnTogetherServerRequest(JToken payload) => OnServerRequest(payload);

    private static JToken? OnServerRequest(JToken payload)
    {
        try
        {
            var pid = payload["pid"]?.ToString() ?? "";
            var itemId = payload["item"]?.ToString() ?? "";
            if (string.IsNullOrEmpty(pid) || string.IsNullOrEmpty(itemId) ||
                !ConsoleSpawnPatch.IsCustomMedicalItem(itemId)) return null;

            var body = EffectSyncNetwork.FindBodyByPid(pid);
            if (body == null)
            {
                Plugin.Log.LogWarning($"[MedicalUseSync] body not found for pid={pid}.");
                return null;
            }

            var sid = payload["sid"]?.ToString() ?? "";
            var item = !string.IsNullOrEmpty(sid) ? FindWorldItemBySyncId(sid, itemId) : FindItem(body, itemId);
            if (item == null)
            {
                if (string.IsNullOrEmpty(sid)) item = FindWorldItemNear(body, itemId);
                if (item == null)
                {
                    Plugin.Log.LogWarning($"[MedicalUseSync] item '{itemId}' not found on {pid} (inventory or ground).");
                    return null;
                }
                Plugin.Log.LogInfo($"[MedicalUseSync] consumed ground '{itemId}' near {pid}.");
            }
            if (item.condition <= 0f) return null;

            // 客机本地执行效果；服务器只消耗对应物品，避免重复执行 useAction。
            try { UnityEngine.Object.Destroy(item.gameObject); } catch { }
            Plugin.Log.LogInfo($"[MedicalUseSync] server consumed '{itemId}' for {pid} (client-authoritative effect).");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[MedicalUseSync] server apply failed: {ex}");
        }
        return null;
    }

    private static string? GetSyncId(Item item)
    {
        try
        {
            var registry = AccessTools.TypeByName("Together.NetObjectRegistry");
            var getter = registry == null ? null : AccessTools.Method(registry, "GetSyncInfo", new[] { typeof(Component) });
            var sync = getter?.Invoke(null, new object[] { item });
            if (sync == null) return null;
            var netId = AccessTools.Property(sync.GetType(), "syncId")?.GetValue(sync);
            if (netId == null) return null;
            var raw = AccessTools.Field(netId.GetType(), "id")?.GetValue(netId);
            return raw is ushort value && value != 0
                ? value.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
        }
        catch { return null; }
    }

    private static Item? FindWorldItemBySyncId(string sid, string id)
    {
        try
        {
            if (!ushort.TryParse(sid, out var value) || value == 0) return null;
            var registry = AccessTools.TypeByName("Together.NetObjectRegistry");
            var netIdType = AccessTools.TypeByName("Together.knetid");
            if (registry == null || netIdType == null) return null;
            var entries = AccessTools.Field(registry, "NetIdToSyncInfoDict")?.GetValue(null) as System.Collections.IDictionary;
            var key = Activator.CreateInstance(netIdType);
            AccessTools.Field(netIdType, "id")?.SetValue(key, value);
            if (entries == null || key == null || !entries.Contains(key)) return null;
            var sync = entries[key];
            var go = sync == null ? null : AccessTools.Field(sync.GetType(), "go")?.GetValue(sync) as GameObject;
            var item = go != null ? go.GetComponent<Item>() : null;
            return item != null && string.Equals(item.id, id, StringComparison.OrdinalIgnoreCase) ? item : null;
        }
        catch { }
        return null;
    }

    private static Item? FindWorldItemNear(Body body, string id)
    {
        try
        {
            var all = UnityEngine.Object.FindObjectsOfType<Item>();
            var pos = body.transform.position;
            Item? best = null;
            float bestDist = 36f; // 6 units
            foreach (var it in all)
            {
                if (it == null || !string.Equals(it.id, id, StringComparison.OrdinalIgnoreCase)) continue;
                if (it.GetComponentInParent<Body>() != null || it.GetComponentInParent<Container>() != null) continue;
                float d = (it.transform.position - pos).sqrMagnitude;
                if (d < bestDist) { bestDist = d; best = it; }
            }
            return best;
        }
        catch { return null; }
    }

    private static Item? FindItem(Body body, string id)
    {
        if (body == null) return null;
        try
        {
            if (body.slots != null)
            {
                for (int i = 0; i < body.slots.Length; i++)
                {
                    var slotItem = body.GetItem(i);
                    if (slotItem != null && string.Equals(slotItem.id, id, StringComparison.OrdinalIgnoreCase))
                        return slotItem;
                }
            }
            var items = body.GetComponentsInChildren<Item>(true);
            foreach (var it in items)
                if (it != null && string.Equals(it.id, id, StringComparison.OrdinalIgnoreCase)) return it;
        }
        catch { }
        return null;
    }
}
