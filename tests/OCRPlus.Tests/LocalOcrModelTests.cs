using System.Diagnostics;
using System.IO;
using System.Text.Json;
using OCRPlus.Providers;

namespace OCRPlus.Tests;

/// <summary>
/// F5b 真实模型回归（环境变量门控）：设置 OCRPLUS_OFFLINE_COMPONENT_DIR 指向含 models/ 与 runtime/ 的组件目录时，
/// 用 C# 本地引擎跑 F5a 60 张固定样本，要求无异常、总体 CER ≤ 8%、预热后 P95 ≤ 2 秒。
/// 未设置环境变量时不执行真实推理（不加载模型），保证普通无模型环境测试稳定。
/// </summary>
public class LocalOcrModelTests
{
    private static int Levenshtein(string a, string b)
    {
        if (a == b) return 0;
        int n = a.Length, m = b.Length;
        var prev = new int[m + 1];
        var cur = new int[m + 1];
        for (int j = 0; j <= m; j++) prev[j] = j;
        for (int i = 1; i <= n; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= m; j++)
                cur[j] = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1),
                    prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev[m];
    }

    private static string Normalize(string t) =>
        string.Join("\n", t.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n').Select(l => l.TrimEnd()));

    private static double Percentile(List<double> values, double q)
    {
        var sorted = values.OrderBy(v => v).ToList();
        if (sorted.Count == 0) return 0;
        double rank = q / 100.0 * (sorted.Count - 1);
        int lo = (int)Math.Floor(rank), hi = (int)Math.Ceiling(rank);
        if (lo == hi) return sorted[lo];
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (rank - lo);
    }

    private static string? FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OCRPlus.sln"))) return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }

    [Fact]
    public void F5aSamples_WithRealModels_MeetsCerAndLatencyTargets()
    {
        string? componentDir = Environment.GetEnvironmentVariable("OCRPLUS_OFFLINE_COMPONENT_DIR");
        if (string.IsNullOrWhiteSpace(componentDir)) return;
        string samplesDir = Environment.GetEnvironmentVariable("OCRPLUS_F5A_SAMPLES_DIR")
            ?? Path.Combine(FindRepoRoot() ?? ".", "docs", "offline-ocr-samples");
        string refPath = Path.Combine(samplesDir, "reference.json");
        Assert.True(File.Exists(refPath), $"缺少固定样本参考文本：{refPath}");

        using var doc = JsonDocument.Parse(File.ReadAllText(refPath));
        var samples = new List<(string Id, string Group, string File, string Reference)>();
        foreach (var s in doc.RootElement.GetProperty("samples").EnumerateArray())
        {
            samples.Add((s.GetProperty("id").GetString()!, s.GetProperty("group").GetString()!,
                s.GetProperty("file").GetString()!, s.GetProperty("reference").GetString()!));
        }
        Assert.True(samples.Count >= 60);

        // 生产组件校验：版本/接口版本/最低应用版本/模型与运行库 SHA-256
        var componentInfo = LocalOcrComponent.Validate(componentDir);
        Assert.True(componentInfo.Valid);
        Assert.Equal(LocalOcrComponent.ExpectedComponentVersion, componentInfo.ComponentVersion);

        using var engine = new LocalOcrEngine(componentDir);
        // 预热（不计入延迟统计）
        foreach (var s in samples.Take(3))
            _ = engine.Recognize(File.ReadAllBytes(Path.Combine(samplesDir, s.File)), CancellationToken.None);

        int totalEdits = 0, totalChars = 0;
        var times = new List<double>();
        var details = new List<object>();
        int failures = 0;
        foreach (var s in samples)
        {
            byte[] png = File.ReadAllBytes(Path.Combine(samplesDir, s.File));
            var sw = Stopwatch.StartNew();
            string text = "";
            string? error = null;
            try { text = engine.Recognize(png, CancellationToken.None); }
            catch (Exception ex) { error = ex.GetType().Name + ": " + ex.Message; }
            sw.Stop();
            times.Add(sw.Elapsed.TotalMilliseconds);
            string refN = Normalize(s.Reference);
            string hypN = Normalize(text);
            int edits = Levenshtein(refN, hypN);
            if (error != null || (refN.Length > 0 && hypN.Length == 0)) failures++;
            totalEdits += edits;
            totalChars += refN.Length;
            details.Add(new
            {
                id = s.Id, group = s.Group, edits, reference_chars = refN.Length,
                cer = refN.Length > 0 ? (double)edits / refN.Length : 0,
                time_ms = sw.Elapsed.TotalMilliseconds, error, ocr_text = hypN,
            });
        }

        double cer = (double)totalEdits / Math.Max(1, totalChars);
        double p50 = Percentile(times, 50), p95 = Percentile(times, 95);
        string? outPath = Environment.GetEnvironmentVariable("OCRPLUS_F5B_RESULTS");
        if (!string.IsNullOrWhiteSpace(outPath))
        {
            File.WriteAllText(outPath, JsonSerializer.Serialize(new
            {
                samples = samples.Count, total_edits = totalEdits, total_chars = totalChars, cer,
                p50_ms = p50, p95_ms = p95, max_ms = times.Max(), failures, details,
            }, new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            }));
        }

        Assert.Equal(0, failures);
        Assert.True(cer <= 0.08, $"C# 本地引擎总体 CER={cer:P2} 超过 8%");
        Assert.True(p95 <= 2000.0, $"C# 本地引擎预热后 P95={p95:F0}ms 超过 2000ms");
    }
}