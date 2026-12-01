using System;
using System.Collections.Generic;
using CUCoreLib.Registries;
using CUTarkovMedicalMod.Core.Effects;
using HarmonyLib;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 注射器收纳盒：配方、只允许本 mod 针剂放入、不在双臂上显示贴图。容器容量由 MedicalRegistrar 的
/// ContainerProperties 交给 CUCoreLib（容量 1.05、单件 0.1、负重倍率 0、标签 stim）。
/// 数值与 v0.5 InjectorBoxItemSystem 一致。
/// </summary>
internal static class InjectorBox
{
    /// <summary>配方：INT 10；1 废料管、4 帆布、2 细绳、2 钉子性质（消耗）；锤击 3、切割 2（工具，不消耗）。</summary>
    public static void RegisterRecipe()
    {
        var recipe = new Recipe
        {
            INT = 10,
            result = new RecipeResult { id = InjectorBoxDef.ItemId, amount = 1, resultCondition = 1f },
            items = new List<RecipeItem>
            {
                new(0f) { specificId = "scraptube" },
                new(0f) { specificId = "canvas" },
                new(0f) { specificId = "canvas" },
                new(0f) { specificId = "canvas" },
                new(0f) { specificId = "canvas" },
                new(0f) { specificId = "string" },
                new(0f) { specificId = "string" },
                new(0f) { quality = new CraftingQuality("nails") },
                new(0f) { quality = new CraftingQuality("nails") },
                new(0f) { quality = new CraftingQuality("hammering", 3f), destroyItem = false },
                new(0f) { quality = new CraftingQuality("cutting", 2f), destroyItem = false },
            },
            category = Recipes.RecipeCategory.Utilities,
        };
        RecipeRegistry.Register(recipe);
        Plugin.Log.LogInfo("[InjectorBox] recipe registered (INT 10).");
    }
}

/// <summary>收纳盒只接受本 mod 的 21 种针剂（原版带 stim 标签的物品也被拒绝）。</summary>
[HarmonyPatch(typeof(Container), nameof(Container.CanHoldItem))]
internal static class InjectorBoxCanHoldItemPatch
{
    private static readonly HashSet<string> Allowed = new(InjectorBoxDef.AllowedItems, StringComparer.Ordinal);

    private static void Postfix(Container __instance, Item item, ref bool __result)
    {
        if (!__result || item == null || __instance == null) return;
        var box = __instance.GetComponent<Item>();
        if (box == null || !string.Equals(box.id, InjectorBoxDef.ItemId, StringComparison.OrdinalIgnoreCase)) return;
        if (!Allowed.Contains(item.id)) __result = false;
    }
}

/// <summary>
/// 收纳盒基于带双臂副贴图的原版预制体；v0.5 在生成时清空 secondaryLimbs，避免两只手臂上都显示贴图。
/// 这里在每次生成穿戴贴图前清空，覆盖所有生成途径（控制台、掉落、合成、读档）。
/// </summary>
[HarmonyPatch(typeof(Wearable), nameof(Wearable.CreateSprites))]
internal static class InjectorBoxWearablePatch
{
    private static void Prefix(Wearable __instance)
    {
        if (__instance == null) return;
        var item = __instance.GetComponent<Item>();
        if (item == null || !string.Equals(item.id, InjectorBoxDef.ItemId, StringComparison.OrdinalIgnoreCase)) return;
        __instance.secondaryLimbs = new string[0];
        __instance.secondaryLimbSprites = new UnityEngine.Sprite[0];
    }
}
