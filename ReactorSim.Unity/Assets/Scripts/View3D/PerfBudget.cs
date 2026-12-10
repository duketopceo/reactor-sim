using System;
using System.Collections.Generic;
using System.Globalization;

namespace ReactorSim
{
    // Pure (no UnityEngine) budget evaluation for the render-cost gate (world rework KTD10, URP KTD16). PerfBudgetCheck feeds it the
    // out/perf reports and design/perf-baseline.json. Control-room and hall views: batches and SetPass calls at most the baseline plus
    // Tolerance (5 %), never less than baseline + ToleranceFloor calls (the counters move by a few calls between runs on small views;
    // the measured spread is recorded in the baseline file). Wing views: batches at most 600 and triangles at most 400,000.
    // Room views do not gate triangles. The crew view and frame time are reported, never gated.
    public static class PerfBudget
    {
        /// <summary>Relative headroom over the baseline for batches and SetPass calls. At least the run-to-run spread measured over three runs.</summary>
        public const double Tolerance = 0.05;
        /// <summary>Smallest headroom in calls: the largest absolute run-to-run spread measured on a gated view was 4, so 5 never flakes on spread alone.</summary>
        public const double ToleranceFloor = 5.0;
        public const int WingMaxBatches = 600;
        public const int WingMaxTriangles = 400000;

        public static readonly string[] RoomViews = { "seat", "stand", "top", "window-seat", "window-stand", "hall-deck" };
        /// <summary>Views that are rendered and measured but never gated: the crew views, the first-person hands views and the nine plant-state views (RenderViewCatalog.States).</summary>
        public static readonly string[] ReportOnlyViews =
        {
            "crew", "crew-back", "hands-seat", "hands-down", "hands-reach", "hands-reach-left", "hands-reach-right",
            "window-seat-shutdown", "window-seat-half-power", "window-seat-scram",
            "window-stand-shutdown", "window-stand-half-power", "window-stand-scram",
            "hall-deck-shutdown", "hall-deck-half-power", "hall-deck-scram",
        };
        public static readonly string[] WingViews = { "corridor", "lift-lobby", "lift", "deck", "turbine-entrance", "turbine-floor", "turbine-pump" };

        public sealed class Baseline
        {
            public double Batches, SetPassCalls;
            /// <summary>Counters ("batches", "setpass") reported for this view but never gated; null or empty gates everything.</summary>
            public string[] ReportOnly;
        }

        public sealed class Limits
        {
            public double MaxBatches, MaxSetPass;
            public double? MaxTriangles;
            public string[] ReportOnly;
        }

        public static bool IsReportOnly(string[] reportOnly, string metric)
        {
            return reportOnly != null && Array.IndexOf(reportOnly, metric) >= 0;
        }

        /// <summary>Gating counters (batches, setpass, triangles) that are unavailable and not listed report-only. Empty when every gating counter is usable.</summary>
        public static List<string> GatingUnavailable(PerfReport report, string[] reportOnly)
        {
            var missing = new List<string>();
            if (!report.Batches.Available && !IsReportOnly(reportOnly, "batches")) missing.Add("batches");
            if (!report.SetPassCalls.Available && !IsReportOnly(reportOnly, "setpass")) missing.Add("setpass");
            if (!report.Triangles.Available && !IsReportOnly(reportOnly, "triangles")) missing.Add("triangles");
            return missing;
        }

        public static double Headroom(double baseline)
        {
            double tolerant = Math.Floor(baseline * (1.0 + Tolerance) + 1e-9);
            return Math.Max(tolerant, baseline + ToleranceFloor);
        }

        public static Limits RoomLimits(double baselineBatches, double baselineSetPass, string[] reportOnly = null)
        {
            return new Limits { MaxBatches = Headroom(baselineBatches), MaxSetPass = Headroom(baselineSetPass), ReportOnly = reportOnly };
        }

        public static Limits WingLimits()
        {
            return new Limits { MaxBatches = WingMaxBatches, MaxSetPass = double.PositiveInfinity, MaxTriangles = WingMaxTriangles };
        }

        /// <summary>The limits for a view, or null with no error for a report-only view (crew). Null with an error when a gated room view has no baseline.</summary>
        public static Limits LimitsFor(string view, IDictionary<string, Baseline> baseline, out string error)
        {
            error = null;
            if (Array.IndexOf(WingViews, view) >= 0) return WingLimits();
            if (Array.IndexOf(RoomViews, view) < 0) return null;
            Baseline b;
            if (baseline == null || !baseline.TryGetValue(view, out b))
            {
                error = view + ": no entry in the perf baseline";
                return null;
            }
            return RoomLimits(b.Batches, b.SetPassCalls, b.ReportOnly);
        }

        /// <summary>Failure lines, each naming the view and the metric. Empty when the view is within its limits.</summary>
        public static List<string> Evaluate(string view, PerfReport report, Limits limits)
        {
            var failures = new List<string>();
            if (report == null) { failures.Add(view + ": perf report missing"); return failures; }
            string mismatch = ViewMismatch(view, report);
            if (mismatch != null) { failures.Add(mismatch); return failures; }
            if (!IsReportOnly(limits.ReportOnly, "batches")) Gate(failures, view, "batches", report.Batches, limits.MaxBatches);
            if (!double.IsPositiveInfinity(limits.MaxSetPass) && !IsReportOnly(limits.ReportOnly, "setpass")) Gate(failures, view, "setpass", report.SetPassCalls, limits.MaxSetPass);
            if (limits.MaxTriangles.HasValue) Gate(failures, view, "triangles", report.Triangles, limits.MaxTriangles.Value);
            return failures;
        }

        /// <summary>Report-only views have no limits but still need a readable report for their own view; null when it has one, else a failure line.</summary>
        public static string ReportOnlyProblem(string view, PerfReport report, string readError)
        {
            if (readError != null) return view + ": " + readError;
            if (report == null) return view + ": perf report missing";
            return ViewMismatch(view, report);
        }

        /// <summary>Null when the report's view field names the view its file was loaded for; otherwise a failure naming that view.</summary>
        public static string ViewMismatch(string view, PerfReport report)
        {
            if (report == null || report.View == view) return null;
            return view + ": perf report view field is \"" + report.View + "\", expected \"" + view + "\"";
        }

        private static void Gate(List<string> failures, string view, string metric, PerfValue value, double max)
        {
            if (!value.Available) { failures.Add(view + " " + metric + ": counter unavailable"); return; }
            if (value.Value > max)
                failures.Add(view + " " + metric + ": " + value.Value.ToString("0.##", CultureInfo.InvariantCulture)
                    + " exceeds the limit " + max.ToString("0.##", CultureInfo.InvariantCulture));
        }
    }
}
