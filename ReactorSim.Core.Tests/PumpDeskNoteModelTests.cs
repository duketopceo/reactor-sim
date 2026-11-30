using Xunit;
using ReactorSim;

namespace ReactorSim.Core.Tests
{
    // U3: the desk note about feed pump A is derived from the snapshot alone and tracks the maintenance loop.
    public class PumpDeskNoteModelTests
    {
        private const string A = "equip.feed_pump_a";
        private const string B = "equip.feed_pump_b";

        private static PlantSnapshot WithState(FeedPumpState state, string holder = "")
        {
            var s = new PlantSnapshot();
            s.PumpState[0] = (double)(int)state;
            s.PumpLockoutHolder = holder;
            return s;
        }

        private static bool Do(Simulation sim, PlantIntent intent)
        {
            sim.EnqueueIntent(intent);
            sim.Tick();
            var log = sim.GetIntentLogSnapshot();
            return !log[log.Count - 1].Rejected;
        }

        private static string NoteOf(Simulation sim) { return PumpDeskNoteModel.Note(sim.Plant.CaptureState()); }

        [Fact]
        public void HealthyPlant_HasAnEmptyNote()
        {
            Assert.Equal("", PumpDeskNoteModel.Note(new PlantSnapshot()));
            Assert.Equal("", PumpDeskNoteModel.Note(WithState(FeedPumpState.Available)));
            Assert.Equal("", PumpDeskNoteModel.Note(WithState(FeedPumpState.Standby)));
        }

        [Fact]
        public void MissingSnapshotOrArrays_GiveAnEmptyNote()
        {
            Assert.Equal("", PumpDeskNoteModel.Note(null));
            var s = new PlantSnapshot { PumpState = null };
            Assert.Equal("", PumpDeskNoteModel.Note(s));
            s.PumpState = new double[0];
            Assert.Equal("", PumpDeskNoteModel.Note(s));
            s.PumpState = new[] { double.NaN, 0.0, 0.0 };
            Assert.Equal("", PumpDeskNoteModel.Note(s));
        }

        [Theory]
        [InlineData(FeedPumpState.LockedOut)]
        [InlineData(FeedPumpState.Repaired)]
        [InlineData(FeedPumpState.TestPassed)]
        public void LockedOutStates_NameTheHolder(FeedPumpState state)
        {
            Assert.Equal("Pump A locked out by Dana", PumpDeskNoteModel.Note(WithState(state, "Dana")));
        }

        [Fact]
        public void LockedOutWithNoHolder_StillSaysLockedOut()
        {
            Assert.Equal("Pump A locked out", PumpDeskNoteModel.Note(WithState(FeedPumpState.LockedOut, "")));
            Assert.Equal("Pump A locked out", PumpDeskNoteModel.Note(WithState(FeedPumpState.LockedOut, null)));
        }

        [Fact]
        public void Testing_ReadsUnderTest_NotLockedOut()
        {
            Assert.Equal("Pump A under test", PumpDeskNoteModel.Note(WithState(FeedPumpState.Testing, "Dana")));
        }

        [Fact]
        public void FaultedAndUnrepaired_NeedsRepair()
        {
            Assert.Equal("Pump A needs repair", PumpDeskNoteModel.Note(WithState(FeedPumpState.Faulted)));
            var stopped = WithState(FeedPumpState.Stopped);
            stopped.PumpFaultActive[0] = 1.0;
            Assert.Equal("Pump A needs repair", PumpDeskNoteModel.Note(stopped));
            var tripped = WithState(FeedPumpState.Stopped);
            tripped.PumpTripped[0] = 1.0;
            Assert.Equal("Pump A needs repair", PumpDeskNoteModel.Note(tripped));
            var inspected = WithState(FeedPumpState.Inspected);
            inspected.PumpFaultActive[0] = 1.0;
            Assert.Equal("Pump A needs repair", PumpDeskNoteModel.Note(inspected));
        }

        [Fact]
        public void PumpStoppedByHand_WithoutAFault_HasNoNote()
        {
            Assert.Equal("", PumpDeskNoteModel.Note(WithState(FeedPumpState.Stopped)));
        }

