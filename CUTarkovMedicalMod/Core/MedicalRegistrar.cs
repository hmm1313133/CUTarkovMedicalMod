using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CUCoreLib.Data;
using CUCoreLib.Registries;
using CUTarkovMedicalMod.Framework;
using UnityEngine;

namespace CUTarkovMedicalMod.Core;

/// <summary>
/// 唯一的注册入口：在 Plugin.Awake 中（CUCoreLib 由 BepInDependency 保证先加载）直接调用
/// CUCoreLib 官方注册表。不再 patch Item.SetupItems、不再反射写 Item.GlobalItems、
/// 不再接管 CustomInstantiate.GetOrCreateTemplate / ResolvePrefab、不再手工重算图标 PPU。
/// </summary>
public static class MedicalRegistrar
{
    public sealed class Result
    {
        public int Items;
        public int Liquids;
        public int Recipes;
        public int Locales;
        public readonly List<string> Warnings = new();
    }

    public static Result RegisterAll(MedicalConfig config)
    {
        var result = new Result();

        using (ItemRegistry.BeginOwnerRegistration(Plugin.ModGuid))
        using (LiquidRegistry.BeginOwnerRegistration(Plugin.ModGuid))
        using (LocaleRegistry.BeginOwnerRegistration(Plugin.ModGuid))
        {
            foreach (var def in Effects.TopicalDefs.Liquids)
            {
                try
                {
                    LiquidRegistry.Register(def.LiquidId, Runtime.Simulation.LiquidHooks.Build(def));
                    result.Liquids++;
                }
                catch (Exception ex)
                {
                    result.Warnings.Add($"liquid '{def.LiquidId}': {ex.Message}");
                    Plugin.Log?.LogError($"[MedicalRegistrar] liquid '{def.LiquidId}' failed: {ex}");
                }
            }

            foreach (var spec in MedicalItems.All)
            {
                if (spec.OrganItem) continue; // OrganSupportItems 走官方 ItemRegistry 自行注册
                try
                {
                    var info = BuildInfo(spec, result);
                    var icon = spec.Prefab == MedicalPrefab.Syringe
                        ? MedicalAssets.GetIconMatchingPrefab(spec.IconFile, spec.PrefabName)
                        : MedicalAssets.GetIcon(spec.IconFile);
                    info.Icon = icon;
                    info.DropPool = config.WorldLootEnabled.Value ? spec.Pools : DropPool.None;

                    // v0.5.1：spec.IconScale 是旧版 AdjustIconToWorldSize 的
                    // worldSizeMultiplier（通过 PPU 除法放大图标），**不能**当成 CUCoreLib
                    // 官方 SpriteScale 用。后者在 ItemRegistryPatches.ApplyCustomScale 里
                    // 直接写成 item.transform.localScale = Vector3.one * SpriteScale，
                    // 并同时放大背包图标 sizeDelta 与碰撞体。实测日志
                    // localScale=(3.25, 3.25, 3.25) → 物品整体放大 2.5~3.25 倍。
                    info.SpriteScale = 1f;

                    // 用官方 float 重载写入 FractionalSpawnFrequency，保留 0.35/0.5/0.6
                    // 这类小数概率。旧写法 Math.Round 到 int 会全部变成 0，
                    // 导致官方 DropPool 只注入 4 个物品（日志 "LootPool injected 4 custom items"）。
                    var frequency = MedicalLootMath.ResolveSpawnFrequency(
                        spec.SpawnFrequency, config.SpawnFrequencyMultiplier.Value);
                    ItemRegistry.Register(spec.Id, info, icon, frequency);
                    MedicalLocalization.Register(spec.Id, info);
                    result.Items++;
                    result.Locales += 2;
                }
                catch (Exception ex)
                {
                    result.Warnings.Add($"item '{spec.Id}': {ex.Message}");
                    Plugin.Log?.LogError($"[MedicalRegistrar] item '{spec.Id}' failed: {ex}");
                }
            }
        }

        // 官方配方注册（Aquapeps 净水片 + 注射器收纳盒）。
        using (RecipeRegistry.BeginOwnerRegistration(Plugin.ModGuid))
        {
            RunRecipe(result, "aquapeps", () => AquapepsRecipePatch.Register());
            RunRecipe(result, "injectorbox", () => InjectorBox.RegisterRecipe());
        }

        // 器官支持/手术物品（4 个）沿用官方 ItemRegistry；其内部已改为从 MedicalItems 派生。
        try { OrganSupportItems.Register(); }
        catch (Exception ex)
        {
            result.Warnings.Add($"organ support items: {ex.Message}");
            Plugin.Log?.LogError($"[MedicalRegistrar] OrganSupportItems.Register failed: {ex}");
        }

        return result;
    }

