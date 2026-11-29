using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Networking;
using UnityEngine.UI;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 假肢安装小游戏：
/// 1) 手持电钻（电钻跟随手）对准骨头钻孔 5 秒，带钻孔音效；
/// 2) 在方框内把 3 颗螺丝拖到 3 个螺丝孔位，完成安装。
/// 木质假肢（peglimb）不走此流程，由 ProsthesisInstallBridge 直接安装。
/// </summary>
public sealed class ProsthesisInstallMinigame : Minigame
{
    private enum Phase { Drill, Screw, Done }

    private readonly Limb _limb;
    private readonly Limb _target;
    private readonly string _itemId;
    private readonly Limb.ProstheticInfo _info;

    private Phase _phase = Phase.Drill;
    private GameObject? _root;

    private Sprite? _drillOff;
    private Sprite? _drillOn;
    private Sprite? _limbSprite;
    private Sprite? _screwSprite;
    private Sprite? _holeSprite;

    private Image? _drillImage;
    private Image? _barFill;
    private readonly List<Image> _targetRings = new();
    private readonly List<Image> _threadHoles = new();
    private readonly List<Vector2> _ringPositions = new();
    private readonly bool[] _holeDone = new bool[3];
    private readonly float[] _holeProgress = new float[3];
    private Sprite? _threadHoleSprite;
    private Image? _mistakeFill;
    private float _mistake;
    private float _cooldown;

    private readonly List<Image> _holes = new();
    private readonly List<Image> _screws = new();
    private readonly List<Vector2> _holePositions = new();
    private readonly List<bool> _screwPlaced = new();
    private readonly List<bool> _holeFilled = new();
    private int _grabbedScrew = -1;
    private int _placedCount;
    private bool _fractured;
    private bool _penaltyLogged;

    private AudioSource? _drillAudio;
    private AudioClip? _drillClip;
    private static ProsthesisInstallMinigame? _active;
    private Image? _baseHand;
    private bool _baseHandWasEnabled = true;

    private const float DrillSeconds = 5f;
    private readonly Vector2 _bonePos = Vector2.zero;
    private readonly Vector2 _bitOffset = new Vector2(-256f, 104f);

    public ProsthesisInstallMinigame(Limb limb, Limb target, string itemId, Limb.ProstheticInfo info)
    {
        _limb = limb;
        _target = target;
        _itemId = itemId;
        _info = info;
    }

    public override HandSpriteType HandType() => HandSpriteType.Grasp;

    public override string GuideLocaleString() => "prosthesisMinigameGuide";

    public override bool NeedsItem() => true;

    public override void Start()
    {
        _drillOff = LoadPng("prosthesis_drill_hand_off.png", new Vector2(100f / 250f, 1f - 90f / 463f));
        _drillOn = LoadPng("prosthesis_drill_hand_on.png", new Vector2(100f / 250f, 1f - 90f / 463f));
        _limbSprite = LoadPng("prosthesis_limb.png", new Vector2(0.5f, 0.5f));
        _threadHoleSprite = LoadPng("prosthesis_thread_hole.png", new Vector2(0.5f, 0.5f));
        _screwSprite = LoadPng("prosthesis_screw.png", new Vector2(0.5f, 0.5f));
        _holeSprite = LoadPng("prosthesis_screw_hole.png", new Vector2(0.5f, 0.5f));
        if (_limbSprite == null) _limbSprite = Resources.Load<Sprite>("Sprites/amputateLimb");

        if (!CreateScreen()) return;
        _active = this;
        Minigame.game.StartCoroutine(LoadDrillAudio());
        BeginDrill();
    }

    private bool CreateScreen()
    {
        try
        {
            Minigame.game.CreateScreen("Special/ProsthesisRepairScreen");
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogError($"[ProsthesisInstall] CreateScreen failed: {ex}");
            Minigame.game.EndMinigame();
            return false;
        }

        if (Minigame.game.spawnedMiniGame == null)
        {
            Minigame.game.EndMinigame();
            return false;
        }
        _root = Minigame.game.spawnedMiniGame.gameObject;
        return _root != null;
    }

