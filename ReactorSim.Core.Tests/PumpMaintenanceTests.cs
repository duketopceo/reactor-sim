using System;
using System.Linq;
using Xunit;

namespace ReactorSim.Tests
{
    public class PumpMaintenanceTests
    {
        private const string A = "equip.feed_pump_a";
        private const string B = "equip.feed_pump_b";
        private const string C = "equip.feed_pump_c";

        private static Simulation FullPower()
        {
            var sim = new Simulation();
            sim.LoadScenarioPreset("full-power");
            return sim;
        }

        private static Simulation Interactive()
        {
            var sim = FullPower();
            sim.ApplyInteractiveTick();
            return sim;
        }

        private static FeedPumpState StateA(Simulation sim) { return sim.Plant.Pumps.StateOf(0); }

        private static IntentLogEntry LastLog(Simulation sim)
        {
            var log = sim.GetIntentLogSnapshot();
            return log[log.Count - 1];
        }

        // Submits one intent and ticks once; returns whether the plant accepted it.
        private static bool Do(Simulation sim, PlantIntent intent)
        {
            sim.EnqueueIntent(intent);
            sim.Tick();
            return !LastLog(sim).Rejected;
        }

        private static void FaultAndStopA(Simulation sim)
        {
            Assert.True(Do(sim, PlantIntent.InjectPumpFault(A, 1.0, "t")));
            Assert.True(Do(sim, PlantIntent.StartPumpAtDesk(B, "t")));
            Assert.True(Do(sim, PlantIntent.StopPumpAtDesk(A, "t")));
            Assert.Equal(FeedPumpState.Stopped, StateA(sim));
        }

        private static void HoldUntilRepaired(Simulation sim, string issuer)
        {
            for (int i = 0; i < 200 && StateA(sim) == FeedPumpState.LockedOut; i++)
                Do(sim, PlantIntent.RepairPump(A, issuer));
            Assert.Equal(FeedPumpState.Repaired, StateA(sim));
        }

        private static void RunSeconds(Simulation sim, double seconds)
        {
            double end = sim.SimSeconds + seconds;
            while (sim.SimSeconds < end) sim.Tick();
        }

        // ---- full loop (R5, R10) ----

        [Fact]
        public void FullLoop_RunsInOrder_CountsRepair_AndRestoresDeliveredFeed()
        {
            var sim = FullPower();
            sim.RunGameMinutes(2.0, null);
            double before = sim.Plant.Thermal.FeedwaterDeliveredFrac;

            Assert.True(Do(sim, PlantIntent.InjectPumpFault(A, 1.0, "t")));
            Assert.Equal(FeedPumpState.Faulted, StateA(sim));
            Assert.True(Do(sim, PlantIntent.StartPumpAtDesk(B, "t")));
            Assert.True(Do(sim, PlantIntent.StopPumpAtDesk(A, "t")));
            Assert.Equal(FeedPumpState.Stopped, StateA(sim));
            Assert.True(Do(sim, PlantIntent.InspectPump(A, "t")));
            Assert.Equal(FeedPumpState.Inspected, StateA(sim));
            Assert.True(Do(sim, PlantIntent.LockoutPump(A, "t")));
            Assert.Equal(FeedPumpState.LockedOut, StateA(sim));
            HoldUntilRepaired(sim, "t");
            Assert.Equal(1, sim.Plant.Pumps.RepairCount);
            Assert.False(sim.Plant.Pumps.IsFaulted(0));
            Assert.False(sim.Plant.Pumps.IsTripped(0));
            Assert.Equal(1.0, sim.Plant.Pumps.Condition(0));
            Assert.True(Do(sim, PlantIntent.TestPump(A, "t")));
            Assert.Equal(FeedPumpState.Testing, StateA(sim));
            RunSeconds(sim, PumpMaintenance.TestDurationSeconds + 2 * sim.TickDt);
            Assert.Equal(FeedPumpState.TestPassed, StateA(sim));
            Assert.True(Do(sim, PlantIntent.RemovePumpLockout(A, "t")));
            Assert.Equal(FeedPumpState.Available, StateA(sim));
            Assert.True(Do(sim, PlantIntent.StartPumpAtDesk(A, "t")));
            Assert.Equal(FeedPumpState.Running, StateA(sim));
            Assert.Equal(1.0, sim.Plant.Pumps.CapacityFrac(0) / FeedPumps.RatedCapacityFrac);

            Assert.True(Do(sim, PlantIntent.StopPumpAtDesk(B, "t")));
            sim.RunGameMinutes(3.0, null);
            Assert.Equal(before, sim.Plant.Thermal.FeedwaterDeliveredFrac, 2);
            Assert.False(sim.Plant.Scrammed);
        }

        // ---- interlocks (R6, R7, KTD7) ----

