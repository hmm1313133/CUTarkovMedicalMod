using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 噩梦系统：当心情为负时，玩家主动睡眠（睡觉按钮/小睡）有概率做噩梦。
/// 心情越差概率越高。噩梦触发后：
/// 1. 唤醒玩家并说"关于噩梦的话"（带字体震动）
/// 2. 保持 20 秒惊恐表情（eyePanicTime）+ 喘气声（由强到弱）
/// 3. 再保持 40 秒流泪表情（specialCrying）
/// 4. 60 秒内无法再次进入睡眠（显示"噩梦"状态栏）
/// 5. 醒来 -5 心情；醒来后 20 秒内随机说一句"惊呼"对话
/// 仅玩家主动睡眠触发（DoRest/TakeANap），昏迷/被击倒等不会触发。
///
/// 触发途径（两条，协同工作）：
/// A. 概率检测：主动睡眠 + 心情为负 + 已睡 5 秒 -> 每秒概率触发
/// B. 原生中断协同：游戏原生在 totalHappiness < -50 时会中断睡眠（HandleBody 调 WakeUp），
///    此时 WakeUp patch 检测到主动睡眠 + 低心情 + 未睡饱 -> 触发噩梦效果。
///    这样即使心情极低被原生中断，也会表现为噩梦惊醒而非普通醒来。
///
/// 药物豁免：体内有安眠药（SleepingPills）或抗抑郁药（Antidepressants）成分时，
/// 即使心情再低也不会做噩梦（两条途径均不触发，原生中断仍表现为普通醒来）。
/// </summary>
public class NightmareSystem : MonoBehaviour
{
    // ===== 配置常量 =====
    public const float MinSleepBeforeNightmare = 5f;   // 入睡至少 5 秒后才可能做噩梦
    public const float PanicDuration = 20f;            // 惊恐表情 20 秒
    public const float CryDuration = 40f;              // 流泪表情 40 秒
    public const float NoSleepCooldown = 60f;          // 噩梦后 60 秒内无法再睡
    public const float MaxChancePerSecond = 0.02f;     // 心情 -100 时每秒 2% 概率（心情 0 时 0%）
    public const float TraumaChancePerPoint = 0.05f;   // 创伤值每 +1，每秒做噩梦概率 +0.05
    public const float HappinessDebuff = 5f;           // 噩梦醒来 -5 心情
    public const float ExclaimDelay = 10f;             // 醒来后 10 秒说一句惊呼（避开噩梦台词）
    private const float PendingSleepTimeout = 2f;      // 主动睡眠请求超时（协程延迟设置 sleeping）
    private const float SuppressWakeUpWindow = 2f;     // 噩梦触发后 2 秒内抑制原生醒来文本

    // 噩梦机制总开关（设置-游戏 中可切换，默认开启）
    internal static bool Enabled = true;

    // 主动睡眠开始时间（由 Update 在 sleeping 变 true 时确认，WakeUp patch 清除）
    internal static float ActiveSleepStartTime = -1f;

    // 玩家请求主动睡眠的时间（DoRest/TakeANap patch 设置，等待 sleeping 变 true 确认）
    private static float _pendingActiveSleepTime = -1f;

    // 噩梦后无法入睡的剩余冷却（供 canTakeNap patch 读取）
    internal static float NoSleepCooldownRemaining;

    // 噩梦进行中状态（static 供 WakeUp patch 访问）
    private static bool _nightmareActive;
    private static float _nightmareTimer;
    private static bool _cryingPhase;
    private static Body? _body;

    // 最近一次噩梦触发时间（用于抑制原生醒来文本）
    internal static float LastNightmareTime = -100f;
    internal static bool JustTriggeredNightmare => Time.time - LastNightmareTime < SuppressWakeUpWindow;
    internal static bool IsNightmareActive => _nightmareActive;
    internal static bool IsExclaimActive => _exclaimActive;

    // 喘气音效播放计时（惊恐阶段周期性播放，不修改原生 stamina）
    private static float _pantTimer;

