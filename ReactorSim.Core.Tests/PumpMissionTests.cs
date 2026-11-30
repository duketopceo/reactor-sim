using System.Linq;
using Xunit;

namespace ReactorSim.Tests
{
    // U6: the guided feed pump mission, its Player-safe start and the free-play fault schedule.
    public class PumpMissionTests
    {
        private const string A = "equip.feed_pump_a";
        private const string B = "equip.feed_pump_b";

        private static FeedPumpState StateA(Simulation sim) { return sim.Plant.Pumps.StateOf(0); }
        private static MissionDefinition Mission(Simulation sim) { return sim.Plant.Assistant.CurrentMission; }

        private static int DoneSteps(Simulation sim) { return Mission(sim).Steps.Count(s => s.Completed); }

        private static bool Do(Simulation sim, PlantIntent intent)
        {
            sim.EnqueueIntent(intent);
            sim.Tick();
            var log = sim.GetIntentLogSnapshot();
            return !log[log.Count - 1].Rejected;
        }

        private static Simulation Started()
        {
            var sim = new Simulation();
            SandboxStart.ApplyPumpMission(sim);
            return sim;
        }

        private static Simulation FullPowerPlain()
        {
            var sim = new Simulation();
            sim.LoadScenarioPreset("full-power");
            return sim;
        }

        private static void RunSeconds(Simulation sim, double seconds)
        {
            double end = sim.SimSeconds + seconds;
            while (sim.SimSeconds < end) sim.Tick();
        }

        private static void RunUntilVibrationAlarm(Simulation sim)
        {
            for (int i = 0; i < 4000 && !sim.Plant.Pumps.IsHighVibration(0); i++) sim.Tick();
            Assert.True(sim.Plant.Pumps.IsHighVibration(0));
        }

        private static void RepairByHolding(Simulation sim)
        {
            for (int i = 0; i < 200 && StateA(sim) == FeedPumpState.LockedOut; i++)
                Do(sim, PlantIntent.RepairPump(A, "t"));
            Assert.Equal(FeedPumpState.Repaired, StateA(sim));
        }

        // ---- start (AE1, R15, R17) ----

        [Fact]
        public void Start_LoadsFullPower_SelectsMission_InjectsExactlyOneMildFault()
        {
            var sim = Started();
            Assert.False(sim.DevMode);
            Assert.Equal(AssistantEngine.PumpMissionIndex, sim.Plant.Assistant.ActiveMissionIndex);
            Assert.Equal("mission-4-feed-pump-repair", Mission(sim).Id);
            Assert.Equal(AssistTier.Advisory, sim.Plant.Assistant.Tier);
            Assert.True(sim.Plant.Core.Power > 0.9);
            Assert.Equal(FeedPumpState.Faulted, StateA(sim));
            Assert.True(sim.Plant.Pumps.IsFaulted(0));
            Assert.Equal(FeedPumps.MildFaultSeverity, sim.Plant.Pumps.FaultSeverity(0));
            Assert.False(sim.Plant.Pumps.IsFaulted(1));
            Assert.False(sim.Plant.Pumps.IsFaulted(2));
            Assert.Equal(0, DoneSteps(sim));
            Assert.Equal(0, Mission(sim).CurrentStepIndex);
            Assert.Equal(0, sim.TickCount);
        }

        [Fact]
        public void NothingHappening_AlarmLights_FeedFalls_AndFirstStepStaysAcknowledge()
        {
            var sim = Started();
            RunSeconds(sim, 10.0);
            double before = sim.Plant.Thermal.FeedwaterDeliveredFrac;
            RunUntilVibrationAlarm(sim);
            Assert.True(sim.Plant.Thermal.FeedwaterDeliveredFrac < before);
            Assert.Equal(0, Mission(sim).CurrentStepIndex);
            Assert.StartsWith("1.", Mission(sim).Steps[0].Title);
            Assert.Contains("Acknowledge", Mission(sim).Steps[0].Title);
        }

        [Fact]
        public void PlayerSelectIntent_OnHealthyRunningPump_InjectsOneMildFault()
        {
            var sim = FullPowerPlain();
            Assert.False(sim.Plant.Pumps.IsFaulted(0));
            Assert.True(Do(sim, PlantIntent.SetMission(AssistantEngine.PumpMissionIndex, "player")));
            Assert.True(sim.Plant.Pumps.IsFaulted(0));
            Assert.Equal(FeedPumps.MildFaultSeverity, sim.Plant.Pumps.FaultSeverity(0));
        }

