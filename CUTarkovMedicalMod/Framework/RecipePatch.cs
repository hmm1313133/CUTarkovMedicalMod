using System;
using System.Collections.Generic;
using HarmonyLib;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// Aquapeps 净化片配方：10% 耐久 + 100ml 地下水 -> 100ml 饮用水。
/// 使用 Harmony Postfix 补丁 Recipes.SetUpRecipes 在游戏配方加载后注入。
/// </summary>
[HarmonyPatch(typeof(Recipes), nameof(Recipes.SetUpRecipes))]
public static class AquapepsRecipePatch
{
    private static bool _installed;

    [HarmonyPostfix]
    public static void Postfix()
    {
        if (_installed) return;
        _installed = true;

        try
        {
            var recipes = Recipes.recipes;
            if (recipes == null)
            {
                Plugin.Log.LogWarning("[AquapepsRecipe] Recipes.recipes is null.");
                return;
            }

            // 创建配方: aquapeps(10%) + 100ml groundwater -> 100ml water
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
                    // 净化片（消耗 10% 耐久，不销毁）
                    new RecipeItem(0f)
                    {
                        specific = true,
                        specificId = AquapepsItemSystem.ItemKey,
                        minimumCondition = 0.1f,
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

            recipe.index = recipes.Count;
            recipes.Add(recipe);

            Plugin.Log.LogInfo("[AquapepsRecipe] Recipe registered: aquapeps(10%) + 100ml groundwater -> 100ml water.");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[AquapepsRecipe] Failed: {ex.Message}");
        }
    }
}
