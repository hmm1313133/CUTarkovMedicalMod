using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework
{
    /// <summary>
    /// R1E 兴奋剂注射器 - 22 世纪军用注射器。
    /// 即时心情 +15；3 分钟内线性恢复大脑完整度 +30、创伤 -40；1 分钟内线性恢复患病 -65、听力损失 -50。
    /// 副作用：延迟 30 秒后饱食度每秒 -1、体重每秒 -0.04kg，持续 1 分钟；延迟 2 分钟后有 30% 概率心脏纤颤 +81（1 分钟线性）。
    /// </summary>
    public static class R1EItemSystem
    {
        internal const string ItemKey = "r1e";
        internal const string BaseGameItemId = "syringe";
        internal const int ItemValue = 19;  // 所有针剂中第 2 高（Mule=20 最高）

        internal static string DisplayName => I18n.Tr("r1e.name");
        internal static string Description => I18n.Tr("r1e.desc");

        // ── 正面效果 ──
        internal const float TotalDuration = 180f;          // 总持续 3 分钟
        internal const float MoodBoost = 15f;                // 即时心情 +15
        internal const float BrainHealTotal = 30f;          // 大脑完整度 +30 / 180s
        internal const float TraumaHealTotal = 40f;         // 创伤 -40 / 180s
        internal const float SicknessHealTotal = 65f;       // 患病 -65 / 60s
        internal const float HearingHealTotal = 50f;        // 听力损失 -50 / 60s
        internal const float SicknessHealDuration = 60f;     // 1 分钟
        internal const float HearingHealDuration = 60f;      // 1 分钟

        // 中风治疗
        internal const float StrokeHealTotal = 200f;         // 中风 -200
        internal const float StrokeHealDuration = 300f;      // 5 分钟

        // ── 副作用 ──
        internal const float SideEffectDelay = 30f;          // 30 秒延迟
        internal const float HungerDrainPerSec = 1f;         // 饱食度 -1/s
        internal const float WeightDrainPerSec = 0.04f;      // 体重 -0.04kg/s
        internal const float SideEffectDuration = 60f;       // 持续 1 分钟

        // ── 心脏纤颤 ──
        internal const float FibrillationDelay = 120f;       // 2 分钟延迟
        internal const float FibrillationChance = 0.20f;     // 20% 概率
        internal const float FibrillationAdd = 10f;          // 心脏纤颤 +10

        private static Sprite? _cachedIcon;

        // ────────────────────────────────────────────────────────────
        //  使用效果
        // ────────────────────────────────────────────────────────────

        private static void R1EUseAction(Body body, Item item)
        {
            if (!KrokMpHelper.ShouldApplyUseEffect(body, item)) return;

            InjectorSound.Play();
            Plugin.Log.LogInfo("R1E useAction invoked by game native system.");

            var ctrl = body.gameObject.GetComponent<R1EEffectController>();
            if (ctrl == null)
                ctrl = body.gameObject.AddComponent<R1EEffectController>();
            ctrl.Activate(body);

            try { body.DropItem(item); } catch { }
            UnityEngine.Object.Destroy(item.gameObject);

            Plugin.Log.LogInfo("Applied R1E: military stimulant activated.");
        }

        // ────────────────────────────────────────────────────────────
        //  配置发放的物品实例
        // ────────────────────────────────────────────────────────────

        public static void ConfigureSpawnedItem(Item item, MedicalGrantRequest request)
        {
            if (!IsR1ERequest(request)) return;

            EnsureRegisteredInItemTable();

            item.id = ItemKey;
            item.SetCondition(1f);

            var marker = item.gameObject.GetComponent<R1EItemMarker>();
            if (marker == null)
                marker = item.gameObject.AddComponent<R1EItemMarker>();

            var icon = TryLoadIcon();
            if (icon != null)
            {
                var sr = item.gameObject.GetComponent<SpriteRenderer>();
                if (sr != null)
                {
                    var adjusted = CreateSpriteMatchingBaseSize(icon.texture, sr.sprite);
                    if (adjusted != null)
                    {
                        adjusted.name = ItemKey + "-icon";
                        sr.sprite = adjusted;
                    }
                    else
                    {
                        sr.sprite = icon;
                    }
                }
            }
        }

        internal static bool IsR1ERequest(MedicalGrantRequest request)
            => request.ItemKey.Equals(ItemKey, StringComparison.OrdinalIgnoreCase);

        // ────────────────────────────────────────────────────────────
        //  ItemInfo 注册
        // ────────────────────────────────────────────────────────────

        public static bool EnsureRegisteredInItemTable()
        {
            try
            {
                var globalItemsField = typeof(Item).GetField("GlobalItems",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (globalItemsField == null) return false;

                var map = globalItemsField.GetValue(null) as System.Collections.IDictionary;
                if (map == null) return false;

                if (map.Contains(ItemKey)) return true;

                ItemInfo? clone = null;
                if (map.Contains(BaseGameItemId))
                {
                    var source = map[BaseGameItemId] as ItemInfo;
                    clone = CloneItemInfo(source);
                }
                if (clone == null)
                    clone = CreateFallbackItemInfo();

                clone.fullName = DisplayName;
                clone.description = Description;
                clone.category = "ModStim";
                clone.weight = 0.1f;
                clone.value = ItemValue;
                clone.usable = true;
                clone.usableOnLimb = false;
                clone.usableWithLMB = false;
                clone.combineable = true;
                clone.destroyAtZeroCondition = true;
                clone.scaleWeightWithCondition = false;
                clone.tags = MergeTags(clone.tags, "drug,medicine,medical,stim,combine,craft");
                clone.SetTags();

                var useMethod = typeof(R1EItemSystem).GetMethod(
                    nameof(R1EUseAction),
                    BindingFlags.Static | BindingFlags.NonPublic);
                if (useMethod != null)
                {
                    clone.useAction = (ItemInfo.Use)Delegate.CreateDelegate(
                        typeof(ItemInfo.Use), useMethod);
                }
                clone.useLimbAction = null;

                map[ItemKey] = clone;
                Plugin.Log.LogInfo("Registered R1E ItemInfo with custom useAction delegate.");
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Failed to register R1E: {ex.Message}");
                return false;
            }
        }

        // ────────────────────────────────────────────────────────────
        //  辅助方法
        // ────────────────────────────────────────────────────────────

        private static ItemInfo CreateFallbackItemInfo()
        {
            var info = new ItemInfo
            {
                fullName = DisplayName,
                description = Description,
                category = "ModStim",
                usable = true,
                usableOnLimb = false,
                usableWithLMB = false,
                combineable = true,
                destroyAtZeroCondition = true,
                scaleWeightWithCondition = false,
                weight = 0.1f,
                value = ItemValue,
                tags = "drug,medicine,medical,stim,combine,craft",
                rec = new Recognition(13)
            };
            info.SetTags();
            return info;
        }

        private static ItemInfo CloneItemInfo(ItemInfo? source)
        {
            if (source == null) return CreateFallbackItemInfo();

            var clone = new ItemInfo
            {
                fullName = source.fullName,
                description = source.description,
                category = source.category,
                slotRotation = source.slotRotation,
                usable = source.usable,
                usableOnLimb = source.usableOnLimb,
                rotSpeed = source.rotSpeed,
                useAction = source.useAction,
                useLimbAction = source.useLimbAction,
                destroyAtZeroCondition = source.destroyAtZeroCondition,
                weight = source.weight,
                scaleWeightWithCondition = source.scaleWeightWithCondition,
                onlyHoldInHands = source.onlyHoldInHands,
                autoAttack = source.autoAttack,
                usableWithLMB = source.usableWithLMB,
                wearable = source.wearable,
                wearableCanBeHeld = source.wearableCanBeHeld,
                desiredWearLimb = source.desiredWearLimb,
                wearSlotId = source.wearSlotId,
                wearableArmor = source.wearableArmor,
                wearableIsolation = source.wearableIsolation,
                wearableHitDurabilityLossMultiplier = source.wearableHitDurabilityLossMultiplier,
                jumpHeightMultChange = source.jumpHeightMultChange,
                combineable = source.combineable,
                ignoreDepression = source.ignoreDepression,
                value = source.value,
                wearableVisualOffset = source.wearableVisualOffset,
                tags = source.tags,
                decayInfo = source.decayInfo,
                decayMinutes = source.decayMinutes,
                rec = new Recognition(13),
                qualities = source.qualities
            };
            clone.SetTags();
            return clone;
        }

        private static string MergeTags(string existing, string additions)
        {
            if (string.IsNullOrWhiteSpace(existing)) return additions;
            var merged = existing;
            foreach (var tag in additions.Split(','))
            {
                var t = tag.Trim();
                if (t.Length > 0 && merged.IndexOf(t, StringComparison.OrdinalIgnoreCase) < 0)
                    merged += "," + t;
            }
            return merged;
        }

        internal static Sprite? TryLoadIcon()
        {
            if (_cachedIcon != null) return _cachedIcon;

            try
            {
                var assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? Paths.PluginPath;
                var assetDir = Path.Combine(assemblyDir, "Framework", "Assets");
                var iconPath = Path.Combine(assetDir, "r1e.png");
                if (!File.Exists(iconPath))
                {
                    iconPath = Path.Combine(assetDir, "r1e.webp");
                    if (!File.Exists(iconPath)) return null;
                }

                var bytes = File.ReadAllBytes(iconPath);
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(texture, bytes, false)) return null;

                texture.filterMode = FilterMode.Bilinear;
                texture.wrapMode = TextureWrapMode.Clamp;

                _cachedIcon = Sprite.Create(texture,
                    new Rect(0, 0, texture.width, texture.height),
                    new Vector2(0.5f, 0.5f), 32f);
                _cachedIcon.name = ItemKey + "-icon";
                return _cachedIcon;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Failed to load R1E icon: {ex.Message}");
                return null;
            }
        }

        private static Sprite? CreateSpriteMatchingBaseSize(Texture2D texture, Sprite? baseSprite)
        {
            if (texture == null) return null;
            if (baseSprite == null)
            {
                return Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                    new Vector2(0.5f, 0.5f), 32f);
            }

            var baseRect = baseSprite.rect;
            var basePpu = baseSprite.pixelsPerUnit > 0f ? baseSprite.pixelsPerUnit : 32f;
            var widthScale = baseRect.width > 0f ? texture.width / baseRect.width : 1f;
            var heightScale = baseRect.height > 0f ? texture.height / baseRect.height : 1f;
            var dominantScale = Mathf.Max(1f, Mathf.Max(widthScale, heightScale));
            return Sprite.Create(texture,
                new Rect(0, 0, texture.width, texture.height),
                new Vector2(0.5f, 0.5f), basePpu * dominantScale);
        }
    }

    /// <summary>
    /// R1E 物品标记组件。
    /// </summary>
    public sealed class R1EItemMarker : MonoBehaviour
    {
        public string itemKey = R1EItemSystem.ItemKey;
        public string displayName = "R1E";
        public string description = "";
    }

    // ────────────────────────────────────────────────────────────
    //  效果控制器
    // ────────────────────────────────────────────────────────────

    /// <summary>
    /// R1E 效果控制器。
    /// 字段命名与 Eff.Ser/Eff.Res 兼容：
    ///   _phase (Phase)        -> d.p   阶段枚举
    ///   _phaseTimer (float)   -> d.pt  剩余时间
    ///   _elapsed (float)      -> d.el  已经过时间
    ///   _buffStarted (bool)   -> d.bs  纤颤掷骰已完成
    ///   _sideEffectActive(bool)->d.sa  纤颤正在生效
    ///   _buffRemaining(float)-> d.br  中风治疗剩余时间
    /// </summary>
    internal sealed class R1EEffectController : MonoBehaviour
    {
        private enum Phase { Idle, Active }

        private Body? _body;
        private Phase _phase = Phase.Idle;
        private float _phaseTimer;
        private float _elapsed;
        private float _buffRemaining;       // 中风治疗剩余时间（Eff 序列化为 d.br）
        private bool _buffStarted;         // 纤颤掷骰已完成（Eff 序列化为 d.bs）
        private bool _sideEffectActive;    // 纤颤正在生效（Eff 序列化为 d.sa）

        internal void Activate(Body body)
        {
            _body = body;
            _phase = Phase.Active;
            _phaseTimer = R1EItemSystem.TotalDuration;
            _buffRemaining = R1EItemSystem.StrokeHealDuration;
            _elapsed = 0f;
            _buffStarted = false;
            _sideEffectActive = false;

            // 即时心情 +15
            body.happiness = Mathf.Clamp(body.happiness + R1EItemSystem.MoodBoost, -100f, 100f);

            enabled = true;
        }

        private void Awake() => enabled = false;

        private void Update()
        {
            if (_body == null || _phase != Phase.Active)
            {
                StimBuffIndicator.HideBuff(R1EItemSystem.ItemKey);
                enabled = false;
                return;
            }

            var dt = Time.deltaTime;
            _phaseTimer -= dt;
            _elapsed += dt;
            _buffRemaining -= dt;

            // 中风治疗 -200 / 300s（持续整个生命周期，包括 _phaseTimer 归零后）
            _body.strokeAmount -= (R1EItemSystem.StrokeHealTotal / R1EItemSystem.StrokeHealDuration) * dt;

            // _phaseTimer 归零后，仅保留中风治疗和状态栏
            if (_phaseTimer > 0f)
            {
                // ── 正面效果（仅 _phaseTimer > 0 时）──

                // 大脑完整度 +30 / 180s
                _body.brainHealth += (R1EItemSystem.BrainHealTotal / R1EItemSystem.TotalDuration) * dt;

                // 显示"神经元快速再生"状态栏（游戏原生 brainGrowSickness > 0 触发 RNRS moodle）
                _body.brainGrowSickness = _phaseTimer;

                // 创伤 -40 / 180s
                _body.traumaAmount -= (R1EItemSystem.TraumaHealTotal / R1EItemSystem.TotalDuration) * dt;

                // 患病 -65 / 60s
                if (_elapsed < R1EItemSystem.SicknessHealDuration)
                {
                    _body.sicknessAmount -= (R1EItemSystem.SicknessHealTotal / R1EItemSystem.SicknessHealDuration) * dt;
                }

                // 听力损失 -50 / 60s
                if (_elapsed < R1EItemSystem.HearingHealDuration)
                {
                    _body.hearingLoss -= (R1EItemSystem.HearingHealTotal / R1EItemSystem.HearingHealDuration) * dt;
                }

                // ── 副作用 ──

                var sideEffectEnd = R1EItemSystem.SideEffectDelay + R1EItemSystem.SideEffectDuration;

                // 饱食度 -1/s（30s~90s）
                if (_elapsed >= R1EItemSystem.SideEffectDelay && _elapsed < sideEffectEnd)
                {
                    _body.hunger -= R1EItemSystem.HungerDrainPerSec * dt;
                }

                // 体重 -0.04kg/s（30s~90s）
                if (_elapsed >= R1EItemSystem.SideEffectDelay && _elapsed < sideEffectEnd)
                {
                    _body.weightOffset -= R1EItemSystem.WeightDrainPerSec * dt;
                }

                // 心脏纤颤 20% 概率（120s 时触发）
                if (_elapsed >= R1EItemSystem.FibrillationDelay && !_buffStarted)
                {
                    _buffStarted = true;
                    if (UnityEngine.Random.value < R1EItemSystem.FibrillationChance)
                    {
                        _sideEffectActive = true;

                        // 设置 fibrillationForced = true，心脏纤颤 +10
                        _body.fibrillationForced = true;
                        _body.fibrillationProgress += R1EItemSystem.FibrillationAdd;

                        Plugin.Log.LogInfo("[R1E] Fibrillation triggered: fibrillationForced=true, +10.");
                    }
                    else
                    {
                        Plugin.Log.LogInfo("[R1E] Fibrillation NOT triggered (80% chance).");
                    }
                }
            }

            // ── 状态栏 ──
            ShowStatus();

            // ── 结束：所有计时器归零后才禁用 ──
            if (_phaseTimer <= 0f && _buffRemaining <= 0f)
            {
                _phase = Phase.Idle;
                StimBuffIndicator.HideBuff(R1EItemSystem.ItemKey);
                enabled = false;
                Plugin.Log.LogInfo("[R1E] Effect ended.");
            }
        }

        private void ShowStatus()
        {
            var icon = R1EItemSystem.TryLoadIcon();

            // 动态副作用描述：仅显示正在生效的饱食/体重消耗，不提前提示
            var negDescs = new List<string>();

            var sideEffectEnd = R1EItemSystem.SideEffectDelay + R1EItemSystem.SideEffectDuration;
            if (_elapsed >= R1EItemSystem.SideEffectDelay && _elapsed < sideEffectEnd)
            {
                negDescs.Add(I18n.TrFmt("r1e.neg.hunger", R1EItemSystem.HungerDrainPerSec));
                negDescs.Add(I18n.TrFmt("r1e.neg.weight", R1EItemSystem.WeightDrainPerSec));
            }

            // 心情为一次性效果，不显示在持续状态栏中
            // 状态栏计时器：使用较长的计时器
            var displayTimer = Mathf.Max(_phaseTimer, _buffRemaining);
            var displayTotal = Mathf.Max(R1EItemSystem.TotalDuration, R1EItemSystem.StrokeHealDuration);

            StimBuffIndicator.ShowBuff(
                R1EItemSystem.ItemKey,
                I18n.Tr("r1e.buff"),
                icon,
                displayTimer,
                displayTotal,
                new Color(0.85f, 0.65f, 0.15f),  // 琥珀金（军用）
                positiveDescs: new[]
                {
                    I18n.Tr("r1e.pos.brain_treatment"),
                    I18n.Tr("r1e.pos.stroke"),
                    I18n.TrFmt("r1e.pos.sickness", R1EItemSystem.SicknessHealTotal),
                    I18n.TrFmt("r1e.pos.hearing", R1EItemSystem.HearingHealTotal),
                },
                negativeDescs: negDescs);
        }
    }

    // ────────────────────────────────────────────────────────────
    //  悬浮提示补丁
    // ────────────────────────────────────────────────────────────

    [HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.ItemHoverDescription))]
    public static class R1EHoverPatch
    {
        [HarmonyPostfix]
        public static void Postfix(Item item, ref ValueTuple<string, string> __result)
        {
            if (item == null) return;

            var marker = item.GetComponent<R1EItemMarker>();
            if (marker == null) return;

            __result.Item1 = R1EItemSystem.DisplayName;
            __result.Item2 = R1EItemSystem.Description;
        }
    }
}