        [Fact]
        public void DeskStart_WhileLockedOut_IsRejected_AndStateUnchanged()
        {
            var sim = FullPower();
            FaultAndStopA(sim);
            Assert.True(Do(sim, PlantIntent.LockoutPump(A, "field")));
            Assert.False(Do(sim, PlantIntent.StartPumpAtDesk(A, "desk")));
            Assert.Equal("not applied", LastLog(sim).Error);
            Assert.Equal(FeedPumpState.LockedOut, StateA(sim));
            Assert.False(sim.Plant.Pumps.IsRunning(0));
        }

        [Fact]
        public void DeskStart_DuringTest_IsRejected()
        {
            var sim = Interactive();
            FaultAndStopA(sim);
            Do(sim, PlantIntent.LockoutPump(A, "t"));
            HoldUntilRepaired(sim, "t");
            Assert.True(Do(sim, PlantIntent.TestPump(A, "t")));
            Assert.False(Do(sim, PlantIntent.StartPumpAtDesk(A, "t")));
            Assert.Equal(FeedPumpState.Testing, StateA(sim));
        }

        [Fact]
        public void DeskStart_WhileFaultedAndUnrepaired_IsRejected_IncludingAfterTrip()
        {
            var sim = FullPower();
            FaultAndStopA(sim);
            Assert.False(Do(sim, PlantIntent.StartPumpAtDesk(A, "t")));
            Assert.Equal(FeedPumpState.Stopped, StateA(sim));

            var tripSim = FullPower();
            Do(tripSim, PlantIntent.InjectPumpFault(A, 2.0, "t"));
            Do(tripSim, PlantIntent.StartPumpAtDesk(B, "t"));
            for (int i = 0; i < 400 && !tripSim.Plant.Pumps.IsTripped(0); i++) tripSim.Tick();
            Assert.True(tripSim.Plant.Pumps.IsTripped(0));
            Assert.False(Do(tripSim, PlantIntent.StartPumpAtDesk(A, "t")));
            Assert.True(Do(tripSim, PlantIntent.LockoutPump(A, "t")));
        }

        [Fact]
        public void DeskStartStop_OnHealthyPumps_Work_ForAllThree()
        {
            var sim = FullPower();
            Assert.True(Do(sim, PlantIntent.StartPumpAtDesk(B, "t")));
            Assert.True(sim.Plant.Pumps.IsRunning(1));
            Assert.True(Do(sim, PlantIntent.StopPumpAtDesk(C, "t")));
            Assert.Equal(FeedPumpState.Stopped, sim.Plant.Pumps.StateOf(2));
            Assert.True(Do(sim, PlantIntent.StartPumpAtDesk(C, "t")));
            Assert.True(Do(sim, PlantIntent.StopPumpAtDesk(A, "t")));
            Assert.Equal(FeedPumpState.Stopped, StateA(sim));
            Assert.True(Do(sim, PlantIntent.StartPumpAtDesk(A, "t")));
            Assert.Equal(FeedPumpState.Running, StateA(sim));
        }

        [Fact]
        public void DeskStartStop_AlreadyInThatState_IsRejected()
        {
            var sim = FullPower();
            Assert.False(Do(sim, PlantIntent.StartPumpAtDesk(A, "t")));
            Assert.False(Do(sim, PlantIntent.StopPumpAtDesk(B, "t")));
        }

        [Fact]
        public void DeskStart_OnHealthyInspectedPump_Runs_SoInspectNeverStrandsAPump()
        {
            var sim = FullPower();
            Do(sim, PlantIntent.StopPumpAtDesk(A, "t"));
            Assert.True(Do(sim, PlantIntent.InspectPump(A, "t")));
            Assert.True(Do(sim, PlantIntent.StartPumpAtDesk(A, "t")));
            Assert.Equal(FeedPumpState.Running, StateA(sim));
        }

        [Fact]
        public void Lockout_WhileRunning_IsRejected_WhileStopped_SucceedsWithoutInspect()
        {
            var sim = FullPower();
            Assert.False(Do(sim, PlantIntent.LockoutPump(A, "t")));
            Assert.Equal(FeedPumpState.Running, StateA(sim));
            Assert.False(Do(sim, PlantIntent.InspectPump(A, "t")));
            FaultAndStopA(sim);
            Assert.True(Do(sim, PlantIntent.LockoutPump(A, "alice")));
            Assert.Equal(FeedPumpState.LockedOut, StateA(sim));
            Assert.Equal("alice", sim.Plant.Maintenance.LockoutHolder);
        }

        [Fact]
        public void Lockout_WhileFaultedRunning_IsRejected()
        {
            var sim = FullPower();
            Do(sim, PlantIntent.InjectPumpFault(A, 1.0, "t"));
            Assert.False(Do(sim, PlantIntent.LockoutPump(A, "t")));
            Assert.Equal(FeedPumpState.Faulted, StateA(sim));
        }