        [Fact]
        public void NoteFollowsTheWholeLoop_ForARealPlant()
        {
            var sim = new Simulation();
            sim.LoadScenarioPreset("full-power");
            Assert.Equal("", NoteOf(sim));
            Assert.True(Do(sim, PlantIntent.InjectPumpFault(A, 1.0, "t")));
            Assert.Equal("Pump A needs repair", NoteOf(sim));
            Assert.True(Do(sim, PlantIntent.StartPumpAtDesk(B, "t")));
            Assert.True(Do(sim, PlantIntent.StopPumpAtDesk(A, "t")));
            Assert.Equal("Pump A needs repair", NoteOf(sim));
            Assert.True(Do(sim, PlantIntent.InspectPump(A, "t")));
            Assert.True(Do(sim, PlantIntent.LockoutPump(A, "Dana")));
            Assert.Equal("Pump A locked out by Dana", NoteOf(sim));
            // AE2: START while locked out is refused and the note says why.
            Assert.False(Do(sim, PlantIntent.StartPumpAtDesk(A, "desk")));
            Assert.Equal("Pump A locked out by Dana", NoteOf(sim));
        }

        // ---- assistant alarm (R8) ----

        [Fact]
        public void Assistant_RaisesPumpAVibrationAlarm_WithCauseAndAction_OnlyWhileHigh()
        {
            var sim = new Simulation();
            sim.LoadScenarioPreset("full-power");
            var engine = new AssistantEngine();
            engine.Evaluate(sim.Plant, 0.0);
            Assert.DoesNotContain(engine.ActiveAlarms, a => a.Code == "FEED_PUMP_A_VIBRATION");

            Assert.True(Do(sim, PlantIntent.InjectPumpFault(A, 2.0, "t")));
            for (int i = 0; i < 2000 && !sim.Plant.Pumps.IsHighVibration(0); i++) sim.Tick();
            Assert.True(sim.Plant.Pumps.IsHighVibration(0));
            engine.Evaluate(sim.Plant, 1.0);
            var alarm = Assert.Single(engine.ActiveAlarms, a => a.Code == "FEED_PUMP_A_VIBRATION");
            Assert.Contains("bearing", alarm.Cause);
            Assert.Equal("Start standby feed pump B, stop pump A, then repair it in the turbine hall.", alarm.NextAction);
            Assert.Contains("mm/s", alarm.CurrentVsLimit);
            Assert.Contains("FEED_PUMP_A_VIBRATION", alarm.ToJson());
        }

        [Fact]
        public void Assistant_PumpAlarmClearsAfterRepair()
        {
            var sim = new Simulation();
            sim.LoadScenarioPreset("full-power");
            var engine = new AssistantEngine();
            Assert.True(Do(sim, PlantIntent.InjectPumpFault(A, 2.0, "t")));
            for (int i = 0; i < 2000 && !sim.Plant.Pumps.IsHighVibration(0); i++) sim.Tick();
            Assert.True(Do(sim, PlantIntent.StartPumpAtDesk(B, "t")));
            Assert.True(Do(sim, PlantIntent.StopPumpAtDesk(A, "t")));
            Assert.True(Do(sim, PlantIntent.InspectPump(A, "t")));
            Assert.True(Do(sim, PlantIntent.LockoutPump(A, "t")));
            for (int i = 0; i < 200 && sim.Plant.Pumps.StateOf(0) == FeedPumpState.LockedOut; i++)
                Do(sim, PlantIntent.RepairPump(A, "t"));
            engine.Evaluate(sim.Plant, 2.0);
            Assert.DoesNotContain(engine.ActiveAlarms, a => a.Code == "FEED_PUMP_A_VIBRATION");
        }

        // ---- display on the SG and feedwater desk (the CRT_A2_Secondary page) ----

        private static string[] SecondaryRows(PlantSnapshot s)
        {
            return ReactorSim.Instruments.CrtPages.Build("CRT_A2_Secondary", s, new ReactorSim.Instruments.ClockState { Scale = 1.0 }, null, null).Split('\n');
        }

        [Fact]
        public void SecondaryPage_ShowsTheNoteOnlyWhileThereIsOne_AndStaysInTheRowBudget()
        {
            var healthy = new PlantSnapshot();
            Assert.DoesNotContain(SecondaryRows(healthy), r => r.Contains("Pump A"));
            var locked = WithState(FeedPumpState.LockedOut, "Dana");
            Assert.Contains(SecondaryRows(locked), r => r == "Pump A locked out by Dana");
            var page = ReactorSim.Instruments.CrtPages.BuildPage("CRT_A2_Secondary", locked, new ReactorSim.Instruments.ClockState { Scale = 1.0 }, null, null);
            Assert.True(page.RowCost <= ReactorSim.Instruments.CrtPages.RowBudget);
            Assert.True(page.MaxCellWidth <= ReactorSim.Instruments.CrtPages.Columns);
        }
    }
}
