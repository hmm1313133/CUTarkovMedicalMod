using System;
using System.Collections.Generic;
using CUTarkovMedicalMod.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 衰竭器官修复小游戏：切开皮肤 → 拉开皮肤 → 用原版注射器小游戏打修复药 → 缝合。
/// 仅腹部、器官衰竭时可用；成功后完整度 65、负担 30。
/// </summary>
internal sealed class OrganRepairMinigame : Minigame
{
    private enum Phase { Cut, Retract, Bone, Inject, Suture, Gauze }

    /// <summary>这次手术要做什么：器官衰竭修复 / 单纯止血 / 骨折内固定。</summary>
    internal enum RepairMode { Organ, Bleed, Fracture }

    /// <summary>一处创口：切口贴图 + 它自己的针眼。止血手术会同时摆出多处，逐处缝合。</summary>
    private sealed class Wound
    {
        internal float Y;
        internal int PlannedStitches;
        internal readonly List<Image> Points = new();

        internal Sprite? CavityArt;
        internal Sprite? SkinArt;
        internal Sprite? SkinUpperArt;
        internal Sprite? SkinLowerArt;
        internal Sprite? FaceUpperArt;
        internal Sprite? FaceLowerArt;

        internal Image? Cavity;
        internal Image? Skin;
        internal Image? SkinUpper;
        internal Image? SkinLower;
        internal Image? FaceUpper;
        internal Image? FaceLower;
    }

    private const float ScreenSize = 1048f;
    private const float CutY = 40f;

    // 切口贴图（自绘）时的固定高度，避免拉开阶段被拉伸变形。
    private const float IncisionCavityH = 6f;    // 腔体比创口多出来的余量（藏在皮缘下面）
    private const float IncisionSkinH = 100f;

    private readonly Limb _limb;
    private readonly Item _item;
    private readonly bool _isCms;
    private readonly bool _liver;
    private readonly bool _resumeSuture;   // 从注射小游戏回来，直接进缝合阶段
    private RepairMode _mode;
    private readonly List<Image> _bones = new();
    private readonly List<Image> _staples = new();
    private bool[] _stapled = new bool[2];
    private int _stapledCount;
    private float _stapleCooldown;
    private Image? _gauze;
    private float _gauzeDelay;
    private bool _loggedTipOffset;
    private Image? _tipMarker;
    private bool _gauzeDragging;
    private Vector2 _gauzePos;
    private static readonly Vector2 GauzeHome = new Vector2(250f, -170f);   // 初始放在离伤口较远的地方
    private static readonly Vector2 GauzeSize = new Vector2(360f, 340f);    // 拖动时大小（贴图是 300x300 方形，保持接近方形）
    private static readonly Vector2 GauzePlaced = new Vector2(400f, 360f);  // 盖上后的大小：宽过 380 的创口，高过最多 3 处伤口（±140）
    private RectTransform? _boneClip;      // 断骨裁剪容器（RectMask2D）
    private float[] _gapXs = System.Array.Empty<float>();     // 本次手术的断口位置
    private float[] _pieceXs = System.Array.Empty<float>();   // 每节骨头的中心
    private float[] _pieceWs = System.Array.Empty<float>();   // 每节骨头的宽度

    private Phase _phase;
    private GameObject? _root;
    private Image? _cutBase;
    private Image? _cutSkin;          // 整张皮缘（旧贴图回退用）
    private Image? _cutSkinUpper;     // 上唇（皮肤）
    private Image? _cutSkinLower;     // 下唇（皮肤）
    private Image? _cutFaceUpper;     // 上唇切面（肌肉断面 + 阴影）
    private Image? _cutFaceLower;     // 下唇切面
    private readonly List<Image> _threads = new();   // 缝合线（点与点之间的淡蓝线）
    private readonly List<Image> _dashes = new();
    private Image? _upperClamp;
    private Image? _lowerClamp;
    private Image? _sutureNeedle;
    private Sprite? _pinchHand;       // 手 + 缝合针
    private Sprite? _staplerHand;     // 手 + 骨钉枪
    private readonly List<Image> _suturePoints = new();
    private Image? _misstepFill;

    private Sprite? _cutBaseArt;
    private Sprite? _cutSkinArt;
    private Sprite? _cutSkinUpperArt;
    private Sprite? _cutSkinLowerArt;
    private Sprite? _cutFaceUpperArt;
    private Sprite? _cutFaceLowerArt;

    private float _cutProgress;
    private float _cutMisstep;
    private float _strayCooldown;
    private float _straySkinTimer;   // 切错时每 0.2 秒扣 1 点皮肤
    private float _strayArmTimer;
    private AudioSource? _sfx;          // 原版截肢音效（循环，按速度调音量）
    private float _lastRetractSpan;
    private bool _loggedHandRect;
    private readonly List<(Image img, Vector2 pos)> _strayCuts = new();   // 切错位置留下的小伤口
    private float _lastCutHandX;
    private const float CutSafeSpeed = 620f;     // 低于这个速度算缓慢切开（放宽了）
    private const float CutRushSpeed = 1500f;    // 到这个速度疼痛拉满
    private float _retractUp;         // 上唇撑开量
    private float _retractDown;       // 下唇撑开量
    private bool _upperHeld;
    private bool _lowerHeld;
    private bool _upperRetracted;
    private bool _lowerRetracted;
    private bool _withdrawing;        // 缝合前把夹子收回的过场
    private float _withdrawT;
    private int _sutureIndex;
    private float _sutureWrongCooldown;
    private float _sutureStartBleed;
    private float _sutureStartSkin;
    private float _sutureMisstep;      // 缝合失误条：扎错一次 +0.2，约 5 次失败
    private float _sutureDx;           // 相邻针眼水平间距（针数多时收窄）
    private float _sutureHitRadius;    // 本次缝合的判定半径（密时收窄，避免点哪都算中）
    private float _suturePointSize;    // 针眼贴图边长（密时收窄，避免重叠）
    private float _bleedPerStitch;     // 止血：每缝一针减掉的 bleedAmount
    private float _bleedLitersPerUnit; // 止血：1 点 bleedAmount 等于多少升/分钟
    private float _kitSpent;           // 本次小游戏已提交/扣掉的手术包耐久（客机本地 condition 不变）
    private readonly List<Wound> _bleedWounds = new();   // 止血手术摆出来的所有伤口
    private Wound? _activeWound;        // 当前正在缝的那一处
    private int _woundIndex;            // 当前是第几处伤口
    private int _stitchedTotal;         // 本次手术已缝的总针数（跨伤口）
    private int _bleedTotalStitches;    // 本次止血手术规划的总针数
    private float _fractureStartTimer;  // 进骨钉阶段时的剩余愈合时间
    private bool _inputArmed;           // 鼠标松开过一次才允许判定（防止进界面那一帧误触）

    internal OrganRepairMinigame(Limb limb, Item item, bool isCms, bool liver, bool resumeSuture = false)
    {
        _limb = limb;
        _item = item;
        _isCms = isCms;
        _liver = liver;
        _resumeSuture = resumeSuture;
        _phase = resumeSuture ? Phase.Suture : Phase.Cut;
    }

    /// <summary>止血 / 骨折内固定用：不走注射阶段。</summary>
    internal OrganRepairMinigame(Limb limb, Item item, bool isCms, RepairMode mode)
        : this(limb, item, isCms, false, false)
    {
        _mode = mode;
        _phase = mode == RepairMode.Bleed ? Phase.Suture : Phase.Cut;
    }

    public override HandSpriteType HandType()
    {
        return _phase switch
        {
            Phase.Cut => HandSpriteType.Blade,
            Phase.Retract => HandSpriteType.Grasp,   // 用手抓夹子
            Phase.Suture => HandSpriteType.Tweezers, // 捏着的手
            _ => HandSpriteType.Grasp
        };
    }

