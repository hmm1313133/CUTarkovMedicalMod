using System;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 补丁 KrokMP 的 CharacterHealthStateSyncPacket.Apply 方法。
///
/// 问题：KrokMP 主机每隔约 1 秒将所有身体状态（temperature/hunger/thirst/sicknessAmount/
/// weightOffset/brainHealth/heartRate 等）同步到客户端，覆盖客户端本地医疗效果控制器的修改。
/// 导致客户端使用针剂后效果每秒被重置。
///
/// 修复：当 Apply 的目标 body 是本地玩家身体且存在活跃的医疗效果控制器时，跳过同步。
/// 客户端是自己身体的权威，医疗效果在本地独立运行，不应被主机状态覆盖。
/// </summary>
public static class KrokMpHealthSyncPatch
{
    private static bool _installed;
    private static Type? _netBodyType;

    /// <summary>
    /// 安装补丁。仅在 KrokMP 已安装时生效。
    /// </summary>
    public static void Install(Harmony harmony)
    {
        if (_installed) return;

        var packetType = AccessTools.TypeByName("KrokoshaCasualtiesMP.CharacterHealthStateSyncPacket");
        if (packetType == null)
        {
            Plugin.Log.LogInfo("[KrokMpHealthSyncPatch] CharacterHealthStateSyncPacket type not found, skipping.");
            return;
        }

        _netBodyType = AccessTools.TypeByName("KrokoshaCasualtiesMP.NetBody");

        // 补丁 Apply(Body body) -- 直接接收 Body 参数的方法
        var applyBodyMethod = AccessTools.Method(packetType, "Apply", new[] { typeof(Body) });
        if (applyBodyMethod != null)
        {
            harmony.Patch(applyBodyMethod,
                prefix: new HarmonyMethod(typeof(KrokMpHealthSyncPatch), nameof(Apply_Body_Prefix)),
                postfix: new HarmonyMethod(typeof(KrokMpHealthSyncPatch), nameof(Apply_Body_Postfix)));
            Plugin.Log.LogInfo("[KrokMpHealthSyncPatch] Patched CharacterHealthStateSyncPacket.Apply(Body).");
        }
        else
        {
            Plugin.Log.LogWarning("[KrokMpHealthSyncPatch] Apply(Body) method not found.");
        }

        // 补丁 Apply(NetBody npc) -- 接收 NetBody 参数的方法（客户端接收同步包时可能调用此重载）
        if (_netBodyType != null)
        {
            var applyNetBodyMethod = AccessTools.Method(packetType, "Apply", new[] { _netBodyType });
            if (applyNetBodyMethod != null)
            {
                harmony.Patch(applyNetBodyMethod,
                    prefix: new HarmonyMethod(typeof(KrokMpHealthSyncPatch), nameof(Apply_NetBody_Prefix)),
                    postfix: new HarmonyMethod(typeof(KrokMpHealthSyncPatch), nameof(Apply_NetBody_Postfix)));
                Plugin.Log.LogInfo("[KrokMpHealthSyncPatch] Patched CharacterHealthStateSyncPacket.Apply(NetBody).");
            }
        }

        _installed = true;
    }

    /// <summary>
    /// Apply(Body body) 的 Prefix：当 body 是本地玩家身体时，选择性保护被医疗效果
    /// 直接修改的字段，但允许其他健康状态（hunger/thirst/temperature 等）正常同步。
    /// 
    /// 完全阻止同步会导致客户端与主机健康状态严重不同步（hunger/thirst 等差异积累）。
    /// 正确做法：保存医疗效果正在修改的字段 -> 允许 Apply -> 恢复被保护的字段。
    /// </summary>
    private static bool Apply_Body_Prefix(object __0)
    {
        if (!KrokMpHelper.IsMultiplayer) return true;
        if (__0 is not Body body) return true;

        var localBody = PlayerCamera.main?.body;
        if (body != localBody) return true;

        if (!HasActiveMedicalEffects(body)) return true;

        // 保存被医疗效果直接修改的字段，Apply 后恢复
        _savedFibrillationForced = body.fibrillationForced;
        _savedFibrillationProgress = body.fibrillationProgress;
        _savedStimulantMultiplier = body.stimulantMultiplier;
        _savedJumpSpeed = body.jumpSpeed;
        _savedBloodVolume = body.bloodVolume;
        _savedOpiateAmount = 0f;
        var pk = body.GetComponent<Painkillers>();
        if (pk != null) _savedOpiateAmount = pk.opiateAmount;
        _hasSavedFields = true;

        return true; // 允许 Apply 执行
    }

