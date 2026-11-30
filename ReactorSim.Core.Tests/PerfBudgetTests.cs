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

        private static readonly PerfBudget.Limits Room = PerfBudget.RoomLimits(1169, 1133);
        private static readonly PerfBudget.Limits Wing = PerfBudget.WingLimits();

        [Fact]
        public void RoomViewPassesAtTheBaseline()
        {
            Assert.Empty(PerfBudget.Evaluate("seat", Report("seat", 1169, 1133, 248626), Room));
        }

        [Fact]
        public void RoomViewFailsOneBatchOver()
        {
            var f = PerfBudget.Evaluate("seat", Report("seat", 1170, 1133, 1), Room);
            var single = Assert.Single(f);
            Assert.Contains("seat", single);
            Assert.Contains("batches", single);
        }

        [Fact]
        public void SetPassToleranceIsTenPercentAndAtLeastOne()
        {
            Assert.Equal(1246, PerfBudget.RoomLimits(1169, 1133).MaxSetPass);
            Assert.Equal(357, PerfBudget.RoomLimits(329, 325).MaxSetPass);
            Assert.Equal(2, PerfBudget.RoomLimits(10, 1).MaxSetPass);
            Assert.Empty(PerfBudget.Evaluate("window-stand", Report("window-stand", 329, 326, 1), PerfBudget.RoomLimits(329, 325)));
            var f = PerfBudget.Evaluate("seat", Report("seat", 1, 1247, 1), Room);
            Assert.Contains("setpass", Assert.Single(f));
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
                { "seat", new PerfBudget.Baseline { Batches = 1169, SetPassCalls = 1133 } },
                { "stand", new PerfBudget.Baseline { Batches = 4406, SetPassCalls = 4351 } },
                { "top", new PerfBudget.Baseline { Batches = 5362, SetPassCalls = 5266 } },
                { "window-seat", new PerfBudget.Baseline { Batches = 755, SetPassCalls = 734 } },
                { "window-stand", new PerfBudget.Baseline { Batches = 329, SetPassCalls = 325 } },
                { "hall-deck", new PerfBudget.Baseline { Batches = 99, SetPassCalls = 102 } },
            };
            string err;
            foreach (string v in new[] { "seat", "stand", "top", "window-seat", "window-stand", "hall-deck" })
            {
                var l = PerfBudget.LimitsFor(v, baseline, out err);
                Assert.NotNull(l);
                Assert.Equal(baseline[v].Batches, l.MaxBatches);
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
    }
}
