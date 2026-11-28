using BepInEx.Configuration;
using CUCoreLib.Registries;
using CUCoreLib.Data;

namespace CUTarkovMedicalMod.Core;

/// <summary>
/// 配置：BepInEx ConfigEntry 单一来源，并一次性注册到 CUCoreLib 的
/// ModOptionsRegistry（官方负责设置菜单、本地化、存档与联机同步），
/// 不再自己 patch Settings.EnsureLoaded / DefaultSettings / Locale.GetOther。
/// </summary>
public sealed class MedicalConfig
{
    private const string Category = "CUTarkovMedicalMod";

    public ConfigEntry<bool> EnableMod { get; }
    public ConfigEntry<bool> DebugLogging { get; }
    public ConfigEntry<bool> WorldLootEnabled { get; }
    public ConfigEntry<float> SpawnFrequencyMultiplier { get; }
    public ConfigEntry<bool> NightmareEnabled { get; }

    public MedicalConfig(ConfigFile config)
    {
        EnableMod = config.Bind("General", "EnableMod", true,
            "Master switch for all medical features.");
        DebugLogging = config.Bind("Debug", "DebugLogging", false,
            "Emit verbose diagnostics for effect activation and sync.");
        WorldLootEnabled = config.Bind("WorldLoot", "Enabled", true,
            "Whether custom medical items appear in official drop pools.");
        SpawnFrequencyMultiplier = config.Bind("WorldLoot", "SpawnFrequencyMultiplier", 1f,
            "Multiplier applied to every item's spawn frequency (0 = no world spawns).");
        NightmareEnabled = config.Bind("General", "NightmareEnabled", true,
            "Allow nightmares when sleeping with negative mood.");

        RegisterOptions();
    }

    private void RegisterOptions()
    {
        ModOptionsRegistry.Register(ModOptionDefinition.Bool(
            "cutarkovmedical.enable", "Enable medical mod", "Master switch.",
            Category, EnableMod.Value, v => EnableMod.Value = v));
        ModOptionsRegistry.Register(ModOptionDefinition.Bool(
            "cutarkovmedical.loot", "World loot", "Spawn custom medical items in the world.",
            Category, WorldLootEnabled.Value, v => WorldLootEnabled.Value = v));
        ModOptionsRegistry.Register(ModOptionDefinition.Float(
            "cutarkovmedical.spawnmult", "Spawn frequency", "Multiplier for all custom item spawn frequencies.",
            Category, SpawnFrequencyMultiplier.Value, 0f, 5f,
            v => SpawnFrequencyMultiplier.Value = v));
        ModOptionsRegistry.Register(ModOptionDefinition.Bool(
            "cutarkovmedical.nightmare", "Nightmares", "Allow nightmares on low mood.",
            Category, NightmareEnabled.Value, v =>
            {
                NightmareEnabled.Value = v;
                Framework.NightmareSystem.Enabled = v;
            }));
        ModOptionsRegistry.Register(ModOptionDefinition.Bool(
            "cutarkovmedical.debug", "Debug logging", "Verbose effect/sync diagnostics.",
            Category, DebugLogging.Value, v => DebugLogging.Value = v));
    }
}
