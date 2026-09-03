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
                    // minimumCondition 同时作为「门槛」和「每次消耗量」。
                    // 用 0.0999f 而非 0.1f：float 累积误差下 1 - 0.1*9 ≈ 0.09999993 < 0.1，
                    // 第 10 次门槛会失败只能使用 9 次；0.0999f 恰好可用满 10 次。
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

/// <summary>
/// 修复净水片 float 精度问题：第 10 次使用后 condition 残留约 0.0009，
/// 不会触发 destroyAtZeroCondition。此处归零确保用完后正常销毁。
/// </summary>
[HarmonyPatch(typeof(RecipeItem), nameof(RecipeItem.UseItem))]
public static class AquapepsConditionZeroPatch
{
    [HarmonyPostfix]
    public static void Postfix(Item item)
    {
        if (item == null) return;
        if (!item.id.Equals(AquapepsItemSystem.ItemKey, StringComparison.OrdinalIgnoreCase)) return;

        // 使用后残留极小耐久时归零，触发 destroyAtZeroCondition 销毁
        if (item.condition > 0f && item.condition < 0.001f)
        {
            item.condition = 0f;
            Plugin.Log.LogInfo("[Aquapeps] Condition zeroed after final use (float precision fix).");
        }
    }
}
