// ReactorSim.Core - feed pump equipment: three pumps, a per-pump capacity ceiling on delivered feed,
// a bearing fault on pump A (rising vibration, falling capacity) and a high-vibration trip latch.
// Deterministic: everything advances in sim time through Step(dt); there is no clock and no randomness here.

using System;
using System.Collections.Generic;

namespace ReactorSim
{
    // Pump A walks this order (plan state diagram). Standby is the healthy idle lineup of pump B at plant start.
    // Values are serialized as numbers; append only, and keep existing values.
    public enum FeedPumpState
    {
        Running = 0,
        Faulted = 1,    // running with a bearing fault (degrading)
        Stopped = 2,
        Inspected = 3,
        LockedOut = 4,
        Repaired = 5,
        Testing = 6,
        TestPassed = 7,
        Available = 8,
        Standby = 9
    }

    public sealed class FeedPumps
    {
        public const int Count = 3;
        public const int FaultablePumpIndex = 0; // only feed pump A carries a bearing fault in this slice

        private static readonly string[] Ids =
        {
            "equip.feed_pump_a",
            "equip.feed_pump_b",
            "equip.feed_pump_c"
        };

        public static readonly IReadOnlyList<string> EquipmentIds = Array.AsReadOnly(Ids);

        // Capacity of one healthy pump, as a fraction of the full-power feed (Thermal.RatedBoilOffPerSec).
        // Two healthy pumps cover 1.2x full-power feed. A ceiling of exactly 1.0x would change the steam-demand-1.2 run
        // (it feeds up to 1.05x), so the pumps carry headroom (plan Risks row 1); FeedPumpDeterminismTests pins it.
        public const double RatedCapacityFrac = 0.6;

        // Vibration levels (mm/s) are original gameplay design choices, not cited plant data: a calm baseline, an
        // alarm that gives the operator minutes to respond, a trip well above it, and a display ceiling.
        public const double HealthyVibrationMmS = 1.0;
        public const double HighVibrationAlarmMmS = 4.5;
        public const double HighVibrationTripMmS = 11.0;
        public const double MaxVibrationMmS = 20.0;

        // Fault progression per sim second at severity 1.0. Vibration reaches the alarm in about 4 sim minutes and the
        // trip in about 11; capacity (pump rating x condition) falls to zero in about 14.
        public const double VibrationRiseMmSPerSec = 0.015;
        public const double ConditionLossPerSec = 0.0012;

        public const double MinFaultSeverity = 0.1;
        public const double MaxFaultSeverity = 2.0;
        public const double MildFaultSeverity = 0.5; // the guided mission's gentler fault

        private readonly FeedPumpState[] _state = new FeedPumpState[Count];
        private readonly bool[] _faultActive = new bool[Count];
        private readonly bool[] _tripped = new bool[Count];
        private readonly double[] _vibration = new double[Count];
        private readonly double[] _condition = new double[Count];
        private readonly double[] _severity = new double[Count];

        public int RepairCount { get; internal set; }

        public FeedPumps()
        {
            Reset();
        }

        public static int IndexOf(string equipmentId)
        {
            if (equipmentId == null) return -1;
            for (int i = 0; i < Ids.Length; i++)
                if (string.Equals(Ids[i], equipmentId, StringComparison.Ordinal)) return i;
            return -1;
        }

        // Default lineup: A and C running, B on standby, everything healthy.
        public void Reset()
        {
            for (int i = 0; i < Count; i++)
            {
                _state[i] = DefaultState(i);
                _faultActive[i] = false;
                _tripped[i] = false;
                _vibration[i] = DefaultVibration(i);
                _condition[i] = 1.0;
                _severity[i] = 1.0;
            }
            RepairCount = 0;
        }

        private static FeedPumpState DefaultState(int i)
        {
            return i == 1 ? FeedPumpState.Standby : FeedPumpState.Running;
        }

        private static double DefaultVibration(int i)
        {
            return DefaultState(i) == FeedPumpState.Running ? HealthyVibrationMmS : 0.0;
        }

        // ---- Read API ----

        public FeedPumpState StateOf(int i) { return InRange(i) ? _state[i] : FeedPumpState.Stopped; }

