using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using CUTarkovMedicalMod.Framework;

namespace CUTarkovMedicalMod.Core;

/// <summary>
/// 启动自检：把「静态可验证」的事实一次性打成汇总日志，替代过去 81 个空 catch
/// 造成的静默降级。失败项只告警、不阻断加载（除清单重复这类硬错误）。
/// </summary>
public static class MedicalDiagnostics
{
    private static ManualLogSource _log = null!;
    private static readonly List<string> _issues = new();

    public static void Initialize(ManualLogSource log) => _log = log;

    public static IReadOnlyList<string> Issues => _issues;

    /// <summary>校验单一物品表自身的一致性，以及它派生的绑定/资源是否齐备。</summary>
    public static void Validate()
    {
        _issues.Clear();
        var asm = typeof(MedicalDiagnostics).Assembly;

        // 1. 表本身（重复 id 在 MedicalItems 静态构造里已抛异常，这里只做统计）。
        var ids = MedicalItems.All.Select(s => s.Id).ToList();
        var duplicate = ids.GroupBy(x => x, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (duplicate.Count > 0) Issue($"duplicate item ids: {string.Join(",", duplicate)}");

        // 2. 图标文件是否存在（资源随 DLL 复制到 <plugin>/Framework/Assets）。
        var pluginDir = Path.GetDirectoryName(asm.Location) ?? "";
        var assetsDir = Path.Combine(pluginDir, "Framework", "Assets");
        foreach (var spec in MedicalItems.All)
        {
            if (string.IsNullOrEmpty(spec.IconFile)) continue;
            if (!File.Exists(Path.Combine(assetsDir, spec.IconFile)))
                Issue($"missing icon '{spec.IconFile}' for '{spec.Id}'");
        }

        // 3. 使用入口绑定（[MedicalUse]）是否覆盖所有需要点击使用的物品。
        var useBindings = DiscoverUseIds(asm);
        foreach (var spec in MedicalItems.All)
        {
            if (spec.OrganItem || spec.Use is MedicalUseKind.None or MedicalUseKind.Container
                or MedicalUseKind.Splint) continue;
            if (Effects.EffectCatalog.TryGetByItem(spec.Id, out _)) continue; // v0.6：由 EffectItemUse 统一绑定
            if (!useBindings.Contains(spec.Id))
                Issue($"no [MedicalUse] binding for '{spec.Id}'");
        }

        // 4. 效果控制器（[MedicalEffect]）是否覆盖所有声明了 EffectId 的物品。
        var effectIds = DiscoverEffectIds(asm);
        foreach (var spec in MedicalItems.All)
        {
            if (spec.EffectId == null) continue;
            if (!effectIds.Contains(spec.EffectId))
                Issue($"no [MedicalEffect] controller for '{spec.EffectId}' (item '{spec.Id}')");
        }
        foreach (var id in effectIds)
        {
            if (!MedicalItems.All.Any(s => s.EffectId == id))
                Issue($"orphan [MedicalEffect] controller '{id}' has no item");
        }
    }

    public static HashSet<string> DiscoverUseIds(Assembly asm)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in SafeTypes(asm))
        foreach (var m in t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
        {
            var a = m.GetCustomAttribute<MedicalUseAttribute>();
            if (a != null) set.Add(a.Id);
        }
        return set;
    }

    public static HashSet<string> DiscoverEffectIds(Assembly asm)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in SafeTypes(asm))
        {
            var a = t.GetCustomAttribute<MedicalEffectAttribute>();
            if (a != null) set.Add(a.Id);
        }
        return set;
    }

    private static IEnumerable<Type> SafeTypes(Assembly asm)
    {
        Type[] types;
        try { types = asm.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray()!; }
        return types.Where(t => t != null);
    }

    public static void AddIssue(string text) => Issue(text);

    private static void Issue(string text)
    {
        _issues.Add(text);
        _log?.LogWarning($"[MedicalDiagnostics] {text}");
    }

    /// <summary>补丁安装汇总（由 Plugin.PatchAllIsolated 调用）。</summary>
    public static void ReportPatches(IReadOnlyList<string> applied, IReadOnlyList<string> failed)
    {
        _log?.LogInfo($"[MedicalDiagnostics] Harmony patches: {applied.Count} installed, {failed.Count} failed.");
        if (failed.Count > 0)
            _log?.LogWarning($"[MedicalDiagnostics] failed patch classes: {string.Join(", ", failed)}");

        // 便于从日志直接确认关键补丁类是否随 DLL 部署（例如 buff 上下文补丁）。
        // 只打印汇总数字时无法区分「补丁没装」和「部署的是旧 DLL」。
        var context = new System.Collections.Generic.List<string>();
        foreach (var name in applied)
            if (name.IndexOf("ContextPatch", System.StringComparison.OrdinalIgnoreCase) >= 0)
                context.Add(name);
        _log?.LogInfo($"[MedicalDiagnostics] context patches: {context.Count} ({string.Join(", ", context)})");
    }

    /// <summary>启动汇总。所有静态可验证事实集中在这一条日志里。</summary>
    public static void ReportStartup(int registeredItems, int liquids, int recipes, int locales)
    {
        _log?.LogInfo("===== CUTarkovMedicalMod startup report =====");
        _log?.LogInfo($"  game/deps : v1.0.2 / CUCoreLib 1.1 / Together 5.5.5 / HarmonyX 2.9");
        try
        {
            // 两端日志直接比对这个指纹即可确认是否部署了同一份 DLL，
            // 不再靠「93 installed / 95 installed」这类补丁数量间接推断。
            var path = typeof(MedicalDiagnostics).Assembly.Location;
            using (var sha = System.Security.Cryptography.SHA256.Create())
            using (var fs = File.OpenRead(path))
            {
                var hash = sha.ComputeHash(fs);
                var tag = BitConverter.ToString(hash, 0, 4).Replace("-", "").ToLowerInvariant();
                _log?.LogInfo($"  assembly  : {Path.GetFileName(path)} sha256:{tag} " +
                              $"built={File.GetLastWriteTimeUtc(path):yyyy-MM-ddTHH:mm:ssZ}");
            }
        }
        catch (Exception ex)
        {
            _log?.LogWarning($"[MedicalDiagnostics] assembly fingerprint failed: {ex.Message}");
        }
        _log?.LogInfo($"  items     : {MedicalItems.All.Count} specs, {registeredItems} registered");
        _log?.LogInfo($"  liquids   : {liquids}   recipes: {recipes}   locales: {locales}");
        _log?.LogInfo($"  multiplayer: available={MedicalExecution.IsAvailable}, " +
                      $"running={MedicalExecution.IsRunning}, authority={MedicalExecution.IsAuthority}, " +
                      $"session={MedicalExecution.SessionId}");
        foreach (var line in Runtime.Compat.TogetherCompat.DescribeForReport())
            _log?.LogInfo("  " + line);
        _log?.LogInfo($"  v0.6 effects: {Effects.EffectCatalog.All.Count} migrated " +
                      $"({string.Join(", ", Effects.EffectCatalog.All.Select(e => e.Id))})");
        _log?.LogInfo($"  consistency issues: {_issues.Count}");
        foreach (var i in _issues) _log?.LogWarning($"    - {i}");
        _log?.LogInfo("===== end startup report =====");
    }
}
