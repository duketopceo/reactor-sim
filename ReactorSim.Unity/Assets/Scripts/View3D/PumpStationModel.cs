using System;

namespace ReactorSim
{
    /// <summary>The field action an E press (or hold) triggers at the pump station.</summary>
    public enum PumpAction { None, Inspect, Lockout, Repair, Test, RemoveLockout }

    /// <summary>What the station shows and offers for one frame. Prompt is null when nothing is shown.</summary>
    public struct PumpStationView
    {
        public bool InRange;
        public string Prompt;
        public PumpAction Action;
        /// <summary>True when Prompt is a refusal reason (the action the player might expect is not allowed yet).</summary>
        public bool Refused;
    }

    // Pump fault repair loop U5 (KTD5, KTD12): pure logic for the pump A station (no UnityEngine). PumpStationInteraction reads
    // Evaluate each frame and submits the intent; PumpVisuals reads the shake, beacon and tag functions. Everything is derived from
    // the PlantSnapshot, so co-op clients and late joiners see the same thing as the host. Linked into ReactorSim.Core.Tests.
    public static class PumpStationModel
    {
        public const string KeyLabel = "E";

        /// <summary>A held repair sends one progress intent at most this often (seconds): 4 Hz (KTD5).</summary>
        public const double RepairHeartbeatSeconds = 0.25;

        /// <summary>Largest shake offset (metres) at any vibration.</summary>
        public const float MaxShakeM = 0.012f;

        /// <summary>Beacon flash period (seconds); the first half is lit.</summary>
        public const float BeaconPeriodSeconds = 0.6f;

        public static PumpStationView Evaluate(PlantSnapshot s, float planX, float planY, bool available, string localName)
        {
            var v = new PumpStationView();
            v.InRange = PumpStationLayout.InRange(planX, planY);
            if (!v.InRange || !available || s == null) return v;

            int idx = FeedPumps.FaultablePumpIndex;
            if (s.PumpState == null || s.PumpState.Length <= idx) return v;
            double raw = s.PumpState[idx];
            if (!FeedPumps.IsKnownState(raw)) return v;

            switch ((FeedPumpState)(int)raw)
            {
                case FeedPumpState.Running:
                case FeedPumpState.Faulted:
                    if (BeaconOn(s) || (FeedPumpState)(int)raw == FeedPumpState.Faulted)
                        return Refuse(v, "Stop pump A at the desk first");
                    v.Prompt = "Pump A: running normally";
                    return v;
                case FeedPumpState.Standby:
                    v.Prompt = "Pump A: standby";
                    return v;
                case FeedPumpState.Stopped:
                    return Offer(v, PumpAction.Inspect, KeyLabel + ": inspect pump A");
                case FeedPumpState.Inspected:
                    return Offer(v, PumpAction.Lockout, KeyLabel + ": lock out pump A");
                case FeedPumpState.LockedOut:
                    return RepairView(v, s, localName);
                case FeedPumpState.Repaired:
                    return Offer(v, PumpAction.Test, KeyLabel + ": run test on pump A");
                case FeedPumpState.Testing:
                    v.Prompt = "Testing pump A " + Percent(s.PumpTestElapsedSeconds / PumpMaintenance.TestDurationSeconds);
                    return v;
                case FeedPumpState.TestPassed:
                    return Offer(v, PumpAction.RemoveLockout, KeyLabel + ": remove lockout on pump A");
                case FeedPumpState.Available:
                    v.Prompt = "Start pump A at the desk";
                    return v;
                default:
                    return v;
            }
        }

        private static PumpStationView RepairView(PumpStationView v, PlantSnapshot s, string localName)
        {
            string holder = s.PumpRepairHolder ?? "";
            bool otherHolds = holder.Length > 0 && !string.Equals(holder, localName ?? "", StringComparison.Ordinal)
                              && !(s.PumpRepairIdleSeconds >= PumpMaintenance.RepairGraceRealSeconds);
            string pct = Percent(s.PumpRepairProgress);
            if (otherHolds)
            {
                v.Prompt = holder + " is repairing pump A " + pct;
                return v;
            }
            return Offer(v, PumpAction.Repair, "Hold " + KeyLabel + ": repair pump A " + pct);
        }

        private static PumpStationView Offer(PumpStationView v, PumpAction action, string prompt)
        {
            v.Action = action;
            v.Prompt = prompt;
            return v;
        }

        private static PumpStationView Refuse(PumpStationView v, string reason)
        {
            v.Prompt = reason;
            v.Refused = true;
            return v;
        }