        [Fact]
        public void PlayerSelectIntent_WithFaultAlreadyRunning_AdoptsWithoutSecondFault()
        {
            var sim = FullPowerPlain();
            Assert.True(Do(sim, PlantIntent.InjectPumpFault(A, 1.5, "chaos")));
            Assert.True(Do(sim, PlantIntent.SetMission(AssistantEngine.PumpMissionIndex, "player")));
            Assert.Equal(1.5, sim.Plant.Pumps.FaultSeverity(0));
            Assert.Equal(FeedPumpState.Faulted, StateA(sim));
        }

        [Fact]
        public void Start_WithFaultAlreadyLockedOut_CompletesEarlierSteps_AndPointsAtRepair()
        {
            var sim = FullPowerPlain();
            Assert.True(Do(sim, PlantIntent.InjectPumpFault(A, 1.0, "free-play")));
            Assert.True(Do(sim, PlantIntent.StartPumpAtDesk(B, "t")));
            Assert.True(Do(sim, PlantIntent.StopPumpAtDesk(A, "t")));
            Assert.True(Do(sim, PlantIntent.LockoutPump(A, "t")));
            Assert.True(Do(sim, PlantIntent.SetMission(AssistantEngine.PumpMissionIndex, "player")));

            Assert.Equal(FeedPumpState.LockedOut, StateA(sim));
            Assert.Equal(0, sim.Plant.Pumps.RepairCount);
            var m = Mission(sim);
            Assert.Equal(5, DoneSteps(sim));
            Assert.Equal(5, m.CurrentStepIndex);
            Assert.StartsWith("6.", m.Steps[5].Title);
            Assert.Contains("repair", m.Steps[5].Title.ToLowerInvariant());
        }

        // ---- steps complete on state, not time ----

        [Fact]
        public void Steps_CompleteOnlyWhenStateIsReached_NotWhenTimePasses()
        {
            var sim = Started();
            RunSeconds(sim, 12 * 60.0);
            Assert.False(StateA(sim) == FeedPumpState.Stopped);
            Assert.Equal(0, DoneSteps(sim));

            Assert.True(Do(sim, PlantIntent.AcknowledgeAlarms("t")));
            Assert.Equal(1, DoneSteps(sim));
            RunSeconds(sim, 60.0);
            Assert.Equal(1, DoneSteps(sim));

            Assert.True(Do(sim, PlantIntent.StartPumpAtDesk(B, "t")));
            Assert.Equal(2, DoneSteps(sim));
            Assert.True(Do(sim, PlantIntent.StopPumpAtDesk(A, "t")));
            Assert.Equal(3, DoneSteps(sim));
            RunSeconds(sim, 120.0);
            Assert.Equal(3, DoneSteps(sim));
            Assert.True(Do(sim, PlantIntent.InspectPump(A, "t")));
            Assert.Equal(4, DoneSteps(sim));
            Assert.True(Do(sim, PlantIntent.LockoutPump(A, "t")));
            Assert.Equal(5, DoneSteps(sim));
            RepairByHolding(sim);
            Assert.Equal(6, DoneSteps(sim));
            Assert.True(Do(sim, PlantIntent.TestPump(A, "t")));
            Assert.Equal(6, DoneSteps(sim));
            RunSeconds(sim, PumpMaintenance.TestDurationSeconds + 2 * sim.TickDt);
            Assert.Equal(7, DoneSteps(sim));
            Assert.True(Do(sim, PlantIntent.RemovePumpLockout(A, "t")));
            Assert.Equal(8, DoneSteps(sim));
            Assert.False(Mission(sim).Completed);
            Assert.True(Do(sim, PlantIntent.StartPumpAtDesk(A, "t")));
            Assert.Equal(9, DoneSteps(sim));
            Assert.True(Mission(sim).Completed);
        }

        [Fact]
        public void LockoutDirectlyFromStopped_SkippingInspect_StillCompletesInspectStep()
        {
            var sim = Started();
            Do(sim, PlantIntent.AcknowledgeAlarms("t"));
            Do(sim, PlantIntent.StartPumpAtDesk(B, "t"));
            Do(sim, PlantIntent.StopPumpAtDesk(A, "t"));
            Assert.True(Do(sim, PlantIntent.LockoutPump(A, "t")));
            Assert.Equal(5, DoneSteps(sim));
        }

