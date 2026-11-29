using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using CUCoreLib.Data;
using HarmonyLib;
using UnityEngine;
using CUTarkovMedicalMod.Core;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 力百汀系统。
/// 复合型广谱抗生素，用于治疗细菌感染。
/// 液体药品，容器 2ml，每次使用 2ml（1 次）。
/// 效果：抵抗力+80（ImmunityBonusManager）持续5分钟；1分钟内每个肢体感染线性减少40%（到60%）。
/// 副作用：心情-3；第5/7/10分钟各有5%概率呕吐。
/// 模式：物品栏饮用（useAction），基于抗生素模式。
/// </summary>
public static class LibatineItemSystem
{
    public const string ItemKey = "libatine";
    public const string BaseGameItemId = "bruisekit";
    public const string LiquidId = "libatine_liquid";

    public static string DisplayName => I18n.Tr("libatine.name");
    public static string Description => I18n.Tr("libatine.desc");

    private const float TotalMl = 2f;        // 容器容量
    private const float MlPerUse = 2f;       // 每次使用量

    // 效果常量
    private const float ImmunityDuration = 300f;       // 5 分钟
    private const float InfectionReduceDuration = 60f; // 1 分钟
    internal const float InfectionTargetRatio = 0.6f;   // 减少到 60%（减少40%）

    // 副作用常量
    private const float HappinessCost = 3f;            // 心情 -3
    private const float VomitChance = 0.05f;           // 5% 概率

    // 银色
    internal static readonly Color SilverColor = new Color(0.75f, 0.75f, 0.78f, 1f);

    private static Sprite? _cachedIcon;

    public static bool IsLibatineRequest(MedicalGrantRequest request)
        => request.ItemKey.Equals(ItemKey, StringComparison.OrdinalIgnoreCase);

    public static void ConfigureSpawnedItem(Item item, MedicalGrantRequest request)
    {
        if (!IsLibatineRequest(request)) return;

        InjectMoodleIcon();

        item.id = ItemKey;
        item.SetCondition(1f);

        // 填充 WaterContainerItem
        var wat = item.GetComponent<WaterContainerItem>();
        if (wat != null)
        {
            wat.stack = new List<LiquidStack> { new LiquidStack(LiquidId, TotalMl) };
            wat.UpdateCondition();
        }
        else
        {
            wat = item.gameObject.AddComponent<WaterContainerItem>();
            wat.stack = new List<LiquidStack> { new LiquidStack(LiquidId, TotalMl) };
        }

        var marker = item.gameObject.GetComponent<LibatineItemMarker>();
        if (marker == null)
            marker = item.gameObject.AddComponent<LibatineItemMarker>();

        var icon = TryLoadIcon();
        if (icon != null)
        {
            var sr = item.gameObject.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                var adjusted = CreateSpriteMatchingBaseSize(icon.texture, sr.sprite, 2f);
                if (adjusted != null)
                {
                    adjusted.name = "libatine-icon";
                    sr.sprite = adjusted;
                }
                else
                {
                    sr.sprite = icon;
                }
            }
        }

