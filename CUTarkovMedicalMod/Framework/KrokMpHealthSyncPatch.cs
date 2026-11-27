using System;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 补丁 KrokMP 的 CharacterHealthStateSyncPacket.Apply 方法。
///
/// Together 客机本地执行医疗效果，保护本地技能和活跃效果字段，
/// 防止主机尚未收到最新推送时的旧健康包撤销本地结果。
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

        var together = KrokMpHelper.IsTogetherInstalled;
        var packetType = AccessTools.TypeByName(together
            ? "Together.CharacterHealthStateSyncPacket"
            : "KrokoshaCasualtiesMP.CharacterHealthStateSyncPacket");
        if (packetType == null)
        {
            Plugin.Log.LogInfo("[KrokMpHealthSyncPatch] CharacterHealthStateSyncPacket type not found, skipping.");
            return;
        }

        _netBodyType = AccessTools.TypeByName(together ? "Together.NetBody" : "KrokoshaCasualtiesMP.NetBody");

        // 补丁 Apply(Body body) -- 直接接收 Body 参数的方法
        var applyBodyMethod = AccessTools.Method(packetType, "Apply", new[] { typeof(Body) });
        if (applyBodyMethod != null)
        {
            harmony.Patch(applyBodyMethod,
                prefix: new HarmonyMethod(typeof(KrokMpHealthSyncPatch), nameof(Apply_Body_Prefix)),
                postfix: new HarmonyMethod(typeof(KrokMpHealthSyncPatch), nameof(Apply_Body_Postfix)),
                transpiler: new HarmonyMethod(typeof(KrokMpHealthSyncPatch), nameof(ProtectLocalMindwipe)));
            Plugin.Log.LogInfo("[KrokMpHealthSyncPatch] Patched CharacterHealthStateSyncPacket.Apply(Body).");
        }
        else
        {
            Plugin.Log.LogWarning("[KrokMpHealthSyncPatch] Apply(Body) method not found.");
        }

        // 补丁 Apply(NetBody npc) -- 接收 NetBody 参数的方法（客户端接收同步包时可能调用此重载）
        if (_netBodyType != null && applyBodyMethod == null)
        {
            var applyNetBodyMethod = AccessTools.Method(packetType, "Apply", new[] { _netBodyType, typeof(bool) })
                ?? AccessTools.Method(packetType, "Apply", new[] { _netBodyType });
            if (applyNetBodyMethod != null)
            {
                harmony.Patch(applyNetBodyMethod,
                    prefix: new HarmonyMethod(typeof(KrokMpHealthSyncPatch), nameof(Apply_NetBody_Prefix)),
                    postfix: new HarmonyMethod(typeof(KrokMpHealthSyncPatch), nameof(Apply_NetBody_Postfix)));
                Plugin.Log.LogInfo("[KrokMpHealthSyncPatch] Patched CharacterHealthStateSyncPacket.Apply(NetBody).");
            }
        }

        var skillsPacket = AccessTools.TypeByName(together
            ? "Together.CharacterSkillsStateSyncPacket"
            : "KrokoshaCasualtiesMP.CharacterSkillsStateSyncPacket");
        var applySkills = skillsPacket == null ? null : AccessTools.Method(skillsPacket, "Apply", new[] { typeof(Body) });
        if (applySkills != null)
            harmony.Patch(applySkills, prefix: new HarmonyMethod(typeof(KrokMpHealthSyncPatch), nameof(ApplySkillsPrefix)));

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
        // 主机已执行权威医疗效果；客机恢复本地预测字段会破坏双方健康一致性。
        if (!KrokMpHelper.IsTogetherInstalled && !KrokMpHelper.IsHost && !KrokMpHelper.IsServer) return true;
        if (__0 is not Body body) return true;

        var localBody = PlayerCamera.main?.body;
        if (body != localBody) return true;

        _hasSavedBrain = HasLocalBrainAuthority(body);
        if (_hasSavedBrain) _savedBrain = body.brainHealth;

        if (body.skills != null)
        {
            _savedStr = body.skills.STR; _savedRes = body.skills.RES; _savedInt = body.skills.INT;
            _savedExpStr = body.skills.expSTR; _savedExpRes = body.skills.expRES; _savedExpInt = body.skills.expINT;
            _hasSavedSkills = true;
        }

        if (!HasActiveMedicalEffects(body) && body.mindWipe == null) return true;

        // 保存被医疗效果直接修改的字段，Apply 后恢复
        _savedFibrillationForced = body.fibrillationForced;
        _savedFibrillationProgress = body.fibrillationProgress;
        _savedStimulantMultiplier = body.stimulantMultiplier;
        _savedJumpSpeed = body.jumpSpeed;
        _savedBloodVolume = body.bloodVolume;
        _savedHunger = body.hunger;
        _savedThirst = body.thirst;
        SaveLimbFields(body);
        MedicalFieldProtection.Save(body);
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
        if (__0 is not Body bodyCheck) return;
        if (bodyCheck != PlayerCamera.main?.body) return;
        if (_hasSavedBrain)
        {
            bodyCheck.brainHealth = _savedBrain;
            _hasSavedBrain = false;
        }
        if (_hasSavedSkills && bodyCheck.skills != null)
        {
            bodyCheck.skills.STR = _savedStr; bodyCheck.skills.RES = _savedRes; bodyCheck.skills.INT = _savedInt;
            bodyCheck.skills.expSTR = _savedExpStr; bodyCheck.skills.expRES = _savedExpRes; bodyCheck.skills.expINT = _savedExpInt;
            bodyCheck.skills.UpdateExpBoundaries();
            _hasSavedSkills = false;
        }
        if (!_hasSavedFields) return;
        if (__0 is not Body body) return;
        if (body != PlayerCamera.main?.body) return;

        body.fibrillationForced = _savedFibrillationForced;
        body.fibrillationProgress = _savedFibrillationProgress;
        body.stimulantMultiplier = _savedStimulantMultiplier;
        body.jumpSpeed = _savedJumpSpeed;
        body.bloodVolume = _savedBloodVolume;
        body.hunger = _savedHunger;
        body.thirst = _savedThirst;
        RestoreLimbFields(body);
        MedicalFieldProtection.Restore(body);
        var pk = body.GetComponent<Painkillers>();
        if (pk != null) pk.opiateAmount = _savedOpiateAmount;

        _hasSavedFields = false;
    }

    // 被保护的字段
    private static bool ApplySkillsPrefix(object __0) =>
        !KrokMpHelper.IsTogetherInstalled || !KrokMpHelper.IsClient ||
        __0 is not Body body || body != PlayerCamera.main?.body;

    private static bool _hasSavedFields;
    private static Body? _localBrainAuthorityBody;
    private static bool _hasSavedBrain;
    private static float _savedBrain;
    internal static void MarkLocalBrainChange(Body body)
    {
        if (body == PlayerCamera.main?.body)
            _localBrainAuthorityBody = body;
    }

    internal static bool HasLocalBrainAuthority(Body body) =>
        _localBrainAuthorityBody != null && body == _localBrainAuthorityBody &&
        body == PlayerCamera.main?.body && KrokMpHelper.IsTogetherInstalled && KrokMpHelper.IsClient;
    private static System.Collections.Generic.IEnumerable<CodeInstruction> ProtectLocalMindwipe(
        System.Collections.Generic.IEnumerable<CodeInstruction> instructions)
    {
        var destroy = AccessTools.Method(typeof(UnityEngine.Object), nameof(UnityEngine.Object.Destroy), new[] { typeof(UnityEngine.Object) });
        var guardedDestroy = AccessTools.Method(typeof(KrokMpHealthSyncPatch), nameof(DestroySyncedComponent));
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(destroy))
                instruction.operand = guardedDestroy;
            yield return instruction;
        }
    }

    private static void DestroySyncedComponent(UnityEngine.Object target)
    {
        if (KrokMpHelper.IsTogetherInstalled && KrokMpHelper.IsMultiplayer &&
            target is MindwipeScript mindwipe && mindwipe.GetComponent<Body>() == PlayerCamera.main?.body)
            return;
        UnityEngine.Object.Destroy(target);
    }
    private static bool _savedFibrillationForced;
    private static float _savedFibrillationProgress;
    private static float _savedStimulantMultiplier;
    private static float _savedJumpSpeed;
    private static float _savedBloodVolume;
    private static float _savedHunger;
    private static float _savedThirst;
    private static bool _hasSavedSkills;
    private static int _savedStr, _savedRes, _savedInt;
    private static float _savedExpStr, _savedExpRes, _savedExpInt;
    private static int _pendingStr, _pendingRes, _pendingInt;
    private static float _pendingExpStr, _pendingExpRes, _pendingExpInt;
    private static readonly float[] _savedBleed = new float[32];
    private static readonly float[] _savedPain = new float[32];
    private static readonly float[] _savedSkin = new float[32];
    private static readonly float[] _savedMuscle = new float[32];

    private static void SaveLimbFields(Body body)
    {
        if (body == null || body.limbs == null) return;
        for (int i = 0; i < body.limbs.Length && i < 32; i++)
        {
            var l = body.limbs[i];
            if (l == null) continue;
            _savedBleed[i] = l.bleedAmount;
            _savedPain[i] = l.pain;
            _savedSkin[i] = l.skinHealth;
            _savedMuscle[i] = l.muscleHealth;
        }
    }

    private static void RestoreLimbFields(Body body)
    {
        if (body == null || body.limbs == null) return;
        for (int i = 0; i < body.limbs.Length && i < 32; i++)
        {
            var l = body.limbs[i];
            if (l == null) continue;
            l.bleedAmount = _savedBleed[i];
            l.pain = _savedPain[i];
            l.skinHealth = _savedSkin[i];
            l.muscleHealth = _savedMuscle[i];
        }
    }
    private static float _savedOpiateAmount;

    /// <summary>
    /// Apply(NetBody npc) 的 Prefix：同样的选择性保护逻辑。
    /// </summary>
    private static bool Apply_NetBody_Prefix(object __0)
    {
        if (!KrokMpHelper.IsMultiplayer) return true;
        if (!KrokMpHelper.IsTogetherInstalled && !KrokMpHelper.IsHost && !KrokMpHelper.IsServer) return true;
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
    private static bool HasActiveMedicalEffects(Body body)
    {
        if (body == null) return false;

        foreach (var kv in Eff.ControllerTypes)
        {
            foreach (var comp in body.GetComponents(kv.Value))
            {
                if (comp is MonoBehaviour mb && mb.enabled)
                    return true;
            }
        }
        return false;
    }
}
