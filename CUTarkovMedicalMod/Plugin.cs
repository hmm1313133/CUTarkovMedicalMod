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

    private void Awake()
    {
        Log = Logger;

        // 初始化管视遮罩系统（全屏黑色径向渐变叠加层）
        try { SkillEffectHelper.InitializeTunnelVision(); }
        catch (Exception ex) { Log.LogError($"InitializeTunnelVision threw: {ex}"); }

        try
        {
            _framework = new MedicalFramework(Config, Logger);
            _framework.Initialize();
        }
        catch (Exception ex) { Log.LogError($"MedicalFramework init threw: {ex}"); }

        try { _debugHotkeys = new MedicalDebugHotkeys(Logger); }
        catch (Exception ex) { Log.LogError($"MedicalDebugHotkeys init threw: {ex}"); }

        try
        {
            MedicalInjectionBridge.RegisterSink(new DefaultMedicalItemGrantSink());
            MedicalSpawnHooks.SetLog(Logger);
            MedicalWorldLootHooks.SetLog(Logger);
        }
        catch (Exception ex)
        {
            Log.LogError($"Setup threw: {ex}");
        }

        var harmony = new Harmony(ModGuid);
        PatchAllIsolated(harmony);

        // Initialize CUCoreLib integration mode.
        try
        {
            IntegrationMode = new CUCoreLibMode();
            IntegrationMode.Initialize(harmony);
        }
        catch (Exception ex) { Log.LogError($"IntegrationMode.Initialize() threw: {ex}"); }

        // 安装 KrokMP PlayerSavedState 桥接（仅 KrokMP 已安装时生效）
        try
        {
            KrokMpStateBridge.Install(harmony);
        }
        catch (Exception ex) { Log.LogError($"KrokMpStateBridge.Install() threw: {ex}"); }

        // 安装 KrokMP 健康同步保护补丁（防止主机同步覆盖客户端本地医疗效果）
        try
        {
            KrokMpHealthSyncPatch.Install(harmony);
        }
        catch (Exception ex) { Log.LogError($"KrokMpHealthSyncPatch.Install() threw: {ex}"); }

        // 安装 QoL 多人存档兼容补丁（仅 QoL Unknown 已安装时生效）
        try
        {
            QolMpSaveCompat.Install(harmony);
        }
        catch (Exception ex) { Log.LogError($"QolMpSaveCompat.Install() threw: {ex}"); }

        // 安装 KrokMP 液体同步补丁（捕获 PackData2 的 KeyNotFoundException）
        try
        {
            KrokMpLiquidSyncPatch.Install(harmony);
        }
        catch (Exception ex) { Log.LogError($"KrokMpLiquidSyncPatch.Install() threw: {ex}"); }

        // 安装效果网络同步（主机广播存档效果到客户端）
        try
        {
            EffectSyncNetwork.Install();
        }
        catch (Exception ex) { Log.LogError($"EffectSyncNetwork.Install() threw: {ex}"); }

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
        _updateNotifier?.Tick();
        _debugHotkeys?.Tick();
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
