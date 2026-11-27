using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

[HarmonyPatch(typeof(Item), "Start")]
internal static class NetworkItemLifecycle
{
    private static MethodInfo? _ensureRegistered;

    [HarmonyPostfix]
    private static void AfterStart(Item __instance)
    {
        if (__instance == null || !__instance.gameObject.activeInHierarchy ||
            !KrokMpHelper.IsTogetherInstalled || !KrokMpHelper.IsMultiplayer ||
            !(KrokMpHelper.IsHost || KrokMpHelper.IsServer) ||
            !ConsoleSpawnPatch.IsCustomItemKey(__instance.id)) return;
        _ensureRegistered ??= AccessTools.Method(AccessTools.TypeByName("Together.NetObjectRegistry"),
            "Server_EnsureItemIsNetworkRegistered", new[] { typeof(GameObject) });
        if (_ensureRegistered == null) return;
        try { _ensureRegistered.Invoke(null, new object[] { __instance.gameObject }); }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[NetworkItemLifecycle] Registration failed for '{__instance.id}': {ex.GetBaseException().Message}");
        }
    }
}
