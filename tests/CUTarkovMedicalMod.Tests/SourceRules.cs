using System;
using System.Linq;
using CUTarkovMedicalMod.Core;

namespace CUTarkovMedicalMod.Tests;

/// <summary>
/// 源码静态规则断言：把 v0.5 重构与实机日志里修过的坑固化成回归用例。
/// 每条规则都对应一次真实故障，新增用例时请在注释里写明它防的是哪次回归。
/// 断言统一用 SourceIndex.CodeOnly 去掉行注释，避免历史说明文字造成误报。
/// </summary>
internal static class SourceRules
{
    public static void Register(TestRunner runner, SourceIndex src)
    {
        // ---------------------------------------------------------------- 基础 / 架构
        runner.Add("source tree: 生产源码可定位且数量合理", () =>
            Check.True(src.Count >= 60, $"only {src.Count} .cs files, repo root may be wrong"));

        runner.Add("protocol: SyncEnvelope 版本与通道未漂移", () =>
        {
            var s = src.Read("Core/MedicalSync.cs");
            Check.Contains(s, "public const int CurrentVersion = 3;", "ver=3");
            Check.Contains(s, "cutarkovmedical.sync.v3", "channel");
            Check.Contains(s, "env.ver == CurrentVersion ? env : null", "old envelopes must be dropped");
        });

        runner.Add("status: 效果状态非客户端权威", () =>
            Check.Contains(src.Read("Core/MedicalEffectStatus.cs"), "ClientAuthoritative = false"));

        runner.Add("harmony: PatchAllIsolated 仍保留", () =>
            Check.Contains(src.Read("Plugin.cs"), "PatchAllIsolated"));

        runner.Add("no-dead-api: 已删除的兼容类型无残留引用", () =>
        {
            foreach (var kv in src.All)
            {
                var code = SourceIndex.CodeOnly(kv.Value);
                Check.DoesNotContain(code, "CUCoreLibMode", kv.Key);
                Check.DoesNotContain(code, "Plugin.IntegrationMode", kv.Key);
                Check.DoesNotContain(code, "KrokMpStateBridge", kv.Key);
            }
        });

        runner.Add("no-empty-catch: 不存在吞掉异常的空 catch", () =>
        {
            foreach (var kv in src.All)
                Check.DoesNotMatch(SourceIndex.CodeOnly(kv.Value), @"catch\s*\{\s*\}", kv.Key);
        });

        runner.Add("no-together-reflection: 不再反射 Together 私有类型做权威判定", () =>
        {
            foreach (var kv in src.All)
                Check.DoesNotMatch(SourceIndex.CodeOnly(kv.Value), @"asm\.GetType\(""Together\.", kv.Key);
        });

        // ---------------------------------------------------------------- 物品放大 / 掉落
        runner.Add("icons: PPU 归一化仍接在 GetIcon 上", () =>
        {
            var s = src.Read("Core/MedicalAssets.cs");
            Check.Contains(s, "ResolveIconPpu(fileName)");
            Check.Matches(s, @"LoadSpriteFromPluginFolder\(\s*_plugin,\s*""Framework/Assets/"" \+ fileName,\s*ppu\s*\)");
        });

        runner.Add("icons: 尺寸计算走共享纯函数（测试项目直接 Link 同一份源码）", () =>
            Check.Contains(src.Read("Core/MedicalAssets.cs"), "MedicalIconSizing.ResolvePpu"));

        runner.Add("registrar: SpriteScale 恒为 1f，绝不复用旧 worldSizeMultiplier", () =>
        {
            var s = src.Read("Core/MedicalRegistrar.cs");
            Check.Contains(s, "info.SpriteScale = 1f;");
            Check.DoesNotContain(s, "SpriteScale = spec.IconScale");
        });

        runner.Add("registrar: 使用官方 float 频率重载且未被 Round 截断", () =>
        {
            var s = src.Read("Core/MedicalRegistrar.cs");
            Check.Contains(s, "ItemRegistry.Register(spec.Id, info, icon, frequency)");
            Check.DoesNotMatch(SourceIndex.CodeOnly(s), @"Math\.Round\s*\(", "no integer rounding of spawn frequency");
        });

        runner.Add("registrar: 频率计算走共享纯函数", () =>
            Check.Contains(src.Read("Core/MedicalRegistrar.cs"), "MedicalLootMath.ResolveSpawnFrequency"));

        runner.Add("spec: 小数掉落频率定义仍在（0.35 / 0.5 / 0.6）", () =>
        {
            var s = src.Read("Core/MedicalItemSpec.cs");
            Check.Contains(s, "spawn: 0.35f");
            Check.Contains(s, "spawn: 0.5f");
            Check.Contains(s, "spawn: 0.6f");
        });

        // ---------------------------------------------------------------- 跨体治疗（双端日志回归）
        runner.Add("cross-body: 伤口拖放优先使用视图展示的 body", () =>
        {
            var s = src.Read("Framework/WoundDropFallback.cs");
            Check.Contains(s, "var body = view.body ??", "must read the displayed body");
            // 只禁止主 drop handler 的旧写法；诊断 patch 里的回退写法是允许的。
            Check.DoesNotMatch(SourceIndex.CodeOnly(s),
                @"var body = __instance\.body \?\? PlayerCamera\.main\?\.body;\s*if \(body\?\.limbs == null \|\| view\.limbImages",
                "old local-only body in drop handler");
        });

        runner.Add("cross-body: 地面拖放从命中对象解析目标 body", () =>
        {
            var s = src.Read("Framework/GroundMedicalUsePatch.cs");
            Check.Contains(s, "targetBody?.UseItem(item)");
            Check.DoesNotContain(s, "__instance.body.UseItem(item);");
        });

        runner.Add("cross-body: 伤口视图诊断日志不误用本地 body", () =>
        {
            var section = SourceIndex.Section(src.Read("Framework/WoundDropFallback.cs"), "WoundViewLayoutDiagPatch");
            Check.Contains(section, "var body = __instance.body", "diag must describe the displayed view");
        });

        runner.Add("cross-body: 手术包入口不再有 localHealer 守卫，统一走 SurgeryFlow", () =>
        {
            // v0.6：CMS / 多功能工具的物品文件已删除，回调由 ItemUseTable 统一指向 SurgeryFlow。
            Check.False(src.Exists("Framework/CmsKitItemSystem.cs"), "CMS item system removed");
            Check.False(src.Exists("Framework/MultiToolItemSystem.cs"), "MultiTool item system removed");
            var table = SourceIndex.CodeOnly(src.Read("Runtime/Invocation/ItemUseTable.cs"));
            Check.Contains(table, "SurgeryFlow.OpenMenu(");
            Check.Contains(table, "SurgeryFlow.OpenMenuFromBodyUse(");
            foreach (var kv in src.All)
            {
                var code = SourceIndex.CodeOnly(kv.Value);
                Check.DoesNotContain(code, "skip surgery menu", kv.Key);
                Check.DoesNotContain(code, "if (mp && !localHealer)", kv.Key);
            }
            Check.Contains(src.Read("Runtime/Interaction/SurgeryFlow.cs"), "StartMinigame(new SurgeryMenuMinigame");
        });

        runner.Add("cross-body: 假肢安装入口不再有 localHealer 守卫", () =>
        {
            var s = src.Read("Framework/ProsthesisInstallBridge.cs");
            Check.DoesNotContain(s, "internal static bool IsLocalHealer()", "bad reflection helper must be gone");
            Check.DoesNotContain(s, "if (IsLocalHealer())", "wood guard");
            Check.DoesNotContain(s, "if (!IsLocalHealer())", "steel/peo guard");
            Check.Contains(s, "MedicalInvocation.Resolve()", "must use the single role resolver");
        });

        runner.Add("cross-body: 假肢同步 pid 与 limbIndex 取自同一个 body", () =>
        {
            var s = src.Read("Framework/ProsthesisInstallSync.cs");
            var code = SourceIndex.CodeOnly(s);
            Check.DoesNotContain(code, "GetLocalPid()", "pid must not come from the local healer");
            Check.DoesNotContain(code, "PlayerCamera.main?.body", "no local-player lookup in request path");
            Check.Contains(s, "GetPidForBody(parent.body)", "pid must come from the target body");
        });

        runner.Add("cross-body: 器官剂量不再丢弃队友身体", () =>
        {
            var s = src.Read("Framework/OrganDoseSync.cs");
            Check.DoesNotContain(s, "if (localBody != body) return;", "cross-body dose must not be dropped");
            Check.DoesNotContain(s, "GetLocalPlayerPidPublic()", "pid must not be the local healer");
            Check.Contains(s, "GetPidForBody(body)", "pid must resolve from the dosed body");
        });

        runner.Add("authority: 手术小游戏不再用反射判定权威端", () =>
        {
            var s = src.Read("Framework/OrganRepairMinigame.cs");
            Check.DoesNotContain(s, "IsMultiplayerRunning() && !IsMultiplayerServer()");
            Check.Contains(s, "MedicalExecution.IsAuthority");
        });

        runner.Add("authority: 肢体处置统一走 host-authoritative", () =>
        {
            var s = src.Read("Framework/LimbSurgery.cs");
            Check.DoesNotContain(s, "bool local = limb.body == localBody;", "old local/remote split");
            Check.Contains(s, "MedicalExecution.IsAuthority");
        });

        // ---------------------------------------------------------------- buff 显示归属（联机实机回归）
        runner.Add("buff: 右下角只渲染本地玩家的 buff（客机 buff 不串到主机）", () =>
        {
            var s = src.Read("Framework/StimBuffIndicator.cs");
            Check.Contains(s, "foreach (var buff in EntriesFor(PlayerCamera.main?.body))");
            Check.Contains(s, "BodyBuffs.TryGetValue(localBody, out var perBody)");
            Check.DoesNotContain(s, "if (LocalBuffs.Count == 0) return;", "old global render path");
        });

        runner.Add("buff: 控制器与 useAction 都注入所属 Body 上下文", () =>
        {
            var s = src.Read("Framework/MedicalEffectContextPatch.cs");
            Check.Contains(s, "internal static class MedicalEffectContextPatch");
            Check.Contains(s, "internal static class MedicalUseContextPatch");
            Check.Contains(s, "GetComponentInParent<Body>()");
            Check.Contains(s, "BodyFromArgs(__args)");
            Check.Contains(s, "MedicalAuthorityService.ContextBody =");
        });

        runner.Add("buff: ContextBody 不再恒 null（存在赋值点）", () =>
        {
            bool assigned = false;
            foreach (var kv in src.All)
                if (SourceIndex.CodeOnly(kv.Value).Contains(
                        "MedicalAuthorityService.ContextBody =", StringComparison.Ordinal))
                    assigned = true;
            Check.True(assigned, "ContextBody must be set by the context patches");
        });

        // ---------------------------------------------------------------- 器官手术 / 部署可观测性（修订记录 E）
        runner.Add("organ: 手术药不再被注册成 usable=false（Together SERVER DENY）", () =>
        {
            var s = src.Read("Framework/OrganSupportItems.cs");
            Check.Contains(s, "info.usable = true;");
            Check.DoesNotContain(s, "info.usable = !surgery;", "old unusable surgery kits");
        });

        runner.Add("organ: 手术菜单读复制来的器官状态，不再读本地组件的默认值", () =>
        {
            var s = SourceIndex.CodeOnly(src.Read("Framework/SurgeryMenuMinigame.cs"));
            Check.Contains(s, "OrganFunctionState.Read(", "replicated read-only view");
            Check.DoesNotContain(s, "OrganFunctionState.Get(", "Get() creates a local component with default 100/100");
            Check.Contains(s, "stateUnknown", "still falls back to server-side check before first replication");
        });

        runner.Add("organ: minigame 切换有等待窗口与退出日志（防静默退出）", () =>
        {
            var menu = src.Read("Framework/SurgeryMenuMinigame.cs");
            var repair = src.Read("Framework/OrganRepairMinigame.cs");
            Check.Contains(menu, "minigame slot still occupied");
            Check.Contains(repair, "inject aborted:");
            Check.Contains(repair, "cannot resume suture:");
        });

        runner.Add("diagnostics: 启动日志能确认关键补丁类是否随 DLL 部署", () =>
            Check.Contains(src.Read("Core/MedicalDiagnostics.cs"), "context patches:"));

        runner.Add("radial: 拖放异常日志保留完整堆栈", () =>
            Check.Contains(src.Read("Framework/GroundMedicalUsePatch.cs"),
                "TryPerformRadialAction failed: {ex}"));

        // ---------------------------------------------------------------- P0 结构性断言（防设计退化，非 bug 断言）
        runner.Add("p0: 死代码文件已删除（1617 行，0 外部调用）", () =>
        {
            foreach (var dead in new[]
                     {
                         "Framework/MedicalFramework.cs",
                         "Framework/MedicalContentStore.cs",
                         "Framework/MedicalDebugHotkeys.cs",
                         "Framework/MedicalInjectionBridge.cs",
                         "Framework/MedicalCompat.cs",
                         "Framework/HoverDescriptionHelper.cs",
                         "Integration/OrganFunctionSaveProvider.cs"
                     })
                Check.False(src.Exists(dead), $"dead file must be gone: {dead}");
        });

        runner.Add("p0: 活类型 MedicalGrantRequest 从死文件中迁出并保留", () =>
        {
            Check.True(src.Exists("Framework/MedicalGrantRequest.cs"), "live type must survive P0 cleanup");
            Check.Contains(src.Read("Framework/MedicalGrantRequest.cs"), "public sealed class MedicalGrantRequest");
        });

        runner.Add("p0: 空门面 / 空壳调用从全库清除", () =>
        {
            var all = string.Join("\n", src.All.Select(kv => SourceIndex.CodeOnly(kv.Value)));
            foreach (var dead in new[]
                     {
                         "HoverDescriptionHelper", "KrokMpHealthSyncPatch", "CoroutineRunner",
                         "ForceAuthoritativeUse", "TunnelViews", "PushClientState",
                         "BeginPreload", "CaptureItemInfo", "MedicalFrameworkApi", "LegacyDefaults"
                     })
                Check.DoesNotContain(all, dead, $"dead symbol '{dead}'");
        });

        runner.Add("p0: 每帧 authority tick 与死状态清理已移除", () =>
            Check.DoesNotContain(SourceIndex.CodeOnly(src.Read("Plugin.cs")),
                "MedicalAuthorityService.Tick()", "dead per-frame tick"));

        runner.Add("p0: 启动日志带 DLL 指纹，可直接比对两端部署版本", () =>
        {
            var d = src.Read("Core/MedicalDiagnostics.cs");
            Check.Contains(d, "sha256:");
            Check.Contains(d, "Assembly.Location");
        });
    }
}