        [Fact]
        public void Repair_WithoutLockout_IsRejected_AndTestNeedsRepair()
        {
            var sim = FullPower();
            FaultAndStopA(sim);
            Assert.False(Do(sim, PlantIntent.RepairPump(A, "t")));
            Assert.Equal(0.0, sim.Plant.Maintenance.RepairProgress);
            Do(sim, PlantIntent.LockoutPump(A, "t"));
            Assert.False(Do(sim, PlantIntent.TestPump(A, "t")));
            Assert.Equal(FeedPumpState.LockedOut, StateA(sim));
        }

        [Fact]
        public void Inspect_TwiceOrAfterLockout_IsRejected()
        {
            var sim = FullPower();
            FaultAndStopA(sim);
            Assert.True(Do(sim, PlantIntent.InspectPump(A, "t")));
            Assert.False(Do(sim, PlantIntent.InspectPump(A, "t")));
            Do(sim, PlantIntent.LockoutPump(A, "t"));
            Assert.False(Do(sim, PlantIntent.InspectPump(A, "t")));
        }

        [Fact]
        public void RemoveLockout_BeforeTestPasses_IsRejected_AtEveryEarlierState()
        {
            var sim = Interactive();
            FaultAndStopA(sim);
            Assert.False(Do(sim, PlantIntent.RemovePumpLockout(A, "t")));
            Do(sim, PlantIntent.LockoutPump(A, "t"));
            Assert.False(Do(sim, PlantIntent.RemovePumpLockout(A, "t")));
            HoldUntilRepaired(sim, "t");
            Assert.False(Do(sim, PlantIntent.RemovePumpLockout(A, "t")));
            Do(sim, PlantIntent.TestPump(A, "t"));
            Assert.False(Do(sim, PlantIntent.RemovePumpLockout(A, "t")));
            Assert.Equal(FeedPumpState.Testing, StateA(sim));
            Assert.Equal("t", sim.Plant.Maintenance.LockoutHolder);
        }

        [Fact]
        public void AnyOperatorMayRemoveLockout_AfterThePass()
        {
            var sim = Interactive();
            FaultAndStopA(sim);
            Do(sim, PlantIntent.LockoutPump(A, "alice"));
            HoldUntilRepaired(sim, "alice");
            Do(sim, PlantIntent.TestPump(A, "alice"));
            RunSeconds(sim, PumpMaintenance.TestDurationSeconds + 3);
            Assert.Equal("alice", sim.Plant.Maintenance.LockoutHolder);
            Assert.True(Do(sim, PlantIntent.RemovePumpLockout(A, "bob")));
            Assert.Equal("", sim.Plant.Maintenance.LockoutHolder);
        }

        [Theory]
        [InlineData("equip.feed_pump_d")]
        [InlineData("")]
        [InlineData("equip.feed_pump_group")]
        [InlineData("EQUIP.FEED_PUMP_A")]
        public void UnknownEquipmentId_IsRejected_ForEveryNewKind(string id)
        {
            var sim = FullPower();
            foreach (var kind in new[] { IntentKind.PumpStartDesk, IntentKind.PumpStopDesk, IntentKind.PumpInspect, IntentKind.PumpLockout,
                IntentKind.PumpRepairProgress, IntentKind.PumpTest, IntentKind.PumpRemoveLockout })
            {
                Assert.False(Do(sim, new PlantIntent(kind, id, 0.0, "t")), kind.ToString());
            }
            Assert.Equal(FeedPumpState.Running, StateA(sim));
        }

        [Theory]
        [InlineData(B)]
        [InlineData(C)]
        public void FieldActions_OnPumpsBAndC_AreRejected(string id)
        {
            var sim = FullPower();
            int i = FeedPumps.IndexOf(id);
            var before = sim.Plant.Pumps.StateOf(i);
            foreach (var kind in new[] { IntentKind.PumpInspect, IntentKind.PumpLockout, IntentKind.PumpRepairProgress, IntentKind.PumpTest, IntentKind.PumpRemoveLockout })
                Assert.False(Do(sim, new PlantIntent(kind, id, 0.0, "t")), kind.ToString());
            Assert.Equal(before, sim.Plant.Pumps.StateOf(i));
            Assert.True(Do(sim, PlantIntent.StopPumpAtDesk(C, "t")));
            Assert.False(Do(sim, PlantIntent.LockoutPump(C, "t")));
            Assert.Equal(FeedPumpState.Stopped, sim.Plant.Pumps.StateOf(2));
        }

        // ---- repair holding (R11, R12, KTD5) ----

