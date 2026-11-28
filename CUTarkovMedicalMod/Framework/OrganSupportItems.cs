using System;
using CUCoreLib.Data;
using CUCoreLib.Registries;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

internal static class OrganSupportItems
{
    internal const string LiverId = "hepatic_support", KidneyId = "renal_support";
    internal const string LiverSurgeryId = "hepatic_surgery", KidneySurgeryId = "renal_surgery";

    internal static bool Matches(string id) =>
        Core.MedicalItems.TryGet(id, out var spec) && spec.OrganItem;

    /// <summary>由唯一物品表派生的 4 个器官支持/手术物品注册。</summary>
    internal static void Register()
    {
        foreach (var spec in Core.MedicalItems.All)
            if (spec.OrganItem) RegisterItem(spec);
    }

    private static void RegisterItem(Core.MedicalItemSpec spec)
    {
        var id = spec.Id;
        var surgery = id.EndsWith("_surgery", StringComparison.Ordinal);
        var info = new CustomItemInfo
        {
            fullName = I18n.Tr(id + ".name"),
            description = I18n.Tr(surgery
                ? (id == LiverSurgeryId ? "organ.surgery.desc.hepatic" : "organ.surgery.desc.kidney")
                : (id == LiverId ? "organ.support.desc.hepatic" : "organ.support.desc.kidney")),
            category = "ModStim",
            weight = spec.Weight,
            value = spec.Value,
            destroyAtZeroCondition = true,
            tags = spec.TagString,
            rec = new Recognition(spec.Recognition),
        };
        info.SetTags();
        info.usable = !surgery;
        info.usableOnLimb = false;
        info.usableWithLMB = false;
        info.useAction = surgery ? null : Use;

        Sprite? icon = surgery ? (id == LiverSurgeryId ? OrganPanelIcons.Liver : OrganPanelIcons.Kidney) : null;
        if (icon == null)
        {
            var prefab = Resources.Load<GameObject>("bruisekit");
            icon = prefab != null ? prefab.GetComponent<SpriteRenderer>()?.sprite : null;
        }
        info.Icon = icon;
        ItemRegistry.Register(id, info, icon);
        Core.MedicalLocalization.Register(id, info);
    }

    internal static void Configure(Item item, string id)
    {
        // v1.0.2 的 Item.Stats 是计算属性（GetItem(id)），只需设置 id。
        item.id = id;
    }

    private static void Use(Body body, Item item)
    {
        if (body == null || item == null || item.condition <= 0f || !MedicalAuthorityService.IsAuthority ||
            !KrokMpHelper.ShouldApplyUseEffect(body, item)) return;

        // 手术包不再支持直接使用：衰竭修复只能走 CMS 手术小游戏。

        OrganFunctionState.Get(body).Support(item.id == LiverId);
        item.SetCondition(0f);
    }
}
