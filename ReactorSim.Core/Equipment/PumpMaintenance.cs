// ReactorSim.Core - feed pump A maintenance state machine (plan U2): inspect, lockout, holder-owned repair,
// timed local test and lockout removal, layered on FeedPumps' run state. Deterministic: everything advances through
// Step(dt) in sim time. Field actions apply to pump A only in this slice; desk start and stop work for A, B and C.

using System;

namespace ReactorSim
{
    public sealed class PumpMaintenance
    {
        // Progress added by one accepted repair intent, at most once per sim tick (KTD5). The pump station submits at 4 Hz,
        // so with the 1 s interactive tick a held key completes the repair in about 8 s (1 / 0.125 quanta).
        public const double RepairQuantum = 0.125;

        // Real seconds a holder may stay silent before the hold frees. Idle time accrues in real seconds (sim dt / clock
        // scale), so changing the clock scale never shifts the threshold.
        public const double RepairGraceRealSeconds = 2.0;

        // Sim seconds the local test runs under lockout before it passes (KTD6).
        public const double TestDurationSeconds = 10.0;

        public string LockoutHolder { get; private set; } = "";
        public string RepairHolder { get; private set; } = "";
        public double RepairProgress { get; private set; }
        // Real seconds since the holder last submitted a repair intent.
        public double RepairIdleSeconds { get; private set; }
        public double TestElapsedSeconds { get; private set; }

        // Effective clock scale (sim seconds per real second); the host sets it before each tick.
        public double ClockScale { get; set; } = 1.0;

        private bool _quantumThisTick;
        // Set by an accepted repair heartbeat; the same tick's Step consumes it and accrues no idle time, so a holder who
        // heartbeats every tick is never expired by a tick that spans the grace in real seconds. Transient, not serialized.
        private bool _heartbeatThisTick;

        public double TestProgress
        {
            get { return Physics.Clamp(TestElapsedSeconds / TestDurationSeconds, 0.0, 1.0); }
        }

        // States in which the pump is tagged out.
        public static bool IsLockedOutState(FeedPumpState s)
        {
            return s == FeedPumpState.LockedOut || s == FeedPumpState.Repaired
                || s == FeedPumpState.Testing || s == FeedPumpState.TestPassed;
        }

        public void Reset()
        {
            LockoutHolder = "";
            RepairHolder = "";
            RepairProgress = 0.0;
            RepairIdleSeconds = 0.0;
            TestElapsedSeconds = 0.0;
            ClockScale = 1.0;
            _quantumThisTick = false;
            _heartbeatThisTick = false;
        }

        // ---- Intent handlers (each returns false when refused and changes nothing) ----

        internal bool DeskStart(Plant plant, int i)
        {
            var pumps = plant.Pumps;
            if (i < 0 || i >= FeedPumps.Count) return false;
            // An inspected, healthy pump is just stopped; inspection is guidance, not an interlock.
            if (pumps.StateOf(i) == FeedPumpState.Inspected && !pumps.IsFaulted(i) && !pumps.IsTripped(i))
                pumps.SetState(i, FeedPumpState.Stopped);
            bool ok = pumps.TryStart(i);
            plant.SyncFeedCeiling();
            return ok;
        }

        internal bool DeskStop(Plant plant, int i)
        {
            bool ok = plant.Pumps.TryStop(i);
            plant.SyncFeedCeiling();
            return ok;
        }

        internal bool Inspect(Plant plant, int i)
        {
            if (i != FeedPumps.FaultablePumpIndex) return false;
            if (plant.Pumps.StateOf(i) != FeedPumpState.Stopped) return false;
            plant.Pumps.SetState(i, FeedPumpState.Inspected);
            return true;
        }

        internal bool Lockout(Plant plant, int i, string issuer)
        {
            if (i != FeedPumps.FaultablePumpIndex) return false;
            var st = plant.Pumps.StateOf(i);
            if (st != FeedPumpState.Stopped && st != FeedPumpState.Inspected) return false;
            plant.Pumps.SetState(i, FeedPumpState.LockedOut);
            LockoutHolder = issuer ?? "";
            ClearRepairHold();
            return true;
        }

        internal bool Repair(Plant plant, int i, string issuer)
        {
            if (i != FeedPumps.FaultablePumpIndex) return false;
            if (plant.Pumps.StateOf(i) != FeedPumpState.LockedOut) return false;
            string who = issuer ?? "";

            if (RepairHolder.Length > 0)
            {
                if (RepairIdleSeconds >= RepairGraceRealSeconds)
                    ClearRepairHold(); // the previous holder let go (even if the same operator returns); start from zero
                else if (!string.Equals(RepairHolder, who, StringComparison.Ordinal))
                    return false;
            }

            RepairHolder = who;
            RepairIdleSeconds = 0.0;
            _heartbeatThisTick = true;
            if (_quantumThisTick) return true; // accepted and holds, but one quantum per tick at most
            _quantumThisTick = true;
            RepairProgress = Math.Min(1.0, RepairProgress + RepairQuantum);
            if (RepairProgress >= 1.0 - 1e-9)
            {
                RepairProgress = 1.0;
                plant.CompletePumpRepair(i);
                plant.Pumps.SetState(i, FeedPumpState.Repaired);
                ReleaseHolder();
            }
            return true;
        }

