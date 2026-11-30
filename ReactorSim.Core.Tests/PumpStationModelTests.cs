using Xunit;
using ReactorSim;

namespace ReactorSim.Core.Tests
{
    // U5: the pump A station prompt, hold throttle and visual functions are derived from the snapshot alone.
    public class PumpStationModelTests
    {
        private const float X = PumpStationLayout.StationX, Y = PumpStationLayout.StationY;

        private static PlantSnapshot With(FeedPumpState state, bool faulted = false, double vib = FeedPumps.HealthyVibrationMmS)
        {
            var s = new PlantSnapshot();
            s.PumpState[0] = (double)(int)state;
            s.PumpFaultActive[0] = faulted ? 1.0 : 0.0;
            s.PumpVibrationMmS[0] = vib;
            return s;
        }

        private static PumpStationView View(PlantSnapshot s, string me = "operator", bool available = true, float x = X, float y = Y)
        {
            return PumpStationModel.Evaluate(s, x, y, available, me);
        }

        [Fact]
        public void OutOfRange_NoPrompt()
        {
            var v = View(With(FeedPumpState.Stopped), x: X + 10f);
            Assert.False(v.InRange);
            Assert.Null(v.Prompt);
            Assert.Equal(PumpAction.None, v.Action);
        }

        [Fact]
        public void MenuOpenOrNoSnapshot_NoPrompt()
        {
            Assert.Null(View(With(FeedPumpState.Stopped), available: false).Prompt);
            Assert.Null(View(null).Prompt);
        }

        [Fact]
        public void FaultedRunningPump_SaysStopAtDesk()
        {
            var v = View(With(FeedPumpState.Faulted, true, 6.0));
            Assert.Equal(PumpAction.None, v.Action);
            Assert.Contains("Stop pump A at the desk first", v.Prompt);
            Assert.True(v.Refused);
        }

        [Fact]
        public void HealthyRunningAndStandby_StatusOnly()
        {
            var r = View(With(FeedPumpState.Running));
            Assert.Equal(PumpAction.None, r.Action);
            Assert.False(r.Refused);
            Assert.NotNull(r.Prompt);
            var b = View(With(FeedPumpState.Standby));
            Assert.Equal(PumpAction.None, b.Action);
            Assert.Contains("standby", b.Prompt);
        }

        [Fact]
        public void StoppedThenInspected_ChainsInspectThenLockout()
        {
            var a = View(With(FeedPumpState.Stopped, true));
            Assert.Equal(PumpAction.Inspect, a.Action);
            Assert.Contains("E: inspect", a.Prompt);
            var b = View(With(FeedPumpState.Inspected, true));
            Assert.Equal(PumpAction.Lockout, b.Action);
            Assert.Contains("E: lock out", b.Prompt);
        }

        [Fact]
        public void LockedOut_HoldToRepairWithProgress()
        {
            var s = With(FeedPumpState.LockedOut, true);
            s.PumpRepairProgress = 0.4;
            s.PumpRepairHolder = "operator";
            var v = View(s);
            Assert.Equal(PumpAction.Repair, v.Action);
            Assert.Contains("Hold E: repair", v.Prompt);
            Assert.Contains("40%", v.Prompt);
        }

        [Fact]
        public void OtherHolderActive_ShowsNameNoAction()
        {
            var s = With(FeedPumpState.LockedOut, true);
            s.PumpRepairHolder = "partner";
            s.PumpRepairProgress = 0.25;
            s.PumpRepairIdleSeconds = 0.5;
            var v = View(s);
            Assert.Equal(PumpAction.None, v.Action);
            Assert.Contains("partner", v.Prompt);
        }

        [Fact]
        public void OtherHolderIdlePastGrace_CanTakeOver()
        {
            var s = With(FeedPumpState.LockedOut, true);
            s.PumpRepairHolder = "partner";
            s.PumpRepairIdleSeconds = PumpMaintenance.RepairGraceRealSeconds + 0.1;
            Assert.Equal(PumpAction.Repair, View(s).Action);
            s.PumpRepairIdleSeconds = PumpMaintenance.RepairGraceRealSeconds - 0.1;
            Assert.Equal(PumpAction.None, View(s).Action);
        }

        [Fact]
        public void RepairedTestingPassedAvailable()
        {
            Assert.Equal(PumpAction.Test, View(With(FeedPumpState.Repaired)).Action);
            Assert.Contains("E: run test", View(With(FeedPumpState.Repaired)).Prompt);
            var t = With(FeedPumpState.Testing);
            t.PumpTestElapsedSeconds = PumpMaintenance.TestDurationSeconds / 2.0;
            var tv = View(t);
            Assert.Equal(PumpAction.None, tv.Action);
            Assert.Contains("50%", tv.Prompt);
            var p = View(With(FeedPumpState.TestPassed));
            Assert.Equal(PumpAction.RemoveLockout, p.Action);
            Assert.Contains("E: remove lockout", p.Prompt);
            var a = View(With(FeedPumpState.Available));
            Assert.Equal(PumpAction.None, a.Action);
            Assert.Contains("Start pump A at the desk", a.Prompt);
        }

