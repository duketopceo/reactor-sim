using System.Collections.Generic;
using Xunit;

namespace ReactorSim.Core.Tests
{
    // World rework U9: the budget evaluation PerfBudgetCheck applies to out/perf/*.json.
    public class PerfBudgetTests
    {
        private static PerfReport Report(string view, double batches, double setPass, double tris)
        {
            return new PerfReport
            {
                View = view, Frames = 300, FrameMsP50 = PerfValue.Of(2), FrameMsP95 = PerfValue.Of(3),
                Batches = PerfValue.Of(batches), SetPassCalls = PerfValue.Of(setPass), DrawCalls = PerfValue.Of(batches),
                Triangles = PerfValue.Of(tris), Vertices = PerfValue.Of(1000),
            };
        }

        private static readonly PerfBudget.Limits Room = PerfBudget.RoomLimits(1000, 400);
        private static readonly PerfBudget.Limits Wing = PerfBudget.WingLimits();

        [Fact]
        public void RoomViewPassesAtTheBaseline()
        {
            Assert.Empty(PerfBudget.Evaluate("seat", Report("seat", 1000, 400, 248626), Room));
        }

        [Fact]
        public void BatchesPassWithinFivePercentAndFailAbove()
        {
            Assert.Equal(1050, Room.MaxBatches);
            Assert.Empty(PerfBudget.Evaluate("seat", Report("seat", 1050, 400, 1), Room));
            var f = PerfBudget.Evaluate("seat", Report("seat", 1051, 400, 1), Room);
            var single = Assert.Single(f);
            Assert.Contains("seat", single);
            Assert.Contains("batches", single);
        }

        [Fact]
        public void SetPassPassesWithinFivePercentAndFailsAbove()
        {
            Assert.Equal(420, Room.MaxSetPass);
            Assert.Empty(PerfBudget.Evaluate("seat", Report("seat", 1, 420, 1), Room));
            Assert.Contains("setpass", Assert.Single(PerfBudget.Evaluate("seat", Report("seat", 1, 421, 1), Room)));
        }

        [Fact]
        public void SmallCountsGetAnAbsoluteFloor()
        {
            Assert.Equal(12, PerfBudget.RoomLimits(7, 7).MaxBatches);
            Assert.Equal(56, PerfBudget.RoomLimits(7, 51).MaxSetPass);
            Assert.Empty(PerfBudget.Evaluate("top", Report("top", 9, 55, 1), PerfBudget.RoomLimits(7, 51)));
            Assert.Contains("batches", Assert.Single(PerfBudget.Evaluate("top", Report("top", 13, 55, 1), PerfBudget.RoomLimits(7, 51))));
        }

        [Fact]
        public void ToleranceIsAtLeastTheMeasuredSpread()
        {
            // Largest relative run-to-run spread on a gated view over three runs, at baseline 43 batches and 38 SetPass calls (seat): 1 and 4 calls.
            Assert.True(PerfBudget.RoomLimits(43, 38).MaxBatches >= 43 + 1);
            Assert.True(PerfBudget.RoomLimits(43, 38).MaxSetPass >= 38 + 4);
            Assert.True(PerfBudget.Tolerance >= 0.05);
        }

        [Fact]
        public void FrameTimeIsRecordedButNeverFails()
        {
            var r = Report("seat", 1000, 400, 1);
            r.FrameMsP50 = PerfValue.Of(500);
            r.FrameMsP95 = PerfValue.Of(900);
            Assert.Empty(PerfBudget.Evaluate("seat", r, Room));
            var w = Report("lift", 100, 10, 1000);
            w.FrameMsP50 = PerfValue.Of(500);
            w.FrameMsP95 = PerfValue.Of(900);
            Assert.Empty(PerfBudget.Evaluate("lift", w, Wing));
        }

        [Fact]
        public void RoomViewsDoNotGateTriangles()
        {
            Assert.Empty(PerfBudget.Evaluate("stand", Report("stand", 1, 1, 9_000_000), Room));
        }

