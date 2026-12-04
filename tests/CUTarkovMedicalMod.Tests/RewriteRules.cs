using System;
using System.Linq;
using System.Text.RegularExpressions;
using CUTarkovMedicalMod.Core.Effects;

namespace CUTarkovMedicalMod.Tests;

/// <summary>
/// v0.6 重写的结构性断言（见 docs/REWRITE_PLAN_V0.6.md 第四节 R0）。
/// 它们约束分层边界，防止新框架退回「模拟里直接画界面、到处反射 Together」的旧结构。
/// </summary>
internal static class RewriteRules
{
    public static void Register(TestRunner runner, SourceIndex src)
    {
        runner.Add("layer: 模拟层不调用任何界面、音效、屏幕效果", () =>
        {
            foreach (var kv in Under(src, "Runtime/Simulation/"))
            {
                var code = SourceIndex.CodeOnly(kv.Value);
                foreach (var banned in new[]
                         {
                             "StimBuffIndicator", "MoodleRegistry", "MedicalMoodles", "TunnelVisionOverlay",
                             "SetTunnelVision", "ClearTunnelVision", "DoAlert", "InjectorSound",
                             "PlayUISound", "AudioSource", "PlayerCamera.main",
                         })
                    Check.DoesNotContain(code, banned, kv.Key);
            }
        });

        runner.Add("layer: 只有 Runtime/Compat 可以引用 Together 的类型名或私有成员", () =>
        {
            foreach (var kv in src.All)
            {
                if (kv.Key.StartsWith("Runtime/Compat/", StringComparison.Ordinal)) continue;
                if (!kv.Key.StartsWith("Runtime/", StringComparison.Ordinal) &&
                    !kv.Key.StartsWith("Core/Effects/", StringComparison.Ordinal)) continue;
                var code = SourceIndex.CodeOnly(kv.Value);
                Check.DoesNotMatch(code, @"""Together\.", kv.Key);
                Check.DoesNotContain(code, "ResolveKrokMpType", kv.Key);
                Check.DoesNotContain(code, "FindKrokMpMember", kv.Key);
                Check.DoesNotContain(code, "last_wounditem_user", kv.Key);
                Check.DoesNotContain(code, "BodyToPlayerDict", kv.Key);
            }
        });

        runner.Add("layer: 效果定义层是纯数据，不引用引擎、不加载资源、不打补丁", () =>
        {
            foreach (var kv in Under(src, "Core/Effects/"))
            {
                var code = SourceIndex.CodeOnly(kv.Value);
                foreach (var banned in new[]
                         {
                             "using UnityEngine", "using HarmonyLib", "using CUCoreLib", "[HarmonyPatch",
                             "File.ReadAllBytes", "Sprite.Create", "Texture2D", "MonoBehaviour",
                         })
                    Check.DoesNotContain(code, banned, kv.Key);
            }
        });

        runner.Add("layer: 原版 Body 字段只在 FieldWrites 里写入，且每个字段都已分类", () =>
        {
            var assign = new Regex(@"\b(?:body|_body|__instance)\.(\w+)\s*(?:[-+*/]?=)(?!=)");
            foreach (var kv in src.All)
            {
                if (!kv.Key.StartsWith("Runtime/", StringComparison.Ordinal)) continue;
                var code = SourceIndex.CodeOnly(kv.Value);
                foreach (Match m in assign.Matches(code))
                {
                    Check.Equal("Runtime/Simulation/FieldWrites.cs", kv.Key, $"Body.{m.Groups[1].Value} written outside FieldWrites");
                    Check.True(FieldSync.IsClassified(m.Groups[1].Value), $"Body.{m.Groups[1].Value} not in FieldSync");
                }
            }
        });

        runner.Add("layer: Framework/ 里直接写原版字段的位置被冻结，只能减少不能增加（R5b 待拆分）", () =>
        {
            // R5a（2026-12-01）已把 Dune 缩放、噩梦的写入移进 FieldWrites，删除无调用方的颤抖辅助方法。
            // 剩下的都在手术链路里（R5b，等手术修复的实机日志后再拆）。数字只能调低。
            var allowed = new System.Collections.Generic.Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["Framework/OrganRepairMinigame.cs"] = 32,
                ["Framework/OrganFunctionState.cs"] = 11,
                ["Framework/OrganRepairSync.cs"] = 6,
                ["Framework/LimbSurgery.cs"] = 6,
                ["Framework/ProsthesisInstallMinigame.cs"] = 4,
            };
            var assign = new Regex(@"\b(?:body|_body|__instance|limb|_limb)\.(\w+)\s*(?:[-+*/]?=)(?!=)");
            // __instance 只在补丁目标是 Body / Limb 时才算原版身体字段；PlayerCamera、Wearable 等是界面状态。
            var uiPatch = new Regex(@"\((?:PlayerCamera|WoundView|Wearable|Container|Talker|MoodleManager)\s+__instance");
            foreach (var kv in src.All)
            {
                if (!kv.Key.StartsWith("Framework/", StringComparison.Ordinal)) continue;
                var code = SourceIndex.CodeOnly(kv.Value);
                int n = 0;
                foreach (Match m in assign.Matches(code))
                    if (!m.Value.StartsWith("__instance", StringComparison.Ordinal) || !uiPatch.IsMatch(code)) n++;
                allowed.TryGetValue(kv.Key, out var max);
                Check.True(n <= max, $"{kv.Key}: {n} direct field writes (allowed {max}); route new writes through FieldWrites");
            }
        });

        runner.Add("r5a: Dune 缩放与噩梦的原版字段写入走 FieldWrites，数值与顺序不变", () =>
        {
            var dune = SourceIndex.CodeOnly(src.Read("Framework/DuneDrugEffectPatch.cs"));
            Check.Contains(dune, "FieldWrites.ApplyDuneScaling(body, state, Fix)");
            Check.Contains(dune, "PositiveScale = 0.8f");
            Check.Contains(dune, "NegativeScale = 1.1f");
            var fw = SourceIndex.CodeOnly(src.Read("Runtime/Simulation/FieldWrites.cs"));
            var scaling = Method(fw, "public static void ApplyDuneScaling(");
            foreach (var f in new[] { "energy", "stamina", "happiness", "immunity", "hunger", "thirst", "bloodVolume",
                                      "adrenaline", "sicknessAmount", "radiationSickness", "internalBleeding" })
                Check.Contains(scaling, "body." + f + " = fix(", "Dune field " + f);
            foreach (var f in new[] { "muscleHealth", "skinHealth", "bleedAmount", "pain" })
                Check.Contains(scaling, "limb." + f + " = fix(", "Dune limb field " + f);
            var night = SourceIndex.CodeOnly(src.Read("Framework/NightmareSystem.cs"));
            var trigger = Method(night, "internal static void TriggerNightmare(");
            Check.True(trigger.IndexOf("AddHappiness(_body, -HappinessDebuff)", StringComparison.Ordinal) <
                       trigger.IndexOf("_body.WakeUp()", StringComparison.Ordinal),
                "happiness is reduced before WakeUp, whose postfix reads totalHappiness");
            Check.Contains(trigger, "NightmareWake(_body, 60f, PanicDuration)");
            Check.DoesNotContain(SourceIndex.CodeOnly(src.Read("Framework/SkillEffectHelper.cs")), "miscShakeIntensity",
                "tremor is written only by FieldWrites (presentation layer)");
        });

        runner.Add("layer: 新框架状态参与存档且不被 CUCoreLib 自身同步覆盖", () =>
        {
            var s = src.Read("Runtime/Simulation/MedicalBodyState.cs");
            Check.Contains(s, "SaveEnabled = true");
            Check.Contains(s, "ClientAuthoritative = true", "replication is done by StateReplicator, not the CUCoreLib pull");
            Check.DoesNotContain(SourceIndex.CodeOnly(s), "Time.time", "timers must be elapsed seconds");
        });

        runner.Add("layer: 主机修改 HealthSync 字段后立即下发", () =>
        {
            var s = SourceIndex.CodeOnly(src.Read("Runtime/Simulation/EffectRunner.cs"));
            Check.Contains(s, "TogetherCompat.PushHealth(");
            Check.Contains(s, "MedicalExecution.IsAuthority", "runner only simulates on authority");
        });

        runner.Add("layer: 物品使用入口先判定角色，旁观重放直接返回", () =>
        {
            var s = SourceIndex.CodeOnly(src.Read("Runtime/Invocation/EffectItemUse.cs"));
            Check.Contains(s, "MedicalInvocation.Resolve()");
            Check.Contains(s, "InvocationRole.Replay");
            Check.Contains(s, "AppliesSimulation(role)");
        });

        runner.Add("migration: 已迁移物品不再残留旧的控制器、使用入口或物品系统", () =>
        {
            var all = string.Join("\n", src.All.Select(kv => SourceIndex.CodeOnly(kv.Value)));
            foreach (var spec in EffectCatalog.All)
            {
                Check.DoesNotMatch(all, $@"\[MedicalUse\(""{Regex.Escape(spec.ItemId)}""", $"old [MedicalUse] for '{spec.ItemId}'");
                Check.DoesNotMatch(all, $@"\[MedicalEffect\(""{Regex.Escape(spec.Id)}""\)\]", $"old [MedicalEffect] for '{spec.Id}'");
            }
            Check.False(src.Exists("Framework/SJ6ItemSystem.cs"), "SJ6ItemSystem.cs deleted");
            Check.DoesNotContain(all, "SJ6ItemSystem", "no references to the deleted system");
            Check.DoesNotContain(all, "SJ6EffectController", "no references to the deleted controller");
        });

        runner.Add("migration: 物品表里已迁移物品不再声明旧控制器", () =>
        {
            var s = SourceIndex.CodeOnly(src.Read("Core/MedicalItemSpec.cs"));
            foreach (var spec in EffectCatalog.All)
                Check.DoesNotMatch(s, $@"Stim\(""{Regex.Escape(spec.ItemId)}"",[^\n]*effect:", $"'{spec.ItemId}' still declares a legacy effect");
        });

        runner.Add("migration: 注册器把已迁移物品统一绑定到新入口", () =>
        {
            var s = SourceIndex.CodeOnly(src.Read("Core/MedicalRegistrar.cs"));
            Check.Contains(s, "ItemUseTable.TryResolve(spec.Id");
            var table = SourceIndex.CodeOnly(src.Read("Runtime/Invocation/ItemUseTable.cs"));
            Check.Contains(table, "EffectCatalog.TryGetByItem(itemId");
            Check.Contains(table, "EffectItemUse.Use");
            Check.Contains(table, "ItemUseDefs.FindBandageKit(itemId)");
            Check.Contains(table, "ItemUseDefs.FindSplint(itemId)");
        });

        runner.Add("migration: 已迁到 ItemUseTable 的物品不再残留旧的物品系统或 [MedicalUse]", () =>
        {
            var all = string.Join("\n", src.All.Select(kv => SourceIndex.CodeOnly(kv.Value)));
            var ids = ItemUseDefs.BandageKits.Select(k => k.ItemId)
                .Concat(ItemUseDefs.Splints.Select(s => s.ItemId))
                .Concat(ItemUseDefs.SurgeryTools.Keys);
            foreach (var id in ids)
                Check.DoesNotMatch(all, $@"\[MedicalUse\(""{Regex.Escape(id)}""", $"old [MedicalUse] for '{id}'");
            foreach (var name in new[] { "GrizzlyKit", "AfakKit", "IfakKit", "SalewaKit", "CmsKit", "MultiTool", "AluSplint", "Tigzresq" })
            {
                Check.False(src.Exists($"Framework/{name}ItemSystem.cs"), $"{name}ItemSystem.cs deleted");
                Check.DoesNotContain(all, name + "ItemSystem", "no references to the deleted system");
            }
        });

        runner.Add("r3: 小游戏的打开时机统一由 InvocationRules.StartsMinigame 决定，只有急救包声明需要主机回调", () =>
        {
            var s = SourceIndex.CodeOnly(src.Read("Runtime/Interaction/KitFlows.cs"));
            var bandage = Method(s, "public static void Bandage(");
            Check.Contains(bandage, "InvocationRules.StartsMinigame(role, MedicalInvocation.HealerIsLocalForLimbUse(role), needsHostCallback: true)");
            Check.Contains(bandage, "FieldWrites.BandageStep(limb, item, kit, normalAngle, thermal)");
            var syringe = Method(SourceIndex.CodeOnly(src.Read("Runtime/Interaction/LiquidFlows.cs")), "public static void Syringe(");
            Check.Contains(syringe, "needsHostCallback: false", "Together injects on the host without the host's minigame");
            int exceptions = 0;
            foreach (var kv in src.All)
                exceptions += Regex.Matches(SourceIndex.CodeOnly(kv.Value), @"needsHostCallback:\s*true").Count;
            Check.Equal(1, exceptions, "only the bandage kit needs the host-side callback");
            var splint = Method(s, "public static void Splint(");
            Check.Contains(splint, "if (simulate) FieldWrites.AttachSplint(limb, def);");
            Check.Contains(splint, "HealerIsLocalForLimbUse(role)", "only the healer hears the splint sound");
        });

        runner.Add("compat: Together 补丁目标解析失败时整类跳过而不是报错", () =>
        {
            var s = SourceIndex.CodeOnly(src.Read("Runtime/Invocation/MedicalInvocation.cs"));
            Check.True(Regex.Matches(s, @"Prepare\(\)\s*=>\s*TargetMethod\(\)\s*!=\s*null").Count >= 2, "Prepare guards");
            var plugin = SourceIndex.CodeOnly(src.Read("Plugin.cs"));
            Check.True(plugin.IndexOf("TogetherCompat.Initialize()", StringComparison.Ordinal) <
                       plugin.IndexOf("PatchAllIsolated(harmony)", StringComparison.Ordinal),
                "TogetherCompat must initialize before patching");
        });

        runner.Add("report: 启动报告包含 Together 兼容检查与已迁移效果列表", () =>
        {
            var s = src.Read("Core/MedicalDiagnostics.cs");
            Check.Contains(s, "TogetherCompat.DescribeForReport()");
            Check.Contains(s, "v0.6 effects:");
        });

        // ---------------------------------------------------------------- R3：小游戏与交互
        runner.Add("r3: 本 mod 的小游戏类型在启动时注册进 Together 的类型表，不再吞 KeyNotFoundException", () =>
        {
            var compat = SourceIndex.CodeOnly(src.Read("Runtime/Compat/TogetherCompat.cs"));
            Check.Contains(compat, "RegisterMinigameTypes()");
            Check.Contains(compat, "\"minigame_ids\"");
            Check.Contains(compat, "OrderBy(t => t.FullName", "deterministic ids across machines");
            Check.Contains(compat, "byte.MaxValue", "255 is Together's no-minigame sentinel");
            Check.Contains(compat, "VersionMatches", "skip on unknown Together versions");
            foreach (var kv in src.All)
                Check.DoesNotContain(SourceIndex.CodeOnly(kv.Value), "catch (System.Collections.Generic.KeyNotFoundException", kv.Key);
        });

        runner.Add("r3: 手术菜单只在施救者本机打开，主机为客户端执行时不开界面", () =>
        {
            var s = SourceIndex.CodeOnly(src.Read("Runtime/Interaction/SurgeryFlow.cs"));
            Check.Contains(s, "MedicalInvocation.Resolve()");
            Check.Contains(s, "HealerIsLocalForLimbUse(role)");
            Check.Contains(s, "HealerIsLocalForBodyUse(role)");
            Check.Matches(s, @"if \(!healerLocal\) return;", "no UI unless the healer is local");
        });

        runner.Add("r3: 肢体用对所有角色都读 Together 记录的施救者，旁观重放不开界面", () =>
        {
            // 客户端 / 旁观客户端收到 Together 的 ApplyWoundItem 重放时施救者不是本机，
            // 不能再按「非主机一律是本机」放行，否则旁观者屏幕上会开手术菜单。
            var s = SourceIndex.CodeOnly(src.Read("Runtime/Invocation/MedicalInvocation.cs"));
            Check.Contains(s, "TogetherCompat.LastWoundItemUser");
            Check.DoesNotContain(s, "healerKnown: true, healerLocal: true", "non-authority must also consult the recorded healer");
            Check.Contains(s, "role == InvocationRole.Replay", "replay never opens UI");
        });

        runner.Add("r3: 器官状态存在 MedicalBodyState 里，界面只读复制来的数据，不再新建本地组件", () =>
        {
            Check.Contains(src.Read("Runtime/Simulation/MedicalBodyState.cs"), "public OrganData Organs");
            var organ = SourceIndex.CodeOnly(src.Read("Framework/OrganFunctionState.cs"));
            Check.Contains(organ, "GetStatus<MedicalBodyState>().Organs", "values live in the replicated status");
            Check.DoesNotMatch(organ, @"internal float (LiverLoad|KidneyLoad|LiverIntegrity|KidneyIntegrity)\s*([,;]|=(?!>))", "no local organ fields");
            foreach (var f in new[] { "Framework/OrganMedicalPanel.cs", "Framework/OrganMoodleIndicator.cs", "Framework/SurgeryMenuMinigame.cs" })
            {
                var s = SourceIndex.CodeOnly(src.Read(f));
                Check.DoesNotContain(s, "OrganFunctionState.Get(", f + " must not create a local component");
                Check.Contains(s, "OrganFunctionState.Read(", f);
            }
            var rep = SourceIndex.CodeOnly(src.Read("Runtime/Replication/StateReplicator.cs"));
            Check.Contains(rep, "local.Organs = ", "client copies organ data to its own body");
            Check.Contains(rep, "OrganMath.IsDefault(state.Organs)", "non-default organ state is sent every second");
        });

        runner.Add("r3: 假肢安装按回调角色分派：小游戏只在施救者本机开，木质假肢只在主机装一次", () =>
        {
            var s = SourceIndex.CodeOnly(src.Read("Framework/ProsthesisInstallBridge.cs"));
            Check.Contains(s, "MedicalInvocation.Resolve()");
            Check.Contains(s, "HealerIsLocalForLimbUse(role)");
            Check.Matches(s, @"if \(!healerLocal\) return;", "no minigame unless the healer is local");
            Check.Matches(s, @"if \(!simulate\) return;", "peg limb is attached only where values change");
            Check.DoesNotContain(s, "RequestInstall(limb, WoodId)", "client must not also request a peg limb install");
        });

        runner.Add("r3: 联机请求按 pid 定位玩家只走 TogetherCompat", () =>
        {
            Check.False(src.All.Any(kv => kv.Key == "Framework/EffectBackup.cs"), "EffectBackup facade removed");
            foreach (var kv in src.All)
            {
                var code = SourceIndex.CodeOnly(kv.Value);
                Check.DoesNotContain(code, "EffectBackup.", kv.Key);
                Check.DoesNotContain(code, "EffectSyncNetwork.", kv.Key);
            }
        });

        // ---------------------------------------------------------------- R4：收尾
        runner.Add("r4: 所有物品系统文件已删除，使用回调只来自 ItemUseTable", () =>
        {
            foreach (var kv in src.All)
                Check.False(kv.Key.StartsWith("Framework/", StringComparison.Ordinal) && kv.Key.EndsWith("ItemSystem.cs", StringComparison.Ordinal),
                    "item system file left: " + kv.Key);
            var reg = SourceIndex.CodeOnly(src.Read("Core/MedicalRegistrar.cs"));
            Check.DoesNotContain(reg, "GetCustomAttribute", "no attribute scanning");
            Check.Contains(reg, "LiquidHooks.Build(def)", "liquids are built from TopicalDefs");
        });

        runner.Add("r4: 液体回调只在修改数值的一端生效，喝 / 涂抹只在该端扣液体", () =>
        {
            var hooks = SourceIndex.CodeOnly(src.Read("Runtime/Simulation/LiquidHooks.cs"));
            Check.Contains(hooks, "if (!MedicalInvocation.AppliesSimulation(MedicalInvocation.Resolve())) return;");
            var flows = SourceIndex.CodeOnly(src.Read("Runtime/Interaction/LiquidFlows.cs"));
            foreach (var m in new[] { "public static void Drink(", "public static void ApplyToLimb(" })
            {
                var body = Method(flows, m);
                Check.Contains(body, "if (!MedicalInvocation.AppliesSimulation(role)) return;", m);
            }
            Check.Contains(Method(flows, "public static void Syringe("), "InvocationRules.StartsMinigame(");
        });

        runner.Add("r4: 生成后的配置统一在 ConfigureSpawned，不再有各自的贴图 / 碰撞箱 / moodle 图标注入", () =>
        {
            foreach (var f in new[] { "Framework/ConsoleSpawnPatch.cs", "Framework/WorldContainerLootSpawner.cs" })
                Check.Contains(SourceIndex.CodeOnly(src.Read(f)), "ConfigureSpawned.Apply(", f);
            var all = string.Join("\n", src.All.Select(kv => SourceIndex.CodeOnly(kv.Value)));
            Check.DoesNotContain(all, "ConfigureSpawnedItem", "legacy per-item configurers");
            Check.DoesNotContain(all, "InjectMoodleIcon", "legacy moodle icon injection");
            Check.DoesNotContain(all, "ResizeColliderToSprite", "colliders come from CUCoreLib");
        });

        runner.Add("r4: 同局断线重连在主机按 pid 保留医疗状态，只在 Together 自己恢复该玩家时写回", () =>
        {
            var s = SourceIndex.CodeOnly(src.Read("Runtime/Replication/ReconnectCache.cs"));
            Check.Contains(s, "TogetherCompat.ScavPlayerOnDestroy");
            Check.Contains(s, "TogetherCompat.TryGetDisconnectingPlayer(");
            Check.Contains(s, "TogetherCompat.WillRestoreSavedPlayer(");
            Check.Contains(s, "MedicalExecution.IsAuthority", "host only");
            Check.Matches(s, @"Prepare\(\)\s*=>\s*TargetMethod\(\)\s*!=\s*null", "skip when Together is missing");
            var compat = SourceIndex.CodeOnly(src.Read("Runtime/Compat/TogetherCompat.cs"));
            Check.Contains(compat, "\"Server_LastPlayerStates\"");
            Check.Contains(compat, "\"DisconnectShouldSaveAnything\"");
            Check.Contains(compat, "\"PreserveSave\"");
        });

        // ---------------------------------------------------------------- v0.6 实机反馈（2026-12-01 双端日志）
        runner.Add("fix: buff 图标用固定 key，不随倒计时变化（否则每秒重播 moodle 出现动画，图标闪烁）", () =>
        {
            var s = SourceIndex.CodeOnly(src.Read("Runtime/Presentation/EffectPresenter.cs"));
            Check.Contains(s, "Icon = MoodleIcons.KeyFor(spec)");
            Check.DoesNotContain(s, "IconSprite =", "IconSprite makes CUCoreLib build the icon key from the moodle name");
            var icons = SourceIndex.CodeOnly(src.Read("Runtime/Presentation/MoodleIcons.cs"));
            Check.Contains(icons, "[HarmonyPatch(typeof(MoodleManager), nameof(MoodleManager.UpdateMoodles))]");
            Check.Contains(icons, "\"cutarkovmedical.buff.\" + spec.Id");
        });

        runner.Add("fix: buff 描述受智力识别与太阳耀斑 / 无芯片层影响（v0.4 行为）", () =>
        {
            var s = SourceIndex.CodeOnly(src.Read("Runtime/Presentation/EffectPresenter.cs"));
            Check.Contains(s, "BuffDisplayRules.Choose(BuffVisibility.Recognizable(spec.ItemId), BuffVisibility.EffectsHidden())");
            Check.Contains(s, "fw.unrecognized_name");
            var vis = SourceIndex.CodeOnly(src.Read("Runtime/Presentation/MoodleIcons.cs"));
            Check.Contains(vis, "mod is IonizedModifier || mod is UnchippedModifier");
            Check.Contains(vis, "info.rec.recognizable");
        });

        runner.Add("fix: 手术流程里打开的原版肢体小游戏都走 TogetherCompat.StartLimbMinigame（否则联机被 Together 拦截）", () =>
        {
            var repair = SourceIndex.CodeOnly(src.Read("Framework/OrganRepairMinigame.cs"));
            Check.Contains(repair, "TogetherCompat.StartLimbMinigame(syringe, limb, medicine)");
            Check.DoesNotContain(repair, "MinigameBase.main.StartMinigame(syringe", "direct start is blocked in multiplayer");
            var menu = SourceIndex.CodeOnly(src.Read("Framework/SurgeryMenuMinigame.cs"));
            Check.Contains(menu, "TogetherCompat.StartLimbMinigame(factory(limb), limb, item)");
            var compat = SourceIndex.CodeOnly(src.Read("Runtime/Compat/TogetherCompat.cs"));
            Check.Contains(compat, "\"applying_on_limb\"");
            Check.Contains(compat, "_applyingOnLimb.SetValue(null, prevLimb)", "the scope is restored afterwards");
        });

        runner.Add("fix: 物品描述末尾写入器官负担（SetupItems 之后、CUCoreLib 注入之后，语言切换后重写）", () =>
        {
            var p = SourceIndex.CodeOnly(src.Read("Framework/OrganBurdenDescriptionPatch.cs"));
            Check.Contains(p, "[HarmonyPatch(typeof(Item), nameof(Item.SetupItems))]");
            Check.Contains(p, "[HarmonyPriority(Priority.Last)]");
            Check.Contains(p, "OrganBurdenRules.DescribeAll()");
            Check.Contains(SourceIndex.CodeOnly(src.Read("Framework/ItemI18nRegistry.cs")), "OrganBurdenRules.DescribeAll()");
        });

        runner.Add("fix: 针剂世界贴图与原版注射器底图同样大小（v0.5 公式），其他物品仍按 2 个世界单位", () =>
        {
            var reg = SourceIndex.CodeOnly(src.Read("Core/MedicalRegistrar.cs"));
            Check.Contains(reg, "spec.Prefab == MedicalPrefab.Syringe");
            Check.Contains(reg, "MedicalAssets.GetIconMatchingPrefab(spec.IconFile, spec.PrefabName)");
        });

        runner.Add("i18n: 已迁移效果引用的所有文案 key 在中英文语言文件里都存在", () =>
        {
            var root = RepoLayout.FindRoot();
            foreach (var lang in new[] { "zh_CN.json", "EN.json" })
            {
                var path = System.IO.Path.Combine(root, "CUTarkovMedicalMod", "Lang", lang);
                var text = System.IO.File.ReadAllText(path);
                foreach (var key in EffectKeys())
                {
                    // 肾上腺素 v0.5 的 buff 名称就是未翻译的原始 key，有意保留。
                    if (key == "adrenaline") continue;
                    Check.Contains(text, "\"" + key + "\"", $"{lang} missing key");
                }
            }
        });
    }