    /// <summary>切开阶段把手术刀横过来拿（100° 与原版截肢小游戏一致），其余阶段不转。</summary>
    public override float HandRotOffset()
    {
        return _phase == Phase.Cut ? 100f : 0f;
    }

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
            Plugin.Log?.LogError($"[OrganRepair] CreateScreen failed: {ex}");
            Minigame.game.EndMinigame();
            return;
        }

        if (Minigame.game.spawnedMiniGame == null)
        {
            Minigame.game.EndMinigame();
            return;
        }

        // 上限疲劳：该器官的修复次数已用尽时直接退出，手术包不会被消耗。
        if (_mode == RepairMode.Organ && !_resumeSuture && RepairLimitReached(out int used, out int limit))
        {
            Plugin.Log?.LogInfo($"[OrganRepair] aborted: repair limit reached ({used}/{limit}).");
            Alert("surgery.menu.repair_limit", new object[] { used, limit });
            Minigame.game.EndMinigame();
            return;
        }

        // 兜底：智力不足不能做器官衰竭修复（多人时以操刀者为准）
        if (!_resumeSuture && !OrganSurgeryGate.CanOperate(out int intellect))
        {
            Plugin.Log?.LogInfo($"[OrganRepair] 智力不足：INT={intellect}（需要 > {OrganSurgeryGate.MinIntellect}），取消手术");
            Alert("surgery.menu.need_int");
            Minigame.game.EndMinigame();
            return;
        }

        // 状态守卫：骨折内固定只解除 broken、清空 boneHealTimer，脱臼要做的是复位。
        // 菜单入口已有 CanFracture 检查，这里再挡一道，防止任何绕过菜单的启动路径白扣一整台耐久。
        if (_mode == RepairMode.Fracture && !LimbSurgery.CanFracture(_limb))
        {
            Plugin.Log?.LogInfo("[OrganRepair] aborted: limb is not fractured.");
            Alert("surgery.menu.no_fracture");
            Minigame.game.EndMinigame();
            return;
        }

        // 耐久预检：器官 / 骨折要求付清整台（切开 + 撑开 + 注射 + 缝合），不够就拒绝开工；
        // 止血按针收费，只要还能支付一针就允许开刀，缝到耐久用尽为止。
        // 旧实现不检查，耐久中途归零会被原版销毁手术包，MinigameBase 随即静默结束小游戏：
        // 器官可能已经修好，但创口不缝合、玩家也看不到任何提示。
        // 从注射小游戏回来（_resumeSuture）时前面的阶段已经扣过，只剩注射 + 缝合，不再重复预检。
        if (!_resumeSuture && !CanStartMode())
        {
            float have = _item != null ? _item.condition : 0f;
            Plugin.Log?.LogInfo($"[OrganRepair] aborted: kit durability {have:0.###} cannot cover this procedure.");
            Alert("surgery.menu.kit_worn");
            Minigame.game.EndMinigame();
            return;
        }

        _root = Minigame.game.spawnedMiniGame.gameObject;
        ClearRoot();
        CreateCutAudio();

        var background = SurgeryArt.Get("surgery_bg.png");
        if (background != null)
            AddImage(background, Vector2.zero, new Vector2(ScreenSize, ScreenSize), Color.white);
        else
            AddImage(WhiteSprite(null), Vector2.zero, new Vector2(ScreenSize, ScreenSize), new Color(0.03f, 0.03f, 0.04f, 1f));

        var field = SurgeryArt.Get("surgery_field.png");
        if (field != null)
            AddImage(field, new Vector2(0f, 40f), new Vector2(480f, 620f), Color.white);
        else if (background == null)
            AddImage(Ellipse(new Color(0.72f, 0.56f, 0.45f)), new Vector2(0f, 40f), new Vector2(480f, 620f), Color.white);

        BuildMisstepBar();
        if (_mode == RepairMode.Bleed)
        {
            // 止血的创口在 BeginSuture 里按规划摆（可能多处），不用主切口的单伤口外观。
            BeginSuture();
        }
        else if (_resumeSuture)
        {
            // 注射完成回来：扣注射阶段的耐久，再把夹子收回、创口合上，开始缝合
            SurgeryCost.Consume(_item, SurgeryCost.OrganInject(_isCms), "inject");
            SetupOpenedWound();
            _phase = Phase.Suture;
            _withdrawing = true;
            _withdrawT = 0f;
            SetGuide("organRepair.guide.suture", new object[] { SutureDefaultPoints, 1, 1 });
        }
        else
        {
            BeginCut();
        }
    }

    /// <summary>把夹子从拉开位慢慢收回到原位，收回后隐藏，创口合拢。</summary>
    private void UpdateWithdraw()
    {
        UpdateRetractAudio();
        _withdrawT = Mathf.Min(1f, _withdrawT + Time.deltaTime / 0.35f);
        float k = Mathf.SmoothStep(0f, 1f, _withdrawT);
        float d = Mathf.Lerp(ClampPullTarget, 0f, k);   // 完全合拢
        if (_upperClamp != null)
            _upperClamp.rectTransform.anchoredPosition = new Vector2(-ClampSideX, CutY + ClampGripOffset + d);
        if (_lowerClamp != null)
            _lowerClamp.rectTransform.anchoredPosition = new Vector2(ClampSideX, CutY - ClampGripOffset - d);
        ApplyRetract(d, d);
        if (_withdrawT < 1f) return;

        _withdrawing = false;
        HideBoneLayer();
        if (_upperClamp != null) _upperClamp.gameObject.SetActive(false);
        if (_lowerClamp != null) _lowerClamp.gameObject.SetActive(false);
        BeginSuture();
    }

    /// <summary>缝合阶段把原版手换成"去镊子的捏合手"（针画在手下面，被手指压住）。</summary>
    private void ApplyPinchHand()
    {
        var host = MinigameBase.main;
        if (host == null || host.handTransform == null) return;
        var img = host.handTransform.GetComponent<Image>();
        if (img == null) return;

        // 优先用"手 + 缝合针"合成图；没有就退回"去镊子的捏合手"
        _pinchHand ??= SurgeryArt.Get("surgery_hand_with_needle.png")
                       ?? SurgeryArt.Get("surgery_hand_pinch.png");
        if (_pinchHand != null) img.sprite = _pinchHand;
    }

    /// <summary>骨钉阶段把原版手换成"手 + 骨钉枪"合成图。</summary>
    private void ApplyStaplerHand()
    {
        var host = MinigameBase.main;
        if (host == null || host.handTransform == null) return;
        var img = host.handTransform.GetComponent<Image>();
        if (img == null) return;
        _staplerHand ??= SurgeryArt.Get("handWithstapler.png");
        if (_staplerHand != null) img.sprite = _staplerHand;
    }

    /// <summary>从注射小游戏回来时，直接把创口摆成"已切开、已撑开"的状态。</summary>
    private void SetupOpenedWound()
    {
        CreateIncisionObjects();
        _cutProgress = 1f;
        if (_cutBase != null)
        {
            _cutBase.gameObject.SetActive(true);
            _cutBase.fillAmount = 1f;
        }
        if (_cutSkinUpper != null)
        {
            _cutSkinUpper.gameObject.SetActive(true);
            _cutSkinUpper.fillAmount = 1f;
        }
        if (_cutSkinLower != null)
        {
            _cutSkinLower.gameObject.SetActive(true);
            _cutSkinLower.fillAmount = 1f;
        }
        if (_cutFaceUpper != null)
        {
            _cutFaceUpper.gameObject.SetActive(true);
            if (_cutFaceUpperArt != null) _cutFaceUpper.fillAmount = 1f;
            _cutFaceUpper.color = Color.white;
        }
        if (_cutFaceLower != null)
        {
            _cutFaceLower.gameObject.SetActive(true);
            if (_cutFaceLowerArt != null) _cutFaceLower.fillAmount = 1f;
            _cutFaceLower.color = Color.white;
        }
        CreateClamps();
        _upperRetracted = _lowerRetracted = true;
        if (_upperClamp != null)
            _upperClamp.rectTransform.anchoredPosition =
                new Vector2(-ClampSideX, CutY + ClampGripOffset + ClampPullTarget);
        if (_lowerClamp != null)
            _lowerClamp.rectTransform.anchoredPosition =
                new Vector2(ClampSideX, CutY - ClampGripOffset - ClampPullTarget);
        ApplyRetract(ClampPullTarget, ClampPullTarget);
    }

    // ------------------------------------------------------------- Cut

    private void BeginCut()
    {
        _phase = Phase.Cut;
        _cutProgress = 0f;
        _cutMisstep = 0f;
        SurgeryHandScale.Set(0.55f);   // 原版刀手缩小
        _lastCutHandX = Minigame.game.handPos.x;
        SetGuide("organRepair.guide.cut");

        var cutGuide = SurgeryArt.Get("surgery_cut_guide.png");
        if (cutGuide != null)
        {
            var guide = AddImage(cutGuide, new Vector2(0f, CutY), new Vector2(360f, 40f), new Color(1f, 1f, 1f, 0.55f));
            if (guide != null) _dashes.Add(guide);
        }
        else
        {
            for (int i = 0; i < 18; i++)
            {
                var dash = AddImage(WhiteSprite(null), new Vector2(-180f + i * 21f, CutY), new Vector2(12f, 3f), new Color(1f, 1f, 1f, 0.55f));
                if (dash != null) _dashes.Add(dash);
            }
        }

        CreateIncisionObjects();
    }

    /// <summary>创建主切口（器官 / 骨折用）：结果写回主切口字段，切开与撑开阶段都读它们。</summary>
    private void CreateIncisionObjects()
    {
        var wound = CreateIncisionAt(CutY);
        _cutBaseArt = wound.CavityArt;
        _cutSkinArt = wound.SkinArt;
        _cutSkinUpperArt = wound.SkinUpperArt;
        _cutSkinLowerArt = wound.SkinLowerArt;
        _cutFaceUpperArt = wound.FaceUpperArt;
        _cutFaceLowerArt = wound.FaceLowerArt;
        _cutBase = wound.Cavity;
        _cutSkin = wound.Skin;
        _cutSkinUpper = wound.SkinUpper;
        _cutSkinLower = wound.SkinLower;
        _cutFaceUpper = wound.FaceUpper;
        _cutFaceLower = wound.FaceLower;
    }

    /// <summary>
    /// 在指定高度建一条切口（腔体 + 上下皮缘 + 上下切面），初始全部隐藏。
    /// 主切口与止血手术的多处伤口共用这一个构建器，保证外观完全一致。
    /// </summary>
    private Wound CreateIncisionAt(float y)
    {
        var wound = new Wound { Y = y };
        wound.CavityArt = SurgeryArt.Get("surgery_incision_cavity.png");
        wound.SkinArt = SurgeryArt.Get("surgery_incision_skin.png");
        wound.SkinUpperArt = SurgeryArt.Get("surgery_incision_skin_upper.png");
        wound.SkinLowerArt = SurgeryArt.Get("surgery_incision_skin_lower.png");
        wound.FaceUpperArt = SurgeryArt.Get("surgery_incision_cutface_upper.png");
        wound.FaceLowerArt = SurgeryArt.Get("surgery_incision_cutface_lower.png");
        bool splitLip = wound.SkinUpperArt != null && wound.SkinLowerArt != null;

        wound.Cavity = AddImage(wound.CavityArt ?? WhiteSprite(null), new Vector2(-180f, y),
            wound.CavityArt != null ? new Vector2(360f, IncisionCavityH) : new Vector2(1f, 6f),
            wound.CavityArt != null ? Color.white : new Color(0.35f, 0.02f, 0.02f, 1f));
        if (wound.Cavity != null) wound.Cavity.rectTransform.pivot = new Vector2(0f, 0.5f);
        if (wound.CavityArt != null && wound.Cavity != null)
        {
            SetFilled(wound.Cavity);
            wound.Cavity.fillAmount = 0f;
        }
        if (wound.Cavity != null) wound.Cavity.gameObject.SetActive(false);

        if (splitLip)
        {
            // 上唇：皮肤（锚在切缘向上长）+ 切面（锚在切缘向下长）
            wound.SkinUpper = AddImage(wound.SkinUpperArt!, new Vector2(-190f, y),
                new Vector2(380f, IncisionSkinH2), Color.white);
            if (wound.SkinUpper != null)
            {
                wound.SkinUpper.rectTransform.pivot = new Vector2(0f, 0f);
                wound.SkinUpper.rectTransform.anchoredPosition = new Vector2(-190f, y);
                SetFilled(wound.SkinUpper);
                wound.SkinUpper.fillAmount = 0f;
                wound.SkinUpper.gameObject.SetActive(false);
            }
            wound.FaceUpper = AddImage(wound.FaceUpperArt ?? WhiteSprite(null), new Vector2(-190f, y),
                new Vector2(380f, IncisionFaceH), wound.FaceUpperArt != null ? Color.white : new Color(0.94f, 0.75f, 0f, 1f));
            if (wound.FaceUpper != null)
            {
                wound.FaceUpper.rectTransform.pivot = new Vector2(0f, 1f);
                wound.FaceUpper.rectTransform.anchoredPosition = new Vector2(-190f, y);
                if (wound.FaceUpperArt != null) SetFilled(wound.FaceUpper);
                wound.FaceUpper.fillAmount = 0f;
                wound.FaceUpper.gameObject.SetActive(false);
            }

            // 下唇：皮肤向下长 + 切面向上长
            wound.SkinLower = AddImage(wound.SkinLowerArt!, new Vector2(-190f, y),
                new Vector2(380f, IncisionSkinH2), Color.white);
            if (wound.SkinLower != null)
            {
                wound.SkinLower.rectTransform.pivot = new Vector2(0f, 1f);
                wound.SkinLower.rectTransform.anchoredPosition = new Vector2(-190f, y);
                SetFilled(wound.SkinLower);
                wound.SkinLower.fillAmount = 0f;
                wound.SkinLower.gameObject.SetActive(false);
            }
            wound.FaceLower = AddImage(wound.FaceLowerArt ?? WhiteSprite(null), new Vector2(-190f, y),
                new Vector2(380f, IncisionFaceH), wound.FaceLowerArt != null ? Color.white : new Color(0.94f, 0.75f, 0f, 1f));
            if (wound.FaceLower != null)
            {
                wound.FaceLower.rectTransform.pivot = new Vector2(0f, 0f);
                wound.FaceLower.rectTransform.anchoredPosition = new Vector2(-190f, y);
                if (wound.FaceLowerArt != null) SetFilled(wound.FaceLower);
                wound.FaceLower.fillAmount = 0f;
                wound.FaceLower.gameObject.SetActive(false);
            }
        }
        else
        {
            // 没有拆分的皮缘贴图时，回退到整张皮缘图（不能上下撑开）。
            wound.Skin = AddImage(wound.SkinArt ?? WhiteSprite(null), new Vector2(wound.SkinArt != null ? -190f : -180f, y),
                wound.SkinArt != null ? new Vector2(380f, IncisionSkinH) : new Vector2(1f, 10f),
                wound.SkinArt != null ? Color.white : new Color(0.9f, 0.55f, 0.5f, 0.9f));
            if (wound.Skin != null) wound.Skin.rectTransform.pivot = new Vector2(0f, 0.5f);
            if (wound.SkinArt != null && wound.Skin != null)
            {
                SetFilled(wound.Skin);
                wound.Skin.fillAmount = 0f;
            }
            if (wound.Skin != null) wound.Skin.gameObject.SetActive(false);
        }
        return wound;
    }

    /// <summary>把一处切口摆成「已切开、待缝合」的样子（止血手术用）。</summary>
    private static void ShowClosedIncision(Wound wound)
    {
        if (wound.Cavity != null)
        {
            wound.Cavity.gameObject.SetActive(true);
            if (wound.CavityArt != null) wound.Cavity.fillAmount = 1f;
        }
        if (wound.SkinUpper != null) { wound.SkinUpper.gameObject.SetActive(true); wound.SkinUpper.fillAmount = 1f; }
        if (wound.SkinLower != null) { wound.SkinLower.gameObject.SetActive(true); wound.SkinLower.fillAmount = 1f; }
        if (wound.Skin != null)
        {
            wound.Skin.gameObject.SetActive(true);
            if (wound.SkinArt != null) wound.Skin.fillAmount = 1f;
        }
        if (wound.FaceUpper != null)
        {
            wound.FaceUpper.gameObject.SetActive(true);
            if (wound.FaceUpperArt != null) wound.FaceUpper.fillAmount = 1f;
            wound.FaceUpper.color = Color.white;
        }
        if (wound.FaceLower != null)
        {
            wound.FaceLower.gameObject.SetActive(true);
            if (wound.FaceLowerArt != null) wound.FaceLower.fillAmount = 1f;
            wound.FaceLower.color = Color.white;
        }
    }

    /// <summary>撑开阶段：按夹子被拉动的速度给声音。</summary>
    private void UpdateRetractAudio()
    {
        float span = _retractUp + _retractDown;
        float speed = Mathf.Abs(span - _lastRetractSpan) / Mathf.Max(1e-4f, Time.deltaTime);
        _lastRetractSpan = span;
        SetSfx(speed / 260f);
    }

    /// <summary>借用原版截肢小游戏的循环音效，按手部速度调音量。</summary>
    private void CreateCutAudio()
    {
        try
        {
            var prefab = Resources.Load<GameObject>("Special/AmputationMinigame");
            var template = prefab != null ? prefab.GetComponent<AudioSource>() : null;
            if (template == null || template.clip == null)
            {
                Plugin.Log?.LogInfo("[OrganRepair] 未找到截肢音效，跳过");
                return;
            }
            var go = new GameObject("surgery_sfx", typeof(AudioSource));
            go.transform.SetParent(Minigame.game.spawnedMiniGame, false);
            var src = go.GetComponent<AudioSource>();
            src.clip = template.clip;
            src.loop = true;
            src.playOnAwake = false;
            src.volume = 0f;
            src.spatialBlend = template.spatialBlend;
            src.outputAudioMixerGroup = template.outputAudioMixerGroup;
            src.Play();
            _sfx = src;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[OrganRepair] 音效初始化失败: {ex.Message}");
        }
    }

    private void SetSfx(float volume)
    {
        if (_sfx != null) _sfx.volume = Mathf.Clamp01(volume);
    }

    /// <summary>在切错的位置留下一条黄色小伤口。</summary>
    private void SpawnStrayCut(Vector2 at)
    {
        var art = SurgeryArt.Get("surgery_cut_stray.png");
        float w = UnityEngine.Random.Range(46f, 78f);
        var pos = new Vector2(Mathf.Clamp(at.x, -186f, 186f),
                              Mathf.Clamp(at.y, CutY - 230f, CutY + 230f));
        var img = AddImage(art ?? WhiteSprite(null), pos, new Vector2(w, w * 0.22f),
            art != null ? Color.white : new Color(0.94f, 0.75f, 0f, 1f));
        if (img == null) return;
        img.rectTransform.localRotation = Quaternion.Euler(0f, 0f, UnityEngine.Random.Range(-30f, 30f));
        _strayCuts.Add((img, pos));
    }

    private static void SetFilled(Image img)
    {
        img.type = Image.Type.Filled;
        img.fillMethod = Image.FillMethod.Horizontal;
        img.fillOrigin = (int)Image.OriginHorizontal.Left;
    }

    private void UpdateCut()
    {
        Vector2 hand = Minigame.game.handPos;
        bool holding = Minigame.game.handClicking;
        float dy = Mathf.Abs(hand.y - CutY);

        // 手的横向速度：划太快会造成大量疼痛和出血
        float handSpeed = Mathf.Abs(hand.x - _lastCutHandX) / Mathf.Max(1e-4f, Time.deltaTime);
        _lastCutHandX = hand.x;
        // 没有上限：手越快，这一帧的疼痛/出血越高
        float rush = Mathf.Max(0f, handSpeed - CutSafeSpeed) / 420f;

        // 切开音效：跟手的横向速度（原版截肢的算法）
        SetSfx(holding && dy <= 45f ? Mathf.Abs(Minigame.game.handVelocity.x) * 0.1f : 0f);

        if (holding)
        {
            if (dy <= 45f)
            {
                float target = Mathf.InverseLerp(-180f, 180f, hand.x);
                _strayArmTimer = 0f;
                if (target > _cutProgress)
                {
                    float dp = target - _cutProgress;
                    _cutProgress = target;                 // 完全跟手，没有限速
                    // 按推进量收费：划得越快，每推进 1% 的疼痛/出血代价越高
                    float k = 1f + rush * 7f;
                    SurgerySideEffectSync.AddLimbDelta(_limb,
                        dp * 15f * k,          // 慢划很轻
                        dp * 2.5f * k,
                        dp * 20f * k);         // 皮肤按进度扣：一刀划满扣 20
                    // 划得越快，失败进度涨得越多
                    _cutMisstep = Mathf.Min(1f, _cutMisstep + dp * rush * 0.25f);
                    if (_cutMisstep >= 1f)
                    {
                        Fail("organRepair.failed.bleed", 40f, 25f, 12f);
                        return;
                    }
                }
                ApplyPain(3.0f, 1.8f, 1.0f);
                // 划得快只加疼痛/出血，不会导致手术失败；失误条只增不减
            }
            else
            {
                float f = Mathf.InverseLerp(45f, 220f, dy);
                _strayArmTimer += Time.deltaTime;

                // 切错：每 0.2 秒扣 1 点皮肤
                _straySkinTimer += Time.deltaTime;
                while (_straySkinTimer >= 0.2f)
                {
                    _straySkinTimer -= 0.2f;
                    SurgerySideEffectSync.AddLimbDelta(_limb, 0f, 0f, 1f);
                }
                // 还没真正下刀（进度为 0）时不涨失误条，避免刚进界面就 1/4
                if (_cutProgress > 0.02f)
                    _cutMisstep = Mathf.Min(1f, _cutMisstep + Time.deltaTime * 1.7f * (0.5f + f));
                ApplyPain(5f + 10f * f, 2f + 8f * f, 1.5f + 4f * f);
                // 切错位置：在那里留下一条黄色伤口，并额外出血
                _strayCooldown -= Time.deltaTime;
                if (_strayArmTimer > 0.3f && _strayCooldown <= 0f && _strayCuts.Count < 16)
                {
                    _strayCooldown = 0.22f;
                    SpawnStrayCut(hand);
                    SurgerySideEffectSync.AddLimbDelta(_limb, 0f, 2.5f, 1.5f);
                }
                if (_cutMisstep >= 1f)
                {
                    Fail("organRepair.failed.bleed", 40f, 25f, 12f);
                    return;
                }
            }
        }
        // 失误条不回退
        else
        {
            _strayArmTimer = 0f;
        }

        if (_cutBase != null)
        {
            _cutBase.gameObject.SetActive(_cutProgress > 0.01f);
            if (_cutBaseArt != null)
                _cutBase.fillAmount = _cutProgress;
            else
                _cutBase.rectTransform.sizeDelta = new Vector2(360f * _cutProgress, _cutProgress < 0.34f ? 6f : _cutProgress < 0.67f ? 11f : 18f);
        }
        if (_cutSkin != null)
        {
            _cutSkin.gameObject.SetActive(_cutProgress > 0.01f);
            if (_cutSkinArt != null)
                _cutSkin.fillAmount = _cutProgress;
            else
                _cutSkin.rectTransform.sizeDelta = new Vector2(360f * _cutProgress, _cutProgress < 0.34f ? 10f : _cutProgress < 0.67f ? 16f : 26f);
        }
        if (_cutSkinUpper != null)
        {
            _cutSkinUpper.gameObject.SetActive(_cutProgress > 0.01f);
            _cutSkinUpper.fillAmount = _cutProgress;
        }
        if (_cutSkinLower != null)
        {
            _cutSkinLower.gameObject.SetActive(_cutProgress > 0.01f);
            _cutSkinLower.fillAmount = _cutProgress;
        }
        if (_cutFaceUpper != null)
        {
            _cutFaceUpper.gameObject.SetActive(_cutProgress > 0.01f);
            if (_cutFaceUpperArt != null) _cutFaceUpper.fillAmount = _cutProgress;
        }
        if (_cutFaceLower != null)
        {
            _cutFaceLower.gameObject.SetActive(_cutProgress > 0.01f);
            if (_cutFaceLowerArt != null) _cutFaceLower.fillAmount = _cutProgress;
        }
        foreach (var dash in _dashes)
        {
            if (dash != null) dash.color = new Color(1f, 1f, 1f, Mathf.Lerp(0.55f, 0.1f, _cutProgress));
        }

        if (_cutProgress >= 0.995f)
        {
            _cutProgress = 1f;
            SurgeryCost.Consume(_item, _mode == RepairMode.Fracture ? SurgeryCost.SurvFractureCut : SurgeryCost.OrganCut(_isCms), "cut");
        BeginRetract();
        }
    }

    // --------------------------------------------------------- Retract

    // 上下两个夹子的初始位置（夹口分别贴在切口上下缘，柄朝外）
    // 上下两个夹子：夹口贴在切口上下缘，往上下拉开时皮缘跟着走。
    private const float ClampGripOffset = 65f;    // 夹子中心到夹口（夹子宽 130 的一半）
    private const float ClampPullTarget = 90f;    // 拉开到这个距离算完成
    private const float ClampPullLimit = 150f;    // 最远可拖
    private const float ClampSideX = 34f;         // 上下夹子左右错开，避免夹口顶在一起
    private const float ClampW = 130f;
    private const float ClampH = 170f;
    private const float IncisionSkinH2 = 28f;     // 单张皮缘（皮肤）贴图的显示高度
    private const float IncisionFaceH = 6f;       // 单张切面贴图的显示高度（很薄一条线）
    private const float SutureGapMax = 0f;        // 缝合时不再留缝，只淡出表皮黄

    // 针相对手的位置（画面单位，想调针的位置改这里）
    private const float SutureNeedleH = 190f;

    // 缝合判定半径：6 针时是 22（越小越难，鼠标必须压在针眼上）；针数变密时按间距收窄。
    private const float SutureHitRadiusMax = 22f;
    private const float SutureHitRadiusMin = 10f;
    private const int SutureDefaultPoints = 6;      // 器官 / 骨折：固定 6 针
    private const float WoundSpacing = 140f;         // 多处伤口上下间距（手术视野高 620）
    private const float SutureSpanX = 160f;         // 针眼左右各到 160（创口 360 宽）
    private const float SutureRowOffset = 20f;      // 上下交错，避免相邻针眼挤在一条线上
    private const float SuturePointSize = 18f;

    // 「手 + 针」贴图里针尖的像素坐标（改这两个数就能把判定点对准针头）
    private const float NeedleTipPxX = 8f;
    private const float NeedleTipPxY = 12f;
    // 额外的手动微调（画面单位，正 X 向右、正 Y 向上）
    private static readonly Vector2 NeedleTipNudge = new Vector2(0f, 0f);

    // 合成贴图里针尖 / 枪口相对手部中心的偏移（画面单位，用来做命中判定）
    private static readonly Vector2 SutureAimOffset = new Vector2(-26f, 135f);
    private static readonly Vector2 BoneAimOffset = new Vector2(-40f, 120f);
    private static readonly Vector2 SutureNeedleOffset = new Vector2(-6f, -SutureNeedleH * 0.8f);   // 针尖正好落在鼠标位置
    private static readonly Vector2 SutureHandOffset = new Vector2(0f, -116f);      // 缝合时手往下，握住针的下半段

    private void BeginRetract()
    {
        _phase = Phase.Retract;
        _upperRetracted = _lowerRetracted = false;
        _upperHeld = _lowerHeld = false;
        _retractUp = 0f;
        _retractDown = 0f;
        SurgeryHandScale.Set(0.75f);
        SetGuide("organRepair.guide.retract");

        if (_cutBase != null && _cutBaseArt != null) _cutBase.fillAmount = 1f;
        if (_cutSkin != null && _cutSkinArt != null) _cutSkin.fillAmount = 1f;
        if (_cutSkinUpper != null) _cutSkinUpper.fillAmount = 1f;
        if (_cutSkinLower != null) _cutSkinLower.fillAmount = 1f;

        CreateClamps();
        ApplyRetract(0f, 0f);
    }

    /// <summary>上下两个夹子：夹口贴在切缘上，往上下拉开时皮缘跟着走。</summary>
    private void CreateClamps()
    {
        // 切口是横向的，所以往上下（垂直切口方向）撑开；同一张贴图旋转 ±90° 复用。
        var clampArt = SurgeryArt.Get("surgery_clamp_left.png") ?? SurgeryArt.Get("surgery_clamp_right.png");
        _upperClamp = AddImage(clampArt ?? ClampSprite(),
            new Vector2(-ClampSideX, CutY + ClampGripOffset), new Vector2(ClampW, ClampH), Color.white);
        if (_upperClamp != null)
            _upperClamp.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -90f);   // 夹口朝下

        _lowerClamp = AddImage(clampArt ?? ClampSprite(),
            new Vector2(ClampSideX, CutY - ClampGripOffset), new Vector2(ClampW, ClampH), Color.white);
        if (_lowerClamp != null)
            _lowerClamp.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 90f);    // 夹口朝上
    }

    /// <summary>上下分别撑开：各自跟自己的夹子走，腔体同时覆盖两边。</summary>
    private void ApplyRetract(float up, float down)
    {
        _retractUp = Mathf.Clamp(up, 0f, ClampPullLimit);
        _retractDown = Mathf.Clamp(down, 0f, ClampPullLimit);
        if (_cutSkinUpper != null)
            _cutSkinUpper.rectTransform.anchoredPosition = new Vector2(-190f, CutY + _retractUp);
        if (_cutSkinLower != null)
            _cutSkinLower.rectTransform.anchoredPosition = new Vector2(-190f, CutY - _retractDown);
        // 小伤口贴在皮肤上：跟着被拉开的那一侧一起移动
        for (int i = 0; i < _strayCuts.Count; i++)
        {
            var img = _strayCuts[i].img;
            if (img == null) continue;
            Vector2 basePos = _strayCuts[i].pos;
            float d = basePos.y - CutY;
            float shift = d >= 0f ? _retractUp : -_retractDown;
            float falloff = Mathf.Clamp01(1f - Mathf.Abs(d) / 150f);
            img.rectTransform.anchoredPosition = basePos + new Vector2(0f, shift * falloff);
        }
        if (_cutFaceUpper != null)
            _cutFaceUpper.rectTransform.anchoredPosition = new Vector2(-190f, CutY + _retractUp);
        if (_cutFaceLower != null)
            _cutFaceLower.rectTransform.anchoredPosition = new Vector2(-190f, CutY - _retractDown);
        if (_cutBase != null && _cutBaseArt != null)
        {
            _cutBase.rectTransform.sizeDelta = new Vector2(360f, IncisionCavityH + _retractUp + _retractDown);
            _cutBase.rectTransform.anchoredPosition = new Vector2(-180f, CutY + (_retractUp - _retractDown) * 0.5f);
        }
    }

    private void UpdateRetract()
    {
        UpdateRetractAudio();
        Vector2 hand = Minigame.game.handPos;
        bool holding = Minigame.game.handClicking;
        ApplyPain(1.2f, 0.2f, 0.2f);

        if (_upperClamp != null && !_upperRetracted)
        {
            if (holding && Vector2.Distance(hand, _upperClamp.rectTransform.anchoredPosition) < 110f) _upperHeld = true;
            if (!holding) _upperHeld = false;
            if (_upperHeld)
            {
                float y = Mathf.Clamp(hand.y, CutY + ClampGripOffset, CutY + ClampGripOffset + ClampPullLimit);
                if (y - (CutY + ClampGripOffset) >= ClampPullTarget)
                {
                    y = CutY + ClampGripOffset + ClampPullTarget;
                    _upperRetracted = true;
                    _upperHeld = false;
                }
                _upperClamp.rectTransform.anchoredPosition = new Vector2(-ClampSideX, y);
            }
        }

        if (_lowerClamp != null && !_lowerRetracted)
        {
            if (holding && Vector2.Distance(hand, _lowerClamp.rectTransform.anchoredPosition) < 110f) _lowerHeld = true;
            if (!holding) _lowerHeld = false;
            if (_lowerHeld)
            {
                float y = Mathf.Clamp(hand.y, CutY - ClampGripOffset - ClampPullLimit, CutY - ClampGripOffset);
                if ((CutY - ClampGripOffset) - y >= ClampPullTarget)
                {
                    y = CutY - ClampGripOffset - ClampPullTarget;
                    _lowerRetracted = true;
                    _lowerHeld = false;
                }
                _lowerClamp.rectTransform.anchoredPosition = new Vector2(ClampSideX, y);
            }
        }

        // 皮缘跟着夹子的实际位置走（松手也不会弹回去），谁拉得多创口就多大。
        float upperD = _upperClamp != null
            ? Mathf.Clamp(_upperClamp.rectTransform.anchoredPosition.y - (CutY + ClampGripOffset), 0f, ClampPullLimit)
            : 0f;
        float lowerD = _lowerClamp != null
            ? Mathf.Clamp((CutY - ClampGripOffset) - _lowerClamp.rectTransform.anchoredPosition.y, 0f, ClampPullLimit)
            : 0f;
        ApplyRetract(upperD, lowerD);

        if (!_upperRetracted || !_lowerRetracted) return;
        if (_mode == RepairMode.Fracture)
        {
            SurgeryCost.Consume(_item, SurgeryCost.SurvFractureRetract, "retract");
            BeginBone();
        }
        else
        {
            SurgeryCost.Consume(_item, SurgeryCost.OrganRetract(_isCms), "retract");
            BeginInject();
        }
    }

    // ---------------------------------------------------------- Inject

    /// <summary>撑开完成后：关掉自己的界面，改用原版注射器小游戏打药，打完再回到缝合阶段。</summary>
    private void BeginInject()
    {
        _phase = Phase.Inject;
        var limb = _limb;
        var item = _item;
        bool isCms = _isCms;
        bool liver = _liver;
        var host = Minigame.game;
        Minigame.game.EndMinigame();
        if (host != null) host.StartCoroutine(RunVanillaInjection(limb, item, isCms, liver));
    }

    private static System.Collections.IEnumerator RunVanillaInjection(Limb limb, Item item, bool isCms, bool liver)
    {
        // EndMinigame() 是同步清空 currentMinigame 的，但 Together 的
        // MinigameBase_StartMinigame_MultiplayerPatch 可能在接下来几帧重新占用槽位。
        // 给一个等待窗口并给每个退出点留日志，避免「到注射环节直接静默退出」无法定位。
        for (int i = 0; i < 30 && MinigameBase.main != null && MinigameBase.main.currentMinigame != null; i++)
            yield return null;
        if (MinigameBase.main == null || MinigameBase.main.currentMinigame != null)
        {
            Plugin.Log.LogWarning("[OrganRepair] inject aborted: minigame slot still occupied.");
            AbortAlert("organRepair.aborted");
            yield break;
        }
        if (limb?.body == null)
        {
            Plugin.Log.LogWarning("[OrganRepair] inject aborted: target limb/body lost.");
            AbortAlert("organRepair.aborted");
            yield break;
        }

        var healer = PlayerCamera.main?.body ?? limb.body;
        string id = liver ? OrganSupportItems.LiverSurgeryId : OrganSupportItems.KidneySurgeryId;
        Item? med = null;
        if (healer == null || !healer.FindByIdThorough(id, out med) || med == null || med.condition <= 0f)
        {
            Plugin.Log.LogWarning($"[OrganRepair] inject aborted: no usable '{id}' in healer inventory.");
            AbortAlert("organRepair.aborted");
            yield break;
        }

        float injected = 0f;
        bool done = false;
        var medicine = med;
        // 原版注射小游戏把 currentItem.condition 当进度：condition 归零就停止回调 OnUse。
        // 旧实现按 amount 原样扣药，condition < 1 的药必然在 injected 推满之前归零，
        // 于是必然落进「注射中断」分支（整支药作废 + 手术取消）。
        // 改为按初始 condition 归一化：推入比例 = 药品消耗比例，injected 推满时药正好用完。
        // 客机本地 condition 不会变（耐久由主机扣），归一化后两端扣掉的药量一致。
        float doseStart = Mathf.Max(1e-4f, medicine.condition);
        SyringeMinigame.OnSyringeUse onUse = amount =>
        {
            if (done) return;
            injected = Mathf.Clamp01(injected + amount);
            // v0.6：药品耐久由主机权威持有，客机本地写会被覆盖，改为按增量同步。
            if (medicine != null)
                SurgerySideEffectSync.ConsumeCondition(medicine, amount * doseStart, "inject-dose");
            if (injected >= 0.999f)
            {
                done = true;
                Minigame.game?.EndMinigame();
            }
        };

        var syringe = new SyringeMinigame(onUse, limb, new Color(0.78f, 0.82f, 0.32f, 1f));
        // 联机时 Together 会拦截不是来自伤口用物品的肢体小游戏，必须经 TogetherCompat 打开（见其注释）。
        Runtime.Compat.TogetherCompat.StartLimbMinigame(syringe, limb, medicine);
        if (MinigameBase.main.currentMinigame == null)
        {
            Plugin.Log.LogWarning("[OrganRepair] inject aborted: syringe minigame was not opened.");
            AbortAlert("organRepair.aborted");
            yield break;
        }

        // 画面下方的"地面"改成黄色（和手术里的血肉同色），提示改成我们的文案
        try
        {
            var root = MinigameBase.main.spawnedMiniGame;
            if (root != null && root.childCount > 1)
            {
                var ground = root.GetChild(1).GetComponent<Image>();
                if (ground != null)
                {
                    ground.sprite = WhiteSprite(null);
                    ground.color = new Color(0.94f, 0.75f, 0f, 1f);
                }
            }
            if (MinigameBase.main.guideText != null)
                MinigameBase.main.guideText.text = I18n.Tr("organRepair.guide.injectVanilla");
        }
        catch (System.Exception ex) { Plugin.Log.LogWarning($"[Medical] ignored: {ex.Message}"); }

        yield return null;

        // 等原版注射小游戏结束（打满药，或玩家中途退出）
        while (MinigameBase.main != null && MinigameBase.main.currentMinigame != null) yield return null;

        if (injected <= 0.0001f)
        {
            Plugin.Log.LogInfo("[OrganRepair] injection exited before any dose; no medicine consumed.");
            AbortAlert("organRepair.aborted");
            yield break;
        }

        if (injected < 0.999f)
        {
            // 已经注射过（哪怕一点点）：药品全部作废，手术不生效
            Plugin.Log.LogWarning($"[OrganRepair] injection incomplete ({injected:0.00}); surgery cancelled.");
            var body2 = PlayerCamera.main?.body ?? limb.body;
            if (body2 != null && body2.FindByIdThorough(id, out var med2) && med2 != null)
                SurgerySideEffectSync.ConsumeCondition(med2, med2.condition, "inject-abort");
            SurgerySideEffectSync.AddLimbDelta(limb, 5f, 0f, 0f);
            PlayerCamera.main?.DoAlert(I18n.Tr("organRepair.failed.inject"), true);
            yield break;
        }

        SettleInjection(limb, liver, injected);

        for (int i = 0; i < 30 && MinigameBase.main != null && MinigameBase.main.currentMinigame != null; i++)
            yield return null;
        if (MinigameBase.main == null || MinigameBase.main.currentMinigame != null)
        {
            Plugin.Log.LogWarning("[OrganRepair] cannot resume suture: minigame slot still occupied.");
            AbortAlert("organRepair.suture_skipped");
            yield break;
        }
        if (item == null || limb?.body == null)
        {
            Plugin.Log.LogWarning("[OrganRepair] cannot resume suture: item or limb lost.");
            AbortAlert("organRepair.suture_skipped");
            yield break;
        }
        // 回到缝合阶段（进去后会先把夹子收回）
        MinigameBase.main.StartMinigame(new OrganRepairMinigame(limb, item, isCms, liver, true), item);
    }

    /// <summary>注射结束的结算：修复器官、加疼痛。</summary>
    /// <remarks>
    /// 药品耐久已在 onUse 里按增量同步扣过；手术包耐久按阶段在缝合开场（<see cref="Start"/>）扣一次。
    /// 旧实现在这里又按 injected 扣了一次「inject-tool」（CMS 0.5 / Surv12 0.3），
    /// 注射环节因此被扣两遍：CMS 一次器官修复合计 1.00、Surv12 合计 0.46。
    /// 现在只留按阶段的 SurgeryCost.OrganInject：CMS 合计 0.50、Surv12 合计 0.16。
    /// </remarks>
    private static void SettleInjection(Limb limb, bool liver, float injected)
    {
        if (limb == null) return;
        injected = Mathf.Clamp01(injected);

        if (injected >= 0.5f)
        {
            if (!MedicalExecution.IsAuthority)
                OrganRepairSync.RequestRepair(limb, liver);
            else if (limb.body != null)
                OrganFunctionState.Get(limb.body).Repair(liver);
        }
        SurgerySideEffectSync.AddLimbDelta(limb, 10f * injected, 0f, 0f);
    }

    // ---------------------------------------------------------- Suture

    /// <summary>按针数算排版：间距、判定半径、针眼边长。针数多时三者一起收，避免重叠与「点哪都算中」。</summary>
    private static void ComputeSutureLayout(int count, out float dx, out float hitRadius, out float pointSize)
    {
        dx = count > 1 ? (SutureSpanX * 2f) / (count - 1) : 0f;
        hitRadius = count > 1
            ? Mathf.Clamp(dx * 0.5f, SutureHitRadiusMin, SutureHitRadiusMax)
            : SutureHitRadiusMax;
        pointSize = Mathf.Clamp(dx * 0.6f, 12f, SuturePointSize);
    }

    /// <summary>在指定高度生成一排针眼放进 into（止血手术每处伤口各有自己的一排）。</summary>
    private void CreateSuturePoints(int count, float centerY, List<Image> into)
    {
        count = Mathf.Clamp(count, 1, BleedSuturePlan.StitchesPerWound);
        ComputeSutureLayout(count, out float dx, out _, out float pointSize);
        var pointArt = SurgeryArt.Get("surgery_suture_point.png");
        for (int i = 0; i < count; i++)
        {
            float x = count > 1 ? -SutureSpanX + i * dx : 0f;
            float y = centerY + (i % 2 == 0 ? SutureRowOffset : -SutureRowOffset);
            var p = AddImage(pointArt ?? CircleSprite(new Color(0.95f, 0.95f, 0.9f)), new Vector2(x, y),
                new Vector2(pointSize, pointSize), Color.white);
            if (p != null) into.Add(p);
        }
    }

    /// <summary>主切口（器官 / 骨折）的一排针眼。</summary>
    private void BuildSuturePoints(int count)
    {
        _sutureIndex = 0;
        CreateSuturePoints(count, CutY, _suturePoints);
        ComputeSutureLayout(_suturePoints.Count, out _sutureDx, out _sutureHitRadius, out _suturePointSize);
        EnsureTipMarker();
    }

    /// <summary>判定点标记：红色小圆，显示当前"针尖判定点"到底在哪（整个小游戏只要一个）。</summary>
    private void EnsureTipMarker()
    {
        if (_tipMarker != null) return;
        _tipMarker = AddImage(CircleSprite(new Color(1f, 0.15f, 0.15f)), Vector2.zero,
            new Vector2(14f, 14f), new Color(1f, 1f, 1f, 0.9f));
        // 针已经画在"手 + 针"合成贴图里，不再单独生成针图
    }

    /// <summary>止血手术的规划：总针数拆到几处伤口上，每处最多 6 针。</summary>
    private BleedSuturePlan PlanBleed()
    {
        var plan = BleedSuturePlan.For(_limb, _sutureStartBleed);
        _bleedPerStitch = plan.BleedPerStitch;
        _bleedLitersPerUnit = BleedSuturePlan.LitersPerMinutePerBleedUnit(BleedSuturePlan.SpeedMultOf(_limb));
        _bleedTotalStitches = plan.TotalStitches;
        Plugin.Log?.LogInfo($"[OrganRepair] bleed plan: {plan.BleedRateLitersPerMinute:0.###} l/m → " +
                            $"{plan.TotalStitches} stitches over {plan.Wounds} wound(s), " +
                            $"{plan.BleedPerStitch:0.###} bleedAmount each, " +
                            $"residual {plan.ResidualLitersPerMinute:0.###} l/m.");
        return plan;
    }

    /// <summary>止血手术：按规划把伤口上下排开，针眼先全部藏着，缝到哪处再亮哪处。</summary>
    private void BuildBleedWounds(BleedSuturePlan plan)
    {
        _bleedWounds.Clear();
        for (int i = 0; i < plan.Wounds; i++)
        {
            // 从上往下排，整体以主切口高度为中心
            float y = CutY + WoundSpacing * ((plan.Wounds - 1) * 0.5f - i);
            var wound = CreateIncisionAt(y);
            wound.PlannedStitches = plan.StitchesInWound(i);
            ShowClosedIncision(wound);
            CreateSuturePoints(wound.PlannedStitches, y, wound.Points);
            foreach (var point in wound.Points)
                if (point != null) point.gameObject.SetActive(false);
            _bleedWounds.Add(wound);
        }
    }

    /// <summary>切到第 index 处伤口：亮出它的针眼，从第一针开始缝。</summary>
    private void BeginWound(int index)
    {
        _woundIndex = index;
        var wound = _bleedWounds[index];
        _activeWound = wound;
        _suturePoints.Clear();
        _suturePoints.AddRange(wound.Points);
        foreach (var point in _suturePoints)
            if (point != null) point.gameObject.SetActive(true);
        _sutureIndex = 0;
        ComputeSutureLayout(_suturePoints.Count, out _sutureDx, out _sutureHitRadius, out _suturePointSize);
        HighlightSuturePoints();
        SetGuide("organRepair.guide.suture",
            new object[] { _suturePoints.Count, index + 1, _bleedWounds.Count });
    }

    /// <summary>当前这一排针眼：第一个待缝的标黄，其余标白。</summary>
    private void HighlightSuturePoints()
    {
        for (int i = 0; i < _suturePoints.Count; i++)
            _suturePoints[i].color = i == _sutureIndex ? new Color(1f, 0.85f, 0.3f) : new Color(0.9f, 0.9f, 0.85f);
    }

    private void BeginSuture()
    {
        _phase = Phase.Suture;
        _sutureIndex = 0;
        _stitchedTotal = 0;
        _woundIndex = 0;
        _sutureStartBleed = _limb != null ? _limb.bleedAmount : 0f;   // 作为缝合止血的起点
        _sutureStartSkin = _limb != null ? _limb.skinHealth : 0f;
        _sutureMisstep = 0f;
        _inputArmed = false;
        SurgeryHandScale.Set(0.45f);   // 手小一点，针更显眼

        if (_mode == RepairMode.Bleed)
        {
            // 止血：可能有多处伤口，逐处缝合
            BuildBleedWounds(PlanBleed());
            EnsureTipMarker();
            BeginWound(0);
            ApplyBleedProgress();
            return;
        }

        BuildSuturePoints(SutureDefaultPoints);
        SetGuide("organRepair.guide.suture", new object[] { _suturePoints.Count, 1, 1 });
        if (_cutBase != null && _cutBaseArt == null) _cutBase.rectTransform.sizeDelta = new Vector2(360f, 12f);
        if (_cutSkin != null && _cutSkinArt == null) _cutSkin.rectTransform.sizeDelta = new Vector2(360f, 34f);
        ApplySutureProgress(0);
        HighlightSuturePoints();
    }

    /// <summary>器官 / 骨折：缝合把创口合上，出血按进度线性收敛到 0，皮肤回升到 90。</summary>
    private void ApplySutureProgress(int stitched)
    {
        float done = (float)stitched / Mathf.Max(1, _suturePoints.Count);     // 0 → 1
        // v0.6：这两个字段是 HealthSynced，客机本地写会被主机快照覆盖，
        // 改为把「目标值」交给主机，由主机在权威状态上取 Min/Max。
        if (_limb != null)
        {
            float bleedTarget = Mathf.Lerp(_sutureStartBleed, 0f, done);
            float skinTarget = Mathf.Lerp(_sutureStartSkin, 90f, done);
            SurgerySideEffectSync.ApplySutureTargets(_limb, bleedTarget, skinTarget);
        }
        FadeIncision(null, done);
    }

    /// <summary>
    /// 止血：每缝一针减掉固定的一档出血（0.05 升/分钟），缝完也不清空剩余出血；
    /// 皮肤按总进度回升到 90；当前这一处伤口按自己的进度合拢。
    /// </summary>
    private void ApplyBleedProgress()
    {
        if (_limb != null)
        {
            float bleedTarget = Mathf.Max(0f, _sutureStartBleed - _stitchedTotal * _bleedPerStitch);
            float overall = (float)_stitchedTotal / Mathf.Max(1, _bleedTotalStitches);
            float skinTarget = Mathf.Lerp(_sutureStartSkin, 90f, overall);
            SurgerySideEffectSync.ApplySutureTargets(_limb, bleedTarget, skinTarget);
        }
        FadeIncision(_activeWound, (float)_sutureIndex / Mathf.Max(1, _suturePoints.Count));
    }

    /// <summary>只让表皮那圈黄色逐渐消失，创口内部不露（wound 为空时淡主切口）。</summary>
    private void FadeIncision(Wound? wound, float done)
    {
        var tint = new Color(1f, 1f, 1f, Mathf.Clamp01(1f - done));
        if (wound != null)
        {
            if (wound.FaceUpper != null) wound.FaceUpper.color = tint;
            if (wound.FaceLower != null) wound.FaceLower.color = tint;
            if (wound.Cavity != null) wound.Cavity.color = tint;
            return;
        }
        if (_cutFaceUpper != null) _cutFaceUpper.color = tint;
        if (_cutFaceLower != null) _cutFaceLower.color = tint;
        if (_cutBase != null) _cutBase.color = tint;
    }

    /// <summary>在两点之间画一根淡蓝色的缝合线。</summary>
    private void AddThread(Vector2 from, Vector2 to)
    {
        Vector2 dir = to - from;
        float length = dir.magnitude;
        if (length < 1f) return;

        var img = AddImage(WhiteSprite(null), (from + to) * 0.5f, new Vector2(length, 3.5f),
            new Color(0.56f, 0.78f, 0.93f, 1f));
        if (img == null) return;
        float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
        img.rectTransform.localRotation = Quaternion.Euler(0f, 0f, angle);
        _threads.Add(img);
    }

    private void UpdateSuture()
    {
        SetSfx(0f);
        Vector2 hand = Minigame.game.handPos;
        ApplyPinchHand();
        var handTf = Minigame.game.handTransform;
        Vector2 mouse = MinigameBase.main != null ? MinigameBase.main.GetMousePos() : hand;
        if (handTf != null)
        {
            // 把 pivot 挪到贴图里的针尖，再把整只手摆到鼠标上：
            // 这样针尖一定正好在鼠标位置，不管贴图怎么缩放
            var handImg = handTf.GetComponent<Image>();
            if (handImg != null && handImg.sprite != null)
                SurgeryHandScale.SetHandPivotPx(handTf, handImg.sprite, NeedleTipPxX, NeedleTipPxY);
            handTf.anchoredPosition = mouse;
            if (!_loggedHandRect)
            {
                _loggedHandRect = true;
                var hi = handTf.GetComponent<Image>();
                Plugin.Log.LogInfo($"[OrganRepair] handRect={handTf.rect.size} sprite={(hi != null && hi.sprite != null ? hi.sprite.rect.size.ToString() : "-")} scale={handTf.localScale}");
            }
        }

        // 进界面时鼠标往往还是按着的：必须松开过一次才开始判定
        if (!_inputArmed)
        {
            if (!Minigame.game.handClicking) _inputArmed = true;
            return;
        }

        // 只认"按下"的那一帧，避免按住不放时缝完之后继续判定成扎错
        if (!Minigame.game.handStartedClicking) return;

        // pivot 已经在针尖上，所以判定点就是鼠标
        Vector2 tip = mouse;
        if (_tipMarker != null)
            _tipMarker.rectTransform.anchoredPosition = tip;

        int expected = Mathf.Clamp(_sutureIndex, 0, _suturePoints.Count - 1);
        float dExp = Vector2.Distance(tip, _suturePoints[expected].rectTransform.anchoredPosition);

        // 只要没点中"当前这个针眼"，一律算扎错（空白处也算）
        if (dExp > _sutureHitRadius)
        {
            if (_sutureWrongCooldown <= 0f)
            {
                SurgerySideEffectSync.AddLimbDelta(_limb, 4f, 1.5f, 0.8f);
                _sutureWrongCooldown = 0.45f;
                Sound.Play("prosthesisclick", Vector2.zero, true, false, null, 0.6f, 0.7f, true);

                // 扎错也涨失败条：5 次左右失败
                _sutureMisstep = Mathf.Min(1f, _sutureMisstep + 0.2f);
                if (_sutureMisstep >= 1f)
                {
                    Fail("organRepair.failed.suture", 30f, 20f, 10f);
                    return;
                }
            }
            return;
        }

        int hitIdx = expected;

        // 止血按针收费：手术包付不起下一针就停在这里（创口不缝合、不敷纱布、不消毒）。
        if (_mode == RepairMode.Bleed && !CanPayStitch())
        {
            AbortSutureOutOfKit();
            return;
        }

        Vector2 stitchedPos = _suturePoints[hitIdx].rectTransform.anchoredPosition;
        _suturePoints[hitIdx].color = new Color(0.4f, 0.9f, 0.4f);
        _sutureIndex++;
        _stitchedTotal++;      // 跨伤口累计：出血与皮肤按它算

        // 连上一个针眼 → 这一段就是缝线
        if (hitIdx > 0)
            AddThread(_suturePoints[hitIdx - 1].rectTransform.anchoredPosition, stitchedPos);

        if (_mode == RepairMode.Bleed)
        {
            ChargeKit(SurgeryCost.BleedStitch(_isCms), "bleed-stitch");
            ApplyBleedProgress();
        }
        else
        {
            ApplySutureProgress(_sutureIndex);
        }

        Sound.Play("prosthesisclick", Vector2.zero, true, false, null, 1f, 1f, true);
        if (_sutureIndex < _suturePoints.Count)
            _suturePoints[_sutureIndex].color = new Color(1f, 0.85f, 0.3f);

        if (_sutureIndex >= _suturePoints.Count)
        {
            if (_mode == RepairMode.Bleed)
            {
                // 这一处缝完了：还有伤口就换下一处，全部缝完才敷纱布。
                if (_woundIndex + 1 < _bleedWounds.Count)
                {
                    BeginWound(_woundIndex + 1);
                    return;
                }
                // 每针已经单独扣过耐久，纱布在 FinishBleed 里扣。
                BeginGauze();
            }
            else if (_mode == RepairMode.Fracture)
            {
                SurgeryCost.Consume(_item, SurgeryCost.SurvFractureSuture, "fracture-suture");
                FinishFracture();
            }
            else
            {
                SurgeryCost.Consume(_item, SurgeryCost.OrganSuture(_isCms), "organ-suture");
                FinishSurgery();
            }
        }
    }

    /// <summary>手术包还能不能支付下一针（客机本地 condition 不变，用本次已提交的量估算余量）。</summary>
    private bool CanPayStitch() =>
        SurgeryCost.CanStartBleed(_item, _isCms, LocalKitSpend);

    /// <summary>客机提交给主机的耐久要自己记账：主机的权威值不会立刻反映到本地 condition。</summary>
    private float LocalKitSpend => MedicalExecution.IsAuthority ? 0f : _kitSpent;

    private void ChargeKit(float amount, string stage)
    {
        SurgeryCost.Consume(_item, amount, stage);
        _kitSpent += amount;
    }

    /// <summary>手术包付不起下一针：停在这里，创口不缝合、不敷纱布、也不消毒。</summary>
    private void AbortSutureOutOfKit()
    {
        Plugin.Log?.LogWarning($"[OrganRepair] bleed suture aborted: kit durability {_item?.condition:0.###} " +
                               $"cannot pay another stitch ({_stitchedTotal}/{_bleedTotalStitches} placed).");
        Alert("organRepair.bleed.kit_spent", new object[] { _stitchedTotal, _bleedTotalStitches });
        Minigame.game.EndMinigame();
    }

    /// <summary>贴图里的针尖相对手部锚点的偏移（含缩放）。</summary>
    private Vector2 NeedleTipOffset(RectTransform handTf)
    {
        var img = handTf.GetComponent<Image>();
        if (img == null || img.sprite == null) return SutureHandOffset;

        Vector2 rectSize = handTf.rect.size;
        Vector2 sprSize = img.sprite.rect.size;
        if (sprSize.x <= 0f || sprSize.y <= 0f) return SutureHandOffset;

        // surgery_hand_with_needle.png（209x558）里针尖的像素坐标 —— 校准这两个数
        const float tipPx = NeedleTipPxX;
        const float tipPy = NeedleTipPxY;
        float localX = (tipPx - sprSize.x * 0.5f) * (rectSize.x / sprSize.x);
        float localY = (sprSize.y * 0.5f - tipPy) * (rectSize.y / sprSize.y);

        Vector3 s = handTf.localScale;
        var offset = new Vector2(localX * s.x, localY * s.y);

        if (!_loggedTipOffset)
        {
            _loggedTipOffset = true;
            Plugin.Log.LogInfo($"[OrganRepair] tipOffset={offset} rect={rectSize} sprite={sprSize} scale={s}");
        }

        // 兜底：偏移算飞了就用老的固定值
        if (Mathf.Abs(offset.x) > 400f || Mathf.Abs(offset.y) > 600f) return SutureHandOffset;
        return offset + NeedleTipNudge;
    }


    // ---------------------------------------------------------- 骨钉

    private const float BoneW = 200f;
    private const float BoneH = 100f;
    private static readonly float[] BoneXs = { -210f, 0f, 210f };   // 比创口宽，溢出部分由遮罩裁掉

    private const float BoneOverlap = 16f;      // 相邻骨节的搭接量
    private const float BoneCloseShift = 16f;   // 每钉一枚，右侧骨段往左收的距离（视觉上"合上"）
    private const float BoneClipW = 376f;   // 断骨可见区域（创口内）
    private const float BoneClipH = 176f;

    private void BeginBone()
    {
        _phase = Phase.Bone;
        _stapledCount = 0;
        SetGuide("organRepair.guide.bone");
        SurgeryHandScale.Set(0.5f);

        ApplyStaplerHand();
        _fractureStartTimer = _limb != null ? _limb.boneHealTimer : 0f;
        _inputArmed = false;

        // 断骨放大后超出创口：套一层 RectMask2D 容器把溢出的部分裁掉
        if (_root != null && _boneClip == null)
        {
            var clipGo = new GameObject("bone_clip", typeof(RectTransform), typeof(RectMask2D));
            clipGo.transform.SetParent(_root.transform, false);
            var crt = (RectTransform)clipGo.transform;
            crt.anchorMin = crt.anchorMax = crt.pivot = new Vector2(0.5f, 0.5f);
            crt.anchoredPosition = new Vector2(0f, CutY);
            crt.sizeDelta = new Vector2(BoneClipW, BoneClipH);
            _boneClip = crt;
        }

        BuildRandomBoneLayout();

        var headArt = SurgeryArt.Get("surgery_bone_head.png");
        var midArt = SurgeryArt.Get("surgery_bone_mid.png");
        var tailArt = SurgeryArt.Get("surgery_bone_tail.png");
        for (int i = 0; i < _pieceXs.Length; i++)
        {
            var art = i == 0 ? headArt : (i == _pieceXs.Length - 1 ? tailArt : midArt);
            var size = new Vector2(_pieceWs[i], BoneH);
            var img = _boneClip != null
                ? AddImageTo(_boneClip, art ?? WhiteSprite(null), new Vector2(_pieceXs[i], 0f), size,
                    art != null ? Color.white : new Color(0.93f, 0.91f, 0.82f, 1f))
                : AddImage(art ?? WhiteSprite(null), new Vector2(_pieceXs[i], CutY), size,
                    art != null ? Color.white : new Color(0.93f, 0.91f, 0.82f, 1f));
            if (img == null) continue;
            _bones.Add(img);
        }
    }

    /// <summary>钉上骨钉后，把断口右侧的骨段往左收一点，视觉上"合在一起"。</summary>
    private void CloseBonesAt(int gapIndex)
    {
        for (int i = gapIndex + 1; i < _bones.Count; i++)
        {
            var bone = _bones[i];
            if (bone == null) continue;
            var p = bone.rectTransform.anchoredPosition;
            bone.rectTransform.anchoredPosition = new Vector2(p.x - BoneCloseShift, p.y);
        }
    }

    /// <summary>随机 3~4 节，断口位置随机（都在创口可见范围内）。</summary>
    private void BuildRandomBoneLayout()
    {
        int pieces = UnityEngine.Random.Range(3, 5);          // 3 或 4
        var gaps = new List<float>();
        int guard = 0;
        while (gaps.Count < pieces - 1 && guard++ < 400)
        {
            float g = UnityEngine.Random.Range(-150f, 150f);
            bool ok = true;
            foreach (var e in gaps)
            {
                if (Mathf.Abs(e - g) < 78f) { ok = false; break; }
            }
            if (ok) gaps.Add(g);
        }
        gaps.Sort();

        _gapXs = gaps.ToArray();
        _stapled = new bool[_gapXs.Length];
        _stapledCount = 0;

        // 骨头两端留足够长的余量，保证被遮罩裁掉后仍是"贯穿"的感觉
        float outer = BoneW * 1.2f;   // 超出裁剪框，保证两端被裁掉
        var edges = new List<float> { -outer };
        edges.AddRange(gaps);
        edges.Add(outer);

        var xs = new List<float>();
        var ws = new List<float>();
        for (int i = 0; i < edges.Count - 1; i++)
        {
            // 每节两侧各多出一点，让相邻骨节互相搭接，看着更贴近
            float w = Mathf.Max(40f, edges[i + 1] - edges[i] + BoneOverlap);
            xs.Add((edges[i] + edges[i + 1]) * 0.5f);
            ws.Add(w);
        }
        _pieceXs = xs.ToArray();
        _pieceWs = ws.ToArray();

        Plugin.Log?.LogInfo($"[OrganRepair] bone layout: {_pieceXs.Length} pieces, gaps=[{string.Join(",", _gapXs)}]");
    }

    private void UpdateBone()
    {
        // 每帧都先换手，避免冷却/未点击时又跳回默认手
        ApplyStaplerHand();

        ApplyPain(1.5f, 0.1f, 0.1f);
        if (_stapleCooldown > 0f) _stapleCooldown -= Time.deltaTime;
        if (!Minigame.game.handClicking || _stapleCooldown > 0f) return;
        Vector2 hand = MinigameBase.main != null ? MinigameBase.main.GetMousePos() : Minigame.game.handPos;
        int best = -1;
        float bestDist = 120f;
        for (int i = 0; i < _gapXs.Length; i++)
        {
            if (_stapled[i]) continue;
            float dist = Mathf.Abs(hand.x - _gapXs[i]) + Mathf.Abs(hand.y - CutY) * 0.6f;
            if (dist < bestDist) { bestDist = dist; best = i; }
        }
        if (best < 0) return;

        var art = SurgeryArt.Get("surgery_staple.png");
        var staple = _boneClip != null
            ? AddImageTo(_boneClip, art ?? WhiteSprite(null), new Vector2(_gapXs[best], 0f),
                new Vector2(56f, 42f), art != null ? Color.white : new Color(0.8f, 0.82f, 0.85f, 1f))
            : AddImage(art ?? WhiteSprite(null), new Vector2(_gapXs[best], CutY), new Vector2(56f, 42f),
                art != null ? Color.white : new Color(0.8f, 0.82f, 0.85f, 1f));
        if (staple != null) _staples.Add(staple);

        _stapled[best] = true;
        _stapledCount++;
        SurgeryCost.Consume(_item, SurgeryCost.SurvFractureStaple, "staple");
        CloseBonesAt(best);

        // 钉一枚 = 减少一段愈合时间；钉满立刻解除骨折
        if (_limb != null && _gapXs.Length > 0)
        {
            float p = (float)_stapledCount / _gapXs.Length;
            bool healed = _stapledCount >= _gapXs.Length;
            SurgerySideEffectSync.SetFractureProgress(_limb,
                healed ? 0f : Mathf.Lerp(_fractureStartTimer, 0f, p), healed);
        }
        _stapleCooldown = 0.35f;
        if (_limb != null) SurgerySideEffectSync.AddLimbDelta(_limb, 2f, 0f, 0f);
        Sound.Play("prosthesisclick", Vector2.zero, true, false, null, 1f, 1f, true);

        if (_stapledCount >= _gapXs.Length)
        {
            _withdrawing = true;
            _withdrawT = 0f;
        }
    }

    /// <summary>把断骨/骨钉全部藏起来（收回夹子之后不该再看见）。</summary>
    private void HideBoneLayer()
    {
        foreach (var bone in _bones)
            if (bone != null) bone.gameObject.SetActive(false);
        foreach (var staple in _staples)
            if (staple != null) staple.gameObject.SetActive(false);
    }

    // ---------------------------------------------------------- 纱布

    private void BeginGauze()
    {
        _phase = Phase.Gauze;
        _gauzeDelay = 0.25f;      // 抬手/起手时间，避免缝完最后一针立刻误触
        _gauzeDragging = false;
        _gauzePos = GauzeHome;
        // 纱布固定盖在手术视野正中（CutY）：多处伤口本来就以它为中心上下排开，一次盖全。
        SetGuide("organRepair.guide.gauze_drag");
        SurgeryHandScale.Set(0.5f);

        var art = SurgeryArt.Get("surgery_gauze.png");
        _gauze = AddImage(art ?? WhiteSprite(null), _gauzePos, GauzeSize, Color.white);
    }

    private void UpdateGauze()
    {
        if (_gauzeDelay > 0f) _gauzeDelay -= Time.deltaTime;

        Vector2 mouse = MinigameBase.main != null ? MinigameBase.main.GetMousePos() : Minigame.game.handPos;

        // 按住纱布才能拖动（按住即可，不要求重新点一次）
        // 按在纱布上就能拖：判定按纱布的实际矩形，纱布放大后不会「点在边上却抓不到」
        if (!_gauzeDragging && _gauzeDelay <= 0f && Minigame.game.handClicking &&
            Mathf.Abs(mouse.x - _gauzePos.x) <= GauzeSize.x * 0.5f &&
            Mathf.Abs(mouse.y - _gauzePos.y) <= GauzeSize.y * 0.5f)
        {
            _gauzeDragging = true;
            Sound.Play("prosthesisclick", Vector2.zero, true, false, null, 0.7f, 1.2f, true);
        }

        if (_gauzeDragging)
        {
            _gauzePos = new Vector2(Mathf.Clamp(mouse.x, -230f, 230f), Mathf.Clamp(mouse.y, -280f, 350f));
            if (_gauze != null)
            {
                _gauze.rectTransform.anchoredPosition = _gauzePos;
                _gauze.color = new Color(1f, 1f, 1f, 0.82f);
            }

            if (Minigame.game.handStoppedClicking)
            {
                _gauzeDragging = false;
                // 松手时纱布盖在创口上才算敷上
                // 松手后一律吸附到正中：范围放宽到能覆盖上中下三处伤口的位置
                bool overWound = Mathf.Abs(_gauzePos.x) <= 180f &&
                                 Mathf.Abs(_gauzePos.y - CutY) <= 150f;
                if (overWound)
                {
                    FinishBleed();
                    return;
                }
                if (_gauze != null) _gauze.color = Color.white;
            }
        }
        else if (_gauze != null)
        {
            _gauze.rectTransform.anchoredPosition = _gauzePos;
        }
    }

    private void FinishBleed()
    {
        SurgeryCost.Consume(_item, SurgeryCost.BleedGauze(_isCms), "gauze");
        // 剩余出血保留：缝合只按针数减掉每针 0.05 升/分钟，这里只做消毒与术后疼痛。
        ApplyProcedure(LimbSurgery.OpCloseWound);
        SurgerySideEffectSync.AddLimbDelta(_limb, 4f, 0f, 0f);
        if (_gauze != null)
        {
            _gauze.color = Color.white;
            _gauze.rectTransform.anchoredPosition = new Vector2(0f, CutY);
            _gauze.rectTransform.sizeDelta = GauzePlaced;
            _gauze.transform.SetAsLastSibling();
        }
        Sound.Play("prosthesisclick", Vector2.zero, true, false, null, 1f, 1f, true);
        // 针数被上限截断时会剩下出血：明确告诉玩家还剩多少、可以再做一次。
        float residual = Mathf.Max(0f, _sutureStartBleed - _stitchedTotal * _bleedPerStitch) * _bleedLitersPerUnit;
        if (residual > 0.005f)
            Alert("organRepair.bleed.partial", new object[] { residual.ToString("0.00") });
        else
            Alert("organRepair.bleed.done");
        if (_sutureNeedle != null) _sutureNeedle.gameObject.SetActive(false);
        Minigame.game.EndMinigame();
    }

    private void FinishFracture()
    {
        ApplyProcedure(LimbSurgery.OpFixFracture);
        // 和器官修复一样收尾：皮肤拉到及格线、出血清零
        SurgerySideEffectSync.RaiseSkinFloor(_limb, 85f);
        SurgerySideEffectSync.ClearBleed(_limb);
        SurgerySideEffectSync.AddLimbDelta(_limb, 12f, 0f, 0f);
        Alert("organRepair.fracture.done");
        if (_sutureNeedle != null) _sutureNeedle.gameObject.SetActive(false);
        Minigame.game.EndMinigame();
    }

    /// <summary>客户端只提交意图；主机/单机才直接结算肢体状态。</summary>
    private void ApplyProcedure(string op)
    {
        // v0.5.1：统一 host-authoritative。旧写法只把「他人身体」交给主机，
        // 客户端给自己处置时直接写 bleedAmount / broken / boneHealTimer，
        // 绕过了 MedicalSync，与主机裁决冲突。
        if (!MedicalExecution.IsAuthority)
        {
            LimbProcedureSync.Request(_limb, op, _isCms);
            return;
        }

        // 止血与消毒现在都由 LimbSurgery.StopBleed 统一处理（v0.6 修复联机不消毒），
        // 这里不再重复写，避免单机与联机行为分叉。
        if (op == LimbSurgery.OpStopBleed)
        {
            LimbSurgery.StopBleed(_limb);
        }
        else if (op == LimbSurgery.OpCloseWound)
        {
            LimbSurgery.CloseWound(_limb);
        }
        else if (op == LimbSurgery.OpFixFracture)
        {
            _limb.broken = false;
            _limb.boneHealTimer = 0f;
        }
    }

    private void FinishSurgery()
    {
        SurgerySideEffectSync.RaiseSkinFloor(_limb, 85f);
        SurgerySideEffectSync.ClearBleed(_limb);
        if (IsClientSide)
            OrganRepairSync.RequestFinalize(_limb, _liver);
        Alert("organRepair.done");
        if (_sutureNeedle != null) _sutureNeedle.gameObject.SetActive(false);
        Minigame.game.EndMinigame();
    }

    // ----------------------------------------------------------- 结算

    /// <summary>多人客机：器官/出血/皮肤由服务器裁决，本地仅在已完成的阶段做即时反馈。</summary>
    private static bool IsClientSide => !MedicalExecution.IsAuthority;

    /// <summary>
    /// 开场预检：器官 / 骨折要求付清整台；止血按针收费，只要还能支付一针就允许开刀。
    /// </summary>
    private bool CanStartMode() => _mode switch
    {
        RepairMode.Bleed => SurgeryCost.CanStartBleed(_item, _isCms),
        RepairMode.Fracture => SurgeryCost.CanAfford(_item, SurgeryCost.RequiredFracture()),
        _ => SurgeryCost.CanAfford(_item, SurgeryCost.RequiredOrgan(_isCms)),
    };

    /// <summary>
    /// 该器官的修复次数是否已经用尽（上限疲劳 75 / 60 / 40，第 4 次起拒绝）。
    /// 读的是主机复制过来的状态，客户端与主机判定一致。
    /// </summary>
    private bool RepairLimitReached(out int used, out int limit)
    {
        used = 0;
        limit = Core.Effects.OrganMath.MaxOrganRepairs;
        if (_limb?.body == null) return false;
        var state = OrganFunctionState.Read(_limb.body);
        if (state == null) return false;
        used = Core.Effects.OrganMath.Repairs(state, _liver);
        return Core.Effects.OrganMath.CheckRepair(state, _liver) ==
               Core.Effects.RepairResult.Exhausted;
    }

    private void DeductDurability(float amount)
    {
        SurgeryCost.Consume(_item, amount, "fail");
    }

    /// <summary>
    /// 持续性副作用（每帧调用）。v0.6：这三个字段属于 FieldSync.HealthSynced，
    /// 客机本地写会被主机快照覆盖，因此统一经 SurgerySideEffectSync 交给主机累加。
    /// </summary>
    private void ApplyPain(float painPerSec, float bleedPerSec, float skinPerSec)
    {
        SurgerySideEffectSync.AddLimbDelta(_limb,
            painPerSec * Time.deltaTime,
            bleedPerSec * Time.deltaTime,
            skinPerSec * Time.deltaTime);
    }

    private void Fail(string key, float bleed, float pain, float skin)
    {
        if (IsClientSide)
            OrganRepairSync.RequestFailure(_limb, bleed, pain, skin, false);
        else
        {
            _limb.bleedAmount += bleed;
            _limb.pain += pain;
            _limb.skinHealth = Mathf.Max(0f, _limb.skinHealth - skin);
        }
        DeductDurability(0.05f);
        Alert(key);
        Minigame.game.EndMinigame();
    }

    public override void Update(List<RaycastResult> uiCasts)
    {
        // MinigameBase.StartMinigame 会在 Start() 之后覆写 guideText，这里补一次引导文本。
        if (!_guideApplied)
        {
            _guideApplied = true;
            ApplyGuide();
        }

        SurgeryHandScale.Tick();
        if (_sutureWrongCooldown > 0f) _sutureWrongCooldown -= Time.deltaTime;
        if (_misstepFill != null)
        {
            float m = _phase == Phase.Cut ? _cutMisstep
                    : (_phase == Phase.Suture ? _sutureMisstep : 0f);
            var rt = _misstepFill.rectTransform;
            rt.sizeDelta = new Vector2(360f * m, 12f);
        }

        if (_withdrawing)
        {
            UpdateWithdraw();
            return;
        }

        switch (_phase)
        {
            case Phase.Cut: UpdateCut(); break;
            case Phase.Retract: UpdateRetract(); break;
            // Phase.Inject 阶段界面已经交给原版注射小游戏，本对象不会再被 Update
            case Phase.Suture: UpdateSuture(); break;
            case Phase.Bone: UpdateBone(); break;
            case Phase.Gauze: UpdateGauze(); break;
        }
    }

    // ----------------------------------------------------------- 辅助

    private void BuildMisstepBar()
    {
        var bgArt = SurgeryArt.Get("surgery_misstep_bg.png");
        var bg = AddImage(bgArt ?? WhiteSprite(null), new Vector2(-180f, -450f), new Vector2(360f, 12f),
            bgArt != null ? Color.white : new Color(0.2f, 0.2f, 0.22f, 1f));
        if (bg != null) bg.rectTransform.pivot = new Vector2(0f, 0.5f);

        var fillArt = SurgeryArt.Get("surgery_misstep_fill.png");
        _misstepFill = AddImage(fillArt ?? WhiteSprite(null), new Vector2(-180f, -450f), new Vector2(0f, 12f),
            fillArt != null ? Color.white : new Color(0.75f, 0.1f, 0.1f, 1f));
        if (_misstepFill != null) _misstepFill.rectTransform.pivot = new Vector2(0f, 0.5f);
    }

    private Image? AddImage(Sprite? sprite, Vector2 pos, Vector2 size, Color tint)
    {
        if (_root == null) return null;
        return AddImageTo(_root.transform, sprite, pos, size, tint);
    }

    private Image? AddImageTo(Transform parent, Sprite? sprite, Vector2 pos, Vector2 size, Color tint)
    {
        var go = new GameObject("organ_repair_img", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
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

    private void ClearRoot()
    {
        if (_root == null) return;
        for (int i = _root.transform.childCount - 1; i >= 0; i--)
        {
            var child = _root.transform.GetChild(i).gameObject;
            child.SetActive(false);
            UnityEngine.Object.Destroy(child);
        }
    }

    private string _guideKey = "organRepair.guide.cut";
    private object[]? _guideArgs;
    private bool _guideApplied;

    private void SetGuide(string key) => SetGuide(key, null);

    private void SetGuide(string key, object[]? args)
    {
        _guideKey = key;
        _guideArgs = args;
        ApplyGuide();
    }

    private void ApplyGuide()
    {
        try
        {
            Minigame.game.guideText.text = _guideArgs != null && _guideArgs.Length > 0
                ? I18n.TrFmt(_guideKey, _guideArgs)
                : I18n.Tr(_guideKey);
        }
        catch (System.Exception ex) { Plugin.Log.LogWarning($"[Medical] ignored: {ex.Message}"); }
    }

    /// <summary>静态协程里的提示：注射阶段本对象已经不在运行，只能直接喊话。</summary>
    private static void AbortAlert(string key)
    {
        try
        {
            PlayerCamera.main?.DoAlert(I18n.Tr(key), true);
        }
        catch (System.Exception ex)
        {
            Plugin.Log.LogWarning($"[OrganRepair] alert '{key}' failed: {ex.Message}");
        }
    }

    private void Alert(string key) => Alert(key, null);

    /// <summary>带参数的提示（例如「已修复 3/3 次」）。</summary>
    private void Alert(string key, object[]? args)
    {
        string text = args != null && args.Length > 0 ? I18n.TrFmt(key, args) : I18n.Tr(key);
        PlayerCamera.main?.DoAlert(text, true);
    }

    private static Sprite? _white;
    private static Sprite WhiteSprite(Color? ignored)
    {
        if (_white != null) return _white;
        var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
        for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++) tex.SetPixel(x, y, Color.white);
        tex.Apply();
        return _white = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 100f);
    }

    // 程序化 Sprite 工厂缓存：旧实现每次调用都 new Texture2D + Sprite.Create 且不释放，
    // 一次手术可能生成上百个贴图。这里按参数缓存，进程内最多保留有限个。
    private static readonly Dictionary<string, Sprite> _spriteCache = new();

    private static Sprite Ellipse(Color color)
    {
        var key = "ellipse:" + ColorUtility.ToHtmlStringRGBA(color);
        if (_spriteCache.TryGetValue(key, out var cached)) return cached;
        const int n = 64;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float dx = (x + 0.5f) / n * 2f - 1f;
            float dy = (y + 0.5f) / n * 2f - 1f;
            tex.SetPixel(x, y, dx * dx + dy * dy <= 1f ? color : Color.clear);
        }
        tex.Apply();
        var sprite = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
        _spriteCache[key] = sprite;
        return sprite;
    }

    private static Sprite CircleSprite(Color color) => Ellipse(color);

    private static Sprite ClampSprite()
    {
        if (_spriteCache.TryGetValue("clamp", out var cached)) return cached;
        const int w = 32, h = 48;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            float nx = x / (float)w - 0.5f;
            float ny = y / (float)h;
            bool line = Mathf.Abs(nx) < 0.06f || Mathf.Abs(nx - (ny - 0.5f) * 0.5f) < 0.06f || Mathf.Abs(nx + (ny - 0.5f) * 0.5f) < 0.06f;
            tex.SetPixel(x, y, line ? new Color(0.85f, 0.85f, 0.88f) : Color.clear);
        }
        tex.Apply();
        var clamp = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
        _spriteCache["clamp"] = clamp;
        return clamp;
    }

    private static Sprite SyringeBodySprite()
    {
        if (_spriteCache.TryGetValue("syringeBody", out var cached)) return cached;
        const int w = 32, h = 128;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            float nx = x / (float)w - 0.5f;
            bool barrel = Mathf.Abs(nx) < 0.32f && y < h * 0.92f;
            bool needle = y >= h * 0.92f && Mathf.Abs(nx) < 0.06f;
            tex.SetPixel(x, y, barrel ? new Color(0.85f, 0.9f, 0.95f) : needle ? new Color(0.9f, 0.9f, 0.95f) : Color.clear);
        }
        tex.Apply();
        var body = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
        _spriteCache["syringeBody"] = body;
        return body;
    }

    private static Sprite NeedleSprite()
    {
        if (_spriteCache.TryGetValue("needle", out var cached)) return cached;
        const int w = 16, h = 64;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            float nx = x / (float)w - 0.5f;
            bool line = Mathf.Abs(nx) < 0.12f;
            tex.SetPixel(x, y, line ? new Color(0.9f, 0.9f, 0.95f) : Color.clear);
        }
        tex.Apply();
        var needle = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
        _spriteCache["needle"] = needle;
        return needle;
    }
}