        private static string Percent(double frac)
        {
            if (double.IsNaN(frac)) frac = 0.0;
            return ((int)Math.Round(Math.Max(0.0, Math.Min(1.0, frac)) * 100.0)).ToString() + "%";
        }

        /// <summary>True when a held repair should send its next progress intent, given real seconds since the last one (4 Hz at most).</summary>
        public static bool ShouldSubmitRepair(double secondsSinceLastSubmit)
        {
            if (double.IsNaN(secondsSinceLastSubmit)) return false;
            return secondsSinceLastSubmit >= RepairHeartbeatSeconds - 1e-9;
        }

        /// <summary>
        /// Same throttle, but never while the sim clock is paused: a heartbeat sent during a pause would queue and then apply a
        /// repair quantum on the first tick after resume from input given while paused.
        /// </summary>
        public static bool ShouldSubmitRepair(double secondsSinceLastSubmit, bool simPaused)
        {
            return !simPaused && ShouldSubmitRepair(secondsSinceLastSubmit);
        }

        private static bool Has(double[] a, int i) { return a != null && a.Length > i; }

        private static bool Running(PlantSnapshot s)
        {
            if (s == null || !Has(s.PumpState, FeedPumps.FaultablePumpIndex)) return false;
            double st = s.PumpState[FeedPumps.FaultablePumpIndex];
            return FeedPumps.IsKnownState(st) && FeedPumps.IsRunningState((FeedPumpState)(int)st);
        }

        /// <summary>Shake amplitude (metres): zero unless pump A runs above healthy vibration, then scaled to the cap at maximum vibration.</summary>
        public static float ShakeAmplitudeM(PlantSnapshot s)
        {
            if (!Running(s) || !Has(s.PumpVibrationMmS, FeedPumps.FaultablePumpIndex)) return 0f;
            double vib = s.PumpVibrationMmS[FeedPumps.FaultablePumpIndex];
            if (double.IsNaN(vib) || vib <= FeedPumps.HealthyVibrationMmS) return 0f;
            double span = FeedPumps.MaxVibrationMmS - FeedPumps.HealthyVibrationMmS;
            double t = Math.Min(1.0, (vib - FeedPumps.HealthyVibrationMmS) / span);
            return (float)(t * MaxShakeM);
        }

        /// <summary>Deterministic offset at a real time (seconds) for an amplitude; each axis stays within the amplitude.</summary>
        public static void ShakeOffset(float time, float amplitude, out float dx, out float dy, out float dz)
        {
            dx = amplitude * (float)Math.Sin(time * 52.0);
            dy = amplitude * 0.5f * (float)Math.Sin(time * 71.0 + 0.7);
            dz = amplitude * (float)Math.Sin(time * 63.0 + 1.9);
        }

        /// <summary>The beacon is armed from the fault until the repair clears it (faulted, tripped or at the vibration alarm).</summary>
        public static bool BeaconOn(PlantSnapshot s)
        {
            if (s == null) return false;
            if (Has(s.PumpFaultActive, FeedPumps.FaultablePumpIndex) && s.PumpFaultActive[FeedPumps.FaultablePumpIndex] > 0.5) return true;
            if (Has(s.PumpTripped, FeedPumps.FaultablePumpIndex) && s.PumpTripped[FeedPumps.FaultablePumpIndex] > 0.5) return true;
            return Running(s) && Has(s.PumpVibrationMmS, FeedPumps.FaultablePumpIndex) && s.PumpVibrationMmS[FeedPumps.FaultablePumpIndex] >= FeedPumps.HighVibrationAlarmMmS;
        }

        /// <summary>Flash phase for the armed beacon (visual only; real time).</summary>
        public static bool BeaconFlashOn(float time)
        {
            float t = time % BeaconPeriodSeconds;
            if (t < 0f) t += BeaconPeriodSeconds;
            return t < BeaconPeriodSeconds * 0.5f;
        }

        /// <summary>The lockout tag hangs on the panel while pump A is in any tagged-out state.</summary>
        public static bool TagVisible(PlantSnapshot s)
        {
            if (s == null || !Has(s.PumpState, FeedPumps.FaultablePumpIndex)) return false;
            double raw = s.PumpState[FeedPumps.FaultablePumpIndex];
            if (!FeedPumps.IsKnownState(raw)) return false;
            return PumpMaintenance.IsLockedOutState((FeedPumpState)(int)raw);
        }
    }
}
