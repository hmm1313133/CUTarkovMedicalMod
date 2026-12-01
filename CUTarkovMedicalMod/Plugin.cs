using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using CUTarkovMedicalMod.Core;
using CUTarkovMedicalMod.Framework;
using HarmonyLib;

namespace CUTarkovMedicalMod;

[BepInPlugin(ModGuid, ModName, ModVersion)]
[BepInDependency("net.cucorelib")]
[BepInDependency("CasualtiesMP", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class Plugin : BaseUnityPlugin
{
    public const string ModGuid = "com.yourname.cu.tarkovmedicalmod";
    public const string ModName = "Casualties: Unknown - Tarkov-Style Medical Mod";
    public const string ModVersion = "0.5.0";

    internal static ManualLogSource Log = null!;
    internal static Plugin Instance = null!;
    internal static MedicalConfig Settings = null!;

    private UpdateNotifier _updateNotifier = null!;

    /// <summary>
    /// 有序、可观测的初始化。所有阶段各自 try/catch 并落日志，
    /// 单点失败不再让整条 Awake 静默半初始化（旧版 10 个吞异常块的教训）。
    /// </summary>
    private void Awake()
    {
        Instance = this;
        Log = Logger;
        MedicalDiagnostics.Initialize(Logger);

        Run("tunnel vision", () => SkillEffectHelper.InitializeTunnelVision());
        Run("config", () => Settings = new MedicalConfig(Config));
        if (Settings == null || !Settings.EnableMod.Value)
        {
            Log.LogInfo($"{ModName} v{ModVersion} disabled by configuration; no registration or patches.");
            return;
        }
        Run("assets", () => MedicalAssets.Initialize(this));

        MedicalRegistrar.Result? registration = null;
        Run("registration", () => registration = MedicalRegistrar.RegisterAll(Settings));

        Run("effect self-check", () => MedicalEffects.SelfCheck());
        Run("consistency checks", () => MedicalDiagnostics.Validate());

        // v0.6：Together 反射解析必须在打补丁前完成（部分补丁的 TargetMethod 依赖它）。
        Run("together compat", () => Runtime.Compat.TogetherCompat.Initialize());

        var harmony = new Harmony(ModGuid);
        PatchAllIsolated(harmony);

        Run("effect presenter", () => Runtime.Presentation.EffectPresenter.Register());
        Run("state replicator", () => Runtime.Replication.StateReplicator.Install(gameObject));

        Run("sync handlers", () =>
        {
            MedicalSync.Install();
            OrganDoseSync.Install();
            OrganRepairSync.Install();
            ProsthesisInstallSync.Install();
            LimbProcedureSync.Install();
        });
        Run("multiplayer sync", () => MedicalAuthorityService.Install());
        Run("nightmare system", () =>
        {
            gameObject.AddComponent<NightmareSystem>();
            NightmareSettings.RegisterSettings();
        });

        if (registration != null)
        {
            foreach (var warning in registration.Warnings)
                Log.LogWarning($"[MedicalDiagnostics] registration: {warning}");
            MedicalDiagnostics.ReportStartup(registration.Items, registration.Liquids,
                registration.Recipes, registration.Locales);
        }

        Run("update notifier", () => _updateNotifier = new UpdateNotifier());
        Log.LogInfo($"{ModName} v{ModVersion} loaded.");
    }

    private void Update()
    {
        Run("nightmare settings", () => NightmareSettings.Tick());
        Run("effect presenter tick", () => Runtime.Presentation.EffectPresenter.Tick());
        _updateNotifier?.Tick();
    }

    private void OnGUI() => _updateNotifier?.OnGUI();

    private static void Run(string stage, Action action)
    {
        try { action(); }
        catch (Exception ex)
        {
            Log?.LogError($"[MedicalStartup] stage '{stage}' failed: {ex}");
            MedicalDiagnostics.AddIssue($"stage '{stage}' failed: {ex.GetType().Name}");
        }
    }

    /// <summary>
    /// 逐类安装 Harmony 补丁。HarmonyX 2.9 的 PatchAll() 仍是无 try/catch 的遍历
    /// （一个补丁类抛异常会中断后续全部安装），因此这里必须保留逐类隔离。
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
                Log.LogError($"[PatchAll] patch class '{type.FullName}' failed: " +
                             $"{ex.GetType().Name}: {ex.Message}");
            }
        }

        MedicalDiagnostics.ReportPatches(applied, failed);
    }

    private static bool HasHarmonyPatchAttribute(Type type)
    {
        if (type.GetCustomAttributes(typeof(HarmonyPatch), true).Length > 0) return true;
        const BindingFlags flags = BindingFlags.Static | BindingFlags.Instance |
                                   BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (var method in type.GetMethods(flags))
            if (method.GetCustomAttributes(typeof(HarmonyPatch), true).Length > 0) return true;
        return false;
    }
}
