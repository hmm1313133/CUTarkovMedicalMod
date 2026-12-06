using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// CMS / Surv12 的肢体使用菜单：
/// 止血、治疗骨折、拔出破片暂未开放；本期只接入「治疗衰竭器官」。
/// 选择后会结束菜单并启动 OrganRepairMinigame。
/// </summary>
internal sealed class SurgeryMenuMinigame : Minigame
{
    private sealed class Entry
    {
        internal RectTransform Rect = null!;
        internal bool Enabled;
        internal Action OnClick = null!;
    }

    private const float ScreenSize = 1048f;
    private static readonly Vector2 ButtonSize = new Vector2(460f, 84f);

    private readonly Limb _limb;
    private readonly Item _item;
    private readonly bool _isCms;
    private readonly List<Entry> _entries = new();
    private GameObject? _root;
    private float _clickCooldown;

    internal SurgeryMenuMinigame(Limb limb, Item item, bool isCms)
    {
        _limb = limb;
        _item = item;
        _isCms = isCms;
    }

    public override HandSpriteType HandType() => HandSpriteType.Grasp;
    public override string GuideLocaleString() => "prosthesisMinigameGuide";
    public override bool NeedsItem() => true;

    public override void Start()
    {
        try
        {
            Minigame.game.CreateScreen("Special/ProsthesisRepairScreen");
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogError($"[SurgeryMenu] CreateScreen failed: {ex}");
            Minigame.game.EndMinigame();
            return;
        }

        if (Minigame.game.spawnedMiniGame == null)
        {
            Minigame.game.EndMinigame();
            return;
        }

        _root = Minigame.game.spawnedMiniGame.gameObject;
        Plugin.Log?.LogInfo($"[SurgeryMenu] Start ok: abdomen={_limb.isAbdomen} hasBody={_limb.body != null} isCms={_isCms}");
        ClearRoot();
        var background = SurgeryArt.Get("surgery_menu_bg.png");
        AddImage(background ?? WhiteSprite(), Vector2.zero, new Vector2(ScreenSize, ScreenSize),
            background != null ? Color.white : new Color(0.04f, 0.04f, 0.05f, 1f));
        ShowMain();
    }

    private void ClearRoot()
    {
        if (_root == null) return;
        for (int i = _root.transform.childCount - 1; i >= 0; i--)
        {
            var child = _root.transform.GetChild(i).gameObject;
            child.SetActive(false);
            UnityEngine.Object.Destroy(child);
        }
        _entries.Clear();
    }

    private void ClearEntriesOnly()
    {
        foreach (var entry in _entries)
        {
            if (entry.Rect != null) UnityEngine.Object.Destroy(entry.Rect.gameObject);
        }
        _entries.Clear();
    }