    private void ClearRoot()
    {
        if (_root == null) return;
        for (int i = _root.transform.childCount - 1; i >= 0; i--)
            UnityEngine.Object.Destroy(_root.transform.GetChild(i).gameObject);
        _drillImage = null;
        _barFill = null;
        _targetRings.Clear();
        _threadHoles.Clear();
        _ringPositions.Clear();
        for (int i = 0; i < 3; i++) { _holeDone[i] = false; _holeProgress[i] = 0f; }
        _mistakeFill = null;
        _mistake = 0f;
        _cooldown = 0f;
        _holes.Clear();
        _screws.Clear();
        _holePositions.Clear();
        _screwPlaced.Clear();
        _holeFilled.Clear();
        _grabbedScrew = -1;
        _placedCount = 0;
    }

    private void BeginDrill()
    {
        _phase = Phase.Drill;
        _fractured = false;
        _penaltyLogged = false;
        ClearRoot();

        // 隐藏原版手部光标，使用电钻贴图里自带的手
        _baseHand = Minigame.game.handTransform.GetComponent<Image>();
        if (_baseHand != null)
        {
            _baseHandWasEnabled = _baseHand.enabled;
            _baseHand.enabled = false;
        }

        // 初始把手放到握把位置，避免第一次点击就被判定为远离骨头
        if (Minigame.game != null)
        {
            Minigame.game.handPos = new Vector2(256f, -104f);
            Minigame.game.handVelocity = Vector2.zero;
        }

        AddImage(_limbSprite, _bonePos, new Vector2(560f, 560f), null);
        Vector2[] ringPositions =
        {
            new Vector2(0f, 110f),
            new Vector2(-95f, -55f),
            new Vector2(95f, -55f)
        };
        for (int i = 0; i < ringPositions.Length; i++)
        {
            var ring = AddImage(MakeRingSprite(Color.white, 128, 10f), ringPositions[i], new Vector2(34f, 34f), null);
            if (ring != null) _targetRings.Add(ring);
            _ringPositions.Add(ringPositions[i]);

            var hole = AddImage(_threadHoleSprite, ringPositions[i], new Vector2(48f, 48f), null);
            if (hole != null) { hole.gameObject.SetActive(false); _threadHoles.Add(hole); }
        }
        _drillImage = AddImage(_drillOff, _bonePos, new Vector2(900f, 1668f), null);
        if (_drillImage != null)
            _drillImage.rectTransform.pivot = new Vector2(100f / 250f, 1f - 90f / 463f);

        AddImage(WhiteSprite(), new Vector2(0f, -470f), new Vector2(500f, 26f), new Color(0.12f, 0.12f, 0.14f, 0.9f));
        _barFill = AddImage(WhiteSprite(), new Vector2(0f, -470f), new Vector2(500f, 26f), new Color(0.75f, 0.75f, 0.78f, 1f));
        if (_barFill != null)
        {
            _barFill.type = Image.Type.Filled;
            _barFill.fillMethod = Image.FillMethod.Horizontal;
            _barFill.fillOrigin = (int)Image.OriginHorizontal.Left;
            _barFill.fillAmount = 0f;
        }

        // 下方红色失误进度条
        AddImage(WhiteSprite(), new Vector2(0f, -505f), new Vector2(500f, 18f), new Color(0.12f, 0.06f, 0.06f, 0.9f));
        _mistakeFill = AddImage(WhiteSprite(), new Vector2(0f, -505f), new Vector2(500f, 18f), new Color(0.85f, 0.15f, 0.15f, 1f));
        if (_mistakeFill != null)
        {
            _mistakeFill.type = Image.Type.Filled;
            _mistakeFill.fillMethod = Image.FillMethod.Horizontal;
            _mistakeFill.fillOrigin = (int)Image.OriginHorizontal.Left;
            _mistakeFill.fillAmount = 0f;
        }
    }

