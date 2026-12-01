using CUTarkovMedicalMod.Core.Effects;

namespace CUTarkovMedicalMod.Tests;

/// <summary>
/// R3：急救包、夹板、手术工具的数值核对。期望值是 v0.5 已删除文件里的常量（以代码为准）：
/// Framework/{GrizzlyKit,IfakKit,AfakKit,SalewaKit,AluSplint,Tigzresq,CmsKit,MultiTool}ItemSystem.cs。
/// </summary>
internal static class R3Parity
{
    public static void Register(TestRunner runner)
    {
        runner.Add("parity grizzlykit: 50 圈、骨折 400、脱臼 300、每整圈消毒 10 秒、表皮直接 330、肌肉 300、止血 15 / 490，金色", () =>
        {
            var k = Kit("grizzlykit");
            Check.Close(50f, k.Divisor, 0f);
            Check.Close(400f, k.Bone, 0f);
            Check.Close(300f, k.Dislocation, 0f);
            Check.Close(10f, k.DisinfectPerAngle, 0f, "per normalAngle, not per perf");
            Check.Close(0f, k.DisinfectPerPerf, 0f);
            Check.Close(330f, k.SkinDirect, 0f);
            Check.Close(0f, k.SkinHeal, 0f, "grizzly heals skin directly");
            Check.Close(300f, k.Muscle, 0f);
            Check.Close(15f, k.BleedReduce, 0f);
            Check.Close(490f, k.BleedSlow, 0f);
            Check.Close(0f, k.Opiate, 0f);
            Check.False(k.HasThermalMode, "no thermal mode");
            Color(k.Color, 1f, 0.84f, 0f);
        });

        runner.Add("parity ifak: 20 圈、骨折 / 脱臼 20、表皮 40、止血 80、消毒 800、阿片 20，银灰", () =>
        {
            var k = Kit("ifak");
            Check.Close(20f, k.Divisor, 0f);
            Check.Close(20f, k.Bone, 0f);
            Check.Close(20f, k.Dislocation, 0f);
            Check.Close(40f, k.SkinHeal, 0f);
            Check.Close(80f, k.BleedSlow, 0f);
            Check.Close(800f, k.DisinfectPerPerf, 0f);
            Check.Close(20f, k.Opiate, 0f);
            Check.Close(0f, k.SkinDirect + k.Muscle + k.BleedReduce + k.DisinfectPerAngle, 0f);
            Color(k.Color, 0.75f, 0.75f, 0.78f);
        });

        runner.Add("parity afak: 30 圈、骨折 / 脱臼 39、表皮 60、止血 126、消毒 1800、阿片 45，银灰", () =>
        {
            var k = Kit("afak");
            Check.Close(30f, k.Divisor, 0f);
            Check.Close(39f, k.Bone, 0f);
            Check.Close(39f, k.Dislocation, 0f);
            Check.Close(60f, k.SkinHeal, 0f);
            Check.Close(126f, k.BleedSlow, 0f);
            Check.Close(1800f, k.DisinfectPerPerf, 0f);
            Check.Close(45f, k.Opiate, 0f);
            Check.Close(0f, k.SkinDirect + k.Muscle + k.BleedReduce + k.DisinfectPerAngle, 0f);
            Color(k.Color, 0.75f, 0.75f, 0.78f);
        });

        runner.Add("parity salewa: 40 圈、骨折 / 脱臼 52、表皮 80、止血 150、消毒 1200；胸部且低于 30℃ 时每整圈 +0.5℃（上限 36）、卡其色", () =>
        {
            var k = Kit("salewa");
            Check.Close(40f, k.Divisor, 0f);
            Check.Close(52f, k.Bone, 0f);
            Check.Close(52f, k.Dislocation, 0f);
            Check.Close(80f, k.SkinHeal, 0f);
            Check.Close(150f, k.BleedSlow, 0f);
            Check.Close(1200f, k.DisinfectPerPerf, 0f);
            Check.Close(0f, k.Opiate, 0f, "salewa has no opiate");
            Check.True(k.HasThermalMode, "thermal mode");
            Check.Close(30f, k.ColdBelow, 0f);
            Check.Close(0.5f, k.TempPerAngle, 0f, "per normalAngle (comment says 0.1)");
            Check.Close(36f, k.TempCap, 0f);
            Color(k.Color, 0.75f, 0.75f, 0.78f);
            Color(k.ThermalColor, 0.76f, 0.69f, 0.57f);
        });

        runner.Add("parity splints: 铝夹板 5 分钟、每次 0.25；Tigzresq 6 分钟、每次 1/6；不归还、额外骨折恢复 0.5", () =>
        {
            var alu = ItemUseDefs.FindSplint("alusplint")!;
            Check.Close(5f, alu.DurationMinutes, 0f);
            Check.Close(0.25f, alu.ConditionCost, 0f);
            var tig = ItemUseDefs.FindSplint("TIGZRESQ")!;
            Check.Close(6f, tig.DurationMinutes, 0f);
            Check.Close(1f / 6f, tig.ConditionCost, 1e-6f);
            foreach (var s in ItemUseDefs.Splints)
            {
                Check.Equal("Asplint.png", s.LimbSprite, s.ItemId);
                Check.Close(8f, s.LimbSpritePpu, 0f, s.ItemId);
            }
            Check.Equal("alusplint_noreturn", ItemUseDefs.NoReturnSplintMarker);
            Check.Close(0.5f, ItemUseDefs.NoReturnSplintExtraBoneHeal, 0f);
        });

        runner.Add("parity surgery tools: CMS 与多功能工具都开手术菜单，isCms 与提示 key 不变", () =>
        {
            Check.True(ItemUseDefs.SurgeryTools.TryGetValue("cms", out var cms), "cms");
            Check.True(cms.isCms, "cms is CMS");
            Check.Equal("cms.alert.dismembered", cms.dismemberedKey);
            Check.True(ItemUseDefs.SurgeryTools.TryGetValue("MultiTool", out var mt), "multitool");
            Check.False(mt.isCms, "multitool is not CMS");
            Check.Equal("multitool.alert.dismembered", mt.dismemberedKey);
        });

        runner.Add("invocation: 小游戏只在施救者本机打开；只有需要主机回调的（急救包）主机也调用；重放从不调用", () =>
        {
            foreach (var hostCallback in new[] { false, true })
            {
                Check.True(InvocationRules.StartsMinigame(InvocationRole.Solo, true, hostCallback), "solo");
                Check.True(InvocationRules.StartsMinigame(InvocationRole.HealerPredict, true, hostCallback), "healer client");
                Check.True(InvocationRules.StartsMinigame(InvocationRole.Authority, true, hostCallback), "host heals");
                Check.False(InvocationRules.StartsMinigame(InvocationRole.Replay, false, hostCallback), "replay");
            }
            Check.False(InvocationRules.StartsMinigame(InvocationRole.Authority, false, needsHostCallback: false), "host for a client: syringe");
            Check.True(InvocationRules.StartsMinigame(InvocationRole.Authority, false, needsHostCallback: true), "host for a client: bandage");
        });

        runner.Add("itemuse: 一个物品只属于一类使用定义", () =>
        {
            var seen = new System.Collections.Generic.HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            foreach (var k in ItemUseDefs.BandageKits) Check.True(seen.Add(k.ItemId), k.ItemId);
            foreach (var s in ItemUseDefs.Splints) Check.True(seen.Add(s.ItemId), s.ItemId);
            foreach (var t in ItemUseDefs.SurgeryTools.Keys) Check.True(seen.Add(t), t);
            foreach (var e in EffectCatalog.All) Check.True(seen.Add(e.ItemId), e.ItemId);
        });
    }

    private static BandageKitDef Kit(string id)
    {
        var k = ItemUseDefs.FindBandageKit(id);
        Check.True(k != null, id + " defined");
        return k!;
    }

    private static void Color(Rgba c, float r, float g, float b)
    {
        Check.Close(r, c.R, 0f, "R");
        Check.Close(g, c.G, 0f, "G");
        Check.Close(b, c.B, 0f, "B");
        Check.Close(1f, c.A, 0f, "A");
    }
}
