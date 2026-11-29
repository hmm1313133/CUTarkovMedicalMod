using System;
using System.Collections.Generic;
using CUCoreLib.Registries;
using HarmonyLib;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// Aquapeps 净化片配方：10% 耐久 + 100ml 地下水 -> 100ml 饮用水。
/// v0.5：改用 CUCoreLib 官方 <see cref="RecipeRegistry.Register"/>（在 Plugin.Awake
/// 由 MedicalRegistrar 一次性注册），不再 patch Recipes.SetUpRecipes，
/// 也不再手工维护 recipe.index（由官方注册表分配）。
/// </summary>
public static class AquapepsRecipePatch
{
    public static void Register()
    {
        var recipe = new Recipe
        {
            INT = 3,
            result = new RecipeResult
            {
                id = "water",
                isLiquid = true,
                resultCondition = 100f,
                amount = 1,
            },
            items = new List<RecipeItem>
            {
                // 净化片（消耗 10% 耐久，不销毁）。
                // 0.0999f 而非 0.1f：避免 float 累积误差导致只能用 9 次。
                new RecipeItem(0f)
                {
                    specific = true,
                    specificId = AquapepsItemSystem.ItemKey,
                    minimumCondition = 0.0999f,
                    destroyItem = false,
                },
                // 100ml 地下水（消耗）
                new RecipeItem(0f)
                {
                    specific = true,
                    specificId = "groundwater",
                    isLiquid = true,
                    minimumCondition = 100f,
                    destroyItem = true,
                },
            },
            category = Recipes.RecipeCategory.Food,
        };

        RecipeRegistry.Register(recipe);
        Plugin.Log?.LogInfo("[AquapepsRecipe] registered via CUCoreLib RecipeRegistry.");
    }
}

/// <summary>
/// 修复净水片 float 精度问题：第 10 次使用后 condition 残留约 0.0009，
/// 不会触发 destroyAtZeroCondition。此处归零确保用完后正常销毁。
/// （游戏数值 bug 修复，官方 API 无替代，保留 Postfix。）
/// </summary>
[HarmonyPatch(typeof(RecipeItem), nameof(RecipeItem.UseItem))]
public static class AquapepsConditionZeroPatch
{
    [HarmonyPostfix]
    public static void Postfix(Item item)
    {
        if (item == null) return;
        if (!item.id.Equals(AquapepsItemSystem.ItemKey, StringComparison.OrdinalIgnoreCase)) return;

        if (item.condition > 0f && item.condition < 0.001f)
        {
            item.condition = 0f;
            Plugin.Log?.LogInfo("[Aquapeps] Condition zeroed after final use (float precision fix).");
        }
    }
}
