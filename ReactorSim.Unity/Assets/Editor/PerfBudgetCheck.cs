#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using ReactorSim;

// Render-cost gate (world rework U9, KTD10; URP re-baseline KTD16). Reads out/perf/perf-<view>.json (written by RenderPerf.Run) and
// design/perf-baseline.json (the URP numbers under "views"; the built-in numbers sit under "history" and are ignored here) and judges every
// RenderViewCatalog view through the pure PerfBudget: control-room and hall views at most baseline + 5 % (and at least +5 calls) batches and
// SetPass calls, wing views at most 600 batches and 400,000 triangles, the crew
// view reported only. A missing report, an unreadable file or an unavailable gating counter fails. Frame time is printed, never gated.
// Prints "[PerfBudgetCheck] FAIL <view> <metric>: ..." per failure, then PASS or FAILED, and exits 0/1.
//   "<Unity.exe>" -batchmode -nographics -projectPath ReactorSim.Unity -executeMethod PerfBudgetCheck.Run -quit -logFile out/unity-PerfBudgetCheck.log
public static class PerfBudgetCheck
{
    public static void Run()
    {
        int failures = 0;
        try
        {
            string repoRoot = DesignData.RepoRoot;
            failures = Check(Path.Combine(repoRoot, "design", "perf-baseline.json"), Path.Combine(repoRoot, "out", "perf"));
        }
        catch (Exception ex)
        {
            Debug.LogError("[PerfBudgetCheck] FAIL exception: " + ex);
            failures++;
        }
        Debug.Log("[PerfBudgetCheck] " + (failures == 0 ? "PASS" : "FAILED") + ", " + failures + " failures");
        if (Application.isBatchMode) EditorApplication.Exit(failures == 0 ? 0 : 1);
    }

    private static int Check(string baselinePath, string perfDir)
    {
        var baseline = LoadBaseline(baselinePath);
        if (baseline == null) { Debug.LogError("[PerfBudgetCheck] FAIL cannot read " + baselinePath); return 1; }
        int failures = 0;
        foreach (var def in RenderViewCatalog.Views)
        {
            string err;
            PerfBudget.Limits limits = PerfBudget.LimitsFor(def.Name, baseline, out err);
            PerfReport report = LoadReport(Path.Combine(perfDir, "perf-" + def.Name + ".json"), out string readError);
            if (err != null) { Debug.LogError("[PerfBudgetCheck] FAIL " + err); failures++; continue; }
            if (limits == null)
            {
                string reportOnlyMismatch = PerfBudget.ReportOnlyProblem(def.Name, report, readError);
                if (reportOnlyMismatch != null) { Debug.LogError("[PerfBudgetCheck] FAIL " + reportOnlyMismatch); failures++; continue; }
                Debug.Log("[PerfBudgetCheck] report-only " + def.Name + Describe(report));
                continue;
            }
            if (readError != null) { Debug.LogError("[PerfBudgetCheck] FAIL " + def.Name + ": " + readError); failures++; continue; }
            var found = PerfBudget.Evaluate(def.Name, report, limits);
            foreach (string f in found) Debug.LogError("[PerfBudgetCheck] FAIL " + f);
            failures += found.Count;
            if (found.Count == 0) Debug.Log("[PerfBudgetCheck] OK " + def.Name + Describe(report));
        }
        return failures;
    }

    private static string Describe(PerfReport r)
    {
        if (r == null) return " (no report)";
        var sb = new StringBuilder();
        sb.Append(" batches=").Append(Fmt(r.Batches)).Append(" setpass=").Append(Fmt(r.SetPassCalls))
          .Append(" tris=").Append(Fmt(r.Triangles)).Append(" p95ms=").Append(Fmt(r.FrameMsP95));
        return sb.ToString();
    }

    private static string Fmt(PerfValue v) { return v.Available ? v.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "n/a"; }

    private static PerfReport LoadReport(string path, out string error)
    {
        error = null;
        if (!File.Exists(path)) return null;   // PerfBudget.Evaluate reports the missing view
        PerfReport report;
        if (!PerfReport.TryParse(File.ReadAllText(path, Encoding.UTF8), out report, out string parseError))
        {
            error = "unreadable perf report " + path + " (" + parseError + ")";
            return null;
        }
        return report;
    }

    private static Dictionary<string, PerfBudget.Baseline> reportOnlyBaseline;
    private static bool reportOnlyLoaded;

    /// <summary>The counters design/perf-baseline.json lists as report_only for a view; empty when none or when the baseline cannot be read.</summary>
    internal static string[] ReportOnlyFor(string view)
    {
        if (!reportOnlyLoaded)
        {
            reportOnlyBaseline = LoadBaseline(Path.Combine(DesignData.RepoRoot, "design", "perf-baseline.json"));
            reportOnlyLoaded = true;
        }
        var baseline = reportOnlyBaseline;
        PerfBudget.Baseline b;
        if (baseline == null || !baseline.TryGetValue(view, out b) || b.ReportOnly == null) return new string[0];
        return b.ReportOnly;
    }

    private static Dictionary<string, PerfBudget.Baseline> LoadBaseline(string path)
    {
        if (!File.Exists(path)) return null;
        var root = DesignData.ParseJson(File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object>;
        var views = DesignData.Get(root, "views") as Dictionary<string, object>;
        if (views == null) return null;
        var map = new Dictionary<string, PerfBudget.Baseline>();
        foreach (var kv in views)
        {
            object b = DesignData.Get(kv.Value, "batches"), s = DesignData.Get(kv.Value, "setpass_calls");
            if (!(b is double) || !(s is double)) return null;
            var reportOnly = new List<string>();
            var listed = DesignData.Get(kv.Value, "report_only") as List<object>;
            if (listed != null) foreach (object o in listed) if (o is string) reportOnly.Add((string)o);
            map[kv.Key] = new PerfBudget.Baseline { Batches = (double)b, SetPassCalls = (double)s, ReportOnly = reportOnly.ToArray() };
        }
        return map;
    }
}
#endif
