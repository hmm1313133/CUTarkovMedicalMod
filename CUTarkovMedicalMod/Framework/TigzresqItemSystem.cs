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
    /// Tigzresq 夹板 - 高级骨折夹板，可使用 6 次，持续 6 分钟。
    /// </summary>
    public static class TigzresqItemSystem
    {
        public const string ItemKey = "tigzresq";
        public const string BaseGameItemId = "splint";

        internal const float Weight = 1.2f;
        internal const int ItemValue = 22;
        internal const int RecognitionLevel = 6;

        private const float SplintDurationMinutes = 6f;
        private const float SplintConditionLossMinute = 1f / SplintDurationMinutes;
        private const float DurabilityCostPerUse = 1f / 6f;  // 6 次使用
        private const string NoReturnMarker = "alusplint_noreturn";  // 共用 AluSplint 的标记

        internal static string DisplayName => I18n.Tr("tigzresq.name");
        internal static string Description => I18n.Tr("tigzresq.desc");

        private static Sprite? _cachedIcon;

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

            AluSplintItemSystem.ResizeColliderToSprite(item);

            // 禁止在物品栏使用（仅可对肢体使用）- CUCoreLib 从模板克隆时继承 usable=true，需覆盖
            if (item.Stats != null)
            {
                item.Stats.usable = false;
                item.Stats.usableOnLimb = true;
                item.Stats.usableWithLMB = false;
            }

            Plugin.Log.LogInfo($"[Tigzresq] Configured spawned item: condition={item.condition}.");
        }

        internal static bool IsTigzresqRequest(MedicalGrantRequest request) =>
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
                    ? AluSplintItemSystem.CloneItemInfo(source)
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

                info.useLimbAction = (limb, item) =>
                {
                    if (limb.isHead || limb.isVital || limb.GetComponent<SplintLimb>() != null)
                        return;

                    Sound.Play("splint", limb.body.transform.position);

                    var splint = limb.gameObject.AddComponent<SplintLimb>();
                    splint.conditionLossMinute = SplintConditionLossMinute;
                    splint.condition = 1f;
                    splint.item = NoReturnMarker;

                    // 在肢体上创建夹板精灵（使用 Asplint.png，与 AluSplint 共用）
                    var splintSprite = AluSplintItemSystem.TryLoadLimbSpritePublic();
                    if (splintSprite != null)
                    {
                        limb.CreateTemporarySprite(splintSprite, -90f, null, scaleLimb: false, 1000f,
                            (Limb x) => !x.GetComponent<SplintLimb>());
                    }

                    // 消耗耐久（6 次使用）
                    item.condition = Mathf.Max(0f, item.condition - DurabilityCostPerUse);
                    if (item.condition <= 0f)
                    {
                        UnityEngine.Object.Destroy(item.gameObject);
                    }
                };

                Item.GlobalItems[ItemKey] = info;
                Plugin.Log.LogInfo(
                    $"[Tigzresq] Registered '{ItemKey}': {SplintDurationMinutes}min duration, "
                    + $"{DurabilityCostPerUse * 100:F1}% durability per use (6 uses), no return on TakeOff.");
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[Tigzresq] Failed: {ex}");
                return false;
            }
        }

        // ────────────────────────────────────────────────────────────
        //  图标加载
        // ────────────────────────────────────────────────────────────

        public static Sprite? TryLoadIconPublic() => TryLoadIcon();

        private static Sprite? TryLoadIcon()
        {
            if (_cachedIcon != null) return _cachedIcon;
            try
            {
                var assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)
                                  ?? Paths.PluginPath;
                var iconPath = Path.Combine(assemblyDir, "Framework", "Assets", "Tigzresq.png");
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
                        _cachedIcon.name = "tigzresq-icon";
                        return _cachedIcon;
                    }
                }

                // 回退到原版夹板图标
                _cachedIcon = Resources.Load<Sprite>("splint");
                if (_cachedIcon != null)
                    Plugin.Log.LogInfo("[Tigzresq] Using vanilla splint icon as fallback.");
            }
            catch (Exception ex) { Plugin.Log.LogWarning($"[Tigzresq] Icon: {ex.Message}"); }
            return _cachedIcon;
        }
    }
}
