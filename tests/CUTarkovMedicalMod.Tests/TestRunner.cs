using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace CUTarkovMedicalMod.Tests;

/// <summary>从测试程序所在目录向上找仓库根，避免依赖当前工作目录。</summary>
internal static class RepoLayout
{
    public static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "CUTarkovMedicalMod", "CUTarkovMedicalMod.csproj")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException(
            "Cannot locate repo root (CUTarkovMedicalMod/CUTarkovMedicalMod.csproj) from " + AppContext.BaseDirectory);
    }
}

/// <summary>生产源码的一次性快照：相对路径 -> 全文。排除 obj/bin。</summary>
internal sealed class SourceIndex
{
    private readonly Dictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);

    public SourceIndex(string root)
    {
        var dir = Path.Combine(root, "CUTarkovMedicalMod");
        foreach (var path in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(dir, path).Replace('\\', '/');
            if (rel.StartsWith("obj/", StringComparison.OrdinalIgnoreCase) ||
                rel.StartsWith("bin/", StringComparison.OrdinalIgnoreCase)) continue;
            _files[rel] = File.ReadAllText(path);
        }
    }

    public int Count => _files.Count;
    public IEnumerable<KeyValuePair<string, string>> All => _files;

    public string Read(string relativePath)
    {
        if (!_files.TryGetValue(relativePath, out var text))
            throw new InvalidOperationException("missing production source: " + relativePath);
        return text;
    }

    /// <summary>结构性断言用：确认某个文件确实不存在（P0 死代码清障）。</summary>
    public bool Exists(string relativePath) => _files.ContainsKey(relativePath);

    /// <summary>去掉 // 行注释，避免静态规则被文档注释里的历史说明误伤。</summary>
    public static string CodeOnly(string content) =>
        Regex.Replace(content, @"//[^\r\n]*", "");

    /// <summary>截取某个 class 的源码片段（从声明处到下一个 internal/public class 之前）。</summary>
    public static string Section(string content, string className)
    {
        int start = content.IndexOf("class " + className, StringComparison.Ordinal);
        if (start < 0) throw new InvalidOperationException("class not found: " + className);
        int next = content.IndexOf("\n    internal static class ", start + 1, StringComparison.Ordinal);
        if (next < 0) next = content.IndexOf("\n    public static class ", start + 1, StringComparison.Ordinal);
        return next < 0 ? content.Substring(start) : content.Substring(start, next - start);
    }
}

internal static class Check
{
    public static void True(bool condition, string message)
    {
        if (!condition) throw new Exception("expected true: " + message);
    }

    public static void False(bool condition, string message) => True(!condition, message);

    public static void Contains(string haystack, string needle, string context = "")
    {
        if (!haystack.Contains(needle, StringComparison.Ordinal))
            throw new Exception($"expected to find '{needle}' {context}");
    }

    public static void DoesNotContain(string haystack, string needle, string context = "")
    {
        if (haystack.Contains(needle, StringComparison.Ordinal))
            throw new Exception($"unexpected '{needle}' {context}");
    }

    public static void Matches(string content, string pattern, string context = "")
    {
        if (!Regex.IsMatch(content, pattern, RegexOptions.Singleline))
            throw new Exception($"expected regex '{pattern}' {context}");
    }

    public static void DoesNotMatch(string content, string pattern, string context = "")
    {
        if (Regex.IsMatch(content, pattern, RegexOptions.Singleline))
            throw new Exception($"unexpected regex '{pattern}' {context}");
    }

    public static void Close(float expected, float actual, float tolerance, string context = "")
    {
        if (float.IsNaN(actual) || Math.Abs(expected - actual) > tolerance)
            throw new Exception($"expected {expected} +/- {tolerance}, got {actual} {context}");
    }

    public static void Equal<T>(T expected, T actual, string context = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"expected '{expected}', got '{actual}' {context}");
    }
}

internal sealed class TestRunner
{
    private readonly List<(string Name, Action Body)> _tests = new();

    public void Add(string name, Action body) => _tests.Add((name, body));

    public int RunAll()
    {
        int passed = 0;
        var failures = new List<string>();
        foreach (var (name, body) in _tests)
        {
            try
            {
                body();
                Console.WriteLine("  PASS  " + name);
                passed++;
            }
            catch (Exception ex)
            {
                Console.WriteLine("  FAIL  " + name);
                Console.WriteLine("        " + ex.Message.Replace("\n", "\n        "));
                failures.Add(name);
            }
        }

        Console.WriteLine();
        Console.WriteLine($"{passed} passed, {failures.Count} failed, {_tests.Count} total");
        if (failures.Count > 0)
        {
            Console.WriteLine("failed cases:");
            foreach (var f in failures) Console.WriteLine("  - " + f);
            return 1;
        }
        Console.WriteLine("ALL GREEN");
        return 0;
    }
}
