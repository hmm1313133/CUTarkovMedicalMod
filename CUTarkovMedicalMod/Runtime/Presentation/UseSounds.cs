using CUTarkovMedicalMod.Core;
using CUTarkovMedicalMod.Core.Effects;
using CUTarkovMedicalMod.Framework;
using UnityEngine;

namespace CUTarkovMedicalMod.Runtime.Presentation;

/// <summary>
/// 物品使用音效。只由施救者本机调用（调用方先判定 HealerIsLocal），主机不会替客户端的操作出声。
/// </summary>
internal static class UseSounds
{
    /// <summary>
    /// <see cref="EffectSpec.InjectorSound"/> 走注射器音效；空字符串不播放；
    /// 其他值是 Framework/Assets 下的 wav 文件名（不含扩展名），在 position 以 2D 播放（v0.5 PlayUseSound 写法）。
    /// </summary>
    public static void Play(string sound, Vector3 position)
    {
        if (string.IsNullOrEmpty(sound)) return;
        if (sound == EffectSpec.InjectorSound)
        {
            InjectorSound.Play();
            return;
        }
        try
        {
            var clip = MedicalAssets.GetAudio(sound + ".wav");
            if (clip != null) Sound.Play(clip, position, true);
        }
        catch (System.Exception ex)
        {
            Plugin.Log.LogWarning($"[UseSounds] '{sound}' failed: {ex.Message}");
        }
    }

    /// <summary>原版音效名（例如 "splint"），在 position 播放。</summary>
    public static void PlayVanilla(string sound, Vector3 position)
    {
        try { Sound.Play(sound, position); }
        catch (System.Exception ex) { Plugin.Log.LogWarning($"[UseSounds] vanilla '{sound}' failed: {ex.Message}"); }
    }
}