    private static System.Collections.Generic.IEnumerable<string> EffectKeys()
    {
        var keys = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal)
        {
            "fw.onetime_prefix", "fw.onetime_warn", "fw.buff_default", "fw.unrecognized_name", "fw.unrecognized_desc",
        };
        void Variant(DisplayVariant? v)
        {
            if (v == null) return;
            if (v.NameKey.Length > 0) keys.Add(v.NameKey);
            foreach (var k in v.PositiveKeys) keys.Add(k);
            foreach (var k in v.NegativeKeys) keys.Add(k);
        }
        void Actions(System.Collections.Generic.IEnumerable<ActionSpec> actions)
        {
            foreach (var a in actions)
            {
                if (a.Kind == ActionKind.Note) keys.Add(a.Key);
                Actions(a.Then);
            }
        }
        foreach (var spec in EffectCatalog.All)
        {
            Variant(spec.Display);
            Variant(spec.RepeatDisplay);
            foreach (var o in spec.Outcomes)
            {
                foreach (var p in o.Phases) { Variant(p.Display); Actions(p.OnEnter); }
                foreach (var w in o.Windows) { Variant(w.Display); Variant(w.RepeatDisplay); Actions(w.OnOpen); }
            }
            foreach (var p in spec.Phases) { Variant(p.Display); Actions(p.OnEnter); }
            foreach (var w in spec.Windows) { Variant(w.Display); Variant(w.RepeatDisplay); Actions(w.OnOpen); }
            Actions(spec.OnFirstApply);
            Actions(spec.OnRepeatApply);
            Actions(spec.OnApply);
            Actions(spec.OnRefresh);
            Actions(spec.OnComplete);
        }
        return keys;
    }

    /// <summary>从方法签名到下一个同级 public/internal/private 成员之间的代码。</summary>
    private static string Method(string code, string signature)
    {
        int start = code.IndexOf(signature, StringComparison.Ordinal);
        if (start < 0) throw new InvalidOperationException("method not found: " + signature);
        int next = Regex.Match(code.Substring(start + signature.Length), @"\n    (public|internal|private) ").Index;
        return next > 0 ? code.Substring(start, signature.Length + next) : code.Substring(start);
    }

    private static System.Collections.Generic.IEnumerable<System.Collections.Generic.KeyValuePair<string, string>> Under(SourceIndex src, string prefix)
    {
        var any = false;
        foreach (var kv in src.All)
        {
            if (!kv.Key.StartsWith(prefix, StringComparison.Ordinal)) continue;
            any = true;
            yield return kv;
        }
        Check.True(any, $"no sources under {prefix}");
    }
}
