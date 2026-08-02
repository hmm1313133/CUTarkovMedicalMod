using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using CUCoreLib.Registries;
using CUCoreLib.Saving;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework
{
    /// <summary>
    /// 注射器收纳盒 - 可穿戴在手臂槽位的容器，100% 负重减免，只收纳 mod 针剂。
    /// 重量 0.2u，不腐坏、不消耗耐久。识别 INT 7，制作 INT 10。
    /// </summary>
    public static class InjectorBoxItemSystem
    {
        internal const string ItemKey = "injectorbox";
        internal const string BaseGameItemId = "bruisekit";
        internal const int RecognitionLevel = 7;
        internal const int CraftingIntRequirement = 10;
        internal const float ItemWeight = 0.2f;
        internal const float ContainerMaxWeight = 1.05f;   // 10根针×0.1=1.0，留5%浮点余量防第10根放不下
        internal const float ContainerMaxWeightPerItem = 0.1f;

        internal static string DisplayName => I18n.Tr("injectorbox.name");
        internal static string Description => I18n.Tr("injectorbox.desc");

        /// <summary>
        /// 所有 mod 兴奋注射器的 ItemKey，用于 CanHoldItem 过滤。
        /// 仅包含兴奋注射器（含 trimadol），不含 AI2（基础医疗注射器）和药品/工具。
        /// </summary>
        private static readonly HashSet<string> ModStimIds = new()
        {
            "etg_c", "mule", "sj1", "sj6", "sj9", "sj12", "propital", "pnb",
            "obdolbos", "obdolbos2", "blueblood", "xtg12", "mildronate",
            "2a2btg", "zagustin", "r1e", "cu_morphine", "trimadol", "p22", "3btg", "adrenaline",
        };

        private static Sprite? _cachedIcon;

        // ────────────────────────────────────────────────────────────
        //  配置发放的物品实例
        // ────────────────────────────────────────────────────────────

        public static void ConfigureSpawnedItem(Item item, MedicalGrantRequest request)
        {
            if (!IsInjectorBoxRequest(request)) return;

            EnsureRegisteredInItemTable();

            item.id = ItemKey;
            item.SetCondition(1f);

            var marker = item.gameObject.AddComponent<InjectorBoxMarker>();

            // 设置容器属性
            var container = item.GetComponent<Container>();
            if (container == null)
                container = item.gameObject.AddComponent<Container>();
            container.maxWeight = ContainerMaxWeight;
            container.maxWeightPerItem = ContainerMaxWeightPerItem;
            container.encumberanceMult = 0f;  // 100% 负重减免
            container.tagRestriction = new string[0];  // 用 CanHoldItem 补丁过滤

            // 清除 Wearable 组件的 secondaryLimbs，防止在双臂上都显示贴图
            var wearable = item.GetComponent<Wearable>();
            if (wearable != null)
            {
                wearable.secondaryLimbs = new string[0];
                wearable.secondaryLimbSprites = new Sprite[0];
                wearable.ClearSprites();
                Plugin.Log.LogInfo("[InjectorBox] Cleared Wearable secondaryLimbs to prevent dual-arm display.");
            }

            // 贴图大小由 CUCoreLib 的 worldSizeMultiplier 控制，不在此覆盖
        }

        internal static bool IsInjectorBoxRequest(MedicalGrantRequest request)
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
                clone.category = "ModWearable";
                clone.weight = ItemWeight;
                clone.value = 16;
                clone.usable = false;
                clone.usableOnLimb = false;
                clone.usableWithLMB = false;
                clone.combineable = false;
                clone.destroyAtZeroCondition = false;
                clone.scaleWeightWithCondition = false;
                clone.wearable = true;
                clone.wearableCanBeHeld = false;
                clone.desiredWearLimb = "DownArmF";
                clone.wearSlotId = "arms";
                clone.slotRotation = 90f;  // 穿戴时旋转 90 度
                clone.wearableArmor = 0f;
                clone.wearableIsolation = 0f;
                clone.decayInfo = 0;  // 不腐坏
                clone.decayMinutes = 0f;
                clone.tags = "container,medicine,medical,wearable";
                clone.SetTags();
                clone.useAction = null;
                clone.useLimbAction = null;

                map[ItemKey] = clone;
                Plugin.Log.LogInfo("Registered InjectorBox ItemInfo (wearable container).");
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Failed to register InjectorBox: {ex.Message}");
                return false;
            }
        }

        private static ItemInfo CreateFallbackItemInfo()
        {
            var info = new ItemInfo
            {
                fullName = DisplayName,
                description = Description,
                category = "ModWearable",
                usable = false,
                wearable = true,
                wearableCanBeHeld = false,
                desiredWearLimb = "UpArmF",
                wearSlotId = "arms",
                slotRotation = 90f,  // 穿戴时旋转 90 度
                destroyAtZeroCondition = false,
                scaleWeightWithCondition = false,
                weight = ItemWeight,
                value = 16,
                decayInfo = 0,
                decayMinutes = 0f,
                tags = "container,medicine,medical,wearable",
                rec = new Recognition(RecognitionLevel),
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
                rec = new Recognition(RecognitionLevel),
                qualities = source.qualities,
            };
            clone.SetTags();
            return clone;
        }

        // ────────────────────────────────────────────────────────────
        //  图标加载
        // ────────────────────────────────────────────────────────────

        internal static Sprite? TryLoadIcon()
        {
            if (_cachedIcon != null) return _cachedIcon;

            try
            {
                var assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? Paths.PluginPath;
                var assetDir = Path.Combine(assemblyDir, "Framework", "Assets");
                var iconPath = Path.Combine(assetDir, "injectorbox.png");
                if (!File.Exists(iconPath)) return null;

                var bytes = File.ReadAllBytes(iconPath);
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(texture, bytes, false)) return null;

                texture.filterMode = FilterMode.Point;
                texture.wrapMode = TextureWrapMode.Clamp;

                _cachedIcon = Sprite.Create(texture,
                    new Rect(0, 0, texture.width, texture.height),
                    new Vector2(0.5f, 0.5f), 32f);
                _cachedIcon.name = ItemKey + "-icon";
                return _cachedIcon;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Failed to load InjectorBox icon: {ex.Message}");
                return null;
            }
        }

        /// <summary>CUCoreLib 调用的公开图标加载入口</summary>
        public static Sprite? TryLoadIconPublic() => TryLoadIcon();

        private static Sprite? CreateSpriteMatchingBaseSize(Texture2D texture, Sprite? baseSprite, float scaleMultiplier = 1f)
        {
            if (texture == null) return null;
            if (baseSprite == null)
            {
                return Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                    new Vector2(0.5f, 0.5f), 32f * scaleMultiplier);
            }

            var baseRect = baseSprite.rect;
            var basePpu = baseSprite.pixelsPerUnit > 0f ? baseSprite.pixelsPerUnit : 32f;
            var widthScale = baseRect.width > 0f ? texture.width / baseRect.width : 1f;
            var heightScale = baseRect.height > 0f ? texture.height / baseRect.height : 1f;
            var dominantScale = Mathf.Max(1f, Mathf.Max(widthScale, heightScale));
            return Sprite.Create(texture,
                new Rect(0, 0, texture.width, texture.height),
                new Vector2(0.5f, 0.5f), basePpu * dominantScale * scaleMultiplier);
        }

        // ────────────────────────────────────────────────────────────
        //  配方注册
        // ────────────────────────────────────────────────────────────

        public static void RegisterRecipe()
        {
            // 确保物品已在 GlobalItems 注册（配方 UI 需要查询名称/描述/图标）
            EnsureRegisteredInItemTable();

            try
            {
                var recipe = new Recipe
                {
                    INT = CraftingIntRequirement,
                    result = new RecipeResult
                    {
                        id = ItemKey,
                        amount = 1,
                        resultCondition = 1f,
                    },
                    items = new List<RecipeItem>
                    {
                        // 1 废料管
                        new RecipeItem(0f) { specificId = "scraptube" },
                        // 4 帆布
                        new RecipeItem(0f) { specificId = "canvas" },
                        new RecipeItem(0f) { specificId = "canvas" },
                        new RecipeItem(0f) { specificId = "canvas" },
                        new RecipeItem(0f) { specificId = "canvas" },
                        // 2 细绳
                        new RecipeItem(0f) { specificId = "string" },
                        new RecipeItem(0f) { specificId = "string" },
                        // 2 钉子性质（消耗）
                        new RecipeItem(0f) { quality = new CraftingQuality("nails") },
                        new RecipeItem(0f) { quality = new CraftingQuality("nails") },
                        // 3 可捶打属性（工具，不消耗）
                        new RecipeItem(0f) { quality = new CraftingQuality("hammering", 3f), destroyItem = false },
                        // 2 切割属性（工具，不消耗）
                        new RecipeItem(0f) { quality = new CraftingQuality("cutting", 2f), destroyItem = false },
                    },
                    category = Recipes.RecipeCategory.Utilities,
                };

                RecipeRegistry.Register(recipe);
                Plugin.Log.LogInfo("Registered InjectorBox crafting recipe (INT 10).");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Failed to register InjectorBox recipe: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// 注射器收纳盒标记组件。
    /// </summary>
    public sealed class InjectorBoxMarker : MonoBehaviour
    {
        public string itemKey = InjectorBoxItemSystem.ItemKey;
    }

    // ────────────────────────────────────────────────────────────
    //  CanHoldItem 补丁：只允许 mod 针剂放入收纳盒
    // ────────────────────────────────────────────────────────────

    [HarmonyPatch(typeof(Container), nameof(Container.CanHoldItem))]
    public static class InjectorBoxCanHoldItemPatch
    {
        // 缓存 ModStimIds 引用，避免每次 CanHoldItem 调用时反射
        private static HashSet<string>? _cachedModStimIds;

        [HarmonyPostfix]
        public static void Postfix(Container __instance, Item item, ref bool __result)
        {
            if (!__result) return;  // 已被原方法拒绝
            if (item == null) return;

            // 检查容器是否为注射器收纳盒
            var containerItem = __instance.GetComponent<Item>();
            if (containerItem == null) return;

            if (!string.Equals(containerItem.id, InjectorBoxItemSystem.ItemKey,
                    StringComparison.OrdinalIgnoreCase))
                return;

            // 只允许 mod 针剂（使用缓存避免反射）
            _cachedModStimIds ??= (HashSet<string>?)typeof(InjectorBoxItemSystem)
                .GetField("ModStimIds", BindingFlags.NonPublic | BindingFlags.Static)
                ?.GetValue(null);

            if (_cachedModStimIds != null && !_cachedModStimIds.Contains(item.id))
            {
                __result = false;
            }
        }
    }

    // ────────────────────────────────────────────────────────────
    //  悬浮提示补丁
    // ────────────────────────────────────────────────────────────

    [HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.ItemHoverDescription))]
    public static class InjectorBoxHoverPatch
    {
        [HarmonyPostfix]
        public static void Postfix(Item item, ref ValueTuple<string, string> __result)
        {
            if (item == null) return;

            var marker = item.GetComponent<InjectorBoxMarker>();
            if (marker == null) return;

            __result.Item1 = InjectorBoxItemSystem.DisplayName;
            __result.Item2 = InjectorBoxItemSystem.Description;
        }
    }
}