        [Fact]
        public void Repair_AddsOneFixedQuantumPerAcceptedTick()
        {
            var sim = Interactive();
            FaultAndStopA(sim);
            Do(sim, PlantIntent.LockoutPump(A, "t"));
            Assert.True(Do(sim, PlantIntent.RepairPump(A, "t")));
            Assert.Equal(PumpMaintenance.RepairQuantum, sim.Plant.Maintenance.RepairProgress, 9);
            Assert.True(Do(sim, PlantIntent.RepairPump(A, "t")));
            Assert.Equal(2 * PumpMaintenance.RepairQuantum, sim.Plant.Maintenance.RepairProgress, 9);
            Assert.Equal("t", sim.Plant.Maintenance.RepairHolder);
        }

        [Fact]
        public void Repair_AtMostOneQuantumPerTick_HoweverManyIntentsArrive()
        {
            var sim = Interactive();
            FaultAndStopA(sim);
            Do(sim, PlantIntent.LockoutPump(A, "t"));
            for (int i = 0; i < 20; i++) sim.EnqueueIntent(PlantIntent.RepairPump(A, "t"));
            sim.Tick();
            Assert.Equal(PumpMaintenance.RepairQuantum, sim.Plant.Maintenance.RepairProgress, 9);
            Assert.Equal(FeedPumpState.LockedOut, StateA(sim));
        }

        [Fact]
        public void Repair_DoesNotAdvanceWhileTheClockIsHalted_AndQueuedBurstAddsOneQuantumOnResume()
        {
            var sim = Interactive();
            FaultAndStopA(sim);
            Do(sim, PlantIntent.LockoutPump(A, "t"));
            sim.EnqueueIntent(PlantIntent.PauseClock("t"));
            sim.Advance(1.0);
            Assert.True(sim.Clock.Halted);
            double before = sim.Plant.Maintenance.RepairProgress;
            for (int i = 0; i < 40; i++) sim.EnqueueIntent(PlantIntent.RepairPump(A, "t"));
            sim.Advance(5.0);
            Assert.Equal(before, sim.Plant.Maintenance.RepairProgress);
            Assert.Equal(FeedPumpState.LockedOut, StateA(sim));

            sim.EnqueueIntent(PlantIntent.ResumeClock("t"));
            sim.Tick();
            Assert.Equal(before + PumpMaintenance.RepairQuantum, sim.Plant.Maintenance.RepairProgress, 9);
        }

        [Fact]
        public void Repair_CompletesAfterTheFixedNumberOfHeldTicks()
        {
            var sim = Interactive();
            FaultAndStopA(sim);
            Do(sim, PlantIntent.LockoutPump(A, "t"));
            int need = (int)Math.Ceiling(1.0 / PumpMaintenance.RepairQuantum - 1e-9);
            for (int i = 0; i < need - 1; i++) Assert.True(Do(sim, PlantIntent.RepairPump(A, "t")));
            Assert.Equal(FeedPumpState.LockedOut, StateA(sim));
            Assert.True(Do(sim, PlantIntent.RepairPump(A, "t")));
            Assert.Equal(FeedPumpState.Repaired, StateA(sim));
            Assert.Equal(1.0, sim.Plant.Maintenance.RepairProgress);
            Assert.Equal("", sim.Plant.Maintenance.RepairHolder);
        }

        [Fact]
        public void TwoIssuers_SecondIsRejectedWhileFirstHolds_AndGraceFreesTheHold()
        {
            var sim = Interactive();
            FaultAndStopA(sim);
            Do(sim, PlantIntent.LockoutPump(A, "alice"));
            Do(sim, PlantIntent.SetTimeScale(1.0, "t"));
            Assert.True(Do(sim, PlantIntent.RepairPump(A, "alice")));
            Assert.True(Do(sim, PlantIntent.RepairPump(A, "alice")));
            double progress = sim.Plant.Maintenance.RepairProgress;
            Assert.False(Do(sim, PlantIntent.RepairPump(A, "bob")));
            Assert.Equal("alice", sim.Plant.Maintenance.RepairHolder);
            Assert.Equal(progress, sim.Plant.Maintenance.RepairProgress);

            RunSeconds(sim, 4.0);
            Assert.Equal("", sim.Plant.Maintenance.RepairHolder);
            Assert.Equal(0.0, sim.Plant.Maintenance.RepairProgress);
            Assert.True(Do(sim, PlantIntent.RepairPump(A, "bob")));
            Assert.Equal("bob", sim.Plant.Maintenance.RepairHolder);
        }

