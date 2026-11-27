using CUCoreLib.Registries;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

internal static class OrganSupportItems
{
    internal const string LiverId = "hepatic_support", KidneyId = "renal_support";
    internal const string LiverSurgeryId = "hepatic_surgery", KidneySurgeryId = "renal_surgery";

    internal static bool Matches(string id) =>
        id == LiverId || id == KidneyId || id == LiverSurgeryId || id == KidneySurgeryId;

    internal static void Register()
    {
        RegisterItem(LiverId, "hepatic_support.name", false);
        RegisterItem(KidneyId, "renal_support.name", false);
        RegisterItem(LiverSurgeryId, "hepatic_surgery.name", true);
        RegisterItem(KidneySurgeryId, "renal_surgery.name", true);
    }

    private static void RegisterItem(string id, string nameKey, bool surgery)
    {
        var info = new ItemInfo
        {
            fullName = I18n.Tr(nameKey),
            description = I18n.Tr(surgery
                ? (id == LiverSurgeryId ? "organ.surgery.desc.hepatic" : "organ.surgery.desc.kidney")
                : (id == LiverId ? "organ.support.desc.hepatic" : "organ.support.desc.kidney")),
            category = "ModStim",
            weight = surgery ? 0.35f : 0.1f,
            value = surgery ? 120 : 18,
            usable = !surgery,          // 手术包只能在手术小游戏里（注射阶段）消耗，不能直接点使用
            usableOnLimb = false,
            usableWithLMB = false,
            destroyAtZeroCondition = true,
            tags = surgery ? "drug,medicine,medical,surgery" : "drug,medicine,medical",
            rec = new Recognition(surgery ? 12 : 8)
        };
        info.SetTags();
        info.useAction = surgery ? null : Use;
        Item.GlobalItems[id] = info;

        Sprite? icon = surgery ? (id == LiverSurgeryId ? OrganPanelIcons.Liver : OrganPanelIcons.Kidney) : null;
        if (icon == null)
        {
            var prefab = Resources.Load<GameObject>("bruisekit");
            icon = prefab != null ? prefab.GetComponent<SpriteRenderer>()?.sprite : null;
        }
        ItemRegistry.Register(id, info, icon);
        ItemI18nRegistry.CaptureItemInfo(id, info);
    }

    internal static void Configure(Item item, string id)
    {
        item.id = id;
        if (Item.GlobalItems.TryGetValue(id, out var info))
            AccessTools.Field(typeof(Item), "<Stats>k__BackingField")?.SetValue(item, info);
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