    /// <summary>
    /// Apply 后恢复被医疗效果保护的字段。
    /// </summary>
    private static void Apply_Body_Postfix(object __0)
    {
        if (!_hasSavedFields) return;
        if (__0 is not Body body) return;
        if (body != PlayerCamera.main?.body) return;

        body.fibrillationForced = _savedFibrillationForced;
        body.fibrillationProgress = _savedFibrillationProgress;
        body.stimulantMultiplier = _savedStimulantMultiplier;
        body.jumpSpeed = _savedJumpSpeed;
        body.bloodVolume = _savedBloodVolume;
        var pk = body.GetComponent<Painkillers>();
        if (pk != null) pk.opiateAmount = _savedOpiateAmount;

        _hasSavedFields = false;
    }

    // 被保护的字段
    private static bool _hasSavedFields;
    private static bool _savedFibrillationForced;
    private static float _savedFibrillationProgress;
    private static float _savedStimulantMultiplier;
    private static float _savedJumpSpeed;
    private static float _savedBloodVolume;
    private static float _savedOpiateAmount;

    /// <summary>
    /// Apply(NetBody npc) 的 Prefix：同样的选择性保护逻辑。
    /// </summary>
    private static bool Apply_NetBody_Prefix(object __0)
    {
        if (!KrokMpHelper.IsMultiplayer) return true;
        if (__0 == null) return true;

        Body? body = null;
        try
        {
            if (__0 is Component comp)
                body = comp.GetComponent<Body>();
        }
        catch { }

        if (body == null) return true;
        if (body != PlayerCamera.main?.body) return true;
        if (!HasActiveMedicalEffects(body)) return true;

        _savedFibrillationForced = body.fibrillationForced;
        _savedFibrillationProgress = body.fibrillationProgress;
        _savedStimulantMultiplier = body.stimulantMultiplier;
        _savedJumpSpeed = body.jumpSpeed;
        _savedBloodVolume = body.bloodVolume;
        _savedOpiateAmount = 0f;
        var pk = body.GetComponent<Painkillers>();
        if (pk != null) _savedOpiateAmount = pk.opiateAmount;
        _hasSavedFields = true;

        return true;
    }

    private static void Apply_NetBody_Postfix(object __0)
    {
        if (!_hasSavedFields) return;
        if (__0 == null) return;

        Body? body = null;
        try { if (__0 is Component comp) body = comp.GetComponent<Body>(); } catch { }
        if (body == null) return;
        if (body != PlayerCamera.main?.body) return;

        body.fibrillationForced = _savedFibrillationForced;
        body.fibrillationProgress = _savedFibrillationProgress;
        body.stimulantMultiplier = _savedStimulantMultiplier;
        body.jumpSpeed = _savedJumpSpeed;
        body.bloodVolume = _savedBloodVolume;
        var pk = body.GetComponent<Painkillers>();
        if (pk != null) pk.opiateAmount = _savedOpiateAmount;

        _hasSavedFields = false;
    }

    /// <summary>
    /// 检查 body 上是否有活跃（enabled）的医疗效果控制器。
    /// 使用 Eff.ControllerTypes 中注册的所有效果控制器类型。
    /// </summary>
    private static float _hasEffectsCacheTime = -1f;
    private static bool _hasEffectsCacheResult;

    private static bool HasActiveMedicalEffects(Body body)
    {
        if (body == null) return false;

        // 缓存 0.5s，避免每次同步事件都遍历 19 个控制器类型
        var now = Time.time;
        if (now - _hasEffectsCacheTime < 0.5f) return _hasEffectsCacheResult;
        _hasEffectsCacheTime = now;

        _hasEffectsCacheResult = false;
        foreach (var kv in Eff.ControllerTypes)
        {
            var comp = body.GetComponent(kv.Value);
            if (comp is MonoBehaviour mb && mb.enabled)
            {
                _hasEffectsCacheResult = true;
                break;
            }
        }
        return _hasEffectsCacheResult;
    }
}
