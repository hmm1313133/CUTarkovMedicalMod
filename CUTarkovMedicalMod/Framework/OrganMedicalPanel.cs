using System;
using System.Globalization;
using System.Text;
using CUTarkovMedicalMod.Core.Effects;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 肝肾完好度显示：L 在患病行右侧，K 在体重行右侧。
/// 数值用独立 TMP 组件渲染：
///  1. 原版 FlashText 直接改 sickText/weightText.color（含 alpha），嵌入的 &lt;color&gt; 会被乘算，
///     导致患病/体重报警闪烁时肝肾数值一起闪；
///  2. 独立组件才能控制字号与位置，不挤占原版文本排版。
/// 悬停说明：数值区域覆盖透明可射线对象，自带 UITooltip。
/// </summary>
[HarmonyPatch(typeof(WoundView), "UpdateView")]
internal static class OrganMedicalPanel
{
    private static TextMeshProUGUI? _liverValue;
    private static TextMeshProUGUI? _kidneyValue;
    private static GameObject? _liverHit;
    private static GameObject? _kidneyHit;
    private static readonly Vector3[] Corners = new Vector3[4];
    private static bool _logged;

    private static void Postfix(WoundView __instance)
    {
        if (__instance == null || __instance.body == null) return;
        if (__instance.sickText == null || __instance.weightText == null) return;

        // v0.6：读复制来的只读状态。打开队友的健康面板时显示的是队友的肝肾（v0.5 客户端恒显示默认 100/0）。
        // 复制尚未到达时按默认值显示。
        var state = OrganFunctionState.Read(__instance.body) ?? new OrganData();
        EnsureViews(__instance);
        LogLayoutOnce(__instance);

        // 两行共用同一列 X：取两行布局 rect 右端的较大值，rect 宽高由布局决定，不随数字位数变化。
        float columnX = ColumnX(__instance.sickText, __instance.weightText);
        UpdateRow(_liverValue, __instance.sickText, columnX, state, true, __instance.normalTextColor, __instance.critTextColor);
        UpdateRow(_kidneyValue, __instance.weightText, columnX, state, false, __instance.normalTextColor, __instance.critTextColor);

        PlaceHit(_liverHit, columnX, RowCenter(__instance.sickText));
        PlaceHit(_kidneyHit, columnX, RowCenter(__instance.weightText));
        SetTip(_liverHit, state, true, __instance.body);
        SetTip(_kidneyHit, state, false, __instance.body);
    }

    private static void UpdateRow(TextMeshProUGUI? label, TextMeshProUGUI? source, float columnX,
        OrganData state, bool liver, Color normalColor, Color critColor)
    {
        if (label == null || source == null) return;

        float integrity = liver ? state.LiverIntegrity : state.KidneyIntegrity;
        float load = liver ? state.LiverLoad : state.KidneyLoad;
        // 平时与其他数值同色（绿色）；只有负担超过 100 或器官衰竭才闪红，节奏与原版 FlashText 一致。
        bool crit = load > 100f || OrganFunctionState.StageOf(liver, integrity) == OrganStage.Failure;
        string prefix = liver ? "L" : "K";
        // 负担用小字号，数值整体更短，避免撞到面板两侧。
        label.text = $"{prefix}{integrity:0}<size=55%>/{load:0}</size>";
        label.fontSize = source.fontSize * 0.9f;
        Color color = crit ? critColor : normalColor;
        color.a = (!crit || Mathf.Sin(Time.unscaledTime * 20f) > 0f) ? 1f : 0f;
        label.color = color;

        var rect = label.rectTransform;
        float sx = Mathf.Abs(rect.lossyScale.x) > 0.0001f ? Mathf.Abs(rect.lossyScale.x) : 1f;
        float sy = Mathf.Abs(rect.lossyScale.y) > 0.0001f ? Mathf.Abs(rect.lossyScale.y) : 1f;
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
        rect.pivot = new Vector2(0f, 0.5f);
        rect.sizeDelta = new Vector2(260f / sx, 30f / sy);
        rect.position = new Vector3(columnX, RowCenter(source), rect.position.z);
    }