        [Fact]
        public void FinalStep_IsNotCompleteAtStart_EvenThoughPumpAIsRunning()
        {
            var sim = FullPowerPlain();
            Do(sim, PlantIntent.SetMission(AssistantEngine.PumpMissionIndex, "player"));
            Assert.True(sim.Plant.Pumps.IsRunning(0));
            var last = Mission(sim).Steps.Last();
            Assert.False(last.Completed);
            Assert.False(last.IsComplete(sim.Plant));
        }

        [Fact]
        public void FinalStep_RequiresARepairAfterMissionStart()
        {
            var sim = Started();
            Assert.False(Mission(sim).Steps.Last().IsComplete(sim.Plant));
            Assert.Equal(sim.Plant.Pumps.RepairCount, sim.Plant.PumpMissionRepairCountStart);
        }

        // ---- compliant run ----

        [Fact]
        public void CompliantHeadlessRun_CompletesEveryStep_WithoutScram()
        {
            var sim = Started();
            RunUntilVibrationAlarm(sim);
            Assert.True(Do(sim, PlantIntent.AcknowledgeAlarms("t")));
            Assert.True(Do(sim, PlantIntent.StartPumpAtDesk(B, "t")));
            Assert.True(Do(sim, PlantIntent.StopPumpAtDesk(A, "t")));
            Assert.True(Do(sim, PlantIntent.InspectPump(A, "t")));
            Assert.True(Do(sim, PlantIntent.LockoutPump(A, "t")));
            RepairByHolding(sim);
            Assert.True(Do(sim, PlantIntent.TestPump(A, "t")));
            RunSeconds(sim, PumpMaintenance.TestDurationSeconds + 2 * sim.TickDt);
            Assert.True(Do(sim, PlantIntent.RemovePumpLockout(A, "t")));
            Assert.True(Do(sim, PlantIntent.StartPumpAtDesk(A, "t")));

            Assert.True(Mission(sim).Completed);
            Assert.Equal(9, DoneSteps(sim));
            RunSeconds(sim, 5 * 60.0);
            Assert.False(sim.Plant.Scrammed);
            Assert.False(sim.Plant.Bop.Turbine.Tripped);
        }

        [Fact]
        public void Mission_HasNineSteps_AndEveryStepHasInstructionText()
        {
            var sim = Started();
            var m = Mission(sim);
            Assert.Equal(9, m.Steps.Count);
            Assert.All(m.Steps, s => Assert.False(string.IsNullOrWhiteSpace(s.Instruction)));
            Assert.DoesNotContain("turbine trip", string.Join(" ", m.Steps.Select(s => s.Instruction)).ToLowerInvariant());
        }

        // ---- restore and preset loads never inject (KTD9) ----

        [Fact]
        public void RestoreState_WithPumpMissionSelected_InjectsNothing()
        {
            var healthy = FullPowerPlain();
            var snap = healthy.CaptureSnapshot();
            snap.ActiveMissionIndex = AssistantEngine.PumpMissionIndex;

            var sim = new Simulation();
            sim.RestoreSnapshot(snap);
            Assert.Equal(AssistantEngine.PumpMissionIndex, sim.Plant.Assistant.ActiveMissionIndex);
            Assert.False(sim.Plant.Pumps.IsFaulted(0));
            Assert.Equal(FeedPumpState.Running, StateA(sim));
            RunSeconds(sim, 60.0);
            Assert.False(sim.Plant.Pumps.IsFaulted(0));
        }

        [Fact]
        public void LoadPreset_AfterPumpMissionSelected_InjectsNothing()
        {
            var sim = Started();
            foreach (var preset in new[] { "full-power", "hot-standby", "xenon-pit", "cold-shutdown" })
            {
                sim.LoadScenarioPreset(preset);
                Assert.False(sim.Plant.Pumps.IsFaulted(0));
                Assert.Equal(FeedPumpState.Running, StateA(sim));
            }
            Do(sim, PlantIntent.SetMission(AssistantEngine.PumpMissionIndex, "player"));
            sim.DevMode = true;
            Assert.True(Do(sim, PlantIntent.LoadPreset("full-power", "dev")));
            Assert.False(sim.Plant.Pumps.IsFaulted(0));
        }