    // 惊呼对话计时（醒来后 10 秒触发）
    private static bool _exclaimPending;
    private static float _exclaimTimer;
    private static bool _exclaimActive; // 惊呼对话显示中（不加震动）

    // 状态栏图标缓存（wake_shock.png）
    private static Sprite? _cachedIcon;

    private void Update()
    {
        if (_body == null)
        {
            _body = PlayerCamera.main?.body;
            if (_body == null) return;
        }

        // 冷却计时 + 状态栏显示
        if (NoSleepCooldownRemaining > 0f)
        {
            NoSleepCooldownRemaining -= Time.deltaTime;
            // 显示"噩梦"状态栏（无法入睡 + 心情降低）
            StimBuffIndicator.ShowBuff(
                "nightmare",
                I18n.Tr("nightmare.buff_name"),
                TryLoadIcon(),
                NoSleepCooldownRemaining,
                NoSleepCooldown,
                new Color(0.8f, 0.2f, 0.2f),
                negativeDescs: new[] { I18n.Tr("nightmare.buff_desc") });
        }
        else
        {
            StimBuffIndicator.HideBuff("nightmare");
        }

        // 惊呼对话：醒来后 10 秒说一句（避开噩梦台词）
        if (_exclaimPending)
        {
            _exclaimTimer -= Time.deltaTime;
            if (_exclaimTimer <= 0f)
            {
                _exclaimPending = false;
                _exclaimActive = true; // 标记惊呼对话显示中（不加震动）
                var talker = _body.GetComponent<Talker>();
                if (talker != null)
                {
                    string line = I18n.Tr("nightmare.exclaim." + UnityEngine.Random.Range(0, 5));
                    talker.Talk(line, null, true, true);
                }
            }
        }

        bool sleeping = _body.sleeping;

        // 主动睡眠确认：玩家请求后 sleeping 变 true 时记录开始时间。
        // 小睡（NapCoroutine）是异步的，sleeping 要等协程 0.3~0.4 秒后才变 true，
        // 所以不能直接在 patch 里记录，必须等 sleeping 真正变 true。
        if (_pendingActiveSleepTime >= 0f)
        {
            if (sleeping)
            {
                ActiveSleepStartTime = Time.time;
                _pendingActiveSleepTime = -1f;
                Plugin.Log.LogInfo("[Nightmare] Active sleep confirmed.");
            }
            else if (Time.time - _pendingActiveSleepTime > PendingSleepTimeout)
            {
                // 超时未入睡（如 canTakeNap 为 false 没睡成），清除请求
                _pendingActiveSleepTime = -1f;
            }
        }

        // 噩梦进行中：处理表情阶段切换（惊恐 20s -> 流泪 40s）
        if (_nightmareActive)
        {
            _nightmareTimer -= Time.deltaTime;

            // 前 20 秒（惊恐阶段）：周期性播放原生喘气音效（不修改 stamina），音量由强到弱
            if (_nightmareTimer > CryDuration)
            {
                _pantTimer -= Time.deltaTime;
                if (_pantTimer <= 0f)
                {
                    _pantTimer = 0.7f; // 每 0.7 秒一声喘气
                    // 惊恐阶段剩余进度：开始时 (60-40)/20=1，结束时 (40-40)/20=0
                    float progress = (_nightmareTimer - CryDuration) / PanicDuration;
                    float volume = 0.1f + 0.7f * progress; // 0.8（强）-> 0.1（弱）
                    // 注意：Sound.Play(string) 会自动加 "Sounds/" 前缀，所以传 "pant" 而非 "Sounds/pant"
                    Sound.Play("pant", _body.transform.position, false, true, _body.transform, volume, 1f, false, false);
                }
            }

            if (!_cryingPhase && _nightmareTimer <= CryDuration)
            {
                _cryingPhase = true;
                _body.specialCrying = true;
            }
            if (_nightmareTimer <= 0f)
            {
                _nightmareActive = false;
                _body.specialCrying = false;
                _exclaimActive = false;
            }
            return;
        }

        // 概率检测（途径 A）：主动睡眠 + 心情为负 + 已睡一段时间 + 不在冷却 + 体内无安眠/抗抑郁药 -> 每秒概率触发
        // 用 totalHappiness（玩家实际看到的心情）而非基础 happiness 字段
        if (Enabled && sleeping && ActiveSleepStartTime >= 0f && _body.totalHappiness < 0f && NoSleepCooldownRemaining <= 0f
            && !HasSleepMedicationInSystem(_body))
        {
            float slept = Time.time - ActiveSleepStartTime;
            if (slept >= MinSleepBeforeNightmare)
            {
                float totalHappiness = _body.totalHappiness;
                // 基础概率（心情）+ 创伤加成（创伤值每 +1，每秒概率 +0.05）
                float chance = MaxChancePerSecond * (Mathf.Abs(totalHappiness) / 100f)
                             + _body.traumaAmount * TraumaChancePerPoint;
                if (UnityEngine.Random.value < chance * Time.deltaTime)
                    TriggerNightmare();
            }
        }
    }