    /// <summary>固定列 X：两行布局 rect 右端取大者再留 18px。rect 尺寸由布局决定，不随数值位数变化。</summary>
    private static float ColumnX(TextMeshProUGUI? a, TextMeshProUGUI? b)
    {
        float right = 0f;
        if (a != null) right = Mathf.Max(right, a.rectTransform.TransformPoint(a.rectTransform.rect.max).x);
        if (b != null) right = Mathf.Max(right, b.rectTransform.TransformPoint(b.rectTransform.rect.max).x);
        return right + 18f;
    }

    private static float RowCenter(TextMeshProUGUI? source)
    {
        if (source == null) return 0f;
        var rect = source.rectTransform;
        return rect.TransformPoint(rect.rect.center).y;
    }

    private static void EnsureViews(WoundView view)
    {
        var liverParent = view.sickText.transform.parent;
        var kidneyParent = view.weightText.transform.parent;

        if (_liverValue == null || _liverValue.transform.parent != liverParent)
            _liverValue = CreateLabel(view.sickText, "OrganValueL", liverParent);
        if (_kidneyValue == null || _kidneyValue.transform.parent != kidneyParent)
            _kidneyValue = CreateLabel(view.weightText, "OrganValueK", kidneyParent);

        if (_liverHit == null) _liverHit = CreateHit(liverParent, "OrganHitL");
        if (_kidneyHit == null) _kidneyHit = CreateHit(kidneyParent, "OrganHitK");
    }