        [Fact]
        public void UnknownState_NoAction()
        {
            var s = With(FeedPumpState.Stopped);
            s.PumpState[0] = 99.0;
            Assert.Equal(PumpAction.None, View(s).Action);
        }

        [Fact]
        public void HoldThrottle_AtMostEvery250Ms()
        {
            Assert.False(PumpStationModel.ShouldSubmitRepair(0.0));
            Assert.False(PumpStationModel.ShouldSubmitRepair(0.2));
            Assert.True(PumpStationModel.ShouldSubmitRepair(0.25));
            Assert.True(PumpStationModel.ShouldSubmitRepair(1.0));
            Assert.True(PumpStationModel.ShouldSubmitRepair(double.PositiveInfinity));
            Assert.False(PumpStationModel.ShouldSubmitRepair(double.NaN));
        }

        [Fact]
        public void HoldThrottle_NeverSubmitsWhileSimPaused()
        {
            Assert.False(PumpStationModel.ShouldSubmitRepair(1.0, true));
            Assert.False(PumpStationModel.ShouldSubmitRepair(double.PositiveInfinity, true));
            Assert.True(PumpStationModel.ShouldSubmitRepair(0.25, false));
            Assert.False(PumpStationModel.ShouldSubmitRepair(0.2, false));
        }

        [Fact]
        public void ShakeAmplitude_ZeroWhenHealthyOrStopped_ScalesAndCaps()
        {
            Assert.Equal(0f, PumpStationModel.ShakeAmplitudeM(With(FeedPumpState.Running)));
            Assert.Equal(0f, PumpStationModel.ShakeAmplitudeM(With(FeedPumpState.Stopped, true, 9.0)));
            Assert.Equal(0f, PumpStationModel.ShakeAmplitudeM(With(FeedPumpState.LockedOut, true, 9.0)));
            float mid = PumpStationModel.ShakeAmplitudeM(With(FeedPumpState.Faulted, true, 6.0));
            float high = PumpStationModel.ShakeAmplitudeM(With(FeedPumpState.Faulted, true, 10.0));
            float max = PumpStationModel.ShakeAmplitudeM(With(FeedPumpState.Faulted, true, 500.0));
            Assert.True(mid > 0f);
            Assert.True(high > mid);
            Assert.True(max >= high);
            Assert.True(max <= PumpStationModel.MaxShakeM + 1e-6f);
            Assert.Equal(0f, PumpStationModel.ShakeAmplitudeM(null));
        }

        [Fact]
        public void ShakeOffset_DeterministicAndBounded()
        {
            float ax, ay, az, bx, by, bz;
            PumpStationModel.ShakeOffset(1.234f, 0.01f, out ax, out ay, out az);
            PumpStationModel.ShakeOffset(1.234f, 0.01f, out bx, out by, out bz);
            Assert.Equal(ax, bx); Assert.Equal(ay, by); Assert.Equal(az, bz);
            Assert.True(System.Math.Abs(ax) <= 0.01f && System.Math.Abs(ay) <= 0.01f && System.Math.Abs(az) <= 0.01f);
            PumpStationModel.ShakeOffset(5f, 0f, out ax, out ay, out az);
            Assert.Equal(0f, ax + ay + az);
        }

        [Fact]
        public void Beacon_OnWhileFaultedOrTrippedUntilRepaired()
        {
            Assert.False(PumpStationModel.BeaconOn(With(FeedPumpState.Running)));
            Assert.True(PumpStationModel.BeaconOn(With(FeedPumpState.Faulted, true, 3.0)));
            Assert.True(PumpStationModel.BeaconOn(With(FeedPumpState.Running, vib: 5.0)));
            var tripped = With(FeedPumpState.Stopped);
            tripped.PumpTripped[0] = 1.0;
            Assert.True(PumpStationModel.BeaconOn(tripped));
            Assert.True(PumpStationModel.BeaconOn(With(FeedPumpState.LockedOut, true, 3.0)));
            Assert.False(PumpStationModel.BeaconOn(With(FeedPumpState.Repaired)));
            Assert.False(PumpStationModel.BeaconOn(null));
        }

        [Fact]
        public void Tag_VisibleWhileLockedOut()
        {
            Assert.False(PumpStationModel.TagVisible(With(FeedPumpState.Stopped)));
            Assert.True(PumpStationModel.TagVisible(With(FeedPumpState.LockedOut)));
            Assert.True(PumpStationModel.TagVisible(With(FeedPumpState.Repaired)));
            Assert.True(PumpStationModel.TagVisible(With(FeedPumpState.Testing)));
            Assert.True(PumpStationModel.TagVisible(With(FeedPumpState.TestPassed)));
            Assert.False(PumpStationModel.TagVisible(With(FeedPumpState.Available)));
            Assert.False(PumpStationModel.TagVisible(null));
        }

        [Fact]
        public void BeaconFlash_Alternates()
        {
            Assert.True(PumpStationModel.BeaconFlashOn(0.0f));
            Assert.False(PumpStationModel.BeaconFlashOn(0.3f));
            Assert.True(PumpStationModel.BeaconFlashOn(0.6f));
        }
    }
}
