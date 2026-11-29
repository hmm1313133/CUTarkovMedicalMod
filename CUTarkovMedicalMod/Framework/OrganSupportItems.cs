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
        // v0.5.1：Together 5.5.5 的 Server_RequestUseItem 校验
        // (Stats.usable || Stats.wearable)。手术药若 usable=false，客机使用会被
        // 服务器直接 SERVER DENY（双端日志 L7340/L7345: res: renal_surgery），
        // 并连带造成物品状态不同步。手术药仍只是 CMS 手术菜单的材料：
        // 给一个只记录日志的空 useAction，让请求能通过网络校验但不产生效果。
        info.usable = true;
        info.usableOnLimb = false;
        info.usableWithLMB = false;
        if (surgery)
            info.useAction = (Body b, Item i) =>
                Plugin.Log.LogInfo($"[OrganSupport] '{i.id}' is a surgery-menu material; open the CMS menu first.");
        else
            info.useAction = Use;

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