        [Fact]
        public void WingViewPassesAtTheTargetAndFailsOneOver()
        {
            Assert.Empty(PerfBudget.Evaluate("lift", Report("lift", 600, 10, 400000), Wing));
            Assert.Contains("batches", Assert.Single(PerfBudget.Evaluate("lift", Report("lift", 601, 10, 400000), Wing)));
            Assert.Contains("triangles", Assert.Single(PerfBudget.Evaluate("lift", Report("lift", 600, 10, 400001), Wing)));
        }

        [Fact]
        public void ReportWhoseViewFieldDisagreesWithItsFileFailsNamingTheView()
        {
            var f = PerfBudget.Evaluate("seat", Report("stand", 1, 1, 1), Room);
            Assert.Contains("seat", Assert.Single(f));
            Assert.Contains("stand", f[0]);
            Assert.Null(PerfBudget.ViewMismatch("seat", Report("seat", 1, 1, 1)));
            Assert.NotNull(PerfBudget.ViewMismatch("seat", Report("stand", 1, 1, 1)));
        }

        [Fact]
        public void ReportOnlyViewNeedsAReadableMatchingReport()
        {
            Assert.Null(PerfBudget.ReportOnlyProblem("crew", Report("crew", 1, 1, 1), null));
            var missing = PerfBudget.ReportOnlyProblem("crew", null, null);
            Assert.NotNull(missing);
            Assert.Contains("crew", missing);
            Assert.Contains("missing", missing);
            var unreadable = PerfBudget.ReportOnlyProblem("crew", null, "unreadable perf report x");
            Assert.Contains("unreadable", unreadable);
            Assert.NotNull(PerfBudget.ReportOnlyProblem("crew", Report("seat", 1, 1, 1), null));
        }

        [Fact]
        public void MissingReportFailsNamingTheView()
        {
            var f = PerfBudget.Evaluate("deck", null, Wing);
            var single = Assert.Single(f);
            Assert.Contains("deck", single);
            Assert.Contains("missing", single);
        }

        [Fact]
        public void UnavailableGatingCounterFails()
        {
            var r = Report("seat", 1, 1, 1);
            r.SetPassCalls = PerfValue.Unavailable;
            var f = PerfBudget.Evaluate("seat", r, Room);
            Assert.Contains("setpass", Assert.Single(f));
            r = Report("deck", 1, 1, 1);
            r.Triangles = PerfValue.Unavailable;
            Assert.Contains("triangles", Assert.Single(PerfBudget.Evaluate("deck", r, Wing)));
            r = Report("deck", 1, 1, 1);
            r.Batches = PerfValue.Unavailable;
            Assert.Contains("batches", Assert.Single(PerfBudget.Evaluate("deck", r, Wing)));
        }

        [Fact]
        public void UnavailableFrameTimeDoesNotFail()
        {
            var r = Report("seat", 1, 1, 1);
            r.FrameMsP95 = PerfValue.Unavailable;
            Assert.Empty(PerfBudget.Evaluate("seat", r, Room));
        }

        [Fact]
        public void LimitsForPicksTheRightGateForEveryCatalogView()
        {
            var baseline = new Dictionary<string, PerfBudget.Baseline>
            {
                { "seat", new PerfBudget.Baseline { Batches = 43, SetPassCalls = 38 } },
                { "stand", new PerfBudget.Baseline { Batches = 181, SetPassCalls = 42 } },
                { "top", new PerfBudget.Baseline { Batches = 7, SetPassCalls = 51 } },
                { "window-seat", new PerfBudget.Baseline { Batches = 134, SetPassCalls = 49 } },
                { "window-stand", new PerfBudget.Baseline { Batches = 71, SetPassCalls = 35 } },
                { "hall-deck", new PerfBudget.Baseline { Batches = 41, SetPassCalls = 31 } },
            };
            string err;
            foreach (string v in new[] { "seat", "stand", "top", "window-seat", "window-stand", "hall-deck" })
            {
                var l = PerfBudget.LimitsFor(v, baseline, out err);
                Assert.NotNull(l);
                Assert.Equal(PerfBudget.Headroom(baseline[v].Batches), l.MaxBatches);
                Assert.Equal(PerfBudget.Headroom(baseline[v].SetPassCalls), l.MaxSetPass);
                Assert.False(l.MaxTriangles.HasValue);
            }
            foreach (string v in new[] { "corridor", "lift-lobby", "lift", "deck", "turbine-entrance", "turbine-floor", "turbine-pump" })
            {
                var l = PerfBudget.LimitsFor(v, baseline, out err);
                Assert.Equal(600, l.MaxBatches);
                Assert.Equal(400000, l.MaxTriangles);
            }
            Assert.Null(PerfBudget.LimitsFor("crew", baseline, out err));   // report only
            Assert.Null(err);
        }

