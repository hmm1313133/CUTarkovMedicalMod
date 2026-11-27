using HarmonyLib;
using TMPro;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 在角色选择界面追加本模组的提示（原版只显示属性与怪癖）。
/// 所有角色都提示"物品与肝肾健康挂钩"，Dune 多一条针剂耐受说明。
/// </summary>
[HarmonyPatch(typeof(PreRunScript), "UpdateCharacterText")]
internal static class CharSelectModNotesPatch
{
    [HarmonyPostfix]
    public static void Postfix(PreRunScript __instance)
    {
        if (__instance == null) return;
        TextMeshProUGUI? target = __instance.charSelectQuirks;
        if (target == null) return;

        var text = new System.Text.StringBuilder();
        text.Append("\n\n<color=#ffcc00>")
            .Append(I18n.Tr("charsel.mod.warn"))
            .Append("</color>")
            .Append('\n')
            .Append("<color=#ffcc00>")
            .Append(I18n.Tr("charsel.mod.gunkeys"))
            .Append("</color>");

        if (PreRunScript.characterSelected == 2)
        {
            text.Append('\n')
                .Append("<color=#ffcc00>")
                .Append(I18n.Tr("charsel.mod.dune_drug"))
                .Append("</color>");
        }

        target.text += text.ToString();
    }
}