    /// <summary>
    /// 检查体内是否有安眠药（SleepingPills）或抗抑郁药（Antidepressants）成分。
    /// 原版机制：两种组件都挂在 Body 同一 GameObject 上，amount 表示体内剩余药量，
    /// 归零时组件自毁（SleepingPills 每秒 -1、醒来 ×0.75；Antidepressants 每秒 -0.185）。
    /// 因此"组件存在且 amount > 0"即体内有药物成分。
    /// </summary>
    internal static bool HasSleepMedicationInSystem(Body? body)
    {
        if (body == null) return false;
        var pills = body.GetComponent<SleepingPills>();
        if (pills != null && pills.amount > 0f) return true;
        var antidepressants = body.GetComponent<Antidepressants>();
        if (antidepressants != null && antidepressants.amount > 0f) return true;
        return false;
    }

    /// <summary>
    /// 触发噩梦效果（唤醒 + 惊恐表情 + 说话 + 冷却 + 心情惩罚 + 惊呼）。防重入。
    /// </summary>
    internal static void TriggerNightmare()
    {
        if (_body == null) return;
        if (_nightmareActive) return;

        _nightmareActive = true;
        _nightmareTimer = PanicDuration + CryDuration; // 60 秒
        _cryingPhase = false;
        NoSleepCooldownRemaining = NoSleepCooldown;
        LastNightmareTime = Time.time; // 抑制原生醒来文本

        // 醒来 -5 心情
        _body.happiness -= HappinessDebuff;

        // 醒来后 10 秒说一句惊呼
        _exclaimPending = true;
        _exclaimTimer = ExclaimDelay;

        // 唤醒玩家（清除 sleeping/forcedSleepQuality/usingSleepingBag）
        _body.WakeUp();
        // 恢复意识，让玩家能操作（get_conscious 要求 consciousness > 30）
        _body.consciousness = Mathf.Max(_body.consciousness, 60f);

        // 惊恐表情 20 秒（FacialExpression 检测 eyePanicTime > 0 显示惊恐，每帧递减）
        _body.eyePanicTime = PanicDuration;

        // 说"关于噩梦的话"（force=true 确保低心情时也显示）。
        // 原生醒来文本已被 SayWakeUp patch 抑制，直接立即说话即可。
        var talker = _body.GetComponent<Talker>();
        if (talker != null)
        {
            string line = I18n.Tr("nightmare.line." + UnityEngine.Random.Range(0, 8));
            talker.Talk(line, null, true, true);
        }

        Plugin.Log.LogInfo($"[Nightmare] Triggered (totalHappiness={_body.totalHappiness}, trauma={_body.traumaAmount}).");
    }

    /// <summary>
    /// 玩家请求主动睡眠（DoRest/TakeANap 调用）。等待 sleeping 变 true 后确认。
    /// </summary>
    internal static void MarkActiveSleepRequest()
    {
        _pendingActiveSleepTime = Time.time;
    }