    private void BeginScrew()
    {
        RestoreBaseHand();
        StopDrillAudio(false);
        _phase = Phase.Screw;
        ClearRoot();

        // 半透明底板 + 方框，表示在假肢上操作
        AddImage(WhiteSprite(), new Vector2(0f, 0f), new Vector2(560f, 380f), new Color(0.08f, 0.08f, 0.09f, 0.55f));
        var frameColor = new Color(0.55f, 0.55f, 0.58f, 0.95f);
        AddImage(WhiteSprite(), new Vector2(0f, 190f), new Vector2(560f, 4f), frameColor);
        AddImage(WhiteSprite(), new Vector2(0f, -190f), new Vector2(560f, 4f), frameColor);
        AddImage(WhiteSprite(), new Vector2(-280f, 0f), new Vector2(4f, 380f), frameColor);
        AddImage(WhiteSprite(), new Vector2(280f, 0f), new Vector2(4f, 380f), frameColor);

        Vector2[] holes =
        {
            new Vector2(-140f, 70f),
            new Vector2(140f, 70f),
            new Vector2(0f, -70f)
        };
        Vector2[] starts =
        {
            new Vector2(-140f, -260f),
            new Vector2(0f, -280f),
            new Vector2(140f, -260f)
        };

        for (int i = 0; i < 3; i++)
        {
            var hole = AddImage(_holeSprite, holes[i], new Vector2(66f, 66f), null);
            if (hole != null) _holes.Add(hole);
            _holePositions.Add(holes[i]);

            var screw = AddImage(_screwSprite, starts[i], new Vector2(60f, 60f), null);
            if (screw != null) _screws.Add(screw);
            _screwPlaced.Add(false);
            _holeFilled.Add(false);
        }
    }

