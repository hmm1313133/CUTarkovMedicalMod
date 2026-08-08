using System;
using System.IO;
using System.Reflection;
using BepInEx;
using CUCoreLib.Data;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework
{
    /// <summary>
    /// 铝固定夹板 - 紧急医疗用夹板，可多次使用。
    /// 对肢体使用时消耗 25% 耐久（4 次使用），使肢体戴上夹板状态持续 5 分钟。
    /// 期间取下不返还物品（与原版夹板不同）。
    /// </summary>
    public static class AluSplintItemSystem
    {
        public const string ItemKey = "alusplint";
        public const string BaseGameItemId = "splint";

        internal const float Weight = 0.8f;
        internal const int ItemValue = 15;
        internal const int RecognitionLevel = 4;

        private const float SplintDurationMinutes = 5f;
        private const float SplintConditionLossMinute = 1f / SplintDurationMinutes;
        private const float DurabilityCostPerUse = 0.25f;
        private const string NoReturnMarker = "alusplint_noreturn";

        internal static string DisplayName => I18n.Tr("alusplint.name");
        internal static string Description => I18n.Tr("alusplint.desc");

        private static Sprite? _cachedIcon;
        private static Sprite? _cachedLimbSprite;

        internal static Sprite? TryLoadLimbSpritePublic() => TryLoadLimbSprite();

        private static Sprite? TryLoadLimbSprite()
        {
            if (_cachedLimbSprite != null) return _cachedLimbSprite;
            try
            {
                var assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)
                                  ?? Paths.PluginPath;
                var iconPath = Path.Combine(assemblyDir, "Framework", "Assets", "Asplint.png");
                if (File.Exists(iconPath))
                {
                    var bytes = File.ReadAllBytes(iconPath);
                    var texture = new Texture2D(2, 2);
                    if (ImageConversion.LoadImage(texture, bytes, false))
                    {
                        texture.filterMode = FilterMode.Point;
                        _cachedLimbSprite = Sprite.Create(texture,
                            new Rect(0, 0, texture.width, texture.height),
                            new Vector2(0.5f, 0.5f), 8f);
                        _cachedLimbSprite.name = "asplint-limb";
                        return _cachedLimbSprite;
                    }
                }
            }
            catch (Exception ex) { Plugin.Log.LogWarning($"[AluSplint] Limb sprite: {ex.Message}"); }
            return null;
        }

        // ────────────────────────────────────────────────────────────
        //  配置发放的物品实例
        // ────────────────────────────────────────────────────────────

        public static void ConfigureSpawnedItem(Item item, MedicalGrantRequest? request = null)
        {
            if (item == null) return;

            EnsureRegisteredInItemTable();

            item.id = ItemKey;
            item.SetCondition(1f);

            var icon = TryLoadIcon();
            var sr = item.GetComponent<SpriteRenderer>();
            if (sr != null && icon != null) sr.sprite = icon;

            ResizeColliderToSprite(item);

            // 禁止在物品栏使用（仅可对肢体使用）- CUCoreLib 从模板克隆时继承 usable=true，需覆盖
            if (item.Stats != null)
            {
                item.Stats.usable = false;
                item.Stats.usableOnLimb = true;
                item.Stats.usableWithLMB = false;
            }

            Plugin.Log.LogInfo($"[AluSplint] Configured spawned item: condition={item.condition}.");
        }

        internal static bool IsAluSplintRequest(MedicalGrantRequest request) =>
            request != null && request.ItemKey.Equals(ItemKey, StringComparison.OrdinalIgnoreCase);

        // ────────────────────────────────────────────────────────────
        //  ItemInfo 注册
        // ────────────────────────────────────────────────────────────

        public static bool EnsureRegisteredInItemTable()
        {
            // 强制重新注册：移除旧条目（可能是无 tags 的旧版），确保使用 CloneItemInfo
            Item.GlobalItems.Remove(ItemKey);
            try
            {
                // 从原版 splint 克隆 ItemInfo，确保继承所有原生属性
                ItemInfo? source = null;
                if (Item.GlobalItems.TryGetValue(BaseGameItemId, out var src))
                    source = src;

                var info = source != null
                    ? CloneItemInfo(source)
                    : new ItemInfo();

                info.fullName = DisplayName;
                info.description = Description;
                info.category = "medical";
                info.slotRotation = 90f;
                info.usable = false;
                info.usableOnLimb = true;
                info.destroyAtZeroCondition = true;
                info.weight = Weight;
                info.value = ItemValue;
                info.rec = new Recognition(RecognitionLevel);
                info.tags = "medicine,medical,splint";
                info.SetTags();

                // 核心：对肢体使用时戴上夹板
                info.useLimbAction = (limb, item) =>
                {
                    if (limb.isHead || limb.isVital || limb.GetComponent<SplintLimb>() != null)
                        return;

                    Sound.Play("splint", limb.body.transform.position);

                    var splint = limb.gameObject.AddComponent<SplintLimb>();
                    splint.conditionLossMinute = SplintConditionLossMinute;
                    splint.condition = 1f;
                    splint.item = NoReturnMarker;

                    // 在肢体上创建夹板精灵（使用 Asplint.png）
                    var splintSprite = TryLoadLimbSprite();
                    if (splintSprite != null)
                    {
                        limb.CreateTemporarySprite(splintSprite, -90f, null, scaleLimb: false, 1000f,
                            (Limb x) => !x.GetComponent<SplintLimb>());
                    }

                    // 消耗 25% 耐久
                    item.condition = Mathf.Max(0f, item.condition - DurabilityCostPerUse);
                    if (item.condition <= 0f)
                    {
                        UnityEngine.Object.Destroy(item.gameObject);
                    }
                };

                Item.GlobalItems[ItemKey] = info;
                Plugin.Log.LogInfo(
                    $"[AluSplint] Registered '{ItemKey}': {SplintDurationMinutes}min duration, "
                    + $"{DurabilityCostPerUse * 100}% durability per use, no return on TakeOff.");
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[AluSplint] Failed: {ex}");
                return false;
            }
        }

        /// <summary>
        /// 从原版 splint 的 ItemInfo 克隆，确保继承原生属性（rotSpeed / qualities / combineable 等），
        /// 避免因缺少属性导致原版 CanHoldItem 校验失败。
        /// </summary>
        public static ItemInfo CloneItemInfo(ItemInfo source)
        {
            return new ItemInfo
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
                rec = source.rec,
                qualities = source.qualities,
            };
        }

        // ────────────────────────────────────────────────────────────
        //  CUCoreLib 注册
        // ────────────────────────────────────────────────────────────

        public static void RegisterWithCUCoreLib(CustomItemInfo customInfo)
        {
            var icon = TryLoadIcon();
            if (icon != null) customInfo.Icon = icon;
            Plugin.Log.LogInfo($"[AluSplint] CUCoreLib: Icon={customInfo.Icon != null}.");
        }

        public static Sprite? TryLoadIconPublic() => TryLoadIcon();

        // ────────────────────────────────────────────────────────────
        //  图标加载
        // ────────────────────────────────────────────────────────────

        private static Sprite? TryLoadIcon()
        {
            if (_cachedIcon != null) return _cachedIcon;
            try
            {
                var assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)
                                  ?? Paths.PluginPath;
                var iconPath = Path.Combine(assemblyDir, "Framework", "Assets", "AluSplint.png");
                if (File.Exists(iconPath))
                {
                    var bytes = File.ReadAllBytes(iconPath);
                    var texture = new Texture2D(2, 2);
                    if (ImageConversion.LoadImage(texture, bytes, false))
                    {
                        texture.filterMode = FilterMode.Point;
                        _cachedIcon = Sprite.Create(texture,
                            new Rect(0, 0, texture.width, texture.height),
                            new Vector2(0.5f, 0.5f), 8.5f);
                        _cachedIcon.name = "alusplint-icon";
                        return _cachedIcon;
                    }
                }

                // 回退到原版夹板图标
                _cachedIcon = Resources.Load<Sprite>("splint");
                if (_cachedIcon != null)
                    Plugin.Log.LogInfo("[AluSplint] Using vanilla splint icon as fallback.");
            }
            catch (Exception ex) { Plugin.Log.LogWarning($"[AluSplint] Icon: {ex.Message}"); }
            return _cachedIcon;
        }

        // ────────────────────────────────────────────────────────────
        //  辅助方法
        // ────────────────────────────────────────────────────────────

        public static void ResizeColliderToSprite(Item item)
        {
            var sr = item.GetComponent<SpriteRenderer>();
            if (sr == null || sr.sprite == null) return;
            var col = item.GetComponent<BoxCollider2D>();
            if (col == null) col = item.gameObject.AddComponent<BoxCollider2D>();
            var bounds = sr.sprite.bounds;
            col.size = new Vector2(bounds.size.x, bounds.size.y);
            col.offset = Vector2.zero;
        }

        // ────────────────────────────────────────────────────────────
        //  Harmony Patch: TakeOff 不返还物品 + 骨折 2x 愈合
        // ────────────────────────────────────────────────────────────

        /// <summary>
        /// 拦截 SplintLimb.TakeOff：如果 item 标记为 "alusplint_noreturn"，
        /// 跳过 Resources.Load + AutoPickUpItem，仅移除夹板状态。
        /// </summary>
        [HarmonyPatch(typeof(SplintLimb), nameof(SplintLimb.TakeOff))]
        public static class SplintTakeOffPatch
        {
            [HarmonyPrefix]
            public static bool Prefix(SplintLimb __instance)
            {
                if (__instance.item != NoReturnMarker)
                    return true;

                var limb = __instance.GetComponent<Limb>();
                if (limb != null)
                    limb.splinted = false;
                UnityEngine.Object.Destroy(__instance);
                return false;
            }
        }

        /// <summary>
        /// SplintLimb.Update Postfix：Alu Splint 额外 0.5x 骨折愈合。
        /// </summary>
        [HarmonyPatch(typeof(SplintLimb), nameof(SplintLimb.Update))]
        public static class SplintUpdatePatch
        {
            [HarmonyPostfix]
            public static void Postfix(SplintLimb __instance)
            {
                if (__instance.item != NoReturnMarker) return;

                var limb = __instance.GetComponent<Limb>();
                if (limb != null && limb.boneHealTimer > 0f)
                {
                    limb.boneHealTimer -= Limb.boneHealSpeed * Time.deltaTime * 0.5f;
                }
            }
        }
    }
}