        public bool IsRunning(int i)
        {
            return InRange(i) && IsRunningState(_state[i]);
        }

        // Running, with or without a bearing fault.
        public static bool IsRunningState(FeedPumpState s)
        {
            return s == FeedPumpState.Running || s == FeedPumpState.Faulted;
        }

        // Running, no bearing fault and not tripped.
        public bool IsHealthyRunning(int i)
        {
            return StateOf(i) == FeedPumpState.Running && !IsFaulted(i) && !IsTripped(i);
        }

        public bool IsFaulted(int i) { return InRange(i) && _faultActive[i]; }
        public bool IsTripped(int i) { return InRange(i) && _tripped[i]; }
        public double VibrationMmS(int i) { return InRange(i) ? _vibration[i] : 0.0; }
        public double Condition(int i) { return InRange(i) ? _condition[i] : 0.0; }
        public double FaultSeverity(int i) { return InRange(i) ? _severity[i] : 1.0; }

        // High-vibration alarm: a running pump at or above the alarm level, or a pump the vibration trip stopped.
        public bool IsHighVibration(int i)
        {
            if (!InRange(i)) return false;
            return _tripped[i] || (IsRunning(i) && _vibration[i] >= HighVibrationAlarmMmS);
        }

        // Delivered capacity of one pump as a fraction of the full-power feed; zero unless it is running.
        public double CapacityFrac(int i)
        {
            return IsRunning(i) ? RatedCapacityFrac * _condition[i] : 0.0;
        }

        public double TotalRunningCapacityFrac
        {
            get
            {
                double sum = 0.0;
                for (int i = 0; i < Count; i++) sum += CapacityFrac(i);
                return sum;
            }
        }

        private static bool InRange(int i) { return i >= 0 && i < Count; }

        // ---- Desk-level run control (U2 wraps these in intents and adds lockout, repair and test) ----

        // Starts a healthy, untripped pump that is on standby, stopped or available. A faulted or tripped pump needs repair first.
        public bool TryStart(int i)
        {
            if (!InRange(i)) return false;
            if (_tripped[i] || _faultActive[i]) return false;
            var st = _state[i];
            if (st != FeedPumpState.Standby && st != FeedPumpState.Stopped && st != FeedPumpState.Available) return false;
            _state[i] = FeedPumpState.Running;
            _vibration[i] = HealthyVibrationMmS;
            return true;
        }

        // Stops a running pump. The bearing fault, if any, stays until repaired.
        public bool TryStop(int i)
        {
            if (!IsRunning(i)) return false;
            _state[i] = FeedPumpState.Stopped;
            _vibration[i] = 0.0;
            return true;
        }

        // R4: a fault starts only on a healthy, running pump A. Anything else is refused and changes nothing.
        public bool InjectBearingFault(int i, double severity)
        {
            if (i != FaultablePumpIndex) return false;
            if (_state[i] != FeedPumpState.Running || _faultActive[i] || _tripped[i]) return false;
            double sev = double.IsNaN(severity) || severity <= 0.0 ? 1.0 : severity;
            _severity[i] = Physics.Clamp(sev, MinFaultSeverity, MaxFaultSeverity);
            _faultActive[i] = true;
            _state[i] = FeedPumpState.Faulted;
            return true;
        }

        // Pump A is repaired: full condition, no fault, trip cleared, one more repair counted. The run state is left
        // to the caller (U2 moves it to Repaired); a pump still marked Faulted returns to Running.
        internal bool RestoreHealthy(int i)
        {
            if (!InRange(i)) return false;
            _faultActive[i] = false;
            _tripped[i] = false;
            _condition[i] = 1.0;
            _severity[i] = 1.0;
            if (_state[i] == FeedPumpState.Faulted) _state[i] = FeedPumpState.Running;
            _vibration[i] = _state[i] == FeedPumpState.Running ? HealthyVibrationMmS : 0.0;
            RepairCount++;
            return true;
        }

        internal void SetState(int i, FeedPumpState state)
        {
            if (InRange(i)) _state[i] = state;
        }

        // ---- Time step ----