    public override void Update(List<RaycastResult> uiCasts)
    {
        var hand = Minigame.game.handPos;

        switch (_phase)
        {
            case Phase.Drill:
            {
                SetGuide("prosthesisInstall.guide.drill");
                bool drilling = Minigame.game.handClicking;

                // 电钻略微震动
                Vector2 jitter = drilling
                    ? new Vector2(UnityEngine.Random.Range(-3f, 3f), UnityEngine.Random.Range(-3f, 3f))
                    : Vector2.zero;
                if (_drillImage != null)
                {
                    _drillImage.rectTransform.anchoredPosition = hand + jitter;
                    _drillImage.rectTransform.localRotation = Quaternion.Euler(0f, 0f,
                        drilling ? UnityEngine.Random.Range(-1.2f, 1.2f) : 0f);
                    _drillImage.sprite = drilling ? _drillOn : _drillOff;
                }

                Vector2 bit = hand + _bitOffset;

                // 找最近的未完成钻孔位
                int active = -1;
                float offset = float.MaxValue;
                for (int i = 0; i < _ringPositions.Count; i++)
                {
                    if (_holeDone[i]) continue;
                    float d = Vector2.Distance(bit, _ringPositions[i]);
                    if (d < offset) { offset = d; active = i; }
                }
                if (active < 0) { BeginScrew(); break; }

                bool onBone = offset < 20f;
                if (_cooldown > 0f) _cooldown -= Time.deltaTime;
                bool inCooldown = _cooldown > 0f;

                // 圆环颜色：当前孔位绿→红，其他孔位白色
                for (int i = 0; i < _targetRings.Count; i++)
                {
                    if (_targetRings[i] == null) continue;
                    if (i == active)
                    {
                        float tcol = Mathf.Clamp01((offset - 20f) / 60f);
                        _targetRings[i].color = Color.Lerp(
                            new Color(0.25f, 0.9f, 0.3f, 0.95f),
                            new Color(1f, 0.15f, 0.15f, 0.95f), tcol);
                    }
                    else
                    {
                        _targetRings[i].color = new Color(1f, 1f, 1f, 0.75f);
                    }
                }

                HandleDrillAudio(drilling);

                if (drilling)
                {
                    if (!inCooldown)
                    {
                    // 每个孔位单独累计，进度不归零
                    if (onBone) _holeProgress[active] += Time.deltaTime;

                    // 正常钻孔：7 疼痛/秒
                    _limb.pain += Time.deltaTime * 7f;

                    // 偏离孔位：最高 20 疼痛/秒 + 0.1 流血/秒
                    if (offset > 22f)
                    {
                        if (!_penaltyLogged)
                        {
                            _penaltyLogged = true;
                            Plugin.Log?.LogInfo($"[ProsthesisInstall] off-center penalty active, offset={offset:F1}");
                        }
                        float f = Mathf.Clamp01((offset - 22f) / 58f);
                        _limb.pain += Time.deltaTime * 13f * f;
                        _limb.bleedAmount += Time.deltaTime * 2f * f;

                        // 失误条：从圆环外开始累计
                        float mf = f;
                        _mistake += Time.deltaTime * 1.8f * mf;
                    }

                    }

                    // 红条满：脱臼并退出
                    if (_mistake >= 1f && !_fractured)
                    {
                        _fractured = true;
                        _mistake = 1f;
                        Plugin.Log?.LogInfo($"[ProsthesisInstall] major mistake at offset {offset:F1} (limb={_limb.name}, target={_target.name})");
                        _target.Dislocate();
                        _limb.Dislocate();
                        _limb.pain += 20f;
                        StopDrillAudio(true);
                        Minigame.game.EndMinigame();
                        return;
                    }

                    // 当前孔位完成
                    if (_holeProgress[active] >= DrillSeconds)
                    {
                        _holeProgress[active] = DrillSeconds;
                        _holeDone[active] = true;
                        if (active < _targetRings.Count && _targetRings[active] != null)
                            _targetRings[active].gameObject.SetActive(false);
                        if (active < _threadHoles.Count && _threadHoles[active] != null)
                            _threadHoles[active].gameObject.SetActive(true);
                        Sound.Play("prosthesisclick", Vector2.zero, true, false, null, 1f, 1f, true);
                        _cooldown = 0.5f;

                        bool allDone = true;
                        for (int i = 0; i < 3; i++) if (!_holeDone[i]) allDone = false;
                        if (allDone) { BeginScrew(); break; }
                    }
                }

                float shownProgress = active >= 0 ? _holeProgress[active] : 0f;
                if (_barFill != null) _barFill.fillAmount = Mathf.Clamp01(shownProgress / DrillSeconds);
                if (_mistakeFill != null) _mistakeFill.fillAmount = Mathf.Clamp01(_mistake);
                break;
            }
            case Phase.Screw:
            {
                SetGuide("prosthesisInstall.guide.screw");
                if (_screws.Count == 0) break;

                if (Minigame.game.handStartedClicking)
                {
                    for (int i = 0; i < _screws.Count; i++)
                    {
                        if (i >= _screwPlaced.Count || _screwPlaced[i]) continue;
                        if (_screws[i] == null) continue;
                        if (Vector2.Distance(hand, _screws[i].rectTransform.anchoredPosition) < 110f)
                        {
                            _grabbedScrew = i;
                            break;
                        }
                    }
                }

                if (_grabbedScrew >= 0 && _grabbedScrew < _screws.Count && _screws[_grabbedScrew] != null)
                    _screws[_grabbedScrew].rectTransform.anchoredPosition = hand;

                if (Minigame.game.handStoppedClicking && _grabbedScrew >= 0)
                {
                    int idx = _grabbedScrew;
                    _grabbedScrew = -1;
                    if (idx >= 0 && idx < _screws.Count && _screws[idx] != null)
                    {
                        Vector2 pos = _screws[idx].rectTransform.anchoredPosition;
                        int nearest = -1;
                        float best = 56f;
                        for (int h = 0; h < _holePositions.Count; h++)
                        {
                            if (h < _holeFilled.Count && _holeFilled[h]) continue;
                            float d = Vector2.Distance(pos, _holePositions[h]);
                            if (d < best) { best = d; nearest = h; }
                        }

                        if (nearest >= 0)
                        {
                            _screws[idx].rectTransform.anchoredPosition = _holePositions[nearest];
                            if (nearest < _holes.Count && _holes[nearest] != null) _holes[nearest].gameObject.SetActive(false);
                            _screwPlaced[idx] = true;
                            _holeFilled[nearest] = true;
                            _placedCount++;
                            Sound.Play("prosthesisclick", Vector2.zero, true, false, null, 1f, 1f, true);
                            if (_placedCount >= 3) Complete();
                        }
                    }
                }
                break;
            }
        }
    }

    private void Complete()
    {
        StopDrillAudio(true);
        _phase = Phase.Done;
        var item = Minigame.game.currentItem;

        // 多人客户端：把安装结果交给服务器，由服务器 AttachProsthetic 并同步。
        if (ProsthesisInstallBridge.IsMultiplayerRunning() && !ProsthesisInstallBridge.IsMultiplayerServer())
        {
            ProsthesisInstallSync.RequestInstall(_limb, _itemId);
            if (item != null) UnityEngine.Object.Destroy(item.gameObject);
            Minigame.game.EndMinigame();
            return;
        }

        _target.AttachProsthetic(_info);
        if (item != null) UnityEngine.Object.Destroy(item.gameObject);
        Minigame.game.EndMinigame();
    }

