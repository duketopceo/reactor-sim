using System;
using System.Collections.Generic;
using Xunit;

namespace ReactorSim.Tests
{
    public class FeedPumpTests
    {
        private const double TickSeconds = 5.0;

        private static Simulation FullPower()
        {
            var sim = new Simulation();
            sim.LoadScenarioPreset("full-power");
            return sim;
        }

        private static void Ticks(Simulation sim, int n)
        {
            for (int i = 0; i < n; i++) sim.Tick();
        }

        // Runs until the predicate holds; returns the sim seconds taken, or -1 when the limit is reached first.
        private static double RunUntil(Simulation sim, Func<Simulation, bool> done, double limitSeconds)
        {
            double start = sim.SimSeconds;
            while (sim.SimSeconds - start < limitSeconds)
            {
                sim.Tick();
                if (done(sim)) return sim.SimSeconds - start;
            }
            return -1.0;
        }

        private static IntentLogEntry LastLog(Simulation sim)
        {
            var log = sim.GetIntentLogSnapshot();
            return log[log.Count - 1];
        }

        // ---- Equipment and lineup (R1) ----

        [Fact]
        public void EquipmentIds_AreStable_AndInFixedOrder()
        {
            Assert.Equal(3, FeedPumps.Count);
            Assert.Equal("equip.feed_pump_a", FeedPumps.EquipmentIds[0]);
            Assert.Equal("equip.feed_pump_b", FeedPumps.EquipmentIds[1]);
            Assert.Equal("equip.feed_pump_c", FeedPumps.EquipmentIds[2]);
            Assert.Equal(0, FeedPumps.IndexOf("equip.feed_pump_a"));
            Assert.Equal(2, FeedPumps.IndexOf("equip.feed_pump_c"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("equip.feed_pump_d")]
        [InlineData("EQUIP.FEED_PUMP_A")]
        [InlineData("equip.feed_pump_group")]
        public void IndexOf_UnknownId_IsMinusOne(string id)
        {
            Assert.Equal(-1, FeedPumps.IndexOf(id));
        }

        [Fact]
        public void DefaultLineup_AAndCRun_BIsStandby_AndTwoPumpsCoverFullPowerFeed()
        {
            var p = new Plant();
            Assert.True(p.Pumps.IsRunning(0));
            Assert.False(p.Pumps.IsRunning(1));
            Assert.True(p.Pumps.IsRunning(2));
            Assert.Equal(FeedPumpState.Standby, p.Pumps.StateOf(1));
            Assert.Equal(FeedPumps.RatedCapacityFrac, p.Pumps.CapacityFrac(0));
            Assert.Equal(0.0, p.Pumps.CapacityFrac(1));
            Assert.Equal(2.0 * FeedPumps.RatedCapacityFrac, p.Pumps.TotalRunningCapacityFrac);
            Assert.True(p.Pumps.TotalRunningCapacityFrac >= 1.0);
            Assert.False(p.Pumps.IsFaulted(0));
            Assert.False(p.Pumps.IsTripped(0));
            Assert.Equal(0, p.Pumps.RepairCount);
        }

        [Fact]
        public void RatedCapacity_HasHeadroomOverTheHighestExistingFeedDemand()
        {
            // Risks row 1: the steam-demand-1.2 run feeds up to 1.05 of full-power feed; two healthy pumps must cover it.
            Assert.True(2.0 * FeedPumps.RatedCapacityFrac > 1.05);
            Assert.True(FeedPumps.RatedCapacityFrac >= 0.5);
        }

        // ---- Fault progression (R2, R3, AE1) ----

        [Fact]
        public void Injection_AtFullPower_RaisesVibration_FallsCapacity_AndStarvesTheSteamGenerator()
        {
            var sim = FullPower();
            double healthyLevel = sim.Plant.Thermal.SecondaryLevelFrac;
            sim.EnqueueIntent(PlantIntent.InjectPumpFault("equip.feed_pump_a"));
            sim.Tick();
            Assert.False(LastLog(sim).Rejected);
            Assert.True(sim.Plant.Pumps.IsFaulted(0));
            Assert.Equal(FeedPumpState.Faulted, sim.Plant.Pumps.StateOf(0));

            double vib0 = sim.Plant.Pumps.VibrationMmS(0);
            double cap0 = sim.Plant.Pumps.CapacityFrac(0);
            Ticks(sim, 24); // two sim minutes
            Assert.True(sim.Plant.Pumps.VibrationMmS(0) > vib0);
            Assert.True(sim.Plant.Pumps.CapacityFrac(0) < cap0);

            double t = RunUntil(sim, s => s.Plant.Thermal.SecondaryLevelFrac < 0.25, 2.0 * 3600.0);
            Assert.True(t > 0.0, "SG level never crossed 0.25");
            Assert.InRange(sim.SimSeconds / 60.0, 35.0, 50.0); // tuned: about 42 sim minutes
            Assert.True(sim.Plant.Thermal.SecondaryLevelFrac < healthyLevel);
            Assert.True(sim.Plant.Thermal.FeedwaterDeliveredFrac < 0.96, "delivered feed must fall below full-power demand");
        }

        [Fact]
        public void FaultedPump_AlarmsOnHighVibration_BeforeItTrips()
        {
            var sim = FullPower();
            sim.EnqueueIntent(PlantIntent.InjectPumpFault("equip.feed_pump_a"));
            sim.Tick();
            Assert.False(sim.Plant.Pumps.IsHighVibration(0));
            double t = RunUntil(sim, s => s.Plant.Pumps.IsHighVibration(0), 3600.0);
            Assert.True(t > 0.0);
            Assert.False(sim.Plant.Pumps.IsTripped(0));
            Assert.True(sim.Plant.Pumps.VibrationMmS(0) >= FeedPumps.HighVibrationAlarmMmS);
            Assert.True(sim.Plant.Pumps.VibrationMmS(0) < FeedPumps.HighVibrationTripMmS);
        }

        [Fact]
        public void VibrationAtTheTripThreshold_LatchesTheTrip_AndStopsThePump()
        {
            var sim = FullPower();
            sim.EnqueueIntent(PlantIntent.InjectPumpFault("equip.feed_pump_a"));
            double t = RunUntil(sim, s => s.Plant.Pumps.IsTripped(0), 3600.0);
            Assert.True(t > 0.0, "pump A never tripped");
            Assert.Equal(FeedPumpState.Stopped, sim.Plant.Pumps.StateOf(0));
            Assert.False(sim.Plant.Pumps.IsRunning(0));
            Assert.Equal(0.0, sim.Plant.Pumps.CapacityFrac(0));
            Assert.True(sim.Plant.Pumps.IsFaulted(0));
            Ticks(sim, 120);
            Assert.True(sim.Plant.Pumps.IsTripped(0));
            Assert.False(sim.Plant.Pumps.TryStart(0));
            Assert.Equal(FeedPumpState.Stopped, sim.Plant.Pumps.StateOf(0));
        }

        [Fact]
        public void StoppingAFaultedPump_StopsTheDamage_AndKeepsTheFault()
        {
            var sim = FullPower();
            sim.EnqueueIntent(PlantIntent.InjectPumpFault("equip.feed_pump_a"));
            Ticks(sim, 24);
            Assert.True(sim.Plant.Pumps.TryStop(0));
            Assert.Equal(FeedPumpState.Stopped, sim.Plant.Pumps.StateOf(0));
            double condition = sim.Plant.Pumps.Condition(0);
            Ticks(sim, 240);
            Assert.Equal(condition, sim.Plant.Pumps.Condition(0));
            Assert.Equal(0.0, sim.Plant.Pumps.VibrationMmS(0));
            Assert.True(sim.Plant.Pumps.IsFaulted(0));
            Assert.False(sim.Plant.Pumps.IsTripped(0));
            Assert.False(sim.Plant.Pumps.TryStart(0)); // faulted and not repaired
        }

        [Fact]
        public void MildSeverity_ProgressesSlowerThanFullSeverity()
        {
            var full = FullPower();
            full.EnqueueIntent(PlantIntent.InjectPumpFault("equip.feed_pump_a", 1.0));
            var mild = FullPower();
            mild.EnqueueIntent(PlantIntent.InjectPumpFault("equip.feed_pump_a", FeedPumps.MildFaultSeverity));
            double tFull = RunUntil(full, s => s.Plant.Pumps.IsHighVibration(0), 7200.0);
            double tMild = RunUntil(mild, s => s.Plant.Pumps.IsHighVibration(0), 7200.0);
            Assert.True(tFull > 0.0 && tMild > tFull);
        }

        // ---- Capacity ceiling (KTD1, AE8) ----

        [Fact]
        public void RaisingTheFeedwaterSetpoint_DoesNotRestoreDelivery_ButStartingBDoes()
        {
            var raised = FullPower();
            raised.EnqueueIntent(PlantIntent.InjectPumpFault("equip.feed_pump_a"));
            raised.EnqueueIntent(PlantIntent.SetFeedwater(2.0));
            Assert.True(RunUntil(raised, s => s.Plant.Pumps.IsTripped(0), 3600.0) > 0.0);
            Ticks(raised, 12);
            double ceiling = raised.Plant.Pumps.TotalRunningCapacityFrac;
            Assert.Equal(FeedPumps.RatedCapacityFrac, ceiling);
            Assert.True(raised.Plant.Thermal.FeedwaterDeliveredFrac <= ceiling + 1e-9);
            Assert.True(raised.Plant.Thermal.FeedwaterDeliveredFrac < 0.96);
            double levelBefore = raised.Plant.Thermal.SecondaryLevelFrac;
            Ticks(raised, 120);
            Assert.True(raised.Plant.Thermal.SecondaryLevelFrac < levelBefore);

            Assert.True(raised.Plant.Pumps.TryStart(1));
            Assert.Equal(FeedPumpState.Running, raised.Plant.Pumps.StateOf(1));
            Ticks(raised, 12);
            Assert.True(raised.Plant.Thermal.FeedwaterDeliveredFrac > ceiling);
            double levelAfterStart = raised.Plant.Thermal.SecondaryLevelFrac;
            Ticks(raised, 720);
            Assert.True(raised.Plant.Thermal.SecondaryLevelFrac > levelAfterStart);
        }

        [Fact]
        public void TotalRunningCapacity_SumsOnlyRunningPumps()
        {
            var p = new Plant();
            Assert.True(p.Pumps.TryStop(2));
            Assert.Equal(FeedPumps.RatedCapacityFrac, p.Pumps.TotalRunningCapacityFrac);
            Assert.True(p.Pumps.TryStart(1));
            Assert.True(p.Pumps.TryStart(2));
            Assert.Equal(3.0 * FeedPumps.RatedCapacityFrac, p.Pumps.TotalRunningCapacityFrac);
        }

        [Fact]
        public void AllPumpsStopped_FeedsNothing_AndStartRestoresIt()
        {
            var sim = FullPower();
            Assert.True(sim.Plant.Pumps.TryStop(0));
            Assert.True(sim.Plant.Pumps.TryStop(2));
            Ticks(sim, 12);
            Assert.Equal(0.0, sim.Plant.Thermal.FeedwaterDeliveredFrac);
            Assert.True(sim.Plant.Pumps.TryStart(0));
            Ticks(sim, 12);
            Assert.True(sim.Plant.Thermal.FeedwaterDeliveredFrac > 0.0);
        }

        [Fact]
        public void StartAndStop_RefuseWrongStates_AndBadIndexes()
        {
            var p = new Plant();
            Assert.False(p.Pumps.TryStart(0));  // already running
            Assert.False(p.Pumps.TryStop(1));   // standby is not running
            Assert.False(p.Pumps.TryStart(-1));
            Assert.False(p.Pumps.TryStart(3));
            Assert.False(p.Pumps.TryStop(-1));
            Assert.False(p.Pumps.TryStop(3));
        }

        // ---- Chaos-class injection intent (R4) ----

        [Fact]
        public void InjectPumpFault_IsAChaosIntent_AndSerializesByName()
        {
            var intent = PlantIntent.InjectPumpFault("equip.feed_pump_a", 0.5, "x");
            Assert.Equal(IntentClass.Chaos, intent.Class);
            Assert.Contains("\"kind\":\"InjectPumpFault\"", intent.ToJson());
            var back = PlantIntent.FromJson(intent.ToJson());
            Assert.Equal(IntentKind.InjectPumpFault, back.Kind);
            Assert.Equal("equip.feed_pump_a", back.Target);
            Assert.Equal(0.5, back.Value);
        }

        [Fact]
        public void Injection_OnAFaultedPump_IsRejectedAndLogged_AndChangesNothing()
        {
            var sim = FullPower();
            sim.EnqueueIntent(PlantIntent.InjectPumpFault("equip.feed_pump_a"));
            Ticks(sim, 12);
            double vib = sim.Plant.Pumps.VibrationMmS(0);
            double condition = sim.Plant.Pumps.Condition(0);
            sim.EnqueueIntent(PlantIntent.InjectPumpFault("equip.feed_pump_a", 2.0));
            sim.Tick();
            Assert.True(LastLog(sim).Rejected);
            Assert.Equal(IntentKind.InjectPumpFault, LastLog(sim).Intent.Kind);
            Assert.Equal(IntentClass.Chaos, LastLog(sim).Class);
            Assert.True(sim.Plant.Pumps.VibrationMmS(0) > vib); // still on the original fault curve
            Assert.True(sim.Plant.Pumps.Condition(0) < condition);
            Assert.Equal(1.0, sim.Plant.Pumps.FaultSeverity(0));
        }

        [Fact]
        public void Injection_OnAStoppedPump_IsRejectedAndLogged()
        {
            var sim = FullPower();
            Assert.True(sim.Plant.Pumps.TryStop(0));
            sim.EnqueueIntent(PlantIntent.InjectPumpFault("equip.feed_pump_a"));
            sim.Tick();
            Assert.True(LastLog(sim).Rejected);
            Assert.False(sim.Plant.Pumps.IsFaulted(0));
            Assert.Equal(FeedPumpState.Stopped, sim.Plant.Pumps.StateOf(0));
        }

        [Fact]
        public void Injection_OnATrippedPump_IsRejected()
        {
            var sim = FullPower();
            sim.EnqueueIntent(PlantIntent.InjectPumpFault("equip.feed_pump_a"));
            Assert.True(RunUntil(sim, s => s.Plant.Pumps.IsTripped(0), 3600.0) > 0.0);
            sim.EnqueueIntent(PlantIntent.InjectPumpFault("equip.feed_pump_a"));
            sim.Tick();
            Assert.True(LastLog(sim).Rejected);
        }

        [Theory]
        [InlineData("equip.feed_pump_b")]
        [InlineData("equip.feed_pump_c")]
        [InlineData("equip.feed_pump_group")]
        [InlineData("nonsense")]
        [InlineData("")]
        public void Injection_OnAnyOtherTarget_IsRejected_AndNothingFaults(string target)
        {
            var sim = FullPower();
            sim.EnqueueIntent(PlantIntent.InjectPumpFault(target));
            sim.Tick();
            Assert.True(LastLog(sim).Rejected);
            for (int i = 0; i < FeedPumps.Count; i++) Assert.False(sim.Plant.Pumps.IsFaulted(i));
        }

        [Fact]
        public void Injection_SeverityIsClamped_AndZeroMeansFull()
        {
            var a = FullPower();
            a.EnqueueIntent(PlantIntent.InjectPumpFault("equip.feed_pump_a", 0.0));
            a.Tick();
            Assert.Equal(1.0, a.Plant.Pumps.FaultSeverity(0));
            var b = FullPower();
            b.EnqueueIntent(PlantIntent.InjectPumpFault("equip.feed_pump_a", 1000.0));
            b.Tick();
            Assert.Equal(FeedPumps.MaxFaultSeverity, b.Plant.Pumps.FaultSeverity(0));
            var c = FullPower();
            c.EnqueueIntent(PlantIntent.InjectPumpFault("equip.feed_pump_a", -3.0));
            c.Tick();
            Assert.Equal(1.0, c.Plant.Pumps.FaultSeverity(0));
        }

        // ---- Snapshot (R13) ----

        [Fact]
        public void SnapshotWithoutPumpKeys_RestoresHealthyPumpsInTheDefaultLineup()
        {
            var p = new Plant();
            p.Pumps.TryStop(2);
            p.RestoreState(PlantSnapshot.FromJson("{\"power\":0.5,\"primaryTempC\":290}"));
            Assert.Equal(FeedPumpState.Running, p.Pumps.StateOf(0));
            Assert.Equal(FeedPumpState.Standby, p.Pumps.StateOf(1));
            Assert.Equal(FeedPumpState.Running, p.Pumps.StateOf(2));
            for (int i = 0; i < FeedPumps.Count; i++)
            {
                Assert.False(p.Pumps.IsFaulted(i));
                Assert.False(p.Pumps.IsTripped(i));
                Assert.Equal(1.0, p.Pumps.Condition(i));
            }
            Assert.Equal(0, p.Pumps.RepairCount);
            Assert.False(p.FaultSchedule.Enabled);
        }

        [Fact]
        public void UnknownStateValue_RestoresPumpAAsStoppedAndFaulted()
        {
            var p = new Plant();
            var snap = PlantSnapshot.FromJson("{\"pumpState\":[99,9,0]}");
            p.RestoreState(snap);
            Assert.Equal(FeedPumpState.Stopped, p.Pumps.StateOf(0));
            Assert.True(p.Pumps.IsFaulted(0));
            Assert.False(p.Pumps.IsRunning(0));
            Assert.Equal(FeedPumpState.Standby, p.Pumps.StateOf(1));
            Assert.Equal(FeedPumpState.Running, p.Pumps.StateOf(2));
        }

        [Theory]
        [InlineData("-1")]
        [InlineData("1.5")]
        [InlineData("10")]
        [InlineData("1e9")]
        public void OtherUnknownStateValues_AlsoFailClosed(string value)
        {
            var p = new Plant();
            p.RestoreState(PlantSnapshot.FromJson("{\"pumpState\":[0,9," + value + "]}"));
            Assert.Equal(FeedPumpState.Stopped, p.Pumps.StateOf(2));
            Assert.True(p.Pumps.IsFaulted(2));
        }

        [Fact]
        public void ShortAndNullArrays_FallBackToDefaultsPerPump()
        {
            var s = new PlantSnapshot();
            s.PumpState = new double[] { (double)FeedPumpState.Stopped };
            s.PumpCondition = null;
            s.PumpVibrationMmS = null;
            var p = new Plant();
            p.RestoreState(s);
            Assert.Equal(FeedPumpState.Stopped, p.Pumps.StateOf(0));
            Assert.Equal(FeedPumpState.Standby, p.Pumps.StateOf(1));
            Assert.Equal(FeedPumpState.Running, p.Pumps.StateOf(2));
            Assert.Equal(1.0, p.Pumps.Condition(0));
        }

        [Fact]
        public void NonFiniteAndOutOfRangeValues_AreSanitizedOnRestore()
        {
            var s = new PlantSnapshot();
            s.PumpCondition = new double[] { double.NaN, 5.0, -2.0 };
            s.PumpVibrationMmS = new double[] { double.PositiveInfinity, double.NaN, -4.0 };
            s.PumpFaultSeverity = new double[] { double.NaN, 99.0, 0.0 };
            s.PumpRepairCount = -7;
            s.FaultScheduleArmedSeconds = double.NaN;
            var p = new Plant();
            p.RestoreState(s);
            for (int i = 0; i < FeedPumps.Count; i++)
            {
                Assert.InRange(p.Pumps.Condition(i), 0.0, 1.0);
                Assert.InRange(p.Pumps.VibrationMmS(i), 0.0, FeedPumps.MaxVibrationMmS);
                Assert.InRange(p.Pumps.FaultSeverity(i), FeedPumps.MinFaultSeverity, FeedPumps.MaxFaultSeverity);
            }
            Assert.Equal(0, p.Pumps.RepairCount);
            Assert.Equal(0.0, p.FaultSchedule.ArmedSeconds);
        }

        [Fact]
        public void ActiveFault_SurvivesCaptureJsonAndRestore_AndResumesBitIdentically()
        {
            var a = FullPower();
            a.Plant.FaultSchedule.Enabled = true;
            a.Plant.FaultSchedule.Seed = 77;
            a.EnqueueIntent(PlantIntent.InjectPumpFault("equip.feed_pump_a", 0.7));
            Ticks(a, 60);
            Assert.True(a.Plant.Pumps.TryStart(1));
            string mid = a.Plant.CaptureState(a.SimSeconds).ToJson();
            Ticks(a, 120);

            var b = new Simulation();
            b.Plant.RestoreState(PlantSnapshot.FromJson(mid));
            Assert.Equal(FeedPumpState.Faulted, b.Plant.Pumps.StateOf(0));
            Assert.Equal(FeedPumpState.Running, b.Plant.Pumps.StateOf(1));
            Assert.Equal(0.7, b.Plant.Pumps.FaultSeverity(0));
            Assert.True(b.Plant.FaultSchedule.Enabled);
            Assert.Equal(77, b.Plant.FaultSchedule.Seed);
            Ticks(b, 120);
            Assert.Equal(a.Plant.CaptureState(0).ToJson(), b.Plant.CaptureState(0).ToJson());
        }

        [Fact]
        public void TrippedPump_SurvivesCaptureJsonAndRestore()
        {
            var sim = FullPower();
            sim.EnqueueIntent(PlantIntent.InjectPumpFault("equip.feed_pump_a"));
            Assert.True(RunUntil(sim, s => s.Plant.Pumps.IsTripped(0), 3600.0) > 0.0);
            var p = new Plant();
            p.RestoreState(PlantSnapshot.FromJson(sim.CaptureSnapshot().ToJson()));
            Assert.True(p.Pumps.IsTripped(0));
            Assert.True(p.Pumps.IsFaulted(0));
            Assert.Equal(FeedPumpState.Stopped, p.Pumps.StateOf(0));
            Assert.Equal(sim.Plant.Pumps.RepairCount, p.Pumps.RepairCount);
        }

        // ---- Preset reset (R14) ----

        [Fact]
        public void PresetLoad_ClearsFault_Trip_Condition_AndLineup()
        {
            var sim = FullPower();
            sim.Plant.FaultSchedule.Enabled = true;
            sim.Plant.FaultSchedule.Seed = 9;
            sim.EnqueueIntent(PlantIntent.InjectPumpFault("equip.feed_pump_a"));
            Assert.True(RunUntil(sim, s => s.Plant.Pumps.IsTripped(0), 3600.0) > 0.0);
            sim.Plant.Pumps.TryStart(1);
            sim.Plant.Pumps.TryStop(2);
            sim.Plant.CompletePumpRepair(0);
            Assert.Equal(1, sim.Plant.Pumps.RepairCount);

            sim.LoadScenarioPreset("full-power");
            Assert.Equal(FeedPumpState.Running, sim.Plant.Pumps.StateOf(0));
            Assert.Equal(FeedPumpState.Standby, sim.Plant.Pumps.StateOf(1));
            Assert.Equal(FeedPumpState.Running, sim.Plant.Pumps.StateOf(2));
            for (int i = 0; i < FeedPumps.Count; i++)
            {
                Assert.False(sim.Plant.Pumps.IsFaulted(i));
                Assert.False(sim.Plant.Pumps.IsTripped(i));
                Assert.Equal(1.0, sim.Plant.Pumps.Condition(i));
            }
            Assert.Equal(0, sim.Plant.Pumps.RepairCount);
            Assert.Equal(0.0, sim.Plant.FaultSchedule.ArmedSeconds);
            Assert.Equal(2.0 * FeedPumps.RatedCapacityFrac, sim.Plant.Thermal.FeedPumpCapacityFrac);
        }

        [Theory]
        [InlineData("cold-shutdown")]
        [InlineData("hot-standby")]
        [InlineData("xenon-pit")]
        public void EveryPreset_ResetsThePumps(string preset)
        {
            var sim = FullPower();
            sim.Plant.Pumps.TryStop(0);
            sim.LoadScenarioPreset(preset);
            Assert.Equal(FeedPumpState.Running, sim.Plant.Pumps.StateOf(0));
        }

        [Fact]
        public void CompletePumpRepair_RestoresHealth_ClearsTheTrip_AndCountsTheRepair()
        {
            var sim = FullPower();
            sim.EnqueueIntent(PlantIntent.InjectPumpFault("equip.feed_pump_a"));
            Assert.True(RunUntil(sim, s => s.Plant.Pumps.IsTripped(0), 3600.0) > 0.0);
            Assert.True(sim.Plant.CompletePumpRepair(0));
            Assert.False(sim.Plant.Pumps.IsFaulted(0));
            Assert.False(sim.Plant.Pumps.IsTripped(0));
            Assert.Equal(1.0, sim.Plant.Pumps.Condition(0));
            Assert.Equal(1, sim.Plant.Pumps.RepairCount);
            Assert.True(sim.Plant.Pumps.TryStart(0));
            Assert.Equal(FeedPumpState.Running, sim.Plant.Pumps.StateOf(0));
            Assert.Equal(FeedPumps.RatedCapacityFrac, sim.Plant.Pumps.CapacityFrac(0));
            Assert.False(sim.Plant.CompletePumpRepair(7));
        }

        // ---- Free-play schedule (R18, KTD14) ----

        [Fact]
        public void Schedule_SameSeedAndRepairCount_GiveTheSameDueTime()
        {
            Assert.Equal(FaultSchedule.DueSeconds(5, 0), FaultSchedule.DueSeconds(5, 0));
            Assert.Equal(FaultSchedule.DueSeconds(12345, 3), FaultSchedule.DueSeconds(12345, 3));
        }

        [Fact]
        public void Schedule_DueTimeVariesWithSeedAndRepairCount()
        {
            var bySeed = new HashSet<double>();
            var byCount = new HashSet<double>();
            for (int i = 0; i < 16; i++)
            {
                bySeed.Add(FaultSchedule.DueSeconds(i, 0));
                byCount.Add(FaultSchedule.DueSeconds(1, i));
            }
            Assert.True(bySeed.Count > 8);
            Assert.True(byCount.Count > 8);
        }

        [Fact]
        public void Schedule_DueTimeNeverUndercutsTheMinimumHealthyInterval()
        {
            for (int seed = -50; seed < 50; seed++)
            {
                for (int repairs = 0; repairs < 20; repairs++)
                {
                    double due = FaultSchedule.DueSeconds(seed, repairs);
                    Assert.True(due >= FaultSchedule.MinHealthyIntervalSeconds);
                    Assert.True(due < FaultSchedule.MinHealthyIntervalSeconds + FaultSchedule.WindowSeconds);
                }
            }
            Assert.True(FaultSchedule.DueSeconds(int.MinValue, int.MaxValue) >= FaultSchedule.MinHealthyIntervalSeconds);
        }

        [Fact]
        public void Schedule_Disabled_NeverFires()
        {
            var sched = new FaultSchedule();
            bool fired = false;
            for (int i = 0; i < 100000; i++) fired |= sched.Advance(60.0, true, 1.0, 0);
            Assert.False(fired);
            Assert.Equal(0.0, sched.ArmedSeconds);
        }

        [Fact]
        public void Schedule_DoesNotFireBeforeTheMinimumHealthyInterval()
        {
            var sched = new FaultSchedule { Enabled = true, Seed = 3 };
            double elapsed = 0.0;
            while (!sched.Advance(1.0, true, 1.0, 0))
            {
                elapsed += 1.0;
                Assert.True(elapsed < 100000.0);
            }
            Assert.True(elapsed + 1.0 >= FaultSchedule.MinHealthyIntervalSeconds);
        }

        [Fact]
        public void Schedule_OnlyCountsTimeWhileFeedIsAboveTheArmingThreshold()
        {
            var sched = new FaultSchedule { Enabled = true, Seed = 3 };
            double low = FaultSchedule.ArmingDeliveredFeedFrac - 0.01;
            for (int i = 0; i < 100000; i++) Assert.False(sched.Advance(60.0, true, low, 0));
            Assert.Equal(0.0, sched.ArmedSeconds);
            sched.Advance(60.0, true, FaultSchedule.ArmingDeliveredFeedFrac + 0.01, 0);
            Assert.Equal(60.0, sched.ArmedSeconds);
        }

        [Fact]
        public void Schedule_DoesNotCountWhilePumpAIsNotHealthyAndRunning()
        {
            var sched = new FaultSchedule { Enabled = true, Seed = 3 };
            for (int i = 0; i < 1000; i++) Assert.False(sched.Advance(60.0, false, 1.0, 0));
            Assert.Equal(0.0, sched.ArmedSeconds);
        }

        [Fact]
        public void Schedule_ASkippedInjectionDoesNotAdvanceIt()
        {
            var sched = new FaultSchedule { Enabled = true, Seed = 3 };
            double due = FaultSchedule.DueSeconds(3, 0);
            Assert.True(sched.Advance(due + 500.0, true, 1.0, 0));
            double armed = sched.ArmedSeconds;
            Assert.Equal(due, armed);
            Assert.True(sched.Advance(60.0, true, 1.0, 0)); // still due: the caller skipped the injection
            Assert.Equal(armed, sched.ArmedSeconds);
            sched.NoteInjected();
            Assert.Equal(0.0, sched.ArmedSeconds);
            Assert.False(sched.Advance(60.0, true, 1.0, 0));
        }

        [Fact]
        public void Schedule_UsesTheRepairCountForTheNextDueTime()
        {
            int seed = 11;
            double due1 = FaultSchedule.DueSeconds(seed, 1);
            Assert.NotEqual(FaultSchedule.DueSeconds(seed, 0), due1);
            var sched = new FaultSchedule { Enabled = true, Seed = seed };
            Assert.False(sched.Advance(due1 - 1.0, true, 1.0, 1));
            Assert.True(sched.Advance(1.0, true, 1.0, 1));
        }

        [Fact]
        public void Schedule_InTheLivePlant_FaultsPumpAAtItsDueTime_AndNeverInColdShutdown()
        {
            var sim = FullPower();
            sim.Plant.FaultSchedule.Enabled = true;
            sim.Plant.FaultSchedule.Seed = 21;
            double due = FaultSchedule.DueSeconds(21, 0);
            double t = RunUntil(sim, s => s.Plant.Pumps.IsFaulted(0), due + 600.0);
            Assert.True(t > 0.0, "scheduled fault never fired");
            Assert.InRange(t, due - 1.0, due + 2.0 * TickSeconds);
            Assert.Equal(0.0, sim.Plant.FaultSchedule.ArmedSeconds);

            var cold = new Simulation();
            cold.LoadScenarioPreset("cold-shutdown");
            cold.Plant.FaultSchedule.Enabled = true;
            cold.Plant.FaultSchedule.Seed = 21;
            Ticks(cold, (int)((FaultSchedule.MinHealthyIntervalSeconds + FaultSchedule.WindowSeconds) / TickSeconds) + 100);
            Assert.False(cold.Plant.Pumps.IsFaulted(0));
        }

        [Fact]
        public void Schedule_AfterARepair_HonorsTheMinimumHealthyInterval()
        {
            var sim = FullPower();
            sim.Plant.FaultSchedule.Enabled = true;
            sim.Plant.FaultSchedule.Seed = 21;
            Assert.True(RunUntil(sim, s => s.Plant.Pumps.IsFaulted(0), 20000.0) > 0.0);
            Assert.True(sim.Plant.CompletePumpRepair(0));
            double repairedAt = sim.SimSeconds;
            double t = RunUntil(sim, s => s.Plant.Pumps.IsFaulted(0), 20000.0);
            Assert.True(t > 0.0);
            Assert.True(sim.SimSeconds - repairedAt >= FaultSchedule.MinHealthyIntervalSeconds);
        }

        [Fact]
        public void Schedule_DefaultsToDisabled_AndNeverFaultsAFreshPlant()
        {
            var sim = FullPower();
            Assert.False(sim.Plant.FaultSchedule.Enabled);
            Ticks(sim, 2000);
            Assert.False(sim.Plant.Pumps.IsFaulted(0));
        }

        [Fact]
        public void NullPumpState_UsesDefaultLineup_AndDoesNotReadNextArray()
        {
            var snap = PlantSnapshot.FromJson("{\"pumpState\": null, \"pumpVibrationMmS\":[1,0,1]}");
            var p = new Plant();
            p.RestoreState(snap);
            Assert.Equal(FeedPumpState.Running, p.Pumps.StateOf(0));
            Assert.Equal(FeedPumpState.Standby, p.Pumps.StateOf(1));
            Assert.Equal(FeedPumpState.Running, p.Pumps.StateOf(2));
            Assert.Equal(3, snap.PumpState.Length);
            Assert.Equal((double)(int)FeedPumpState.Standby, snap.PumpState[1]);
        }

        [Fact]
        public void InvalidEntriesInPumpState_FailClosed_NotRunning()
        {
            var p = new Plant();
            p.RestoreState(PlantSnapshot.FromJson("{\"pumpState\":[null,9,0]}"));
            Assert.Equal(FeedPumpState.Stopped, p.Pumps.StateOf(0));
            Assert.True(p.Pumps.IsFaulted(0));
            Assert.False(p.Pumps.IsRunning(0));
            Assert.Equal(FeedPumpState.Standby, p.Pumps.StateOf(1));
            Assert.Equal(FeedPumpState.Running, p.Pumps.StateOf(2));

            var q = new Plant();
            q.RestoreState(PlantSnapshot.FromJson("{\"pumpState\":[\"x\",9,0]}"));
            Assert.Equal(FeedPumpState.Stopped, q.Pumps.StateOf(0));
            Assert.True(q.Pumps.IsFaulted(0));
        }

        [Fact]
        public void TopLevelStringPumpState_DoesNotReadNextArray_AndKeepsDefaults()
        {
            var snap = PlantSnapshot.FromJson("{\"pumpState\":\"x\",\"pumpVibrationMmS\":[1,0,1]}");
            Assert.Equal(3, snap.PumpState.Length);
            Assert.Equal((double)(int)FeedPumpState.Standby, snap.PumpState[1]);
            Assert.Equal(1.0, snap.PumpVibrationMmS[0]);
            var p = new Plant();
            p.RestoreState(snap);
            Assert.Equal(FeedPumpState.Running, p.Pumps.StateOf(0));
            Assert.Equal(FeedPumpState.Standby, p.Pumps.StateOf(1));
            Assert.Equal(FeedPumpState.Running, p.Pumps.StateOf(2));
        }

        [Fact]
        public void UnterminatedPumpStateArray_FailsEveryPumpClosed()
        {
            var snap = PlantSnapshot.FromJson("{\"pumpState\":[0,9");
            Assert.Equal(FeedPumps.Count, snap.PumpState.Length);
            Assert.All(snap.PumpState, v => Assert.True(double.IsNaN(v)));
            var p = new Plant();
            p.RestoreState(snap);
            for (int i = 0; i < FeedPumps.Count; i++)
            {
                Assert.Equal(FeedPumpState.Stopped, p.Pumps.StateOf(i));
                Assert.True(p.Pumps.IsFaulted(i));
                Assert.False(p.Pumps.IsRunning(i));
            }
        }

        [Fact]
        public void UnterminatedPumpStateArray_FollowedByOtherKeys_DoesNotBorrowTheirBrackets()
        {
            var snap = PlantSnapshot.FromJson("{\"pumpState\":[0,9,\"pumpVibrationMmS\":[1,0,1]}");
            var p = new Plant();
            p.RestoreState(snap);
            Assert.False(p.Pumps.IsRunning(0));
            Assert.True(p.Pumps.IsFaulted(0));
        }

        [Theory]
        [InlineData("pumpFaultActive")]
        [InlineData("pumpTripped")]
        public void MalformedFlagArray_FailsClosed_NoNaNReachesPhysics(string key)
        {
            var p = new Plant();
            p.RestoreState(PlantSnapshot.FromJson("{\"" + key + "\":[1,0"));
            for (int i = 0; i < FeedPumps.Count; i++)
            {
                if (key == "pumpTripped") Assert.False(p.Pumps.IsRunning(i));
                else Assert.True(p.Pumps.IsFaulted(i));
            }
            for (int i = 0; i < 50; i++) p.Step(1.0);
            for (int i = 0; i < FeedPumps.Count; i++)
            {
                Assert.True(Physics.IsFinite(p.Pumps.VibrationMmS(i)));
                Assert.True(Physics.IsFinite(p.Pumps.Condition(i)));
            }
        }

        [Theory]
        [InlineData("pumpVibrationMmS")]
        [InlineData("pumpCondition")]
        [InlineData("pumpFaultSeverity")]
        public void MalformedNumericArray_StaysFiniteAndSane(string key)
        {
            var p = new Plant();
            p.RestoreState(PlantSnapshot.FromJson("{\"" + key + "\":[1,0"));
            for (int i = 0; i < 50; i++) p.Step(1.0);
            for (int i = 0; i < FeedPumps.Count; i++)
            {
                Assert.True(Physics.IsFinite(p.Pumps.VibrationMmS(i)));
                Assert.True(Physics.IsFinite(p.Pumps.Condition(i)));
            }
        }
    }
}