        [Theory]
        [InlineData(1.0)]
        [InlineData(10.0)]
        public void Grace_IsAboutTwoRealSeconds_AtAnyClockScale(double scale)
        {
            var sim = Interactive();
            FaultAndStopA(sim);
            Do(sim, PlantIntent.LockoutPump(A, "alice"));
            Do(sim, PlantIntent.SetTimeScale(scale, "t"));
            Assert.Equal(scale, sim.Clock.EffectiveScale);
            Do(sim, PlantIntent.RepairPump(A, "alice"));
            int ticks = 0;
            while (sim.Plant.Maintenance.RepairHolder.Length > 0 && ticks < 1000) { sim.Tick(); ticks++; }
            double realSeconds = ticks * sim.TickDt / scale;
            Assert.InRange(realSeconds, 1.5, 3.5);
            Assert.Equal(0.0, sim.Plant.Maintenance.RepairProgress);
        }

        [Fact]
        public void ScaleChangeMidIdle_DoesNotShiftExpiry()
        {
            var sim = Interactive();
            FaultAndStopA(sim);
            Do(sim, PlantIntent.LockoutPump(A, "alice"));
            Do(sim, PlantIntent.RepairPump(A, "alice"));
            double realIdle = 0.0;
            int guard = 0;
            while (sim.Plant.Maintenance.RepairHolder.Length > 0 && guard++ < 2000)
            {
                if (realIdle >= 1.0) Do(sim, PlantIntent.SetTimeScale(10.0, "t"));
                double scale = sim.Clock.EffectiveScale;
                sim.Tick();
                if (sim.Plant.Maintenance.RepairHolder.Length > 0) realIdle += sim.TickDt / scale;
            }
            Assert.Equal(0, sim.Plant.Maintenance.RepairHolder.Length);
            Assert.InRange(realIdle, PumpMaintenance.RepairGraceRealSeconds - 0.5, PumpMaintenance.RepairGraceRealSeconds + 0.5);
        }

        [Fact]
        public void SameOperatorReturningAfterGrace_RestartsFromOneQuantum()
        {
            var sim = Interactive();
            FaultAndStopA(sim);
            Do(sim, PlantIntent.LockoutPump(A, "alice"));
            for (int i = 0; i < 3; i++) Assert.True(Do(sim, PlantIntent.RepairPump(A, "alice")));
            sim.Plant.Maintenance.Restore(SnapshotWithIdle(sim, PumpMaintenance.RepairGraceRealSeconds + 0.1), FeedPumpState.LockedOut);
            Assert.True(Do(sim, PlantIntent.RepairPump(A, "alice")));
            Assert.Equal(PumpMaintenance.RepairQuantum, sim.Plant.Maintenance.RepairProgress, 9);
        }

        private static PlantSnapshot SnapshotWithIdle(Simulation sim, double idle)
        {
            var s = sim.Plant.CaptureState();
            s.PumpRepairIdleSeconds = idle;
            return s;
        }

        [Fact]
        public void HoldSubmittedEveryTick_NeverExpires_EvenWithFiveSecondTicks()
        {
            var sim = FullPower();
            FaultAndStopA(sim);
            Do(sim, PlantIntent.LockoutPump(A, "t"));
            for (int i = 0; i < 4; i++) Assert.True(Do(sim, PlantIntent.RepairPump(A, "t")));
            Assert.Equal(4 * PumpMaintenance.RepairQuantum, sim.Plant.Maintenance.RepairProgress, 9);
        }

        [Fact]
        public void HeartbeatEveryTick_AtHalfSpeedWithOneSecondTicks_CompletesRepair()
        {
            var sim = Interactive();
            FaultAndStopA(sim);
            Do(sim, PlantIntent.LockoutPump(A, "alice"));
            Do(sim, PlantIntent.SetTimeScale(0.5, "t"));
            Assert.Equal(0.5, sim.Clock.EffectiveScale);
            for (int i = 0; i < 20 && StateA(sim) == FeedPumpState.LockedOut; i++)
                Assert.True(Do(sim, PlantIntent.RepairPump(A, "alice")));
            Assert.Equal(FeedPumpState.Repaired, StateA(sim));
        }

        [Fact]
        public void HeartbeatEveryTick_AtNormalSpeedWithFiveSecondTicks_CompletesRepair()
        {
            var sim = FullPower();
            FaultAndStopA(sim);
            Do(sim, PlantIntent.LockoutPump(A, "alice"));
            Do(sim, PlantIntent.SetTimeScale(1.0, "t"));
            Assert.Equal(1.0, sim.Clock.EffectiveScale);
            Assert.True(sim.TickDt >= 5.0 - 1e-9);
            for (int i = 0; i < 20 && StateA(sim) == FeedPumpState.LockedOut; i++)
                Assert.True(Do(sim, PlantIntent.RepairPump(A, "alice")));
            Assert.Equal(FeedPumpState.Repaired, StateA(sim));
        }