    private static void RunRecipe(Result result, string name, Action action)
    {
        try { action(); result.Recipes++; }
        catch (Exception ex)
        {
            result.Warnings.Add($"recipe '{name}': {ex.Message}");
            Plugin.Log?.LogError($"[MedicalRegistrar] recipe '{name}' failed: {ex}");
        }
    }

    private static CustomItemInfo BuildInfo(MedicalItemSpec spec, Result result)    {
        var info = new CustomItemInfo
        {
            fullName = I18n.Tr(spec.Id + ".name"),
            description = I18n.Tr(spec.Id + ".desc"),
            category = "ModStim",
            weight = spec.Weight,
            value = spec.Value,
            tags = spec.TagString,
            rec = new Recognition(spec.Recognition),
            capacity = spec.Capacity,
            autoFill = false,
            scaleWeightWithCondition = false,
            rotSpeed = 0f,
        };
        info.SetTags();

        // 可用标志由实际绑定的使用回调决定（ItemUseTable）：只有肢体回调的物品（急救包、夹板、外用药、AI-2）
        // usable=false、usableOnLimb=true，与 v0.5 一致；CMS / 多功能工具两者都为 true。
        bool tableItem = Runtime.Invocation.ItemUseTable.TryResolve(spec.Id, out var tableUse, out var tableLimb);
        info.usable = tableUse != null;
        info.usableOnLimb = tableLimb != null;
        info.usableWithLMB = false;
        info.destroyAtZeroCondition = spec.Use != MedicalUseKind.Container;
        info.wearable = spec.Wearable;

        // 可穿戴物品必须给出穿戴部位，否则原版 Body.WearWearable 会在
        // LimbByName(item.Stats.desiredWearLimb) 拿到 null 后直接 limb.dismembered 抛 NullReferenceException
        // （v0.6 实机：注射器收纳盒拖到身上穿戴失败，两端各 4~9 次同样堆栈）。
        // 取值与原版手臂物品一致：wearSlotId="arms"、desiredWearLimb="DownArmF"（README 记的"手臂（arms）"）。
        if (spec.Wearable)
        {
            info.wearSlotId = WearSlotIdFor(spec.Id);
            info.desiredWearLimb = WearLimbFor(spec.Id);
        }

        // 液体：官方 LiquidRegistry 回调已在 CustomLiquidInfo 中声明，
        // 这里只需给出容量与初始内容，不再每次调用重设 onHealthUse。
        if (spec.LiquidId != null && spec.Capacity > 0f)
        {
            info.defaultContents = new List<LiquidStack> { new(spec.LiquidId, spec.Capacity) };
        }
        else if (spec.Prefab == MedicalPrefab.Syringe)
        {
            // capacity=0 + 一条 0ml 内容：ChooseTemplateId 选中 "waterbottle"（含
            // WaterContainerItem），同时跳过 ApplyCustomItemComponents 的 condition 重算，
            // 避免物品被判定为 0 耐久而消失。集中在这一处，不再散落于 38 个文件。
            info.defaultContents = new List<LiquidStack> { new("water", 0f) };
        }
        else
        {
            info.defaultContents = null;
        }

        if (spec.Use == MedicalUseKind.Container)
        {
            info.Container = new ContainerProperties
            {
                Capacity = Effects.InjectorBoxDef.ContainerMaxWeight,
                MaxWeightPerItem = Effects.InjectorBoxDef.ContainerMaxWeightPerItem,
                EncumbranceReduction = 0f,
                TagRestriction = new[] { "stim" },
            };
        }

        if (tableUse != null) info.useAction = tableUse;
        if (tableLimb != null) info.useLimbAction = tableLimb;
        if (!tableItem && spec.Use is not (MedicalUseKind.None or MedicalUseKind.Container))
            result.Warnings.Add($"no use callback for '{spec.Id}' in ItemUseTable");

        return info;
    }

    /// <summary>
    /// 可穿戴物品的槽位 id（对应原版 <c>ItemInfo.wearSlotId</c>）。
    /// 目前只有注射器收纳盒，按 README 戴在手臂槽位（arms）。
    /// 新增可穿戴物品时在这里登记，未登记的会退化到 arms 并在启动报告里提示。
    /// </summary>
    private static string WearSlotIdFor(string itemId) => "arms";

    /// <summary>
    /// 可穿戴物品的肢体名（对应原版 <c>ItemInfo.desiredWearLimb</c>）。
    /// 与原版手臂物品一致用 "DownArmF"；留空会让 Body.WearWearable 抛 NullReferenceException。
    /// </summary>
    private static string WearLimbFor(string itemId) => "DownArmF";

}