        Plugin.Log.LogInfo($"[Libatine] Configured spawned item '{ItemKey}' (condition={item.condition}).");
    }

    /// <summary>
    /// 物品栏使用 — 饮用液体，消耗 2ml 并触发 onDrink 回调。
    /// </summary>
    [MedicalUse("libatine")]
    private static void LibatineUseAction(Body body, Item item)
    {
        if (!KrokMpHelper.ShouldApplyUseEffect(body, item)) return;

        try
        {
            var wat = item.GetComponent<WaterContainerItem>();
            if (wat == null)
            {
                Plugin.Log.LogWarning("[Libatine] WaterContainerItem not found on item!");
                return;
            }

            // 饮用消耗液体并调用 onDrink 回调
            wat.Drink(body, MlPerUse, "drink");
            PlayUseSound(item, "bottle");
            Plugin.Log.LogInfo($"[Libatine] Used {MlPerUse}ml, effects applied.");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[Libatine] Failed to use: {ex.Message}");
        }
    }

    private static AudioClip? _cachedUseSound;
    private static string? _cachedUseSoundName;

    private static void PlayUseSound(Item item, string soundName)
    {
        try
        {
            if (_cachedUseSound == null || _cachedUseSoundName != soundName)
            {
                var assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? Paths.PluginPath;
                var soundPath = Path.Combine(assemblyDir, "Framework", "Assets", $"{soundName}.wav");
                if (File.Exists(soundPath))
                {
                    _cachedUseSound = MedAudioCache.Get(soundPath);
                    if (_cachedUseSound != null)
                        _cachedUseSoundName = soundName;
                }
            }
            if (_cachedUseSound != null)
                Sound.Play(_cachedUseSound, item.transform.position, true);
        }
        catch (System.Exception ex) { Plugin.Log.LogWarning($"[Medical] ignored: {ex.Message}"); }
    }

    #region Liquid Registration

    /// <summary>
    /// 构建 Libatine 自定义液体信息（由 [MedicalLiquid] 注册器一次性注册）。
    /// </summary>
    [MedicalLiquid("libatine_liquid")]
    public static CUCoreLib.Data.CustomLiquidInfo BuildLiquidInfo()
    {
        var info = new CustomLiquidInfo
        {
            name = "Libatine",
            color = SilverColor,
            valuePerLiter = 70f,
            injectable = false,
            injectionSickness = 0f,
            healthUsable = false,
        };

        info.onDrink = delegate(float ml, Body body)
            {
                if (body == null) return;

                // === 立即效果 ===
                // 1) 抵抗力 +80 持续 5 分钟（通过 ImmunityBonusManager，支持多来源叠加）
                ImmunityBonusManager.AddBonus(body, 80f, ImmunityDuration, ItemKey);

                // 2) 心情 -3
                body.happiness = Mathf.Max(-100f, body.happiness - HappinessCost);

                // === 延迟效果（通过效果控制器处理）===
                // - 1分钟内每个肢体感染线性减少40%（到60%）
                // - 第5/7/10分钟各有5%概率呕吐
                LibatineEffectController.Attach(body).Activate();

                Plugin.Log.LogInfo($"[Libatine] Effects applied: immunity+80 for {ImmunityDuration}s, infection reduce {InfectionTargetRatio:P0} over {InfectionReduceDuration}s, happiness-{HappinessCost}.");
            };

        return info;
    }

    #endregion

    #region Icon

    internal static Sprite? TryLoadIcon()
    {
        if (_cachedIcon != null) return _cachedIcon;

        try
        {
            var assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? Paths.PluginPath;
            var assetDir = Path.Combine(assemblyDir, "Framework", "Assets");
            var iconPath = Path.Combine(assetDir, "libatine.png");
            bool found = File.Exists(iconPath);

            if (!found)
            {
                iconPath = Path.Combine(assetDir, "augmentin.webp");
                found = File.Exists(iconPath);
                if (!found) return null;
            }

            var bytes = File.ReadAllBytes(iconPath);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(texture, bytes, false)) return null;

            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;

            _cachedIcon = Sprite.Create(texture,
                new Rect(0, 0, texture.width, texture.height),
                new Vector2(0.5f, 0.5f), 32f);
            _cachedIcon.name = "libatine-icon";
            return _cachedIcon;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Failed to load Libatine icon: {ex.Message}");
            return null;
        }
    }

    private static Sprite? CreateSpriteMatchingBaseSize(Texture2D texture, Sprite? baseSprite, float sizeMultiplier = 1f)
    {
        if (texture == null) return null;
        if (baseSprite == null)
            return Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                new Vector2(0.5f, 0.5f), 32f / sizeMultiplier);

        var baseRect = baseSprite.rect;
        var basePpu = baseSprite.pixelsPerUnit > 0f ? baseSprite.pixelsPerUnit : 32f;
        var widthScale = baseRect.width > 0f ? texture.width / baseRect.width : 1f;
        var heightScale = baseRect.height > 0f ? texture.height / baseRect.height : 1f;
        var dominantScale = Mathf.Max(1f, Mathf.Max(widthScale, heightScale));
        return Sprite.Create(texture,
            new Rect(0, 0, texture.width, texture.height),
            new Vector2(0.5f, 0.5f), basePpu * dominantScale / sizeMultiplier);
    }

    public static Sprite? TryGetLibatineIcon() => TryLoadIcon();

    public static void InjectMoodleIcon()
    {
        var icon = TryGetLibatineIcon();
        if (icon == null) return;

        try
        {
            var manager = MoodleManager.main;
            if (manager == null) return;

            var iconsField = typeof(MoodleManager).GetField("icons",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (iconsField == null) return;

            var icons = iconsField.GetValue(manager) as Dictionary<string, Sprite>;
            if (icons == null) return;

            if (!icons.ContainsKey(ItemKey))
                icons[ItemKey] = icon;
        }
        catch (System.Exception ex) { Plugin.Log.LogWarning($"[Medical] ignored: {ex.Message}"); }
    }

    #endregion
}

/// <summary>
/// 力百汀物品标记组件。
/// </summary>
public sealed class LibatineItemMarker : MonoBehaviour
{
    public string itemKey = LibatineItemSystem.ItemKey;
    public string displayName = LibatineItemSystem.DisplayName;
    public string description = LibatineItemSystem.Description;
}

/// <summary>
/// 力百汀效果控制器。
/// 1) 1分钟内每个肢体感染线性减少40%（到60%）。
/// 2) 第5/7/10分钟各有5%概率呕吐。
/// 3) 效果结束时清除抵抗力加成。
/// </summary>
[MedicalEffect("libatine")]
public sealed class LibatineEffectController : MonoBehaviour, IMedicalEffectController
{
    public string EffectId => "libatine";
    public Newtonsoft.Json.Linq.JObject CaptureState() => CUTarkovMedicalMod.Core.MedicalStateSerializer.Capture(this);
    public void RestoreState(Newtonsoft.Json.Linq.JObject state) => CUTarkovMedicalMod.Core.MedicalStateSerializer.Restore(this, state);
    public void ActivateOrRefresh() => Activate();
    private Body? _body;
    private float _timer;