        [Fact]
        public void HolderWhoStopsHeartbeating_StillExpiresAfterAboutTwoRealSeconds()
        {
            var sim = Interactive();
            FaultAndStopA(sim);
            Do(sim, PlantIntent.LockoutPump(A, "alice"));
            Do(sim, PlantIntent.SetTimeScale(0.5, "t"));
            for (int i = 0; i < 3; i++) Assert.True(Do(sim, PlantIntent.RepairPump(A, "alice")));
            int ticks = 0;
            while (sim.Plant.Maintenance.RepairHolder.Length > 0 && ticks < 100) { sim.Tick(); ticks++; }
            double realSeconds = ticks * sim.TickDt / sim.Clock.EffectiveScale;
            Assert.InRange(realSeconds, 1.5, 4.5);
            Assert.Equal(0.0, sim.Plant.Maintenance.RepairProgress);
        }

        // ---- test phase (KTD6) ----

        [Fact]
        public void Test_RunsForTheFixedDuration_ThenPasses()
        {
            var sim = Interactive();
            FaultAndStopA(sim);
            Do(sim, PlantIntent.LockoutPump(A, "t"));
            HoldUntilRepaired(sim, "t");
            Assert.Equal(0.0, sim.Plant.Maintenance.TestProgress);
            Assert.True(Do(sim, PlantIntent.TestPump(A, "t")));
            RunSeconds(sim, PumpMaintenance.TestDurationSeconds / 2.0);
            Assert.Equal(FeedPumpState.Testing, StateA(sim));
            Assert.InRange(sim.Plant.Maintenance.TestProgress, 0.3, 0.8);
            RunSeconds(sim, PumpMaintenance.TestDurationSeconds);
            Assert.Equal(FeedPumpState.TestPassed, StateA(sim));
            Assert.Equal(1.0, sim.Plant.Maintenance.TestProgress);
            Assert.True(sim.Plant.Pumps.VibrationMmS(0) < FeedPumps.HighVibrationAlarmMmS);
        }

        [Fact]
        public void Test_RestoredMidRun_ResumesWhereItWas()
        {
            var sim = Interactive();
            FaultAndStopA(sim);
            Do(sim, PlantIntent.LockoutPump(A, "t"));
            HoldUntilRepaired(sim, "t");
            Do(sim, PlantIntent.TestPump(A, "t"));
            RunSeconds(sim, 4.0);
            double mid = sim.Plant.Maintenance.TestProgress;
            Assert.InRange(mid, 0.1, 0.9);

            var other = new Simulation();
            other.ApplyInteractiveTick();
            other.RestoreSnapshot(PlantSnapshot.FromJson(sim.CaptureSnapshot().ToJson()));
            Assert.Equal(FeedPumpState.Testing, other.Plant.Pumps.StateOf(0));
            Assert.Equal(mid, other.Plant.Maintenance.TestProgress, 9);
            RunSeconds(other, PumpMaintenance.TestDurationSeconds);
            Assert.Equal(FeedPumpState.TestPassed, other.Plant.Pumps.StateOf(0));
        }

        [Fact]
        public void Test_DoesNotAdvanceWhileTheClockIsPaused()
        {
            var sim = Interactive();
            FaultAndStopA(sim);
            Do(sim, PlantIntent.LockoutPump(A, "t"));
            HoldUntilRepaired(sim, "t");
            Do(sim, PlantIntent.TestPump(A, "t"));
            sim.EnqueueIntent(PlantIntent.PauseClock("t"));
            sim.Advance(1.0);
            double at = sim.Plant.Maintenance.TestProgress;
            sim.Advance(60.0);
            Assert.Equal(at, sim.Plant.Maintenance.TestProgress);
        }

        // ---- persistence (R13, AE5) ----

        [Fact]
        public void Snapshot_AtFortyPercent_RestoresProgressAndHolder_ThenIdleFreesTheHold()
        {
            var sim = Interactive();
            FaultAndStopA(sim);
            Do(sim, PlantIntent.LockoutPump(A, "alice"));
            Do(sim, PlantIntent.SetTimeScale(1.0, "t"));
            while (sim.Plant.Maintenance.RepairProgress < 0.4) Assert.True(Do(sim, PlantIntent.RepairPump(A, "alice")));
            double progress = sim.Plant.Maintenance.RepairProgress;
            string json = sim.CaptureSnapshot().ToJson();

            var other = new Simulation();
            other.ApplyInteractiveTick();
            other.RestoreSnapshot(PlantSnapshot.FromJson(json));
            Assert.Equal(progress, other.Plant.Maintenance.RepairProgress, 9);
            Assert.Equal("alice", other.Plant.Maintenance.RepairHolder);
            Assert.Equal("alice", other.Plant.Maintenance.LockoutHolder);
            Assert.Equal(FeedPumpState.LockedOut, other.Plant.Pumps.StateOf(0));
            Assert.Equal(1, FeedPumps.EquipmentIds.Count(id => id == A));

            // The restored sim runs at the default 10x, so the grace is 20 sim seconds; idle was 1 s at capture.
            Assert.False(Do(other, PlantIntent.RepairPump(A, "bob")));
            Assert.Equal("alice", other.Plant.Maintenance.RepairHolder);
            RunSeconds(other, 25.0);
            Assert.Equal("", other.Plant.Maintenance.RepairHolder);
            Assert.True(Do(other, PlantIntent.RepairPump(A, "bob")));
        }