    private void ShowMain()
    {
        ClearEntriesOnly();
        string partName = _limb != null ? _limb.fullName : "";
        SetGuideText(string.Format(I18n.Tr("surgery.menu.title"), partName));

        bool abdomen = _limb != null && _limb.isAbdomen;
        // v0.6：读复制来的只读器官状态，客户端对队友手术时也能拿到主机结算的真实数值。
        // 复制尚未到达（null）时标记为未知，交给 PickOrgan 让玩家自选、由主机裁决。
        bool liverFail = false, kidneyFail = false, stateKnown = false;
        if (abdomen && _limb != null && _limb.body != null)
        {
            var state = OrganFunctionState.Read(_limb.body);
            if (state != null)
            {
                stateKnown = true;
                liverFail = Core.Effects.OrganMath.IsFailing(true, state.LiverIntegrity);
                kidneyFail = Core.Effects.OrganMath.IsFailing(false, state.KidneyIntegrity);
            }
        }

        bool organEnabled = abdomen;

        // 按可用项动态排版，避免 CMS 少一个按钮时中间空一块
        var entries = new List<(string key, Action act, string icon, bool enabled)>
        {
            ("surgery.menu.disclocation", DoDislocation, "surgery_icon_fracture.png", true),
        };
        // 骨折内固定只有 Surv12 能做，CMS 界面干脆不显示这个按钮
        if (!_isCms)
            entries.Add(("surgery.menu.fracture", DoFracture, "surgery_icon_fracture.png", true));
        entries.Add(("surgery.menu.stop_bleed", DoStopBleed, "surgery_icon_stop_bleed.png", true));
        entries.Add(("surgery.menu.shrapnel", DoShrapnel, "surgery_icon_shrapnel.png", true));
        entries.Add(("surgery.menu.organ", () => PickOrgan(liverFail, kidneyFail, stateKnown), "surgery_icon_organ.png", organEnabled));

        const float spacing = 110f;
        float top = (entries.Count - 1) * spacing * 0.5f;
        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            AddButton(e.key, new Vector2(0f, top - i * spacing), e.enabled, e.act, e.icon);
        }
    }

    /// <summary>止血：清空该肢体出血。</summary>
    private void DoStopBleed()
    {
        if (_limb.dismembered) { Alert("surgery.menu.not_abdomen"); return; }
        if (!LimbSurgery.CanStopBleed(_limb)) { Alert("surgery.menu.no_bleed"); return; }
        // 止血按针收费：只要还能支付一针就允许开刀，缝到耐久用尽为止（剩余出血保留）。
        if (!SurgeryCost.CanStartBleed(_item, _isCms))
        {
            Alert("surgery.menu.kit_worn");
            return;
        }

        // 耐久按阶段扣（缝合 / 敷纱布），这里不预扣
        LaunchRepairMinigame(OrganRepairMinigame.RepairMode.Bleed);
    }

    /// <summary>复位脱臼：两种手术包都能做。</summary>
    private void DoDislocation()
    {
        if (_limb.dismembered) { Alert("surgery.menu.not_abdomen"); return; }
        if (!_limb.dislocated) { Alert("surgery.menu.no_dislocation"); return; }
        if (!SurgeryCost.CanAfford(_item, SurgeryCost.Dislocation(_isCms)))
        {
            Alert("surgery.menu.kit_worn");
            return;
        }

        // 耐久等原版小游戏真的开起来才扣：槽位被占时小游戏开不起来，旧实现先扣后开等于白扣。
        // wrench = true：用扳手复位（疼痛 4~10，徒手是 15~24）
        LaunchVanilla(limb => new DislocationMinigame(limb, true), null, _item,
            SurgeryCost.Dislocation(_isCms), "dislocation");
    }

    /// <summary>骨折内固定：只有真的骨折才能做；脱臼请用「复位脱臼」。</summary>
    private void DoFracture()
    {
        if (_limb.dismembered) { Alert("surgery.menu.not_abdomen"); return; }

        // 骨折内固定是 Surv12 专属
        if (_isCms) { Alert("surgery.menu.fracture_surv12_only"); return; }

        if (!LimbSurgery.CanFracture(_limb)) { Alert("surgery.menu.no_fracture"); return; }
        if (!SurgeryCost.CanAfford(_item, SurgeryCost.RequiredFracture()))
        {
            Alert("surgery.menu.kit_worn");
            return;
        }

        LaunchRepairMinigame(OrganRepairMinigame.RepairMode.Fracture);
    }

    /// <summary>拔出破片：直接交给原版取弹片小游戏。</summary>
    private void DoShrapnel()
    {
        if (_limb.dismembered) { Alert("surgery.menu.not_abdomen"); return; }
        if (!LimbSurgery.CanShrapnel(_limb)) { Alert("surgery.menu.no_shrapnel"); return; }
        if (!SurgeryCost.CanAfford(_item, SurgeryCost.Shrapnel(_isCms)))
        {
            Alert("surgery.menu.kit_worn");
            return;
        }

        // 用镊子小游戏取破片；必须把手术包作为 currentItem 传进去，
        // 否则 ShrapnelMinigame 的 hasTweezers 分支会判定"没有镊子"直接结束
        // 耐久同样等小游戏真的开起来才扣。
        LaunchVanilla(limb => new ShrapnelMinigame(limb, true), _item, _item,
            SurgeryCost.Shrapnel(_isCms), "shrapnel");
    }

    /// <summary>关闭菜单，下一帧启动我们自己的手术小游戏（止血 / 骨折专有流程）。</summary>
    private void LaunchRepairMinigame(OrganRepairMinigame.RepairMode mode)
    {
        var limb = _limb;
        var item = _item;
        bool isCms = _isCms;
        var host = Minigame.game;
        Minigame.game.EndMinigame();
        host.StartCoroutine(LaunchRepairNextFrame(limb, item, isCms, mode));
    }

    private static System.Collections.IEnumerator LaunchRepairNextFrame(Limb limb, Item item, bool isCms,
        OrganRepairMinigame.RepairMode mode)
    {
        yield return null;
        if (MinigameBase.main == null || MinigameBase.main.currentMinigame != null) yield break;
        MinigameBase.main.StartMinigame(new OrganRepairMinigame(limb, item, isCms, mode), item);
    }

    /// <summary>关闭菜单，下一帧启动原版小游戏；小游戏真的开起来之后才扣手术包耐久。</summary>
    private void LaunchVanilla(System.Func<Limb, Minigame> factory, Item? item, Item kit, float cost, string stage)
    {
        var limb = _limb;
        var host = Minigame.game;
        Minigame.game.EndMinigame();
        host.StartCoroutine(LaunchVanillaNextFrame(limb, factory, item, kit, cost, stage));
    }

    private static System.Collections.IEnumerator LaunchVanillaNextFrame(Limb limb,
        System.Func<Limb, Minigame> factory, Item? item, Item kit, float cost, string stage)
    {
        yield return null;
        yield return null;
        if (MinigameBase.main == null || MinigameBase.main.currentMinigame != null) yield break;
        if (limb == null || limb.body == null) yield break;
        // 复位脱臼 / 取破片是带 limb 的原版小游戏，走与器官注射相同的入口，避免联机时被 Together 拦截。
        Runtime.Compat.TogetherCompat.StartLimbMinigame(factory(limb), limb, item);
        var opened = MinigameBase.main.currentMinigame;
        Plugin.Log.LogInfo($"[SurgeryMenu] vanilla minigame -> {(opened != null ? opened.GetType().Name : "not opened")}");
        // 旧实现先扣耐久再启动：槽位被占时小游戏开不起来，耐久白扣且玩家看不到任何提示。
        if (opened == null)
        {
            Plugin.Log.LogWarning($"[SurgeryMenu] {stage}: vanilla minigame was not opened; kit durability not charged.");
            yield break;
        }
        SurgeryCost.Consume(kit, cost, stage);
    }

    private void ShowOrganChoice()
    {
        ClearEntriesOnly();
        SetGuide("surgery.menu.organ.guide");

        AddButton("organ.liver", new Vector2(0f, 140f), true, () => LaunchRepair(true), "surgery_icon_liver.png");
        AddButton("organ.kidney", new Vector2(0f, 30f), true, () => LaunchRepair(false), "surgery_icon_kidney.png");
        AddButton("surgery.menu.back", new Vector2(0f, -120f), true, ShowMain, "surgery_icon_back.png");
    }

    private void PickOrgan(bool liverFail, bool kidneyFail, bool stateKnown)
    {
        if (!_limb.isAbdomen)
        {
            Alert("surgery.menu.not_abdomen");
            return;
        }

        // v0.6：器官状态由主机复制给所有客户端，这里拿到的是真实数值。
        // 只有复制尚未到达（stateKnown=false）时才让玩家自选，由 OrganRepairSync 的服务器 handler 裁决。
        bool stateUnknown = !stateKnown;
        if (!stateUnknown && !liverFail && !kidneyFail)
        {
            Alert("surgery.menu.not_failing");
            return;
        }

        if (!OrganSurgeryGate.CanOperate(out int intellect))
        {
            Plugin.Log?.LogInfo($"[SurgeryMenu] 智力不足：INT={intellect}（需要 > {OrganSurgeryGate.MinIntellect}）");
            Alert("surgery.menu.need_int");
            return;
        }

        if (stateUnknown || (liverFail && kidneyFail))
        {
            ShowOrganChoice();
            return;
        }

        LaunchRepair(liverFail);
    }

    private void LaunchRepair(bool liver)
    {
        if (!_limb.isAbdomen)
        {
            Alert("surgery.menu.not_abdomen");
            return;
        }

        if (!OrganSurgeryGate.CanOperate(out int intellect))
        {
            Plugin.Log?.LogInfo($"[SurgeryMenu] 智力不足：INT={intellect}（需要 > {OrganSurgeryGate.MinIntellect}）");
            Alert("surgery.menu.need_int");
            return;
        }

        if (!HasMedicine(_limb, liver, out _))
        {
            Alert("surgery.menu.no_medicine");
            return;
        }

        if (!SurgeryCost.CanAfford(_item, SurgeryCost.RequiredOrgan(_isCms)))
        {
            Alert("surgery.menu.kit_worn");
            return;
        }

        // v0.6：客户端也能读到复制来的真实器官状态；复制尚未到达时交给服务器 handler 裁决。
        // 上限疲劳：修复次数用尽后不再开手术，手术包也不消耗。
        var state = OrganFunctionState.Read(_limb.body);
        if (state != null)
        {
            var check = Core.Effects.OrganMath.CheckRepair(state, liver);
            if (check == Core.Effects.RepairResult.NotFailing)
            {
                Alert("surgery.menu.not_failing");
                return;
            }
            if (check == Core.Effects.RepairResult.Exhausted)
            {
                int used = Core.Effects.OrganMath.Repairs(state, liver);
                Alert("surgery.menu.repair_limit",
                    new object[] { used, Core.Effects.OrganMath.MaxOrganRepairs });
                return;
            }
        }

        // 先关闭菜单，下一帧启动手术小游戏，避免在 Update 中途销毁/重建屏幕。
        var limb = _limb;
        var item = _item;
        bool isCms = _isCms;
        var host = Minigame.game;
        Minigame.game.EndMinigame();
        host.StartCoroutine(LaunchNextFrame(limb, item, isCms, liver));
    }

    private static System.Collections.IEnumerator LaunchNextFrame(Limb limb, Item item, bool isCms, bool liver)
    {
        // EndMinigame() 是同步清空 currentMinigame 的，但 Together 的
        // MinigameBase_StartMinigame_MultiplayerPatch 可能在接下来几帧重新占用槽位。
        // 给一个等待窗口并留日志，避免「选完器官直接静默退出」无法定位。
        for (int i = 0; i < 30 && MinigameBase.main != null && MinigameBase.main.currentMinigame != null; i++)
            yield return null;
        if (MinigameBase.main == null || MinigameBase.main.currentMinigame != null)
        {
            Plugin.Log.LogWarning("[SurgeryMenu] cannot launch organ repair: minigame slot still occupied.");
            yield break;
        }
        if (item == null || limb?.body == null)
        {
            Plugin.Log.LogWarning("[SurgeryMenu] cannot launch organ repair: item or limb lost.");
            yield break;
        }
        MinigameBase.main.StartMinigame(new OrganRepairMinigame(limb, item, isCms, liver), item);
    }

    internal static bool HasMedicine(Limb limb, bool liver, out Item? medicine)
    {
        medicine = null;
        if (limb?.body == null) return false;
        // 修复药由治疗者提供，从治疗者背包检查（多人时目标可能是他人）
        var healer = PlayerCamera.main?.body ?? limb.body;
        string id = liver ? OrganSupportItems.LiverSurgeryId : OrganSupportItems.KidneySurgeryId;
        return healer.FindByIdThorough(id, out medicine) && medicine != null && medicine.condition > 0f;
    }

    public override void Update(List<RaycastResult> uiCasts)
    {
        // MinigameBase.StartMinigame 会在 Start() 之后覆写 guideText，这里补一次引导文本。
        if (!_guideApplied)
        {
            _guideApplied = true;
            ApplyGuide();
        }

        if (_clickCooldown > 0f)
        {
            _clickCooldown -= Time.deltaTime;
            return;
        }

        if (!Minigame.game.handStartedClicking) return;

        Vector2 hand = Minigame.game.handPos;
        foreach (var entry in _entries)
        {
            if (entry.Rect == null) continue;
            Vector2 pos = entry.Rect.anchoredPosition;
            var rect = new Rect(pos - ButtonSize * 0.5f, ButtonSize);
            if (!rect.Contains(hand)) continue;

            if (!entry.Enabled)
            {
                Alert("surgery.menu.locked");
                return;
            }

            _clickCooldown = 0.35f;
            Sound.Play("prosthesisclick", Vector2.zero, true, false, null, 1f, 1f, true);
            entry.OnClick();
            return;
        }
    }

    private void AddButton(string localeKey, Vector2 pos, bool enabled, Action? onClick, string? iconFile = null)
    {
        var buttonArt = (enabled ? SurgeryArt.Get("surgery_btn_enabled.png") : SurgeryArt.Get("surgery_btn_disabled.png"))
                        ?? SurgeryArt.Get("surgery_btn.png");
        var background = AddImage(buttonArt ?? WhiteSprite(), pos, ButtonSize,
            buttonArt != null ? Color.white : enabled ? new Color(0.20f, 0.26f, 0.24f, 1f) : new Color(0.16f, 0.16f, 0.18f, 1f));
        if (background == null) return;

        var rect = background.rectTransform;
        var entry = new Entry
        {
            Rect = rect,
            Enabled = enabled,
            OnClick = onClick ?? (() => { })
        };
        _entries.Add(entry);

        if (!string.IsNullOrEmpty(iconFile))
        {
            var iconSprite = SurgeryArt.Get(iconFile!);
            if (iconSprite != null)
            {
                var iconGo = new GameObject("icon", typeof(RectTransform), typeof(Image));
                iconGo.transform.SetParent(rect, false);
                var iconRect = (RectTransform)iconGo.transform;
                iconRect.anchorMin = iconRect.anchorMax = iconRect.pivot = new Vector2(0.5f, 0.5f);
                iconRect.anchoredPosition = new Vector2(-ButtonSize.x * 0.5f + 44f, 0f);
                iconRect.sizeDelta = new Vector2(56f, 56f);
                var iconImage = iconGo.GetComponent<Image>();
                iconImage.sprite = iconSprite;
                iconImage.preserveAspect = true;
                iconImage.color = enabled ? Color.white : new Color(0.55f, 0.55f, 0.6f, 1f);
                iconImage.raycastTarget = false;
            }
        }

        var labelGo = new GameObject("label", typeof(RectTransform));
        labelGo.transform.SetParent(rect, false);
        var labelRect = (RectTransform)labelGo.transform;
        labelRect.anchorMin = labelRect.anchorMax = labelRect.pivot = new Vector2(0.5f, 0.5f);
        labelRect.anchoredPosition = Vector2.zero;
        labelRect.sizeDelta = new Vector2(ButtonSize.x - 24f, ButtonSize.y - 8f);

        var label = labelGo.AddComponent<TextMeshProUGUI>();
        label.text = I18n.Tr(localeKey);
        label.fontSize = 30f;
        label.alignment = TextAlignmentOptions.Center;
        label.enableWordWrapping = false;
        label.raycastTarget = false;
        label.color = enabled ? Color.white : new Color(0.55f, 0.55f, 0.58f, 1f);
        var font = Minigame.game.guideText != null ? Minigame.game.guideText.font : null;
        if (font == null) font = TMP_Settings.defaultFontAsset;
        if (font != null) label.font = font;
    }

    private string _guideKey = "surgery.menu.guide";
    private string? _guideRaw;
    private bool _guideApplied;

    private void SetGuide(string key)
    {
        _guideKey = key;
        _guideRaw = null;
        ApplyGuide();
    }

    /// <summary>直接显示一段文本（不走 key）。</summary>
    private void SetGuideText(string text)
    {
        _guideRaw = text;
        ApplyGuide();
    }

    private void ApplyGuide()
    {
        string text = !string.IsNullOrEmpty(_guideRaw) ? _guideRaw! : I18n.Tr(_guideKey);
        try { Minigame.game.guideText.text = text; } catch (System.Exception ex) { Plugin.Log.LogWarning($"[Medical] ignored: {ex.Message}"); }
    }

    private void Alert(string key) => Alert(key, null);

    /// <summary>带参数的提示（例如「已修复 3/3 次」）。</summary>
    private void Alert(string key, object[]? args)
    {
        string text = args != null && args.Length > 0 ? I18n.TrFmt(key, args) : I18n.Tr(key);
        PlayerCamera.main?.DoAlert(text, true);
        Sound.Play("prosthesisclick", Vector2.zero, true, false, null, 1f, 1f, true);
    }

    private Image? AddImage(Sprite? sprite, Vector2 pos, Vector2 size, Color tint)
    {
        if (_root == null) return null;
        var go = new GameObject("surgery_menu_img", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(_root.transform, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var img = go.GetComponent<Image>();
        img.sprite = sprite;
        img.color = tint;
        img.raycastTarget = false;
        return img;
    }

    private static Sprite? _white;
    private static Sprite WhiteSprite()
    {
        if (_white != null) return _white;
        var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
        for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++) tex.SetPixel(x, y, Color.white);
        tex.Apply();
        return _white = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 100f);
    }
}