        internal bool StartTest(Plant plant, int i)
        {
            if (i != FeedPumps.FaultablePumpIndex) return false;
            if (plant.Pumps.StateOf(i) != FeedPumpState.Repaired) return false;
            plant.Pumps.SetState(i, FeedPumpState.Testing);
            TestElapsedSeconds = 0.0;
            return true;
        }

        internal bool RemoveLockout(Plant plant, int i)
        {
            if (i != FeedPumps.FaultablePumpIndex) return false;
            if (plant.Pumps.StateOf(i) != FeedPumpState.TestPassed) return false;
            plant.Pumps.SetState(i, FeedPumpState.Available);
            LockoutHolder = "";
            ClearRepairHold();
            RepairProgress = 0.0;
            TestElapsedSeconds = 0.0;
            return true;
        }

        private void ReleaseHolder()
        {
            RepairHolder = "";
            RepairIdleSeconds = 0.0;
        }

        private void ClearRepairHold()
        {
            ReleaseHolder();
            RepairProgress = 0.0;
        }

        // ---- Time step (runs once per Plant.Step, before the pump physics) ----

        public void Step(Plant plant, double dt)
        {
            _quantumThisTick = false;
            bool heartbeat = _heartbeatThisTick;
            _heartbeatThisTick = false;
            if (!(dt > 0.0)) return;
            var pumps = plant.Pumps;
            int i = FeedPumps.FaultablePumpIndex;
            var st = pumps.StateOf(i);

            if (RepairHolder.Length > 0)
            {
                if (st != FeedPumpState.LockedOut)
                {
                    ReleaseHolder();
                }
                else if (RepairIdleSeconds >= RepairGraceRealSeconds)
                {
                    ClearRepairHold(); // idle past the grace: progress resets and the hold frees
                }
                else if (!heartbeat && ClockScale > 0.0)
                {
                    RepairIdleSeconds += dt / ClockScale;
                }
            }

            if (st == FeedPumpState.Testing)
            {
                TestElapsedSeconds += dt;
                if (TestElapsedSeconds >= TestDurationSeconds)
                {
                    if (pumps.VibrationMmS(i) < FeedPumps.HighVibrationAlarmMmS)
                    {
                        TestElapsedSeconds = TestDurationSeconds;
                        pumps.SetState(i, FeedPumpState.TestPassed);
                    }
                    else
                    {
                        TestElapsedSeconds = 0.0;
                        pumps.SetState(i, FeedPumpState.Repaired);
                    }
                }
            }
        }

        // ---- Snapshot ----

        public void Capture(PlantSnapshot s)
        {
            s.PumpLockoutHolder = LockoutHolder;
            s.PumpRepairHolder = RepairHolder;
            s.PumpRepairProgress = RepairProgress;
            s.PumpRepairIdleSeconds = RepairIdleSeconds;
            s.PumpTestElapsedSeconds = TestElapsedSeconds;
        }

        // Call after FeedPumps.Restore: what is meaningful depends on the restored pump A state.
        public void Restore(PlantSnapshot s, FeedPumpState stateA)
        {
            bool tagged = IsLockedOutState(stateA);
            LockoutHolder = tagged ? (s.PumpLockoutHolder ?? "") : "";

            bool repairing = stateA == FeedPumpState.LockedOut;
            RepairHolder = repairing ? (s.PumpRepairHolder ?? "") : "";
            RepairIdleSeconds = repairing && RepairHolder.Length > 0 ? NonNegative(s.PumpRepairIdleSeconds) : 0.0;

            if (repairing) RepairProgress = Physics.Clamp(Finite(s.PumpRepairProgress), 0.0, 1.0);
            else if (tagged) RepairProgress = 1.0;
            else RepairProgress = 0.0;
            if (repairing && RepairHolder.Length == 0) RepairProgress = 0.0;

            if (stateA == FeedPumpState.Testing)
                TestElapsedSeconds = Physics.Clamp(Finite(s.PumpTestElapsedSeconds), 0.0, TestDurationSeconds);
            else
                TestElapsedSeconds = stateA == FeedPumpState.TestPassed ? TestDurationSeconds : 0.0;
            _quantumThisTick = false;
            _heartbeatThisTick = false;
        }

        private static double Finite(double v)
        {
            return Physics.IsFinite(v) ? v : 0.0;
        }

        private static double NonNegative(double v)
        {
            return Math.Max(0.0, Finite(v));
        }
    }
}