        [Fact]
        public void Snapshot_RoundTripsEveryNewFieldThroughJson()
        {
            var sim = Interactive();
            FaultAndStopA(sim);
            Do(sim, PlantIntent.LockoutPump(A, "a \"quoted\" name"));
            Do(sim, PlantIntent.RepairPump(A, "holder one"));
            var s = sim.CaptureSnapshot();
            var back = PlantSnapshot.FromJson(s.ToJson());
            Assert.Equal(s.PumpLockoutHolder, back.PumpLockoutHolder);
            Assert.Equal("holder one", back.PumpRepairHolder);
            Assert.Equal(s.PumpRepairProgress, back.PumpRepairProgress);
            Assert.Equal(s.PumpRepairIdleSeconds, back.PumpRepairIdleSeconds);
            Assert.Equal(s.PumpTestElapsedSeconds, back.PumpTestElapsedSeconds);
            Assert.Equal("a \"quoted\" name", back.PumpLockoutHolder);
        }

        [Fact]
        public void OldSnapshot_WithoutMaintenanceFields_RestoresNoLockoutNoHolder()
        {
            var sim = FullPower();
            string json = sim.CaptureSnapshot().ToJson();
            int cut = json.IndexOf(",\"pumpLockoutHolder\"", StringComparison.Ordinal);
            Assert.True(cut > 0);
            string old = json.Substring(0, cut) + "}";
            var other = new Simulation();
            other.RestoreSnapshot(PlantSnapshot.FromJson(old));
            Assert.Equal("", other.Plant.Maintenance.LockoutHolder);
            Assert.Equal("", other.Plant.Maintenance.RepairHolder);
            Assert.Equal(0.0, other.Plant.Maintenance.RepairProgress);
            Assert.Equal(FeedPumpState.Running, other.Plant.Pumps.StateOf(0));
            Assert.Equal(FeedPumpState.Standby, other.Plant.Pumps.StateOf(1));
        }

        [Fact]
        public void Restore_OfLockedOutStateWithJunkFields_IsClampedAndSane()
        {
            var s = new PlantSnapshot();
            s.PumpState[0] = (double)(int)FeedPumpState.LockedOut;
            s.PumpFaultActive[0] = 1.0;
            s.PumpRepairProgress = 7.5;
            s.PumpRepairIdleSeconds = double.NaN;
            s.PumpTestElapsedSeconds = -3.0;
            s.PumpRepairHolder = "x";
            var p = new Plant();
            p.RestoreState(s);
            Assert.Equal(1.0, p.Maintenance.RepairProgress);
            Assert.Equal(0.0, p.Maintenance.RepairIdleSeconds);
            Assert.Equal(0.0, p.Maintenance.TestProgress);
        }

        [Fact]
        public void Restore_WhenNotLockedOut_DropsStaleHoldersAndProgress()
        {
            var s = new PlantSnapshot();
            s.PumpLockoutHolder = "ghost";
            s.PumpRepairHolder = "ghost";
            s.PumpRepairProgress = 0.5;
            var p = new Plant();
            p.RestoreState(s);
            Assert.Equal("", p.Maintenance.LockoutHolder);
            Assert.Equal("", p.Maintenance.RepairHolder);
            Assert.Equal(0.0, p.Maintenance.RepairProgress);
        }

        [Fact]
        public void LoadScenarioPreset_ResetsAllMaintenanceState()
        {
            var sim = Interactive();
            FaultAndStopA(sim);
            Do(sim, PlantIntent.LockoutPump(A, "alice"));
            Do(sim, PlantIntent.RepairPump(A, "alice"));
            sim.LoadScenarioPreset("full-power");
            Assert.Equal("", sim.Plant.Maintenance.LockoutHolder);
            Assert.Equal("", sim.Plant.Maintenance.RepairHolder);
            Assert.Equal(0.0, sim.Plant.Maintenance.RepairProgress);
            Assert.Equal(FeedPumpState.Running, StateA(sim));
            Assert.Equal(FeedPumpState.Standby, sim.Plant.Pumps.StateOf(1));
        }

        // ---- independence from trips ----

