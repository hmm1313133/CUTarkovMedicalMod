using System;
using HarmonyLib;
using UnityEngine.Audio;

namespace CUTarkovMedicalMod.Runtime.Presentation;

/// <summary>
/// 本机听觉增强（3-(b-TG)）。原版 PlayerCamera.HandleAmbientSound 每帧把混音器 "Volume" 重设为 muteTimeVolume，
/// 这里在它之后叠加一次增量：效果结束后下一帧自然恢复，不会逐帧累加。
/// v0.5 挂在 LateUpdate 上读取当前值再加 3dB，如果原版没有每帧重写会无限累加；改挂在原版写入点之后。
/// </summary>
[HarmonyPatch(typeof(PlayerCamera), "HandleAmbientSound")]
internal static class EffectHearingPatch
{
    private static bool _warned;

    private static void Postfix()
    {
        var db = EffectPresenter.HearingBoostDb;
        if (db <= 0f) return;
        try
        {
            AudioMixer? mixer = WorldGeneration.world != null && WorldGeneration.world.soundMixerGroup != null
                ? WorldGeneration.world.soundMixerGroup.audioMixer
                : null;
            if (mixer == null || !mixer.GetFloat("Volume", out var current)) return;
            mixer.SetFloat("Volume", current + db);
        }
        catch (Exception ex)
        {
            if (_warned) return;
            _warned = true;
            Plugin.Log.LogWarning($"[EffectHearing] mixer boost failed: {ex.Message}");
        }
    }
}
