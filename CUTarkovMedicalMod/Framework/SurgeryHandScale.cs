using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 手术小游戏里临时缩小原版手部贴图（切开时刀、缝线时针都显得过大）。
/// 原版每帧都会把手部 localScale 重置成 ±1，所以这里在 Minigame.Update 里逐帧压回去
/// （Minigame.Update 在 UpdateHandVisuals 之后调用），离开本小游戏时自动失效。
/// </summary>
internal static class SurgeryHandScale
{
    private static float _factor = 1f;
    private static bool _hideVanilla;
    private static readonly System.Collections.Generic.List<GameObject> _tools =
        new System.Collections.Generic.List<GameObject>();

    /// <summary>设置目标缩放（1 = 原版大小）。</summary>
    internal static void Set(float factor)
    {
        _factor = factor;
    }

    /// <summary>隐藏原版手（用我们自绘的"拿刀的手/捏针的手"代替）。</summary>
    internal static void SetHideVanilla(bool hide)
    {
        _hideVanilla = hide;
    }

    /// <summary>每帧调用：把原版刚重置的 localScale / color 再压回目标值。</summary>
    internal static void Tick()
    {
        var host = MinigameBase.main;
        if (host == null || host.handTransform == null) return;
        if (_hideVanilla)
        {
            var img = host.handTransform.GetComponent<UnityEngine.UI.Image>();
            if (img != null) img.color = new Color(1f, 1f, 1f, 0f);
        }
        if (Mathf.Abs(_factor - 1f) < 0.01f) return;
        var s = host.handTransform.localScale;
        float sign = s.x < 0f ? -1f : 1f;
        host.handTransform.localScale = new Vector3(sign * _factor, _factor, 1f);
    }

    /// <summary>登记挂在手部下面的工具/遮罩，小游戏开始/结束时统一销毁。</summary>
    internal static void RegisterTool(GameObject go)
    {
        if (go != null) _tools.Add(go);
    }

    private static void ClearTools()
    {
        foreach (var g in _tools)
            if (g != null) UnityEngine.Object.Destroy(g);
        _tools.Clear();
    }

    private static bool _pivotSaved;
    private static Vector2 _savedPivot;
    private static RectTransform? _pivotTf;

    /// <summary>
    /// 把手的 pivot 挪到贴图里的某个像素点（比如针尖）。
    /// 这样 anchoredPosition 指的就是那个点，不受贴图缩放/拉伸方式影响。
    /// </summary>
    internal static void SetHandPivotPx(RectTransform rt, Sprite sprite, float px, float py)
    {
        if (rt == null || sprite == null) return;
        var size = sprite.rect.size;
        if (size.x <= 0f || size.y <= 0f) return;

        if (!_pivotSaved || _pivotTf != rt)
        {
            _savedPivot = rt.pivot;
            _pivotTf = rt;
            _pivotSaved = true;
        }
        rt.pivot = new Vector2(px / size.x, 1f - py / size.y);
    }

    internal static void Reset()
    {
        _factor = 1f;
        _hideVanilla = false;
        ClearTools();
        if (_pivotSaved && _pivotTf != null) _pivotTf.pivot = _savedPivot;
        _pivotSaved = false;
        _pivotTf = null;
    }
}

[HarmonyPatch(typeof(MinigameBase), nameof(MinigameBase.EndMinigame))]
internal static class SurgeryHandScaleEndPatch
{
    [HarmonyPostfix]
    public static void Postfix() => SurgeryHandScale.Reset();
}

[HarmonyPatch(typeof(MinigameBase), nameof(MinigameBase.StartMinigame))]
internal static class SurgeryHandScaleStartPatch
{
    [HarmonyPrefix]
    public static void Prefix() => SurgeryHandScale.Reset();
}