    /// <summary>
    /// 醒来时清除主动睡眠标记。
    /// </summary>
    internal static void ClearActiveSleep()
    {
        ActiveSleepStartTime = -1f;
        _pendingActiveSleepTime = -1f;
    }

    /// <summary>
    /// 加载噩梦状态栏图标（Framework/Assets/wake_shock.png）。
    /// </summary>
    internal static Sprite? TryLoadIcon()
    {
        if (_cachedIcon != null) return _cachedIcon;

        try
        {
            var assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? Paths.PluginPath;
            var iconPath = Path.Combine(assemblyDir, "Framework", "Assets", "wake_shock.png");
            if (!File.Exists(iconPath)) return null;

            var bytes = File.ReadAllBytes(iconPath);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(texture, bytes, false)) return null;

            texture.filterMode = FilterMode.Bilinear;
            texture.wrapMode = TextureWrapMode.Clamp;

            _cachedIcon = Sprite.Create(texture,
                new Rect(0, 0, texture.width, texture.height),
                new Vector2(0.5f, 0.5f), 32f);
            _cachedIcon.name = "nightmare-icon";
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[Nightmare] TryLoadIcon failed: {ex.Message}");
        }
        return _cachedIcon;
    }
}

/// <summary>
/// 睡觉按钮（TraderScript.DoRest）：标记主动睡眠请求。
/// </summary>
[HarmonyPatch(typeof(TraderScript), nameof(TraderScript.DoRest))]
public static class NightmareDoRestPatch
{
    [HarmonyPostfix]
    static void Postfix()
    {
        NightmareSystem.MarkActiveSleepRequest();
    }
}

/// <summary>
/// 小睡（Body.TakeANap）：标记主动睡眠请求。
/// </summary>
[HarmonyPatch(typeof(Body), nameof(Body.TakeANap))]
public static class NightmareTakeANapPatch
{
    [HarmonyPostfix]
    static void Postfix()
    {
        NightmareSystem.MarkActiveSleepRequest();
    }
}

/// <summary>
/// 醒来（Body.WakeUp）：
/// 1. 若为主动睡眠 + 低心情 + 未睡饱（游戏原生因 totalHappiness < -50 中断睡眠）-> 触发噩梦
/// 2. 清除主动睡眠标记
/// </summary>
[HarmonyPatch(typeof(Body), nameof(Body.WakeUp))]
public static class NightmareWakeUpPatch
{
    [HarmonyPostfix]
    static void Postfix(Body __instance)
    {
        // 主动睡眠中 + 心情极低（< -50，游戏原生中断睡眠的心情阈值）-> 噩梦惊醒。
        // 不用 energy 判断：原生自然醒阈值是 energy >= 99，但有时 energy 停在 98.x
        // 会被疼痛/饥饿等其他条件中断，用 energy 判断会误判为噩梦。
        // 心情 < -50 时原生必然在 energy 达到 99 前中断睡眠，所以此条件精确对应"心情差被中断"。
        // 体内有安眠药/抗抑郁药成分时不触发噩梦（原生中断仍会发生，但表现为普通醒来）。
        if (NightmareSystem.Enabled &&
            NightmareSystem.ActiveSleepStartTime >= 0f &&
            __instance.totalHappiness < -50f &&
            !NightmareSystem.HasSleepMedicationInSystem(__instance))
        {
            NightmareSystem.TriggerNightmare();
        }
        NightmareSystem.ClearActiveSleep();
    }
}

/// <summary>
/// 抑制原生醒来文本：噩梦触发后 2 秒内，Talker.SayWakeUp 返回空协程，
/// 不显示 "wakeup" 醒来文本（避免与噩梦文本叠加，观感更好）。
/// </summary>
[HarmonyPatch(typeof(Talker), nameof(Talker.SayWakeUp))]
public static class NightmareSuppressWakeUpTextPatch
{
    [HarmonyPrefix]
    static bool Prefix(ref IEnumerator __result)
    {
        if (NightmareSystem.JustTriggeredNightmare)
        {
            __result = EmptyCoroutine();
            return false;
        }
        return true;
    }