    private void SetGuide(string key)
    {
        try { Minigame.game.guideText.text = I18n.Tr(key); } catch (System.Exception ex) { Plugin.Log.LogWarning($"[Medical] ignored: {ex.Message}"); }
    }

    private Image? AddImage(Sprite? sprite, Vector2 pos, Vector2 size, Color? tint)
    {
        if (_root == null) return null;
        var go = new GameObject("prosthesis_img", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(_root.transform, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var img = go.GetComponent<Image>();
        img.sprite = sprite;
        img.raycastTarget = false;
        if (tint.HasValue) img.color = tint.Value;
        return img;
    }


    private System.Collections.IEnumerator LoadDrillAudio()
    {
        var dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? AppDomain.CurrentDomain.BaseDirectory;
        var path = Path.Combine(dir, "Framework", "Assets", "prosthesis_drill.wav");
        if (!File.Exists(path)) yield break;

        using (var req = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, AudioType.WAV))
        {
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success)
            {
                Plugin.Log.LogWarning($"[ProsthesisInstall] drill audio load failed: {req.error}");
                yield break;
            }
            _drillClip = DownloadHandlerAudioClip.GetContent(req);
        }

        if (_drillClip == null) yield break;
        if (Minigame.game == null || Minigame.game.currentMinigame != this) yield break;

        var go = new GameObject("prosthesis_drill_audio");
        go.transform.SetParent(Minigame.game.transform, false);
        _drillAudio = go.AddComponent<AudioSource>();
        _drillAudio.playOnAwake = false;
        _drillAudio.loop = true;
        _drillAudio.spatialBlend = 0f;
        _drillAudio.volume = 0.8f;
        _drillAudio.clip = _drillClip;
    }

    private void HandleDrillAudio(bool drilling)
    {
        if (_drillAudio == null) return;
        if (drilling)
        {
            // 启动电钻：播放；松开停止
            if (!_drillAudio.isPlaying)
            {
                _drillAudio.time = 0f;
                _drillAudio.Play();
            }
        }
        else if (_drillAudio.isPlaying)
        {
            _drillAudio.Stop();
        }
    }

    private void StopDrillAudio(bool destroy)
    {
        if (_drillAudio != null)
        {
            _drillAudio.Stop();
            if (destroy)
            {
                UnityEngine.Object.Destroy(_drillAudio.gameObject);
                _drillAudio = null;
            }
        }
    }

    private void RestoreBaseHand()
    {
        if (_baseHand != null) _baseHand.enabled = _baseHandWasEnabled;
    }

    public static void StopAudioStatic()
    {
        if (_active != null)
        {
            _active.StopDrillAudio(true);
            _active.RestoreBaseHand();
            _active = null;
        }
    }

    private static Sprite? LoadPng(string fileName, Vector2 pivot)
    {
        try
        {
            var dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? AppDomain.CurrentDomain.BaseDirectory;
            var path = Path.Combine(dir, "Framework", "Assets", fileName);
            if (!File.Exists(path)) return null;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(tex, File.ReadAllBytes(path), false)) return null;
            tex.filterMode = FilterMode.Point;
            tex.wrapMode = TextureWrapMode.Clamp;
            return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), pivot, 100f);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[ProsthesisInstall] LoadPng({fileName}) failed: {ex.Message}");
            return null;
        }
    }

    private static Sprite? _white;
    private static Sprite? WhiteSprite()
    {
        if (_white != null) return _white;
        var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
        for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++) tex.SetPixel(x, y, Color.white);
        tex.Apply();
        return _white = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 100f);
    }

    private static Sprite MakeRingSprite(Color color, int size, float thickness)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        float r = size * 0.5f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r));
                tex.SetPixel(x, y, (d <= r - 1f && d >= r - thickness) ? color : Color.clear);
            }
        tex.Apply();
        tex.filterMode = FilterMode.Bilinear;
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }
}