        [Fact]
        public void RestoreMidMission_RederivesTheCompletedSteps()
        {
            var sim = Started();
            RunUntilVibrationAlarm(sim);
            Do(sim, PlantIntent.AcknowledgeAlarms("t"));
            Do(sim, PlantIntent.StartPumpAtDesk(B, "t"));
            Do(sim, PlantIntent.StopPumpAtDesk(A, "t"));
            Do(sim, PlantIntent.LockoutPump(A, "t"));
            RepairByHolding(sim);
            Assert.Equal(6, DoneSteps(sim));

            string json = sim.CaptureSnapshot().ToJson();
            var restored = new Simulation();
            restored.RestoreSnapshot(PlantSnapshot.FromJson(json));
            Assert.Equal(AssistantEngine.PumpMissionIndex, restored.Plant.Assistant.ActiveMissionIndex);
            Assert.Equal(6, DoneSteps(restored));
            Assert.Equal(6, Mission(restored).CurrentStepIndex);
            Assert.Equal(FeedPumpState.Repaired, StateA(restored));
            Assert.False(Mission(restored).Steps.Last().IsComplete(restored.Plant));
        }

        [Fact]
        public void RestoreAfterTheFinalStart_StillShowsTheMissionComplete()
        {
            var sim = Started();
            Do(sim, PlantIntent.AcknowledgeAlarms("t"));
            Do(sim, PlantIntent.StartPumpAtDesk(B, "t"));
            Do(sim, PlantIntent.StopPumpAtDesk(A, "t"));
            Do(sim, PlantIntent.LockoutPump(A, "t"));
            RepairByHolding(sim);
            Do(sim, PlantIntent.TestPump(A, "t"));
            RunSeconds(sim, PumpMaintenance.TestDurationSeconds + 2 * sim.TickDt);
            Do(sim, PlantIntent.RemovePumpLockout(A, "t"));
            Do(sim, PlantIntent.StartPumpAtDesk(A, "t"));
            Assert.True(Mission(sim).Completed);

            var restored = new Simulation();
            restored.RestoreSnapshot(PlantSnapshot.FromJson(sim.CaptureSnapshot().ToJson()));
            Assert.Equal(9, DoneSteps(restored));
            Assert.True(Mission(restored).Completed);
        }

        // ---- free-play schedule (R18, KTD14) ----

        [Fact]
        public void Schedule_IsOnForSandbox_WithTheFixedSeed()
        {
            var sim = new Simulation();
            SandboxStart.ApplySandbox(sim);
            Assert.True(sim.Plant.FaultSchedule.Enabled);
            Assert.Equal(SandboxStart.FaultScheduleSeed, sim.Plant.FaultSchedule.Seed);
            Assert.Equal(0, sim.Plant.Assistant.ActiveMissionIndex);
        }

        [Fact]
        public void Schedule_IsOffForMissionsPumpMissionAndPresets()
        {
            var m = new Simulation();
            SandboxStart.Apply(m);
            Assert.False(m.Plant.FaultSchedule.Enabled);

            Assert.False(Started().Plant.FaultSchedule.Enabled);

            foreach (var preset in new[] { "full-power", "hot-standby", "xenon-pit", "cold-shutdown" })
            {
                var sim = new Simulation();
                sim.LoadScenarioPreset(preset);
                Assert.False(sim.Plant.FaultSchedule.Enabled);
            }
        }

        [Fact]
        public void Schedule_InSandbox_ArmsOnlyWhileFeedFlows()
        {
            var cold = new Simulation();
            SandboxStart.ApplySandbox(cold);
            RunSeconds(cold, 300.0);
            Assert.Equal(0.0, cold.Plant.FaultSchedule.ArmedSeconds);

            var running = new Simulation();
            SandboxStart.ApplySandbox(running);
            running.LoadScenarioPreset("full-power");
            Assert.True(running.Plant.FaultSchedule.Enabled);
            RunSeconds(running, 300.0);
            Assert.True(running.Plant.FaultSchedule.ArmedSeconds > 100.0);
        }

        // ---- review fixes: acknowledgement while lit, baseline at selection, alarm text ----

        [Fact]
        public void Acknowledge_BeforeAlarmLights_DoesNotCountForStepOne_ButWhileLitDoes()
        {
            var sim = Started();
            Assert.True(Do(sim, PlantIntent.AcknowledgeAlarms("t")));
            Assert.False(sim.Plant.Pumps.IsHighVibration(0));
            Assert.False(Mission(sim).Steps[0].Completed);
            RunUntilVibrationAlarm(sim);
            sim.Tick();
            Assert.False(Mission(sim).Steps[0].Completed);
            Assert.True(Do(sim, PlantIntent.AcknowledgeAlarms("t")));
            Assert.True(Mission(sim).Steps[0].Completed);
        }