    private static TextMeshProUGUI CreateLabel(TextMeshProUGUI source, string name, Transform parent)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);

        var text = go.AddComponent<TextMeshProUGUI>();
        text.font = source.font;
        text.fontSharedMaterial = source.fontSharedMaterial;
        text.fontSize = source.fontSize;
        text.fontStyle = source.fontStyle;
        text.color = Color.white;
        text.richText = true;
        text.enableWordWrapping = false;
        text.overflowMode = TextOverflowModes.Overflow;
        text.raycastTarget = false;
        text.alignment = TextAlignmentOptions.MidlineLeft;

        var layout = go.AddComponent<LayoutElement>();
        layout.ignoreLayout = true;
        return text;
    }

    private static GameObject? CreateHit(Transform parent, string name)
    {
        var go = new GameObject(name);
        var image = go.AddComponent<Image>();
        image.sprite = null;
        image.type = Image.Type.Simple;
        image.color = new Color(0f, 0f, 0f, 0f);
        image.raycastTarget = true;

        var tip = go.AddComponent<UITooltip>();
        tip.skipLocale = true;
        tip.tipName = "器官状态";

        var layout = go.AddComponent<LayoutElement>();
        layout.ignoreLayout = true;

        go.transform.SetParent(parent, false);
        return go;
    }

    private static void PlaceHit(GameObject? hit, float worldX, float worldY)
    {
        if (hit == null) return;
        var rect = (RectTransform)hit.transform;
        Vector3 scale = rect.lossyScale;
        float sx = Mathf.Abs(scale.x) > 0.0001f ? Mathf.Abs(scale.x) : 1f;
        float sy = Mathf.Abs(scale.y) > 0.0001f ? Mathf.Abs(scale.y) : 1f;
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
        rect.pivot = new Vector2(0f, 0.5f);
        rect.sizeDelta = new Vector2(120f / sx, 18f / sy);
        rect.position = new Vector3(worldX, worldY, rect.position.z);
    }

    private static void SetTip(GameObject? hit, OrganData state, bool liver, Body body)
    {
        if (hit == null) return;
        var tip = hit.GetComponent<UITooltip>();
        if (tip == null) return;

        float integrity = liver ? state.LiverIntegrity : state.KidneyIntegrity;
        float load = liver ? state.LiverLoad : state.KidneyLoad;
        string organ = I18n.Tr(liver ? "organ.liver" : "organ.kidney");
        string loadName = LoadName(OrganFunctionState.LoadStageOf(load));
        string stageName = StageName(OrganFunctionState.StageOf(liver, integrity));

        tip.tipName = I18n.TrFmt("organ.tip.name", organ, integrity, load);
        tip.tipDesc = I18n.TrFmt("organ.tip.desc", organ, integrity, stageName, load, loadName,
            StressLines(state, liver, body),
            I18n.Tr(liver ? "organ.hint.liver" : "organ.hint.kidney"));
    }

    /// <summary>
    /// 当前正在影响该器官的身体因素（血氧低、饥饿、毒素等），带当前数值、触发阈值与每秒影响。
    /// 数值与结算共用 <see cref="OrganMath.StressorAt"/>：面板上看到的就是实际结算用的那一份，
    /// 不会出现「面板列了因素、实际没结算」的漂移。只列出对这个器官有影响的因素。
    /// </summary>
    private static string StressLines(OrganData state, bool liver, Body body)
    {
        if (body == null) return string.Empty;
        var v = OrganFunctionState.VitalsOf(body);
        // 支持剂把外界压力降到 30%（与 OrganMath.ExternalStress 一致），显示折算后的实际速率。
        bool support = liver ? state.LiverSupport > 0f : state.KidneySupport > 0f;

        var text = new StringBuilder();
        for (int i = 0; i < OrganMath.StressorCount; i++)
        {
            var s = OrganMath.StressorAt(v, i);
            float loadRate = liver ? s.LiverLoad : s.KidneyLoad;
            float erosion = liver ? s.LiverErosion : s.KidneyErosion;
            if (loadRate <= 0f && erosion <= 0f) continue;
            if (support) loadRate *= 0.3f;

            var effects = new StringBuilder();
            if (loadRate > 0f) effects.Append(I18n.TrFmt("organ.stress.load", OrganPanelText.Num(loadRate)));
            if (erosion > 0f)
            {
                if (effects.Length > 0) effects.Append(I18n.Tr("organ.stress.sep"));
                effects.Append(I18n.TrFmt("organ.stress.erosion", OrganPanelText.Num(erosion)));
            }

            text.Append(I18n.TrFmt(float.IsNaN(s.Threshold) ? "organ.stress.line.plain" : "organ.stress.line.below",
                I18n.Tr("organ.stress." + s.Key), OrganPanelText.Num(s.Value), OrganPanelText.Num(s.Threshold),
                effects.ToString()));
        }

        return text.Length == 0 ? I18n.Tr("organ.stress.none") : I18n.Tr("organ.stress.title") + text;
    }

    private static string LoadName(LoadStage stage) => I18n.Tr(stage switch
    {
        LoadStage.Overdrawn => "organ.load.overdrawn",
        LoadStage.Severe => "organ.load.severe",
        LoadStage.Moderate => "organ.load.moderate",
        LoadStage.Mild => "organ.load.mild",
        _ => "organ.load.clear"
    });

    private static string StageName(OrganStage stage) => I18n.Tr(stage switch
    {
        OrganStage.Failure => "organ.stage.failure",
        OrganStage.Damaged => "organ.stage.damaged",
        _ => "organ.stage.normal"
    });

    private static void LogLayoutOnce(WoundView view)
    {
        if (_logged) return;
        _logged = true;
        try
        {
            Plugin.Log.LogInfo($"[OrganPanel] screen={Screen.width}x{Screen.height} " +
                $"sick={RectInfo(view.sickText.rectTransform)} sickBounds={view.sickText.textBounds} " +
                $"weight={RectInfo(view.weightText.rectTransform)} weightBounds={view.weightText.textBounds} " +
                $"main={RectInfo(view.mainStatsTrans as RectTransform)} " +
                $"parent={RectInfo(view.sickText.transform.parent as RectTransform)} " +
                $"fontSize={view.sickText.fontSize:0.#}");
        }
        catch (System.Exception ex) { Plugin.Log.LogWarning($"[Medical] ignored: {ex.Message}"); }
    }

    private static string RectInfo(RectTransform? rect)
    {
        if (rect == null) return "null";
        rect.GetWorldCorners(Corners);
        return $"{rect.name}(L{Corners[0].x:0.#},R{Corners[2].x:0.#},B{Corners[0].y:0.#},T{Corners[2].y:0.#},w{rect.rect.width:0},h{rect.rect.height:0})";
    }
}

/// <summary>
/// 面板文本用的数值格式化。放在补丁类之外：Harmony 分析器会把补丁类里方法的参数当成补丁参数，
/// 在补丁类内写 <c>number.ToString(...)</c> 会报 Harmony003 警告。
/// </summary>
internal static class OrganPanelText
{
    /// <summary>固定不变文化，避免小数点跟着系统区域变成逗号。</summary>
    internal static string Num(float number) => number.ToString("0.##", CultureInfo.InvariantCulture);
}