    // 感染减少
    private Dictionary<Limb, float> _initialInfections = new();
    private bool _infectionReduceActive;
    private float _infectionReduceRemaining;

    // 呕吐时间点（秒）
    private static readonly float[] VomitTimes = { 300f, 420f, 600f }; // 5min, 7min, 10min
    private bool[] _vomitChecked = { false, false, false };

    // 总持续时间（10分钟 + 余量）
    private const float TotalDuration = 620f;

    public static LibatineEffectController Attach(Body body)
    {
        var controller = body.gameObject.GetComponent<LibatineEffectController>();
        if (controller == null)
            controller = body.gameObject.AddComponent<LibatineEffectController>();
        controller._body = body;
        return controller;
    }

    public void Activate()
    {
        _timer = 0f;
        _infectionReduceActive = true;
        _infectionReduceRemaining = 60f; // 1 分钟
        _vomitChecked[0] = false;
        _vomitChecked[1] = false;
        _vomitChecked[2] = false;

        // 记录每个肢体的初始感染值
        _initialInfections.Clear();
        if (_body != null && _body.limbs != null)
        {
            foreach (var limb in _body.limbs)
            {
                if (limb == null || limb.dismembered) continue;
                _initialInfections[limb] = limb.infectionAmount;
            }
        }

        enabled = true;
        Plugin.Log.LogInfo("[Libatine] Effect controller activated: infection reduce 60s, vomit checks at 5/7/10min.");
    }

    private void Awake() => enabled = false;

    private void Update()
    {
        if (_body == null)
        {
            enabled = false;
            return;
        }

        _timer += Time.deltaTime;

        // === 感染线性减少 ===
        if (_infectionReduceActive)
        {
            _infectionReduceRemaining -= Time.deltaTime;
            float progress = Mathf.Clamp01(1f - _infectionReduceRemaining / 60f);

            foreach (var kvp in _initialInfections)
            {
                var limb = kvp.Key;
                if (limb == null || limb.dismembered) continue;
                float initial = kvp.Value;
                float target = initial * LibatineItemSystem.InfectionTargetRatio;
                limb.infectionAmount = Mathf.Lerp(initial, target, progress);
            }

            if (_infectionReduceRemaining <= 0f)
            {
                _infectionReduceActive = false;
                // 确保最终值精确为60%
                foreach (var kvp in _initialInfections)
                {
                    var limb = kvp.Key;
                    if (limb == null || limb.dismembered) continue;
                    limb.infectionAmount = kvp.Value * LibatineItemSystem.InfectionTargetRatio;
                }
                Plugin.Log.LogInfo("[Libatine] Infection reduce complete (60s -> 60%).");
            }
        }

        // === 延迟呕吐检查 ===
        for (int i = 0; i < VomitTimes.Length; i++)
        {
            if (!_vomitChecked[i] && _timer >= VomitTimes[i])
            {
                _vomitChecked[i] = true;
                float roll = UnityEngine.Random.value;
                Plugin.Log.LogInfo($"[Libatine] Vomit check at {VomitTimes[i] / 60f:F0}min: roll={roll:F3}, threshold={0.05f}");
                if (roll < 0.05f)
                {
                    try
                    {
                        _body.vomiter?.Vomit();
                        Plugin.Log.LogInfo($"[Libatine] Vomiting triggered (5% chance at {VomitTimes[i] / 60f:F0}min).");
                    }
                    catch (Exception ex)
                    {
                        Plugin.Log.LogWarning($"[Libatine] Vomit failed: {ex.Message}");
                    }
                }
            }
        }

        // === 结束 ===
        if (_timer >= TotalDuration)
        {
            if (_body != null)
                ImmunityBonusManager.ClearBonus(_body, LibatineItemSystem.ItemKey);
            enabled = false;
            Plugin.Log.LogInfo("[Libatine] All effects ended.");
        }
    }

    private void OnDisable()
    {
        // 清除抵抗力加成
        if (_body != null)
            ImmunityBonusManager.ClearBonus(_body, LibatineItemSystem.ItemKey);
    }
}

/// <summary>
/// 修改力百汀物品悬浮提示。
/// </summary>
[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.ItemHoverDescription))]
public static class LibatineHoverPatch
{
    [HarmonyPostfix]
    public static void Postfix(Item item, ref ValueTuple<string, string> __result)
    {
        if (item == null) return;

        var marker = item.GetComponent<LibatineItemMarker>();
        if (marker == null) return;
        if (item.Stats?.rec == null || !item.Stats.rec.recognizable) return;

        __result.Item1 = marker.displayName;
        HoverDescriptionHelper.StripEffectsWhenNotExpanded(ref __result);
    }
}