        [Fact]
        public void RoomViewWithoutABaselineEntryIsAnError()
        {
            string err;
            Assert.Null(PerfBudget.LimitsFor("seat", new Dictionary<string, PerfBudget.Baseline>(), out err));
            Assert.Contains("seat", err);
        }

        private static readonly string[] BatchesOnly = { "batches" };

        [Fact]
        public void ReportOnlyBatchesAreNotGatedButStillReported()
        {
            var limits = PerfBudget.RoomLimits(10, 60, BatchesOnly);
            var r = Report("top", 9999, 60, 1);
            Assert.Empty(PerfBudget.Evaluate("top", r, limits));
            Assert.True(r.Batches.Available);
            Assert.Equal(9999, r.Batches.Value);
            Assert.Contains("setpass", Assert.Single(PerfBudget.Evaluate("top", Report("top", 1, 66, 1), limits)));
        }

        [Fact]
        public void ViewWithoutReportOnlyStillGatesBatches()
        {
            var limits = PerfBudget.RoomLimits(10, 60);
            Assert.Contains("batches", Assert.Single(PerfBudget.Evaluate("top", Report("top", 16, 60, 1), limits)));
            Assert.Contains("batches", Assert.Single(PerfBudget.Evaluate("top", Report("top", 16, 60, 1), PerfBudget.RoomLimits(10, 60, new string[0]))));
        }

        [Fact]
        public void UnavailableReportOnlyBatchesDoNotFailButGatedOnesDo()
        {
            var r = Report("top", 1, 60, 1);
            r.Batches = PerfValue.Unavailable;
            Assert.Empty(PerfBudget.Evaluate("top", r, PerfBudget.RoomLimits(10, 60, BatchesOnly)));
            Assert.Contains("batches", Assert.Single(PerfBudget.Evaluate("top", r, PerfBudget.RoomLimits(10, 60))));
        }

        [Fact]
        public void GatingUnavailableListsOnlyGatedCounters()
        {
            var r = Report("top", 1, 1, 1);
            r.Batches = PerfValue.Unavailable;
            Assert.Equal(new[] { "batches" }, PerfBudget.GatingUnavailable(r, null));
            Assert.Empty(PerfBudget.GatingUnavailable(r, BatchesOnly));
            r.SetPassCalls = PerfValue.Unavailable;
            Assert.Equal(new[] { "setpass" }, PerfBudget.GatingUnavailable(r, BatchesOnly));
            r.Triangles = PerfValue.Unavailable;
            Assert.Equal(new[] { "setpass", "triangles" }, PerfBudget.GatingUnavailable(r, BatchesOnly));
        }

        [Fact]
        public void LimitsForCarriesTheBaselineReportOnlyList()
        {
            var baseline = new Dictionary<string, PerfBudget.Baseline>
            {
                { "top", new PerfBudget.Baseline { Batches = 10, SetPassCalls = 60, ReportOnly = BatchesOnly } },
                { "seat", new PerfBudget.Baseline { Batches = 10, SetPassCalls = 60 } },
            };
            string err;
            Assert.Empty(PerfBudget.Evaluate("top", Report("top", 500, 60, 1), PerfBudget.LimitsFor("top", baseline, out err)));
            Assert.Contains("batches", Assert.Single(PerfBudget.Evaluate("seat", Report("seat", 500, 60, 1), PerfBudget.LimitsFor("seat", baseline, out err))));
        }
    }
}
