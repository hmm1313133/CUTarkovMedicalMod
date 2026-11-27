using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using CUTarkovMedicalMod.Framework;
using CUTarkovMedicalMod.Integration;

namespace CUTarkovMedicalMod;

[BepInPlugin(ModGuid, ModName, ModVersion)]
[BepInDependency("net.cucorelib")]
[BepInDependency("CasualtiesMP", BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("KrokoshaCasualtiesMP", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class Plugin : BaseUnityPlugin
{
    public const string ModGuid = "com.yourname.cu.tarkovmedicalmod";
    public const string ModName = "Casualties: Unknown - Tarkov-Style Medical Mod";
    public const string ModVersion = "0.4.6";

    internal static ManualLogSource Log = null!;
    internal static CUCoreLibMode IntegrationMode = null!;

    private MedicalFramework _framework = null!;
    private MedicalDebugHotkeys _debugHotkeys = null!;
    private UpdateNotifier _updateNotifier = null!;
    private int _tickCounter;
    private bool _organDescriptionsApplied;

    private void Awake()
    {
        Log = Logger;

        // 音效预加载：把 Framework/Assets 下的 wav 在主菜单阶段逐帧载入缓存，
        // 避免首次注射/用药时在主线程自旋解码（审查报告医疗 P0-1）。
        MedAudioCache.BeginPreload(this);

        // 初始化管视遮罩系统（全屏黑色径向渐变叠加层）
        try { SkillEffectHelper.InitializeTunnelVision(); }
        catch (Exception ex) { Log.LogError($"InitializeTunnelVision threw: {ex}"); }

        try
        {
            _framework = new MedicalFramework(Config, Logger);
            _framework.Initialize();
        }
        catch (Exception ex) { Log.LogError($"MedicalFramework init threw: {ex}"); }

        // 启动自检：确认所有 *EffectController 都登记进了存档/联机序列化表。
        try { Eff.SelfCheck(); }
        catch (Exception ex) { Log.LogWarning($"Eff.SelfCheck threw: {ex.Message}"); }

        try { _debugHotkeys = new MedicalDebugHotkeys(Logger); }
        catch (Exception ex) { Log.LogError($"MedicalDebugHotkeys init threw: {ex}"); }

        try
        {
            MedicalInjectionBridge.RegisterSink(new DefaultMedicalItemGrantSink());
            MedicalSpawnHooks.SetLog(Logger);
        }
        catch (Exception ex)
        {
            Log.LogError($"Setup threw: {ex}");
        }

        var harmony = new Harmony(ModGuid);
        PatchAllIsolated(harmony);

        // Item.SetupItems 可能已在插件加载前执行，这里补一次假肢安装代理覆盖。
        try { ProsthesisInstallBridge.Apply(); }
        catch (Exception ex) { Log.LogWarning($"ProsthesisInstallBridge.Apply threw: {ex.Message}"); }

        // Initialize CUCoreLib integration mode.
        try
        {
            IntegrationMode = new CUCoreLibMode();
            IntegrationMode.Initialize(harmony);
        }
        catch (Exception ex) { Log.LogError($"IntegrationMode.Initialize() threw: {ex}"); }

        MedicalAuthorityService.Install();

        // 注册器官修复服务器处理器（多人手术同步）
        try { OrganRepairSync.Install(); }
        catch (Exception ex) { Log.LogWarning($"OrganRepairSync.Install threw: {ex.Message}"); }

        // 安装 KrokMP 液体同步补丁（捕获 PackData2 的 KeyNotFoundException）
        try
        {
            KrokMpLiquidSyncPatch.Install(harmony);
        }
        catch (Exception ex) { Log.LogError($"KrokMpLiquidSyncPatch.Install() threw: {ex}"); }


        // 挂载噩梦系统（心情为负时主动睡眠有概率做噩梦）
        try
        {
            gameObject.AddComponent<NightmareSystem>();
            NightmareSettings.RegisterSettings();
        }
        catch (Exception ex) { Log.LogError($"NightmareSystem init threw: {ex}"); }

        Log.LogInfo($"{ModName} loaded. Enabled={_framework.EffectiveMode != MedicalFeatureMode.Disabled}, KrokMP={_framework.KrokMpDetected}");
        Log.LogInfo($"Medical content source: {_framework.ContentSource}");
        Log.LogInfo($"Catalog item count: {_framework.Catalog.Count}");
        Log.LogInfo(_framework.DescribeCompatibility());

        // 创建更新提醒实例（由 Plugin 的 Update/OnGUI 驱动）
        _updateNotifier = new UpdateNotifier();
    }

    private void Update()
    {
        // 首次 Update 时补写器官负担描述：保证 I18n 已完成语言检测。
        if (!_organDescriptionsApplied)
        {
            _organDescriptionsApplied = true;
            try { OrganBurdenRules.DescribeAll(); }
            catch (Exception ex) { Log.LogWarning($"OrganBurden DescribeAll threw: {ex.Message}"); }
        }

        _updateNotifier?.Tick();
        _debugHotkeys?.Tick();
        MedicalAuthorityService.Tick();
        NightmareSettings.Tick(); // 延迟注册噩梦设置开关（等待 Settings 就绪）

        _tickCounter++;
        if (_tickCounter < 300) return;
        _tickCounter = 0;

        MedicalSpawnHooks.TickGlobalGrantFallback();
    }

    private void OnGUI()
    {
        _updateNotifier?.OnGUI();
    }

    /// <summary>
    /// 逐类安装 Harmony 补丁，替代 harmony.PatchAll()。
    ///
    /// 原因：HarmonyX 的 PatchAll() 内部是无 try/catch 的 foreach（CollectionExtensions.Do），
    /// 只要有一个补丁类抛异常（Transpiler 找不到 IL 锚点、目标方法在游戏更新后改名等），
    /// 整个遍历就会中断，排在它之后的所有补丁类会被静默跳过——日志里只留下一条
    /// "PatchAll() threw"，很难看出有多少功能因此失效。
    ///
    /// 实际事故：Body.HandlePeriodicChecks 的 IL 与编译期不一致时，
    /// MuleEncumberancePatch.Transpiler 抛 InvalidOperationException →
    /// PatchAll 中断 → 其后 36 个补丁类（v0.4.5 Release DLL 实测，含 StimBuffPatch_UpdateMoodles、
    /// StimBuffPatch_MoodleManagerAwake、StimStatusPatch、Nightmare 系列）全部未安装，
    /// 玩家表现为"鼠标放到状态栏也不显示针剂 buff 图标和详情"。
    ///
    /// 这里对每个补丁类单独 try/catch，单个补丁类失败只影响它自己。
    /// </summary>
    private static void PatchAllIsolated(Harmony harmony)
    {
        var applied = new List<string>();
        var failed = new List<string>();

        foreach (var type in AccessTools.GetTypesFromAssembly(typeof(Plugin).Assembly))
        {
            if (!HasHarmonyPatchAttribute(type)) continue;

            try
            {
                harmony.CreateClassProcessor(type).Patch();
                applied.Add(type.Name);
            }
            catch (Exception ex)
            {
                failed.Add(type.Name);
                Log.LogError($"[PatchAll] 补丁类 '{type.FullName}' 安装失败，已跳过：" +
                             $"{ex.GetType().Name}: {ex.Message}");
            }
        }

        Log.LogInfo($"[PatchAll] 已安装 {applied.Count} 个补丁类，失败 {failed.Count} 个。");
        if (failed.Count > 0)
            Log.LogWarning($"[PatchAll] 失败的补丁类：{string.Join(", ", failed)}");
    }

    /// <summary>
    /// 判断类型是否携带 Harmony 补丁声明（类型级或方法级 [HarmonyPatch]）。
    /// </summary>
    private static bool HasHarmonyPatchAttribute(Type type)
    {
        if (type.GetCustomAttributes(typeof(HarmonyPatch), true).Length > 0) return true;

        const BindingFlags flags = BindingFlags.Static | BindingFlags.Instance |
                                   BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (var method in type.GetMethods(flags))
        {
            if (method.GetCustomAttributes(typeof(HarmonyPatch), true).Length > 0) return true;
        }
        return false;
    }
}