    private static IEnumerator EmptyCoroutine()
    {
        yield break;
    }
}

/// <summary>
/// 对话字体震动：噩梦进行中时，给对话气泡加随机抖动。
/// 游戏原生 Talker.LateUpdate 已根据 averagePain 有轻微抖动（Random.insideUnitCircle * pain * 0.0025），
/// 此处噩梦期间叠加更强的随机震动，模拟惊恐时说话颤抖。
/// </summary>
[HarmonyPatch(typeof(Talker), nameof(Talker.LateUpdate))]
public static class NightmareTalkShakePatch
{
    [HarmonyPostfix]
    static void Postfix(Talker __instance)
    {
        if (!NightmareSystem.IsNightmareActive) return;
        if (NightmareSystem.IsExclaimActive) return; // 惊呼对话不加震动
        if (__instance.text == null) return;

        var rt = __instance.text.rectTransform;
        if (rt == null) return;

        // 随机抖动（幅度 0.15，比原生疼痛抖动更明显）
        rt.position += (Vector3)(UnityEngine.Random.insideUnitCircle * 0.15f);
    }
}

/// <summary>
/// 噩梦后冷却期内禁止再次入睡（canTakeNap 返回 false）。
/// </summary>
[HarmonyPatch(typeof(Body), nameof(Body.canTakeNap), MethodType.Getter)]
public static class NightmareCanTakeNapPatch
{
    [HarmonyPrefix]
    static bool Prefix(ref bool __result)
    {
        if (NightmareSystem.NoSleepCooldownRemaining > 0f)
        {
            __result = false;
            return false;
        }
        return true;
    }
}

/// <summary>
/// 在设置-游戏中注册"噩梦"开关（类似原生"弱化疼痛表现"）。
/// 使用 CUCoreLib 的 ModOptionsRegistry（自动处理设置菜单注册、本地化、存档/网络同步）。
/// 在 Plugin.Awake 中调用 RegisterSettings()。
/// 注意：选项 ID 必须使用命名空间格式（含点号），否则 ModOptionsRegistry.Validate 会拒绝注册。
/// 注册后主动把中英文翻译写入 Locale.currentLang.other（含维基中文等中文变体识别），
/// 确保设置界面显示正确语言。
/// </summary>
public static class NightmareSettings
{
    public const string SettingName = "cutarkovmedical.nightmare";

    private static bool _registered;
    private static bool _localeInjected;

    /// <summary>
    /// Harmony Postfix on Settings.EnsureLoaded。
    /// 如果 EnsureLoaded 在我们之后被调用（比如首次打开设置菜单），这里捕获并注册。
    /// </summary>
    [HarmonyPatch(typeof(Settings), nameof(Settings.EnsureLoaded))]
    [HarmonyPostfix]
    public static void EnsureLoaded_Postfix()
    {
        TryRegister();
    }

    /// <summary>
    /// Plugin.Update 每帧调用，一旦注册成功则停止。
    /// 确保在 Settings.settings 初始化后注册（走 MergeIntoLoadedSettings 直接 Add 路径）。
    /// </summary>
    public static void Tick()
    {
        if (!_registered)
            TryRegister();
        else if (!_localeInjected)
            InjectLocale(); // 注册成功后仍尝试注入翻译（语言加载后生效，注入成功后停止）
    }

    /// <summary>
    /// 首次尝试注册（Plugin.Awake 调用）。
    /// </summary>
    public static void RegisterSettings()
    {
        TryRegister();
    }