        [Fact]
        public void ScramDuringRepair_LeavesMaintenanceStateUnchanged()
        {
            var sim = Interactive();
            FaultAndStopA(sim);
            Do(sim, PlantIntent.LockoutPump(A, "t"));
            Do(sim, PlantIntent.RepairPump(A, "t"));
            double progress = sim.Plant.Maintenance.RepairProgress;
            Assert.True(Do(sim, PlantIntent.TriggerScram("t")));
            Assert.True(sim.Plant.Scrammed);
            Assert.Equal(FeedPumpState.LockedOut, StateA(sim));
            Assert.Equal(progress, sim.Plant.Maintenance.RepairProgress);
            Assert.Equal("t", sim.Plant.Maintenance.RepairHolder);
        }

        // ---- audit trail ----

        [Fact]
        public void RepairProgressIntents_AreNotInRecentIntents_ButOtherPumpIntentsAre()
        {
            var plant = new Plant();
            plant.Apply(PlantIntent.StopPumpAtDesk(A, "t"));
            plant.Apply(PlantIntent.LockoutPump(A, "t"));
            plant.Apply(PlantIntent.RepairPump(A, "t"));
            Assert.DoesNotContain(plant.RecentIntents, i => i.Kind == IntentKind.PumpRepairProgress);
            Assert.Contains(plant.RecentIntents, i => i.Kind == IntentKind.PumpLockout);
            Assert.Contains(plant.RecentIntents, i => i.Kind == IntentKind.PumpStopDesk);
        }

        [Fact]
        public void RepairProgressIntent_IsStillLoggedInTheSimulationIntentLog()
        {
            var sim = FullPower();
            FaultAndStopA(sim);
            Do(sim, PlantIntent.LockoutPump(A, "t"));
            Do(sim, PlantIntent.RepairPump(A, "t"));
            Assert.Equal(IntentKind.PumpRepairProgress, LastLog(sim).Intent.Kind);
        }

        // ---- intent plumbing ----

        [Fact]
        public void NewKinds_ArePlayerClass_AppendedAfterInjectPumpFault_AndSerializeByName()
        {
            var kinds = new[] { IntentKind.PumpStartDesk, IntentKind.PumpStopDesk, IntentKind.PumpInspect, IntentKind.PumpLockout,
                IntentKind.PumpRepairProgress, IntentKind.PumpTest, IntentKind.PumpRemoveLockout };
            Assert.Equal(33, (int)IntentKind.PumpStartDesk);
            foreach (var k in kinds)
            {
                Assert.True((int)k > (int)IntentKind.InjectPumpFault);
                Assert.Equal(IntentClass.Player, PlantIntent.ClassOf(k));
                var intent = new PlantIntent(k, A, 0.0, "x");
                var back = PlantIntent.FromJson(intent.ToJson());
                Assert.Equal(k, back.Kind);
                Assert.Equal(A, back.Target);
            }
        }

        [Fact]
        public void Factories_BuildTheRightKindAndTarget()
        {
            Assert.Equal(IntentKind.PumpStartDesk, PlantIntent.StartPumpAtDesk(A).Kind);
            Assert.Equal(IntentKind.PumpStopDesk, PlantIntent.StopPumpAtDesk(B).Kind);
            Assert.Equal(IntentKind.PumpInspect, PlantIntent.InspectPump(A).Kind);
            Assert.Equal(IntentKind.PumpLockout, PlantIntent.LockoutPump(A).Kind);
            Assert.Equal(IntentKind.PumpRepairProgress, PlantIntent.RepairPump(A).Kind);
            Assert.Equal(IntentKind.PumpTest, PlantIntent.TestPump(A).Kind);
            Assert.Equal(IntentKind.PumpRemoveLockout, PlantIntent.RemovePumpLockout(A).Kind);
            Assert.Equal(C, PlantIntent.StartPumpAtDesk(C, "x").Target);
        }

        [Fact]
        public void NullIssuer_DefaultsToLocal_AndStillHolds()
        {
            var sim = FullPower();
            FaultAndStopA(sim);
            Do(sim, PlantIntent.LockoutPump(A, null));
            Assert.Equal("local", sim.Plant.Maintenance.LockoutHolder);
        }

        [Fact]
        public void HolderNamesWithControlCharacters_RoundTripThroughSnapshotJson()
        {
            string tricky = "a\tb\bc\fd\ne\rf\u0001g\u001fh\"i\\j";
            string escaped = PlantIntent.EscapeJson(tricky);
            foreach (char c in escaped) Assert.True(c >= ' ');
            Assert.Contains("\\t", escaped);
            Assert.Contains("\\u0001", escaped);

            var s = new PlantSnapshot { PumpLockoutHolder = tricky, PumpRepairHolder = tricky };
            var back = PlantSnapshot.FromJson(s.ToJson());
            Assert.Equal(tricky, back.PumpLockoutHolder);
            Assert.Equal(tricky, back.PumpRepairHolder);
        }
    }
}
