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

    private sealed class UseBinding
    {
        public MethodInfo? Use;
        public MethodInfo? Limb;
    }

    public static Result RegisterAll(MedicalConfig config)
    {
        var result = new Result();
        var asm = typeof(MedicalRegistrar).Assembly;
        var uses = DiscoverUseBindings(asm, result);
        var liquids = DiscoverLiquidBuilders(asm, result);

        using (ItemRegistry.BeginOwnerRegistration(Plugin.ModGuid))
        using (LiquidRegistry.BeginOwnerRegistration(Plugin.ModGuid))
        using (LocaleRegistry.BeginOwnerRegistration(Plugin.ModGuid))
        {
            foreach (var kv in liquids)
            {
                try
                {
                    var info = kv.Value.Invoke(null, null) as CustomLiquidInfo;
                    if (info == null) { result.Warnings.Add($"liquid builder '{kv.Key}' returned null"); continue; }
                    LiquidRegistry.Register(kv.Key, info);
                    result.Liquids++;
                }
                catch (Exception ex)
                {
                    result.Warnings.Add($"liquid '{kv.Key}': {ex.Message}");
                    Plugin.Log?.LogError($"[MedicalRegistrar] liquid '{kv.Key}' failed: {ex}");
                }
            }

            foreach (var spec in MedicalItems.All)
            {
                if (spec.OrganItem) continue; // OrganSupportItems 走官方 ItemRegistry 自行注册
                try
                {
                    var info = BuildInfo(spec, uses, result);
                    var icon = MedicalAssets.GetIcon(spec.IconFile);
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
            RunRecipe(result, "injectorbox", () => InjectorBoxItemSystem.RegisterRecipe());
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

    private static CustomItemInfo BuildInfo(MedicalItemSpec spec,
        Dictionary<string, UseBinding> uses, Result result)
    {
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

        // 可用标志由**实际绑定的使用入口**决定，而不是从 Use 枚举猜：
        // AI-2 / 金星 / 凡士林 / 急救包 / 夹板只有 [MedicalUse(..., onLimb:true)]，
        // 旧版 ConfigureSpawnedItem 也是把它们设成 usable=false, usableOnLimb=true。
        // CMS / Surv12 同时有 Body+Limb 两个入口，因此两者都为 true。
        // v0.6：已迁移的物品由 ItemUseTable 统一提供回调，不再需要 [MedicalUse]。
        var binding = uses.TryGetValue(spec.Id, out var b) ? b : null;
        bool tableItem = Runtime.Invocation.ItemUseTable.TryResolve(spec.Id, out var tableUse, out var tableLimb);
        info.usable = tableItem ? tableUse != null : binding?.Use != null;
        info.usableOnLimb = tableItem ? tableLimb != null : binding?.Limb != null;
        info.usableWithLMB = false;
        info.destroyAtZeroCondition = spec.Use != MedicalUseKind.Container;
        info.wearable = spec.Wearable;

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
                Capacity = InjectorBoxItemSystem.ContainerMaxWeight,
                MaxWeightPerItem = InjectorBoxItemSystem.ContainerMaxWeightPerItem,
                EncumbranceReduction = 0f,
                TagRestriction = new[] { "stim" },
            };
        }

        if (tableItem)
        {
            if (tableUse != null) info.useAction = tableUse;
            if (tableLimb != null) info.useLimbAction = tableLimb;
        }
        else if (binding != null)
        {
            if (binding.Use != null)
            {
                try { info.useAction = (ItemInfo.Use)Delegate.CreateDelegate(typeof(ItemInfo.Use), binding.Use); }
                catch (Exception ex) { result.Warnings.Add($"useAction '{spec.Id}': {ex.Message}"); }
            }
            if (binding.Limb != null)
            {
                try { info.useLimbAction = (ItemInfo.UseLimb)Delegate.CreateDelegate(typeof(ItemInfo.UseLimb), binding.Limb); }
                catch (Exception ex) { result.Warnings.Add($"useLimbAction '{spec.Id}': {ex.Message}"); }
            }
        }
        else if (spec.Use is not (MedicalUseKind.None or MedicalUseKind.Container or MedicalUseKind.Splint))
        {
            result.Warnings.Add($"no [MedicalUse] binding for '{spec.Id}'");
        }

        return info;
    }

    private static Dictionary<string, UseBinding> DiscoverUseBindings(Assembly asm, Result result)
    {
        var map = new Dictionary<string, UseBinding>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in SafeTypes(asm))
        foreach (var m in t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
        {
            var attr = m.GetCustomAttribute<MedicalUseAttribute>();
            if (attr == null) continue;
            if (!map.TryGetValue(attr.Id, out var b)) { b = new UseBinding(); map[attr.Id] = b; }
            if (attr.OnLimb) b.Limb = m; else b.Use = m;
        }
        return map;
    }

    private static Dictionary<string, MethodInfo> DiscoverLiquidBuilders(Assembly asm, Result result)
    {
        var map = new Dictionary<string, MethodInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in SafeTypes(asm))
        foreach (var m in t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
        {
            var attr = m.GetCustomAttribute<MedicalLiquidAttribute>();
            if (attr == null) continue;
            map[attr.Id] = m;
        }
        return map;
    }

    private static IEnumerable<Type> SafeTypes(Assembly asm)
    {
        Type[] types;
        try { types = asm.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray()!; }
        return types.Where(t => t != null);
    }
}
