// Pure (no UnityEngine): the LED honesty rule (control-room polish KTD6). Every glowing indicator is exactly one of
//   Bound       driven by an existing state source (a lamp predicate, the alarm tracker, a control state, CRT page liveness, snapshot presence);
//   Constant    a fixed non-informational power or standby light, never changing with plant state while its equipment is shown powered;
//   Unavailable dark: an out-of-service row, a standby face, or a state with no source.
// There is no flicker or random class by construction: a Bound or Constant LED is either steadily on or steadily off for a given input.
namespace ReactorSim.View3D
{
    public enum LedKind { Bound, Constant, Unavailable }

    public static class LedSource
    {
        /// <summary>
        /// Classifies an LED. outOfService: the row is tagged out of service (readiness needs_core_model or a pending binding). standbyFace:
        /// the monitor face is a standby page, not a live CRT page. hasSource: an existing state source drives it. isPowerClass: a fixed power light.
        /// Out of service and standby always win and stay dark.
        /// </summary>
        public static LedKind Classify(bool outOfService, bool standbyFace, bool hasSource, bool isPowerClass)
        {
            if (outOfService || standbyFace) return LedKind.Unavailable;
            if (hasSource) return LedKind.Bound;
            if (isPowerClass) return LedKind.Constant;
            return LedKind.Unavailable;
        }

        /// <summary>Whether the LED is lit. Bound follows its source, Constant is on, Unavailable is off.</summary>
        public static bool Lit(LedKind kind, bool sourceActive)
        {
            switch (kind)
            {
                case LedKind.Bound: return sourceActive;
                case LedKind.Constant: return true;
                default: return false;
            }
        }

        /// <summary>The link LED rows on the panel headers are Bound to one source only: the plant snapshot being present. Green when live, the amber row when not.</summary>
        public static bool LinkRowLit(bool snapshotPresent, bool amberRow)
        {
            return amberRow ? !snapshotPresent : snapshotPresent;
        }

        /// <summary>A monitor power LED is Bound to its page: lit while a live CRT page shows, dark for a standby face or out-of-service tag.</summary>
        public static bool MonitorPowerLit(bool livePage, bool snapshotPresent, bool outOfService, bool standbyFace)
        {
            var kind = Classify(outOfService, standbyFace, true, false);
            return Lit(kind, livePage && snapshotPresent);
        }
    }
}