    private static void TryRegister()
    {
        if (_registered) return;

        try
        {
            // 方式1：ModOptionsRegistry.Register（负责进 RegisteredOptions，用于存档/网络同步）。
            // 注意：首次调用成功后 RegisteredOptions 已有该选项，后续重复调用会返回 false（duplicate），
            // 但这不影响我们手动 Add 到 Settings.settings。
            var option = CUCoreLib.Data.ModOptionDefinition.Bool(
                SettingName,
                I18n.Tr("nightmare.setting_name"),
                I18n.Tr("nightmare.setting_desc"),
                Setting.SettingCategory.Game,
                true, // 默认开启
                value => NightmareSystem.Enabled = value);
            CUCoreLib.Registries.ModOptionsRegistry.Register(option);

            // Settings 未就绪时等待（EnsureLoaded_Postfix / Tick 会在就绪后重试）
            if (Settings.settings == null)
            {
                Plugin.Log.LogInfo("[Nightmare] Settings not loaded yet; will register on EnsureLoaded.");
                return;
            }

            // 方式2：直接手动 Add SettingBool 到 Settings.settings（绕开 MergeIntoLoadedSettings 时机问题）。
            // 无论 Register 是否 duplicate，只要 Settings.settings 就绪且不含该选项，就确保加入。
            bool exists = Settings.settings.Any(s => s.name == SettingName);
            if (!exists)
            {
                var setting = new SettingBool
                {
                    name = SettingName,
                    value = true, // 默认开启
                    category = Setting.SettingCategory.Game,
                };
                setting.apply = () => NightmareSystem.Enabled = setting.value;
                Settings.settings.Add(setting);
                setting.Apply();
                Plugin.Log.LogInfo("[Nightmare] Manually added SettingBool to Settings.settings.");
            }

            _registered = true;
            InjectLocale(); // 注入设置选项中英文翻译
            Plugin.Log.LogInfo("[Nightmare] Registered 'cutarkovmedical.nightmare' toggle (Game tab).");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[Nightmare] CUCoreLib settings registration failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 把噩梦开关的中英文翻译写入 Locale.currentLang.other，
    /// 设置界面 Locale.GetString(id, 3) 会命中（否则回退英文 Label）。
    /// </summary>
    private static void InjectLocale()
    {
        try
        {
            if (Locale.currentLang == null)
            {
                Plugin.Log.LogInfo("[Nightmare] Locale not loaded yet; will inject on next Tick.");
                return;
            }

            bool isChinese = IsChineseLanguage(Locale.currentLangName);
            string name = isChinese ? I18n.Tr("nightmare.setting_name") : "Nightmare System";
            string desc = isChinese ? I18n.Tr("nightmare.setting_desc") : "When mood is negative, active sleep has a chance to trigger a nightmare (higher chance with lower mood). No nightmares while sleeping pills or antidepressants are in your system.";

            Locale.currentLang.other[SettingName] = name;
            Locale.currentLang.other[SettingName + "dsc"] = desc;
            // 同时注册到 CUCoreLib CustomLocales（Locale.GetString 兜底）
            CUCoreLib.Registries.LocaleRegistry.Register(CUCoreLib.Registries.LocaleRegistry.LocaleCategory.Option, SettingName, name);
            CUCoreLib.Registries.LocaleRegistry.Register(CUCoreLib.Registries.LocaleRegistry.LocaleCategory.Option, SettingName + "dsc", desc);

            _localeInjected = true; // 注入成功，停止后续 Tick 重试（避免 log 刷屏）
            Plugin.Log.LogInfo($"[Nightmare] Injected option locale (lang={Locale.currentLangName}, chinese={isChinese}).");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[Nightmare] Locale inject failed: {ex.Message}");
        }
    }

    /// <summary>判断当前语言是否为中文（含维基中文等中文变体）。</summary>
    private static bool IsChineseLanguage(string langName)
    {
        if (string.IsNullOrWhiteSpace(langName)) return false;
        var name = langName.Trim();
        if (name.Equals("EN", StringComparison.OrdinalIgnoreCase)) return false;
        return name.IndexOf("中文", StringComparison.Ordinal) >= 0
               || name.IndexOf("Chinese", StringComparison.OrdinalIgnoreCase) >= 0
               || name.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
    }
}
