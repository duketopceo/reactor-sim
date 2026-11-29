using System;

// Pure logic (no UnityEngine): where the lift call point is and what its prompt says (Phase 2 KTD7). The operator is "at the call
// point" when standing on a landing of the car: both landings share one plan position (the car's centre line), so the floor under
// the feet decides which one. LiftInteraction (the MonoBehaviour) reads this and drives LiftTransitionModel. Linked into ReactorSim.Core.Tests.
namespace ReactorSim
{
    public static class LiftCallModel
    {
        /// <summary>Horizontal reach (m) of a landing's call point: inside the car, which is 2.4 m wide.</summary>
        public const float ReachM = 1.0f;
        /// <summary>The feet must be within this height (m) of the landing floor.</summary>
        public const float FloorToleranceM = 0.5f;
        /// <summary>The activation key.</summary>
        public const string KeyLabel = "E";

        /// <summary>
        /// The landing the operator can call the lift from, given the feet position in the room frame (x, y plan, h height), or null
        /// when none is in reach or any input is not finite.
        /// </summary>
        public static RouteGraph.LiftLanding Nearest(float x, float y, float floorH)
        {
            if (float.IsNaN(x) || float.IsInfinity(x) || float.IsNaN(y) || float.IsInfinity(y) || float.IsNaN(floorH) || float.IsInfinity(floorH)) return null;
            RouteGraph.LiftLanding best = null;
            float bestD = float.MaxValue;
            foreach (var l in RouteGraph.Landings)
            {
                if (Math.Abs(floorH - l.FloorH) > FloorToleranceM) continue;
                float dx = x - l.X, dy = y - l.Y;
                float d = (float)Math.Sqrt(dx * dx + dy * dy);
                if (d <= ReachM && d < bestD) { bestD = d; best = l; }
            }
            return best;
        }

        /// <summary>
        /// True when the lift may be called: the operator's input is live (RoomInputGate disables OperatorController for the tablet,
        /// clipboard and checklist) and the pause menu is closed. A transfer already running is not affected.
        /// </summary>
        public static bool Available(bool operatorInputEnabled, bool pauseMenuOpen)
        {
            return operatorInputEnabled && !pauseMenuOpen;
        }

        /// <summary>The prompt shown at a landing, or null for an unknown landing.</summary>
        public static string Prompt(string landingId)
        {
            if (landingId == "landing.lift_lower") return KeyLabel + "  ride the lift up to the reactor deck";
            if (landingId == "landing.lift_upper") return KeyLabel + "  ride the lift down to the corridor";
            return null;
        }
    }
}
