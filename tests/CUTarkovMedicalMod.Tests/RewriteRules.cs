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

        runner.Add("r3: 急救包在每个非重放角色都开小游戏（Together 需要主机记下 OnUse 回调），数值只在回调里改", () =>
        {
            var s = SourceIndex.CodeOnly(src.Read("Runtime/Interaction/KitFlows.cs"));
            var bandage = Method(s, "public static void Bandage(");
            Check.Contains(bandage, "InvocationRole.Replay) return;");
            Check.Contains(bandage, "FieldWrites.BandageStep(limb, item, kit, normalAngle, thermal)");
            Check.DoesNotContain(bandage, "AppliesSimulation", "the host must also start the minigame to capture OnUse");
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
            "fw.onetime_prefix", "fw.onetime_warn", "fw.buff_default",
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
