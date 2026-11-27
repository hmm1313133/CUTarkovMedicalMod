using System;
using System.Collections.Generic;
using System.Reflection;
using CUCoreLib.Helpers;
using CUCoreLib.Registries;
using CUTarkovMedicalMod.Integration;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

[HarmonyPatch]
internal static class MedicalTemplateFactory
{
    private static readonly Dictionary<string, GameObject> Templates = new(StringComparer.OrdinalIgnoreCase);
    private static GameObject? _root;
    private static bool _applyingIcon;

    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(CustomInstantiate), nameof(CustomInstantiate.GetOrCreateTemplate));
        yield return AccessTools.Method(typeof(CustomInstantiate), nameof(CustomInstantiate.ResolvePrefab));
    }

    internal static void Invalidate()
    {
        foreach (var template in Templates.Values) if (template != null) UnityEngine.Object.Destroy(template);
        Templates.Clear();
    }

    private static bool Prefix(string id, ref GameObject __result)
    {
        if (string.IsNullOrEmpty(id) || !ConsoleSpawnPatch.IsCustomMedicalItem(id)) return true;
        if (Templates.TryGetValue(id, out var cached) && cached != null)
        {
            __result = cached;
            return false;
        }
        if (!ConsoleSpawnPatch.CustomItemPrefabs.TryGetValue(id, out var prefabId)) return true;
        var prefab = Resources.Load<GameObject>(prefabId);
        if (prefab == null) throw new InvalidOperationException($"Medical base prefab unavailable: {id}/{prefabId}");
        if (_root == null)
        {
            _root = new GameObject("CUTarkovMedicalTemplates");
            _root.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(_root);
        }
        // 先以“激活”状态实例化，让 Awake 执行并绑定 Item.rb / WaterContainerItem.item / stack 等引用，
        // 再立即停用并挂到非激活根下。
        // 若直接作为非激活根的子物体实例化，Unity 不会执行 Awake，WaterContainerItem.item 为 null，
        // 随后 ConfigureCustomItem 内的 Item.SetCondition -> WaterContainerItem.Capacity 会抛空引用，
        // 导致模板停留在基础预制体（原生注射器）的精灵与默认配置上。
        var template = UnityEngine.Object.Instantiate(prefab);
        try
        {
            template.transform.SetParent(_root.transform, false);
            template.SetActive(false);
            template.name = id;
            var item = template.GetComponent<Item>();
            if (item == null) throw new InvalidOperationException($"Medical template has no Item: {id}");
            item.id = id;
            try
            {
                // Item.GlobalItems 在控制台初始化阶段（QoL 预热 spawn 预览）仍为 null，
                // 此时 ConfigureSpawnedItem 里的 Item.SetCondition -> Item.GetItem 必然空引用，
                // 只会在日志里刷一堆无害异常。物品注册完成后会 Invalidate 并重建模板，届时再完整配置。
                if (Item.GlobalItems != null && Item.GlobalItems.ContainsKey(id))
                    ConsoleSpawnPatch.ConfigureCustomItem(item, new MedicalGrantRequest(id, id, 1, "TemplateSetup", prefabId));
            }
            catch (Exception ex)
            {
                // 单个物品的图标/标记配置失败不应让整条生成链中断。
                Plugin.Log.LogError($"[MedicalTemplate] ConfigureCustomItem('{id}') failed:\n{ex}");
            }
            // 无论如何都把模板精灵改成自定义图标：模板精灵会被控制台 spawn 预览等 UI 直接读取
            // （CUCoreLib.ItemRegistry.TryGetIcon 在物品尚未注册时会退回 CustomInstantiate 模板精灵），
            // 沿用基础预制体精灵就会出现“世界内外观正常、预览图却是原生注射器”的现象。
            ApplyTemplateIcon(id, template);
            Templates[id] = template;
            __result = template;
            return false;
        }
        catch
        {
            UnityEngine.Object.Destroy(template);
            throw;
        }
    }

    /// <summary>
    /// 将模板的 SpriteRenderer.sprite 强制设为该物品的自定义图标。
    /// 优先按 MedicalItemDefinitions 自行加载图标并做世界尺寸 PPU 校正：
    /// ItemRegistry.TryGetIcon 在物品尚未注册时会回调 CustomInstantiate.GetOrCreateTemplate，
    /// 也就是会重入本 Patch 造成无限递归，因此只在定义缺失时才走注册表。
    /// </summary>
    private static void ApplyTemplateIcon(string id, GameObject template)
    {
        if (_applyingIcon) return;
        _applyingIcon = true;
        try
        {
            var sr = template.GetComponent<SpriteRenderer>() ?? template.GetComponentInChildren<SpriteRenderer>(true);
            if (sr == null) return;

            Sprite? icon = null;
            if (MedicalItemDefinitions.ById.TryGetValue(id, out var def))
            {
                icon = CUCoreLibMode.AdjustIconToWorldSize(def.ResolveIcon(), def.BasePrefab, def.WorldSizeMultiplier);
            }
            else if (ItemRegistry.TryGetIcon(id, out var registered))
            {
                icon = registered;
            }

            if (icon == null) return;
            sr.sprite = icon;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[MedicalTemplate] ApplyTemplateIcon('{id}') failed: {ex.Message}");
        }
        finally
        {
            _applyingIcon = false;
        }
    }
}