        public void Step(double dt)
        {
            if (!(dt > 0.0)) return;
            for (int i = 0; i < Count; i++)
            {
                if (IsRunning(i))
                {
                    if (_faultActive[i])
                    {
                        _vibration[i] = Math.Min(MaxVibrationMmS, _vibration[i] + VibrationRiseMmSPerSec * _severity[i] * dt);
                        _condition[i] = Math.Max(0.0, _condition[i] - ConditionLossPerSec * _severity[i] * dt);
                        if (_vibration[i] >= HighVibrationTripMmS)
                        {
                            _tripped[i] = true;
                            _state[i] = FeedPumpState.Stopped;
                            _vibration[i] = 0.0;
                        }
                    }
                    else
                    {
                        _vibration[i] = HealthyVibrationMmS;
                    }
                }
                else
                {
                    _vibration[i] = _state[i] == FeedPumpState.Testing && !_faultActive[i] ? HealthyVibrationMmS : 0.0;
                }
            }
        }

        // ---- Snapshot ----

        public void Capture(PlantSnapshot s)
        {
            for (int i = 0; i < Count; i++)
            {
                s.PumpState[i] = (double)(int)_state[i];
                s.PumpVibrationMmS[i] = _vibration[i];
                s.PumpCondition[i] = _condition[i];
                s.PumpFaultActive[i] = _faultActive[i] ? 1.0 : 0.0;
                s.PumpTripped[i] = _tripped[i] ? 1.0 : 0.0;
                s.PumpFaultSeverity[i] = _severity[i];
            }
            s.PumpRepairCount = RepairCount;
        }

        // A missing or short array falls back to the default lineup. An unknown state value restores fail-closed:
        // stopped and faulted, so nothing starts it without a repair.
        public void Restore(PlantSnapshot s)
        {
            for (int i = 0; i < Count; i++)
            {
                double raw = At(s.PumpState, i, (double)(int)DefaultState(i));
                bool known = IsKnownState(raw);
                var state = known ? (FeedPumpState)(int)raw : FeedPumpState.Stopped;
                // A non-finite flag (malformed snapshot entry) fails closed: faulted and tripped, never silently healthy.
                double faultRaw = At(s.PumpFaultActive, i, 0.0);
                double trippedRaw = At(s.PumpTripped, i, 0.0);
                bool fault = !known || state == FeedPumpState.Faulted || !Physics.IsFinite(faultRaw) || faultRaw >= 0.5;
                bool tripped = !Physics.IsFinite(trippedRaw) || trippedRaw >= 0.5;
                if (state == FeedPumpState.Running && fault) state = FeedPumpState.Faulted;
                if (tripped && (state == FeedPumpState.Running || state == FeedPumpState.Faulted)) state = FeedPumpState.Stopped;

                _state[i] = state;
                _faultActive[i] = fault;
                _tripped[i] = tripped;
                _condition[i] = Physics.Clamp(Finite(At(s.PumpCondition, i, 1.0), 1.0), 0.0, 1.0);
                _vibration[i] = Physics.Clamp(Finite(At(s.PumpVibrationMmS, i, DefaultVibration(i)), DefaultVibration(i)), 0.0, MaxVibrationMmS);
                _severity[i] = Physics.Clamp(Finite(At(s.PumpFaultSeverity, i, 1.0), 1.0), MinFaultSeverity, MaxFaultSeverity);
            }
            RepairCount = Math.Max(0, s.PumpRepairCount);
        }

        // Restore-path guard that does not count toward Physics.SanitizeHits (that counter flags numerics failures on the step path).
        private static double Finite(double v, double fallback)
        {
            return Physics.IsFinite(v) ? v : fallback;
        }

        // True for a finite whole number that is a defined FeedPumpState value.
        public static bool IsKnownState(double raw)
        {
            if (!Physics.IsFinite(raw)) return false;
            if (raw < 0.0 || raw > (double)(int)FeedPumpState.Standby) return false;
            return raw == Math.Floor(raw);
        }

        private static double At(double[] arr, int i, double fallback)
        {
            return arr != null && i < arr.Length ? arr[i] : fallback;
        }
    }
}