        [Fact]
        public void AlarmAcknowledgedFlag_SurvivesSnapshotRestore_AndDefaultsFalseForOldSnapshots()
        {
            var sim = Started();
            RunUntilVibrationAlarm(sim);
            Assert.True(Do(sim, PlantIntent.AcknowledgeAlarms("t")));
            Assert.True(sim.Plant.PumpAAlarmAcked);
            var snap = PlantSnapshot.FromJson(sim.CaptureSnapshot().ToJson());
            Assert.True(snap.PumpAAlarmAcked);
            var other = new Plant();
            other.RestoreState(snap);
            Assert.True(other.PumpAAlarmAcked);
            Assert.False(PlantSnapshot.FromJson("{\"alarmAckSeq\":3}").PumpAAlarmAcked);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void SelectingMission_AfterRepairAlreadyDone_StillCompletesStepNine(int stopAt)
        {
            var sim = FullPowerPlain();
            Assert.True(Do(sim, PlantIntent.InjectPumpFault(A, 1.0, "free-play")));
            Assert.True(Do(sim, PlantIntent.StartPumpAtDesk(B, "t")));
            Assert.True(Do(sim, PlantIntent.StopPumpAtDesk(A, "t")));
            Assert.True(Do(sim, PlantIntent.LockoutPump(A, "t")));
            RepairByHolding(sim);
            if (stopAt >= 1)
            {
                Assert.True(Do(sim, PlantIntent.TestPump(A, "t")));
                for (int i = 0; i < 400 && StateA(sim) != FeedPumpState.TestPassed; i++) sim.Tick();
                Assert.Equal(FeedPumpState.TestPassed, StateA(sim));
            }
            if (stopAt >= 2)
            {
                Assert.True(Do(sim, PlantIntent.RemovePumpLockout(A, "t")));
                Assert.Equal(FeedPumpState.Available, StateA(sim));
            }
            Assert.Equal(1, sim.Plant.Pumps.RepairCount);
            Assert.True(Do(sim, PlantIntent.SetMission(AssistantEngine.PumpMissionIndex, "player")));
            Assert.Equal(0, sim.Plant.PumpMissionRepairCountStart);

            if (stopAt < 1)
            {
                Assert.True(Do(sim, PlantIntent.TestPump(A, "t")));
                for (int i = 0; i < 400 && StateA(sim) != FeedPumpState.TestPassed; i++) sim.Tick();
            }
            if (stopAt < 2) Assert.True(Do(sim, PlantIntent.RemovePumpLockout(A, "t")));
            Assert.True(Do(sim, PlantIntent.StartPumpAtDesk(A, "t")));
            sim.Tick();
            Assert.True(Mission(sim).Steps[8].Completed);
            Assert.True(Mission(sim).Completed);
        }

        [Fact]
        public void SelectingMission_NormalPath_BaselineIsCurrentRepairCount()
        {
            var sim = FullPowerPlain();
            Assert.True(Do(sim, PlantIntent.SetMission(AssistantEngine.PumpMissionIndex, "player")));
            Assert.Equal(0, sim.Plant.PumpMissionRepairCountStart);
            Assert.False(Mission(sim).Completed);
        }

        [Fact]
        public void PumpAVibrationAlarm_OnlyClaimsFeedShortfallWhenSgLevelIsFalling()
        {
            var sim = Started();
            RunUntilVibrationAlarm(sim);
            sim.Tick();
            sim.Plant.Thermal.SecondaryLevelFrac = 0.6;
            sim.Plant.Assistant.Evaluate(sim.Plant, sim.GameMinutes);
            var calm = sim.Plant.Assistant.ActiveAlarms.First(a => a.Code == "FEED_PUMP_A_VIBRATION");
            Assert.DoesNotContain("no longer covers demand", calm.Cause);
            Assert.Contains("bearing fault", calm.Cause);
            sim.Plant.Thermal.SecondaryLevelFrac = 0.4;
            sim.Plant.Assistant.Evaluate(sim.Plant, sim.GameMinutes);
            var short_ = sim.Plant.Assistant.ActiveAlarms.First(a => a.Code == "FEED_PUMP_A_VIBRATION");
            Assert.Contains("no longer covers demand", short_.Cause);
        }
    }
}
