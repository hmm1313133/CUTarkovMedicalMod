using System;
using CUTarkovMedicalMod.Core;
using CUTarkovMedicalMod.Core.Effects;

namespace CUTarkovMedicalMod.Tests;

/// <summary>
/// 直接调用生产源码（通过 csproj 的 Compile Link）的纯逻辑测试。
/// 这些类不引用 Unity，所以同一份文件同时被主项目和测试项目编译。
/// </summary>
internal static class PureLogicTests
{
    public static void Register(TestRunner runner)
    {
        runner.Add("PNG IHDR: 解析标准 16x16 头", () =>
        {
            Check.True(MedicalIconSizing.TryReadPngSize(PngHeader(16, 16), out var w, out var h), "valid PNG");
            Check.Equal(16, w);
            Check.Equal(16, h);
        });

        runner.Add("PNG IHDR: 解析实测的异形图标尺寸", () =>
        {
            foreach (var (w, h) in new[] { (64, 64), (59, 22), (32, 16), (16, 28) })
            {
                Check.True(MedicalIconSizing.TryReadPngSize(PngHeader(w, h), out var gotW, out var gotH), $"{w}x{h}");
                Check.Equal(w, gotW);
                Check.Equal(h, gotH);
            }
        });

        runner.Add("PNG IHDR: 非 PNG / 短头 / 错误标记 / 零尺寸均回退", () =>
        {
            var bad = new byte[24];
            Check.False(MedicalIconSizing.TryReadPngSize(bad, out _, out _), "all-zero header");
            Check.False(MedicalIconSizing.TryReadPngSize(new byte[10], out _, out _), "short header");
            Check.False(MedicalIconSizing.TryReadPngSize(null, out _, out _), "null header");

            var wrongMagic = PngHeader(16, 16);
            wrongMagic[12] = (byte)'J';
            Check.False(MedicalIconSizing.TryReadPngSize(wrongMagic, out _, out _), "bad IHDR marker");
            Check.False(MedicalIconSizing.TryReadPngSize(PngHeader(0, 16), out _, out _), "zero width");
            Check.False(MedicalIconSizing.TryReadPngSize(PngHeader(16, -1), out _, out _), "negative height");
        });

        runner.Add("图标 PPU: 不同像素尺寸归一到同一世界尺寸", () =>
        {
            Check.Close(8f, MedicalIconSizing.ComputePpu(16, 16), 0.001f, "16x16");
            Check.Close(32f, MedicalIconSizing.ComputePpu(64, 64), 0.001f, "64x64 grizzlykit");
            Check.Close(29.5f, MedicalIconSizing.ComputePpu(59, 22), 0.001f, "59x22 multitool");
            Check.Close(16f, MedicalIconSizing.ComputePpu(32, 16), 0.001f, "32x16 cms");

            foreach (var (w, h) in new[] { (16, 16), (64, 64), (59, 22), (32, 16), (16, 28) })
            {
                float ppu = MedicalIconSizing.ResolvePpu(PngHeader(w, h));
                float worldSize = Math.Max(w, h) / ppu;
                Check.Close(2f, worldSize, 0.001f, $"world size for {w}x{h}");
            }
        });

        runner.Add("图标 PPU: 非法尺寸与非 PNG 回退到官方 8 PPU", () =>
        {
            Check.Close(8f, MedicalIconSizing.ComputePpu(0, 0), 0.001f);
            Check.Close(8f, MedicalIconSizing.ComputePpu(-5, -5), 0.001f);
            Check.Close(8f, MedicalIconSizing.ResolvePpu(null), 0.001f);
            Check.Close(8f, MedicalIconSizing.ResolvePpu(new byte[24]), 0.001f);
        });

        runner.Add("图标 PPU: 针剂按原版底图尺寸匹配（v0.5 CreateSpriteMatchingBaseSize）", () =>
        {
            // 图标与底图同尺寸：PPU 不变；图标比底图大：按较大的比例放大 PPU；图标比底图小：不缩小（max 1）。
            Check.Close(32f, MedicalIconSizing.MatchBasePpu(16, 16, 16f, 16f, 32f), 1e-4f, "same size");
            Check.Close(64f, MedicalIconSizing.MatchBasePpu(32, 16, 16f, 16f, 32f), 1e-4f, "twice as wide");
            Check.Close(32f, MedicalIconSizing.MatchBasePpu(8, 8, 16f, 16f, 32f), 1e-4f, "smaller icon keeps base PPU");
            Check.Close(32f, MedicalIconSizing.MatchBasePpu(16, 16, 16f, 16f, 0f), 1e-4f, "invalid base PPU falls back to 32");
            Check.True(float.IsNaN(MedicalIconSizing.MatchBasePpu(16, 16, 0f, 16f, 32f)), "invalid base size");
        });

        runner.Add("掉落频率: 小数必须保留，不能被 Round 成 0", () =>
        {
            foreach (float f in new[] { 0.35f, 0.5f, 0.6f, 1f })
            {
                float resolved = MedicalLootMath.ResolveSpawnFrequency(f, 1f);
                Check.Close(f, resolved, 0.0001f, $"base={f}");
                Check.True(resolved > 0f, "fractional frequency must survive");
            }
        });

        runner.Add("掉落频率: 倍率生效且负值被 clamp 到 0", () =>
        {
            Check.Close(0.7f, MedicalLootMath.ResolveSpawnFrequency(0.35f, 2f), 0.0001f);
            Check.Close(1.2f, MedicalLootMath.ResolveSpawnFrequency(0.6f, 2f), 0.0001f);
            Check.Close(0f, MedicalLootMath.ResolveSpawnFrequency(-1f, 1f), 0.0001f);
            Check.Close(0f, MedicalLootMath.ResolveSpawnFrequency(0.35f, -1f), 0.0001f);
        });

        runner.Add("掉落频率: NaN/Infinity 收敛为 0（官方 ValidateSpawnFrequency 会拒绝非有限值）", () =>
        {
            Check.Close(0f, MedicalLootMath.ResolveSpawnFrequency(float.NaN, 1f), 0f);
            Check.Close(0f, MedicalLootMath.ResolveSpawnFrequency(float.PositiveInfinity, 1f), 0f);
            Check.Close(0f, MedicalLootMath.ResolveSpawnFrequency(1f, float.NaN), 0f);
            Check.Close(0f, MedicalLootMath.ResolveSpawnFrequency(1f, float.NegativeInfinity), 0f);
        });

        runner.Add("掉落频率: 任意输入下结果始终有限且非负", () =>
        {
            foreach (float a in new[] { 0f, 0.35f, 1f, 100f, -3f, float.NaN, float.PositiveInfinity })
            foreach (float b in new[] { 0f, 1f, 2f, -1f, float.NaN, float.NegativeInfinity })
            {
                float v = MedicalLootMath.ResolveSpawnFrequency(a, b);
                Check.False(float.IsNaN(v) || float.IsInfinity(v), $"non-finite for ({a}, {b})");
                Check.True(v >= 0f, $"negative for ({a}, {b})");
            }
        });

        runner.Add("器官 heal: 完全治疗恢复肝肾，但不清掉修复次数", () =>
        {
            var o = new OrganData
            {
                LiverLoad = 120f,
                KidneyLoad = 90f,
                LiverIntegrity = 10f,
                KidneyIntegrity = 20f,
                LiverSupport = 250f,
                KidneySupport = 200f,
                StaminaPenalty = 420f,
            };

            OrganMath.Heal(o);

            Check.Close(100f, o.LiverIntegrity, 0.001f, "肝完好度回到 100");
            Check.Close(100f, o.KidneyIntegrity, 0.001f, "肾完好度回到 100");
            Check.Close(0f, o.LiverLoad, 0.001f, "肝负担清零");
            Check.Close(0f, o.KidneyLoad, 0.001f, "肾负担清零");
            Check.Close(0f, o.LiverSupport, 0.001f, "肝支持计时清零");
            Check.Close(0f, o.KidneySupport, 0.001f, "肾支持计时清零");
            Check.Close(0f, o.StaminaPenalty, 0.001f, "术后虚弱清零");

            // heal 是调试指令（cheat）：修复次数一并清零，不受 75/60/40 上限疲劳限制
            var repaired = new OrganData { LiverIntegrity = 5f, LiverLoad = 80f, LiverRepairs = 2 };
            OrganMath.Heal(repaired);
            Check.Close(100f, repaired.LiverIntegrity, 0.001f, "修复次数清零后肝完好度回到 100");
            Check.Close(0f, repaired.LiverLoad, 0.001f, "负担清零");
            Check.True(repaired.LiverRepairs == 0, "修复次数清零");
        });
    }

    private static byte[] PngHeader(int width, int height)
    {
        var b = new byte[24];
        b[0] = 0x89; b[1] = 0x50; b[2] = 0x4E; b[3] = 0x47;
        b[4] = 0x0D; b[5] = 0x0A; b[6] = 0x1A; b[7] = 0x0A;
        b[11] = 13; // IHDR chunk length
        b[12] = (byte)'I'; b[13] = (byte)'H'; b[14] = (byte)'D'; b[15] = (byte)'R';
        b[16] = (byte)(width >> 24); b[17] = (byte)(width >> 16);
        b[18] = (byte)(width >> 8); b[19] = (byte)width;
        b[20] = (byte)(height >> 24); b[21] = (byte)(height >> 16);
        b[22] = (byte)(height >> 8); b[23] = (byte)height;
        return b;
    }
}
