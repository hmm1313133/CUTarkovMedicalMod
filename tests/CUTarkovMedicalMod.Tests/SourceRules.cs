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

        runner.Add("status: 效果状态由主机广播，旧的客户端重建状态已删除", () =>
        {
            // v0.6：MedicalEffectStatus（ClientAuthoritative=false，客户端重建控制器）已删除，
            // 状态在 MedicalBodyState 里，由 StateReplicator 从主机广播（见 RewriteRules 的 layer 断言）。
            Check.False(src.Exists("Core/MedicalEffectStatus.cs"), "legacy status removed");
            Check.Contains(src.Read("Runtime/Simulation/MedicalBodyState.cs"), "ClientAuthoritative = true");
        });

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

        runner.Add("cross-body: 伤口拖放把肢体交给原版 ApplyWoundItem（Together 才会写施救者并发包）", () =>
        {
            // 直接调 useLimbAction 会绕过 Together 的 PlayerCamera_ApplyWoundItem_MultiplayerPatch：
            // 主机读不到 last_wounditem_user，手术菜单永远打不开（v0.6 双端日志：23 次 healerLocal=False）。
            var s = SourceIndex.CodeOnly(src.Read("Framework/WoundDropFallback.cs"));
            Check.Contains(s, "__instance.ApplyWoundItem(item)");
            Check.DoesNotContain(s, "item.Stats?.useLimbAction(limb, item)", "direct call bypasses Together's ApplyWoundItem patch");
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
            // v0.6：buff 由 MoodleRegistry.RegisterBody 生成，CUCoreLib 只为本机显示的 Body 调用；
            // 数据来自复制状态，不再有按 Body 分桶的静态表。
            var s = SourceIndex.CodeOnly(src.Read("Runtime/Presentation/EffectPresenter.cs"));
            Check.Contains(s, "MoodleRegistry.RegisterBody<MedicalBodyState>(");
            Check.Contains(s, "if (spec.Hidden) continue;", "items without a v0.5 buff stay hidden");
            var nightmare = SourceIndex.CodeOnly(src.Read("Framework/NightmareSystem.cs"));
            Check.Contains(nightmare, "MoodleRegistry.AddMoodle(", "nightmare buff on the local player only");
        });

        runner.Add("buff: 旧的 buff 静态表、Body 上下文注入与客户端控制器重建已删除", () =>
        {
            foreach (var f in new[]
                     {
                         "Framework/StimBuffIndicator.cs", "Framework/MedicalEffectContextPatch.cs",
                         "Framework/MedicalAuthorityService.cs", "Core/MedicalEffectBridge.cs", "Core/MedicalEffects.cs",
                         "Core/MedicalEffectStatus.cs", "Core/MedicalStateSerializer.cs", "Core/MedicalMoodles.cs",
                         "Core/MedicalBootstrap.cs", "Core/MedicalUseAttribute.cs",
                     })
                Check.False(src.Exists(f), f + " deleted");
            var all = string.Join("\n", src.All.Select(kv => SourceIndex.CodeOnly(kv.Value)));
            foreach (var sym in new[]
                     {
                         "StimBuffIndicator", "ContextBody", "MedicalAuthorityService", "MedicalEffectBridge",
                         "IMedicalEffectController", "[MedicalEffect(", "[MedicalUse(", "[MedicalLiquid(", "MedicalStateSerializer",
                     })
                Check.DoesNotContain(all, sym, $"legacy symbol '{sym}'");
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

        runner.Add("diagnostics: 启动报告列出已迁移效果与 Together 兼容状态", () =>
        {
            // v0.6：上下文补丁已删除，改为确认新框架的效果目录与 Together 解析结果。
            var d = src.Read("Core/MedicalDiagnostics.cs");
            Check.Contains(d, "v0.6 effects:");
            Check.Contains(d, "TogetherCompat.DescribeForReport()");
            Check.DoesNotContain(SourceIndex.CodeOnly(d), "ContextPatch");
        });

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

        // ---------------------------------------------------------------- v0.6 实机反馈（2026-12-06）
        runner.Add("organ: 状态栏条目走 MoodleRegistry 主组，不再自己给 MoodleManager 打补丁", () =>
        {
            // 原版 AddAllMoodles() 中途把 sideMoodles 置 true，此后的 moodle 只有鼠标靠近屏幕底部才显示；
            // 在 UpdateMoodles 的 Postfix 里直接 AddMoodle 会让肝肾状态永远落在侧栏组（实机反馈：必须把鼠标挪到状态栏附近）。
            var s = SourceIndex.CodeOnly(src.Read("Framework/OrganMoodleIndicator.cs"));
            Check.Contains(s, "MoodleRegistry.RegisterBody<MedicalBodyState>(");
            Check.Contains(s, "Important = true", "主组常驻显示");
            Check.DoesNotContain(s, "[HarmonyPatch(typeof(MoodleManager)", "不再自己打 moodle 补丁");
            Check.DoesNotContain(s, ".AddMoodle(", "不在主组阶段之外直接加 moodle");
            Check.Contains(src.Read("Plugin.cs"), "OrganMoodleIndicator.Register()");
        });

        runner.Add("immunity: 修正只在原版重算的那一帧应用一次，且只有 FieldWrites 一个写入者", () =>
        {
            // v0.5 的无门控 Postfix 每帧减一次减幅，两次重算之间重复约 30 次，
            // 免疫力在 0 与正确值之间跳动（实机反馈：一用 AI-2 就复现）。
            var mods = SourceIndex.CodeOnly(src.Read("Runtime/Simulation/ImmunityModifiers.cs"));
            Check.Contains(mods, "PeriodicChecks.HalfSecondTicked(", "必须先判断本帧是否重算");
            Check.Contains(mods, "MedicalExecution.IsAuthority", "immunity 由主机下发，客户端不重复应用");
            Check.Contains(mods, "ImmunityReductionManager.GetTotalReduction(", "药物减幅");
            Check.Contains(mods, "OrganMath.LiverSeverity(", "肝损伤压制");
            Check.Contains(mods, "FieldWrites.ApplyImmunityModifiers(", "原版字段只由 FieldWrites 写");

            var all = string.Join("\n", src.All.Select(kv => SourceIndex.CodeOnly(kv.Value)));
            Check.DoesNotContain(all, "MedicalImmunityReductionPostfix", "旧的每帧减幅补丁已删除");
            Check.DoesNotContain(all, "OrganImmunityPatch", "旧的肝损伤免疫补丁已删除");

            foreach (var kv in src.All)
            {
                if (kv.Key == "Runtime/Simulation/FieldWrites.cs") continue;
                Check.DoesNotMatch(SourceIndex.CodeOnly(kv.Value),
                    @"\.(immunity|curImmunityMult)\s*[-+*/]?=(?!=)", kv.Key + " 不得直接写免疫力");
            }
        });

        runner.Add("periodic: 原版定时器判断集中在一处，字段缺失时降级为不应用", () =>
        {
            var p = SourceIndex.CodeOnly(src.Read("Runtime/Simulation/PeriodicChecks.cs"));
            Check.Contains(p, "halfSecondCheckTime");
            Check.Contains(p, "secondCheckTime");
            Check.Contains(p, "WarnOnce", "字段缺失要告警");
            Check.Contains(SourceIndex.CodeOnly(src.Read("Framework/OrganFunctionState.cs")),
                "PeriodicChecks.SecondTicked(", "凝血补丁复用同一处判断");
        });

        runner.Add("organ: 压力阈值只在 OrganMath 定义一次，HasExternalStress 不再各写字面量", () =>
        {
            // 2026-12-06 实机反馈（衰竭过快）：毒素 0 起算 / 80 拉满、血容量 <60、口渴与饥饿 <20、血氧 <80（35 拉满）。
            // 阈值原先在 OrganMath 与 OrganFunctionState.HasExternalStress 各写一份字面量，改动时容易漏掉一处。
            var math = SourceIndex.CodeOnly(src.Read("Core/Effects/OrganMath.cs"));
            Check.Contains(math, "public const float VenomStressFull = 80f;");
            Check.Contains(math, "public const float LowBloodVolumeThreshold = 60f;");
            Check.Contains(math, "public const float ThirstStressThreshold = 20f;");
            Check.Contains(math, "public const float HungerStressThreshold = 20f;");
            Check.Contains(math, "public const float HypoxiaThreshold = 80f;");
            Check.Contains(math, "public const float HypoxiaFullSpan = 45f;");
            var state = SourceIndex.CodeOnly(src.Read("Framework/OrganFunctionState.cs"));
            Check.Contains(state, "OrganMath.LowBloodVolumeThreshold");
            Check.Contains(state, "OrganMath.ThirstStressThreshold");
            Check.Contains(state, "OrganMath.HungerStressThreshold");
            Check.Contains(state, "OrganMath.HypoxiaThreshold");
        });

        runner.Add("organ: 物品路径只在物品真的被用掉时结算（液体瓶一律交给液体路径）", () =>
        {
            // 实机 2026-12-06：布洛芬瓶喝空后按住攻击键，原版每帧调用 UseItemInHand，
            // 旧逻辑只要液体没被扣掉就按整件物品结算一次，几帧内把肝肾负担顶到 200。
            var p = SourceIndex.CodeOnly(src.Read("Framework/OrganDrugExposurePatch.cs"));
            Check.Contains(p, "if (state.Water != null)", "液体容器物品不得走物品路径结算");
            Check.Contains(p, "OrganBurdenRules.SettlesByItemDrain(id!)", "唯一例外是手动 Drain 的 lrd / makeshiftlrd");
            Check.Contains(p, "Consumed(state)", "必须判断物品是否真的被用掉");
            Check.Contains(p, "ConditionBefore", "用耐久变化判断是否被消耗");
            Check.Contains(p, "MedicalExecution.IsAuthority", "主机/单机要求真的被消耗，客户端才按实例转发");
            Check.Contains(p, "ForwardOnce(", "客户端转发要去重");
        });

        runner.Add("organ: 支持剂与手术药剂有描述文本和专属贴图", () =>
        {
            // 实机反馈 2026-12-06：肝肾支持剂没有介绍文本（描述被写成 "hepatic_support.desc" 字面量），
            // 贴图也不是自己的（注册时退回 bruisekit 预制体的图）。
            var loc = SourceIndex.CodeOnly(src.Read("Core/MedicalLocalization.cs"));
            Check.Contains(loc, "I18n.Has(kv.Key + \".desc\")", "缺失的 desc key 不能覆盖注册时写好的描述");
            Check.Contains(SourceIndex.CodeOnly(src.Read("Framework/I18n.cs")), "public static bool Has(",
                "I18n 要能判断 key 是否存在（Tr 找不到时返回 key 本身）");
            var support = SourceIndex.CodeOnly(src.Read("Framework/OrganSupportItems.cs"));
            Check.Contains(support, "I18n.Tr(id + \".desc\")", "器官物品的描述走自己的 .desc key");
            Check.Contains(support, "MedicalAssets.GetIcon(spec.IconFile)", "器官物品用自己的贴图");
            Check.Contains(SourceIndex.CodeOnly(src.Read("Core/MedicalItemSpec.cs")), "IconFile = id + \".png\"",
                "器官物品的贴图文件按 id 命名");
            foreach (var id in new[] { "hepatic_support", "renal_support", "hepatic_surgery", "renal_surgery" })
            {
                var icon = id + ".png";
                var asset = System.IO.Path.Combine(RepoLayout.FindRoot(), "CUTarkovMedicalMod", "Framework", "Assets", icon);
                Check.True(System.IO.File.Exists(asset), "missing icon file " + icon);
                foreach (var lang in new[] { "zh_CN.json", "EN.json" })
                {
                    var path = System.IO.Path.Combine(RepoLayout.FindRoot(), "CUTarkovMedicalMod", "Lang", lang);
                    Check.Contains(System.IO.File.ReadAllText(path), "\"" + id + ".desc\"", lang + " missing " + id + ".desc");
                }
            }
        });

        runner.Add("organ: 容器内液体的负担介绍接在原版悬停描述上", () =>
        {
            // 实机反馈 2026-12-06：所有容器中的液体都看不到肝肾负担介绍。
            // 原版 tooltip 由 PlayerCamera.ItemHoverDescription 拼装，液体那一行只取 Locale 描述，不经过 ItemInfo.description。
            var p = SourceIndex.CodeOnly(src.Read("Framework/OrganBurdenDescriptionPatch.cs"));
            Check.Contains(p, "nameof(PlayerCamera.ItemHoverDescription)");
            Check.Contains(p, "OrganBurdenRules.DescribeLiquids(");
            Check.Contains(p, "__result.Item2 += block;", "液体负担段追加在原版悬停描述末尾（下侧）");
            Check.DoesNotContain(p, "item.Stats?.description", "不再插到物品描述后面");
            Check.Contains(SourceIndex.CodeOnly(src.Read("Framework/OrganBurdenRules.cs")),
                "I18n.Tr(\"organ.load.title\")", "液体段复用物品段的标题，外观一致");
            var rules = SourceIndex.CodeOnly(src.Read("Framework/OrganBurdenRules.cs"));
            Check.Contains(rules, "internal static string DescribeLiquids(");
            Check.Contains(rules, "rec.recognizable", "未识别的物品不能泄露负担信息");
            Check.Contains(rules, "SameRule(", "与物品规则数值等价的液体不重复写负担表（血袋 bloodbag / 血液 blood）");
            Check.Contains(rules, "seen.Add(key)", "同一容器里重复的液体只写一次");
            foreach (var lang in new[] { "zh_CN.json", "EN.json" })
            {
                var path = System.IO.Path.Combine(RepoLayout.FindRoot(), "CUTarkovMedicalMod", "Lang", lang);
                Check.Contains(System.IO.File.ReadAllText(path), "\"organ.load.liquid\"",
                    lang + " missing organ.load.liquid");
            }
        });

        runner.Add("organ: 健康面板的肝肾详细介绍列出当前影响因素，且与结算共用同一份公式", () =>
        {
            // 2026-12-06：tooltip 里要能看到血氧低、饥饿等正在影响肝肾的因素；
            // 阈值与速率必须来自 OrganMath.StressorAt，面板不得自己再写一份。
            var panel = SourceIndex.CodeOnly(src.Read("Framework/OrganMedicalPanel.cs"));
            Check.Contains(panel, "OrganMath.StressorAt(", "面板必须复用结算用的因素分解");
            Check.Contains(panel, "OrganFunctionState.VitalsOf(", "面板读与结算同一份身体数值快照");
            var math = SourceIndex.CodeOnly(src.Read("Core/Effects/OrganMath.cs"));
            Check.Contains(math, "public static OrganStressor StressorAt(");
            Check.Contains(math, "StressorAt(v, i)", "ExternalStress / SevereErosion 从分解汇总");
            foreach (var lang in new[] { "zh_CN.json", "EN.json" })
            {
                var path = System.IO.Path.Combine(RepoLayout.FindRoot(), "CUTarkovMedicalMod", "Lang", lang);
                var text = System.IO.File.ReadAllText(path);
                foreach (var key in new[] { "organ.stress.title", "organ.stress.none", "organ.stress.line.below",
                                            "organ.stress.line.plain", "organ.stress.load", "organ.stress.erosion",
                                            "organ.stress.sep", "organ.stress.venom", "organ.stress.septic",
                                            "organ.stress.blood", "organ.stress.thirst", "organ.stress.hunger",
                                            "organ.stress.oxygen" })
                    Check.Contains(text, "\"" + key + "\"", lang + " missing " + key);
            }
        });

        runner.Add("etg: 血容量按游戏显示的升数换算（bloodToLiters × bloodScale）", () =>
        {
            // 2026-12-06：角色 bloodScale 不同，固定内部增量换算出的升数不等量，改为按升给药。
            var fw = SourceIndex.CodeOnly(src.Read("Runtime/Simulation/FieldWrites.cs"));
            Check.Contains(fw, "bloodToLiters(1f)", "升 ↔ 内部刻度换算走原版方法");
            Check.Contains(fw, "body.bloodScale", "换算要考虑角色血容量倍率");
            Check.Contains(SourceIndex.CodeOnly(src.Read("Runtime/Simulation/EffectRunner.cs")),
                "case OpKind.BloodVolumeLiters:", "按升给血容量的算子必须被维持");
            Check.Contains(SourceIndex.CodeOnly(src.Read("Core/Effects/EffectSpec.cs")),
                "BloodVolumeLiters", "算子定义在纯数据层");
            Check.Contains(SourceIndex.CodeOnly(src.Read("Core/Effects/OrganMath.cs")),
                "ClearanceFactor(integrity, failureThreshold)", "负担消退与完整度挂钩");
        });

        runner.Add("xtg12: 毒素按固定速率清除，不用快照缩放（那等于变相锁 0）", () =>
        {
            // 实机反馈 2026-12-06：毒素渐进清除且不锁 0，每秒 0.1 游戏单位（ppm）。
            // FieldScaleFromSnapshot 会把窗口内新增的毒素每帧覆盖回「快照 × 进度」，等于变相锁 0。
            var s = SourceIndex.CodeOnly(src.Read("Core/Effects/StimEffects2.cs"));
            Check.Contains(s, "OpSpec.FieldTick(BodyField.VenomTotal, -VenomClearPerSecond", "固定速率扣减");
            Check.DoesNotContain(s, "FieldScaleFromSnapshot(BodyField.VenomTotal", "不能用快照缩放");
            Check.Contains(s, "VenomUnitsPerPpm = 10f", "1 ppm = 10 代码单位（WoundView 显示换算）");
        });

        runner.Add("organ: 0 负担的物品也要显示负担行（数值本身不变）", () =>
        {
            // 实机反馈 2026-12-06：肥皂这类「负担为 0」的物品完全不显示负担段，
            // 玩家分不清是「表里没写」还是「值就是 0」。显示层不再跳过 0，结算层照旧不加负担。
            var rules = SourceIndex.CodeOnly(src.Read("Framework/OrganBurdenRules.cs"));
            Check.DoesNotContain(rules,
                "if (Mathf.Approximately(liver, 0f) && Mathf.Approximately(kidney, 0f)) return;",
                "0 也必须写出来");
            Check.Contains(rules, "if (liver == 0f && kidney == 0f) return;", "结算仍然不加负担");
            Check.Contains(rules, "static string Signed(", "0 要显示成 0");
            Check.Contains(rules, "I18n.TrFmt(key, Signed(liver), Signed(kidney))", "途径行照写");
        });

        runner.Add("organ: 手术滥用有上限（75/60/40、负担只减 80、术后虚弱、掉落）", () =>
        {
            // 2026-12-06 实机反馈：玩家可以无脑手术包把器官刷回健康。
            // 方案：修复上限疲劳（75 / 60 / 40，第 4 次拒绝）、负担只减 80、
            // 每次手术后耐力上限 −20% / 10 分钟（状态栏提示）、支持药与手术药都进掉落表。
            var math = SourceIndex.CodeOnly(src.Read("Core/Effects/OrganMath.cs"));
            Check.Contains(math, "public static readonly float[] RepairIntegrityCaps = { 75f, 60f, 40f };");
            Check.Contains(math, "public const int MaxOrganRepairs = 3;");
            Check.Contains(math, "public const float RepairLoadRelief = 80f;");
            Check.Contains(math, "public const float PostRepairStaminaPenalty = 0.2f;");
            Check.Contains(math, "public const float PostRepairPenaltySeconds = 600f;");
            Check.Contains(math, "public static RepairResult CheckRepair(");
            Check.Contains(math, "public static float IntegrityCap(");
            Check.Contains(math, "public static float StaminaCapWithPenalty(");

            // 三处拦截：手术菜单、小游戏开场、主机同步；药不能被白白消耗。
            var menu = SourceIndex.CodeOnly(src.Read("Framework/SurgeryMenuMinigame.cs"));
            Check.Contains(menu, "RepairResult.Exhausted", "手术菜单要拦下修复次数用尽的器官");
            Check.Contains(menu, "surgery.menu.repair_limit");
            var mini = SourceIndex.CodeOnly(src.Read("Framework/OrganRepairMinigame.cs"));
            Check.Contains(mini, "RepairLimitReached(", "小游戏开场再拦一次，手术包不被消耗");
            var sync = SourceIndex.CodeOnly(src.Read("Framework/OrganRepairSync.cs"));
            Check.Contains(sync, "RepairResult.Exhausted", "主机要拒绝第 4 次修复");

            // 耐力上限惩罚：原版字段只经 FieldWrites 写，状态栏要有提示。
            var fw = SourceIndex.CodeOnly(src.Read("Runtime/Simulation/FieldWrites.cs"));
            Check.Contains(fw, "public static void ClampStamina(", "耐力裁剪走 FieldWrites");
            var state = SourceIndex.CodeOnly(src.Read("Framework/OrganFunctionState.cs"));
            Check.Contains(state, "FieldWrites.ClampStamina(", "裁剪只经 FieldWrites");
            Check.Contains(state, "OrganMath.StaminaCapWithPenalty(");
            var moodle = SourceIndex.CodeOnly(src.Read("Framework/OrganMoodleIndicator.cs"));
            Check.Contains(moodle, "BuildWeakness(", "状态栏要有术后虚弱条目");
            Check.Contains(moodle, "organ.moodle.weakness");

            // 掉落：手术药进表，支持药提权，尸体掉落也用同一份权重表。
            var spec = SourceIndex.CodeOnly(src.Read("Core/MedicalItemSpec.cs"));
            Check.Contains(spec, "[\"hepatic_surgery\"] = (\"medicine\", 4)");
            Check.Contains(spec, "[\"renal_surgery\"] = (\"medicine\", 4)");
            Check.Contains(spec, "[\"hepatic_support\"] = (\"medicine\", 10)");
            var loot = SourceIndex.CodeOnly(src.Read("Framework/WorldContainerLootSpawner.cs"));
            Check.Contains(loot, ".Where(s => s.LootGroup == \"medicine\")", "尸体掉落也要用同一份权重表");

            foreach (var lang in new[] { "zh_CN.json", "EN.json" })
            {
                var path = System.IO.Path.Combine(RepoLayout.FindRoot(), "CUTarkovMedicalMod", "Lang", lang);
                var text = System.IO.File.ReadAllText(path);
                foreach (var key in new[] { "organ.moodle.weakness", "organ.moodle.weakness.desc", "surgery.menu.repair_limit" })
                    Check.Contains(text, "\"" + key + "\"", lang + " missing " + key);
            }
        });

        runner.Add("organ: 同名液体与固体物品用不同规则（cereal 液体每 100ml，固体每次 0/0）", () =>
        {
            // 2026-12-06 核查：cereal 既是固体食物 id，也是 bowlofcereal 里的液体 id。
            // 旧实现只有一条无单位规则：固体被按 2/1 结算（设计表是 0/0），
            // 液体只是靠「每口恰好 100ml」巧合等于「每 100ml 2/1」。
            var rules = SourceIndex.CodeOnly(src.Read("Framework/OrganBurdenRules.cs"));
            Check.Contains(rules, "[\"cereal\"] = \"cereal_liquid\"", "液体覆盖表要把 cereal 映射到独立规则键");
            Check.Contains(rules, "S|cereal|0|0", "固体 cereal 每次 0/0");
            Check.Contains(rules, "S|cereal_liquid|2|1|100", "液体 cereal 每 100ml 2/1");
            Check.Contains(rules, "S|cereal_liquid|2.6|1.3", "Dune 覆盖表跟着液体键");
            Check.Contains(rules, "internal static bool TryResolveLiquid(", "液体解析入口");
            Check.Contains(rules, "internal static void ApplyLiquid(", "液体结算入口");
            Check.Contains(rules, "TryResolveLiquid(stack.liquidId", "容器内液体介绍也要走覆盖表");
            var patch = SourceIndex.CodeOnly(src.Read("Framework/OrganDrugExposurePatch.cs"));
            Check.Contains(patch, "OrganBurdenRules.ApplyLiquid(body, state.Ids[i]", "液体路径改走液体入口");
        });

        runner.Add("organ: chocolatemilk 肾值与设计表一致（40/17）", () =>
        {
            // 2026-12-06 核查：代码里写成 40/7，设计表是 40/17（转写少 10）。
            var rules = SourceIndex.CodeOnly(src.Read("Framework/OrganBurdenRules.cs"));
            Check.Contains(rules, "S|chocolatemilk|40|17|100");
            Check.DoesNotContain(rules, "S|chocolatemilk|40|7|100", "旧值不能残留");
        });

        runner.Add("organ: 5 种此前漏收的固体食物已进规则表与设计表", () =>
        {
            // 2026-12-06 核查：spicevineleaf / bulbskin / heatfernsponge / redfoliage / funguschunk
            // 在原版 Item.cs 里可食用，但设计表与规则表都没有它们（吃了不加负担，也没有负担段）。
            var rules = SourceIndex.CodeOnly(src.Read("Framework/OrganBurdenRules.cs"));
            foreach (var row in new[] { "S|spicevineleaf|2|1", "S|bulbskin|3|1", "S|heatfernsponge|3|2",
                                        "S|redfoliage|21|10", "S|funguschunk|15|10" })
                Check.Contains(rules, row);
            var md = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoLayout.FindRoot(), "器官负担物品表.md"));
            foreach (var id in new[] { "spicevineleaf", "bulbskin", "heatfernsponge", "redfoliage", "funguschunk" })
                Check.Contains(md, "| " + id + " |", "设计表也要补上 " + id);
        });

        runner.Add("organ: lrd / makeshiftlrd 手动 Drain 的液体由物品路径按实际扣量结算", () =>
        {
            // 2026-12-06 核查：它们的 useLimbAction 直接 Drain(lrdserum 25ml)，不调用 Inject / ApplyToLimb，
            // 而物品路径又因为带 WaterContainerItem 被跳过 → 设计表的 10/17 从不结算。
            var rules = SourceIndex.CodeOnly(src.Read("Framework/OrganBurdenRules.cs"));
            Check.Contains(rules, "internal static bool SettlesByItemDrain(", "要有手动 Drain 物品白名单");
            Check.Contains(rules, "\"lrd\",", "lrd 在白名单里");
            Check.Contains(rules, "\"makeshiftlrd\",", "makeshiftlrd 在白名单里");
            var patch = SourceIndex.CodeOnly(src.Read("Framework/OrganDrugExposurePatch.cs"));
            Check.Contains(patch, "OrganBurdenRules.SettlesByItemDrain(id!)", "物品路径要认这个白名单");
            Check.Contains(patch, "ApplyDrainedLiquids(", "按使用前后的液体差额结算");
            Check.Contains(patch, "LiquidsBefore", "使用前要记液体快照");
        });

        runner.Add("organ: 2026-12-06 量级复核后的数值（输液减负、ketchup、sugar、果汁、奶）", () =>
        {
            // 逐项与用户确认后的结果：输液减负下调到一袋约 -30、ketchup 肾减半、
            // sugar 肾按标定注释改 0.1（并移除 Dune 覆盖）、果汁族统一 0/0、奶类下调；
            // bunchunk 20/20 明确保留不动。
            var rules = SourceIndex.CodeOnly(src.Read("Framework/OrganBurdenRules.cs"));
            foreach (var row in new[]
                     {
                         "D|saline|0|-4|0|-1|100", "D|ringersolution|0|-5|0|-1|100",
                         "D|blood|0|-3|4|5|100", "D|bloodbag|0|-3|4|5|100", "D|bloodbaghuman|0|-3|4|5|100",
                         "S|ketchup|1|8|100", "S|sugar|1.2|0.1",
                         "S|orangejuice|0|0|100", "S|lemonade|0|0|100",
                         "S|milk|2|1|100", "S|powderedmilk|1.5|1|100",
                         "S|bunchunk|20|20",
                     })
                Check.Contains(rules, row);
            Check.DoesNotContain(rules, "S|sugar|1.6|6.6", "Dune sugar 覆盖已移除");
            Check.DoesNotContain(rules, "S|orangejuice|-1|-1", "果汁族统一 0/0");
            Check.DoesNotContain(rules, "S|lemonade|-1|0", "果汁族统一 0/0");
            var md = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoLayout.FindRoot(), "器官负担物品表.md"));
            Check.Contains(md, "| 0 | -4 | 0 | -1 | 每100ml |", "设计表 saline");
            Check.Contains(md, "| 1 | 8 | 每 100ml |", "设计表 ketchup");
            Check.Contains(md, "| 1.2 | 0.1 | 每次 |", "设计表 sugar");
        });

        runner.Add("surgery: 手术包耐久开场预检、按阶段只扣一次、不会中途归零", () =>
        {
            // 2026-12-06 核查出的 8 条问题里，用户确认要修的部分：
            // 1) 注射阶段被扣两次（SettleInjection 的 inject-tool + 缝合开场的 OrganInject）；
            // 2) 耐久不足不拦截，中途归零会被原版销毁手术包、小游戏静默中断；
            // 3) 手术药 condition < 1 必然失败（原版注射小游戏把 condition 当进度）；
            // 4) 注射阶段提前退出只写日志，玩家看不到提示；
            // 5) 脱臼 / 破片先扣耐久再启动，小游戏开不起来时耐久白扣；
            // 7) ConsumeMedicine / ApplyRepair / ConsumeDurability 三处死代码。
            var cost = SourceIndex.CodeOnly(src.Read("Framework/SurgeryCost.cs"));
            Check.Contains(cost, "internal const float KitFloor = 0.02f;", "手术包耐久下限");
            Check.Contains(cost, "internal static bool CanAfford(", "开场预检入口");
            Check.Contains(cost, "internal static float RequiredOrgan(");
            Check.Contains(cost, "internal static bool CanStartBleed(", "止血按针收费：能付一针就能开刀");
            Check.Contains(cost, "internal static float RequiredFracture(");
            Check.Contains(cost, "keepFloor: true", "手术包扣减要留下限");

            var sync = SourceIndex.CodeOnly(src.Read("Framework/SurgerySideEffectSync.cs"));
            Check.Contains(sync, "bool keepFloor = false", "客机提交耐久时要带上是否留下限");
            Check.Contains(sync, "[\"keepFloor\"] = keepFloor");

            var mini = SourceIndex.CodeOnly(src.Read("Framework/OrganRepairMinigame.cs"));
            Check.DoesNotContain(mini, "inject-tool", "注射阶段不能重复扣手术包耐久");
            Check.Contains(mini, "SurgeryCost.Consume(_item, SurgeryCost.OrganInject(_isCms), \"inject\")", "只留按阶段的一次");
            Check.Contains(mini, "CanStartMode()", "小游戏开场也要预检");
            Check.Contains(mini, "amount * doseStart", "药品按初始 condition 归一化");
            Check.Contains(mini, "organRepair.aborted", "提前退出要给玩家提示");
            Check.Contains(mini, "organRepair.suture_skipped", "器官已修好但没能缝合要提示");
            Check.DoesNotContain(mini, "private void ConsumeMedicine(", "死代码删除");
            Check.DoesNotContain(mini, "private void ApplyRepair(", "死代码删除");

            var menu = SourceIndex.CodeOnly(src.Read("Framework/SurgeryMenuMinigame.cs"));
            Check.Contains(menu, "SurgeryCost.CanAfford(_item, SurgeryCost.RequiredOrgan(_isCms))");
            Check.Contains(menu, "SurgeryCost.CanStartBleed(_item, _isCms)", "止血不要求开场付清整台");
            Check.Contains(menu, "SurgeryCost.CanAfford(_item, SurgeryCost.RequiredFracture())");
            Check.Contains(menu, "kit durability not charged", "小游戏没开起来就不扣耐久");
            Check.DoesNotContain(menu, "private void ConsumeDurability(", "死代码删除");

            foreach (var lang in new[] { "zh_CN.json", "EN.json" })
            {
                var path = System.IO.Path.Combine(RepoLayout.FindRoot(), "CUTarkovMedicalMod", "Lang", lang);
                var text = System.IO.File.ReadAllText(path);
                foreach (var key in new[] { "surgery.menu.kit_worn", "organRepair.aborted", "organRepair.suture_skipped" })
                    Check.Contains(text, "\"" + key + "\"", lang + " missing " + key);
            }
        });

        runner.Add("surgery: 止血按失血速率排针眼、按针扣耐久，缝不完的出血保留", () =>
        {
            // 2026-12-06 用户口径：每针减 0.05 升/分钟（伤口界面显示的失血速率），
            // CMS 每针 8% / Surv12 每针 4%；手术包付不起下一针就停；剩余出血保留、只消毒。
            var plan = SourceIndex.CodeOnly(src.Read("Framework/BleedSuturePlan.cs"));
            Check.Contains(plan, "internal const float LitersPerBloodUnit = 0.025f;", "原版 bloodToLiters 口径");
            Check.Contains(plan, "internal const float LitersPerMinutePerStitch = 0.05f;");
            Check.Contains(plan, "internal const int MinStitches = 3;");
            Check.Contains(plan, "internal const int StitchesPerWound = 6;", "每处伤口最多 6 针，不把一处挤满");
            Check.Contains(plan, "internal const int MaxWounds = 3;", "最多 3 处伤口");
            Check.Contains(plan, "internal const int MaxTotalStitches = StitchesPerWound * MaxWounds;", "总针数上限 18");
            Check.Contains(plan, "internal int StitchesInWound(int index)", "总针数拆到各处伤口");
            Check.Contains(plan, "internal static BleedSuturePlan For(");

            var cost = SourceIndex.CodeOnly(src.Read("Framework/SurgeryCost.cs"));
            Check.Contains(cost, "internal const float CmsBleedStitch = 0.08f;");
            Check.Contains(cost, "internal const float SurvBleedStitch = 0.04f;");
            Check.Contains(cost, "internal const float SurvFractureStaple = 0.10f;", "Surv 骨钉每钉 10%");
            Check.DoesNotContain(cost, "BleedSuture(", "止血不再按整台一次性扣");

            var mini = SourceIndex.CodeOnly(src.Read("Framework/OrganRepairMinigame.cs"));
            Check.Contains(mini, "BleedSuturePlan.For(", "针数按失血速率规划");
            Check.Contains(mini, "ChargeKit(SurgeryCost.BleedStitch(_isCms), \"bleed-stitch\")", "每针单独扣耐久");
            Check.Contains(mini, "AbortSutureOutOfKit()", "付不起下一针就停");
            Check.Contains(mini, "Mathf.Clamp(dx * 0.5f, SutureHitRadiusMin, SutureHitRadiusMax)", "密排时收窄判定半径");
            Check.Contains(mini, "BuildBleedWounds(", "止血按规划摆出多处伤口");
            Check.Contains(mini, "BeginWound(_woundIndex + 1)", "缝完一处切到下一处");
            Check.Contains(mini, "CreateIncisionAt(", "主切口与多处伤口共用构建器");
            Check.Contains(mini, "ShowClosedIncision(", "多处伤口一开始就摆成待缝合的样子");
            Check.Contains(mini, "LimbSurgery.OpCloseWound", "收尾只消毒、不清空出血");
            Check.DoesNotContain(mini, "AddStitch(", "死代码删除");

            var limbSurgery = SourceIndex.CodeOnly(src.Read("Framework/LimbSurgery.cs"));
            Check.Contains(limbSurgery, "internal const string OpCloseWound");
            Check.Contains(limbSurgery, "internal static bool CloseWound(");
            Check.Contains(limbSurgery, "SurgerySideEffectSync.Disinfect(", "消毒走同步通道，不新增原版字段直写");

            var spec = SourceIndex.CodeOnly(src.Read("Core/MedicalItemSpec.cs"));
            Check.Contains(spec, "Weight = surgery ? 0.2f : 0.35f", "手术药剂 0.2u / 支持剂 0.35u");

            foreach (var lang in new[] { "zh_CN.json", "EN.json" })
            {
                var path = System.IO.Path.Combine(RepoLayout.FindRoot(), "CUTarkovMedicalMod", "Lang", lang);
                var text = System.IO.File.ReadAllText(path);
                foreach (var key in new[] { "organRepair.bleed.partial", "organRepair.bleed.kit_spent" })
                    Check.Contains(text, "\"" + key + "\"", lang + " missing " + key);
            }
        });

        runner.Add("surgery: 脱臼不能触发骨折内固定（只认 broken）", () =>
        {
            // 原版 Limb.dislocated 与 Limb.broken 是两个独立字段，FixFracture 只解除 broken；
            // 旧写法 broken || dislocated 让纯脱臼也能开骨折内固定：白扣整台耐久，脱臼却没解决。
            var limbSurgery = SourceIndex.CodeOnly(src.Read("Framework/LimbSurgery.cs"));
            Check.Contains(limbSurgery, "internal static bool CanFracture(Limb limb) => limb != null && limb.broken;",
                "骨折内固定只认 broken");
            Check.DoesNotContain(limbSurgery, "limb.broken || limb.dislocated", "脱臼不再算骨折治疗");
            Check.Contains(limbSurgery, "internal static bool FixFracture(Limb limb)", "结算仍然只处理骨折");

            var mini = SourceIndex.CodeOnly(src.Read("Framework/OrganRepairMinigame.cs"));
            Check.Contains(mini, "_mode == RepairMode.Fracture && !LimbSurgery.CanFracture(_limb)",
                "小游戏启动时再挡一道，防止绕过菜单白扣耐久");

            var menu = SourceIndex.CodeOnly(src.Read("Framework/SurgeryMenuMinigame.cs"));
            Check.Contains(menu, "if (!LimbSurgery.CanFracture(_limb))", "菜单入口仍走同一个判定");
            Check.Contains(menu, "if (!_limb.dislocated)", "脱臼有自己的复位入口");
        });

        runner.Add("surgery: 原版 heal 指令也恢复肝肾状态", () =>
        {
            // 原版 Body.Heal()（控制台 heal 指令）只恢复肢体与原版身体数值，
            // 肝肾状态在 MedicalBodyState.Organs 里，原版完全不知道 → 必须补一个补丁。
            var math = SourceIndex.CodeOnly(src.Read("Core/Effects/OrganMath.cs"));
            Check.Contains(math, "public static void Heal(OrganData o)", "完全治疗的纯函数");
            Check.Contains(math, "o.LiverRepairs = 0", "heal 是调试指令：修复次数一并清零");
            Check.Contains(math, "o.KidneyRepairs = 0", "heal 是调试指令：修复次数一并清零");

            var patch = SourceIndex.CodeOnly(src.Read("Runtime/Simulation/OrganHealPatch.cs"));
            Check.Contains(patch, "[HarmonyPatch(typeof(Body), \"Heal\")]", "补丁挂在原版 Body.Heal");
            Check.Contains(patch, "OrganFunctionState.HealState(__instance)", "补丁调用器官状态恢复");
        });
    }
}
