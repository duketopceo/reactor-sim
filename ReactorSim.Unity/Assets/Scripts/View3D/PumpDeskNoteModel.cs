using System;
using ReactorSim;

// Pure logic (no UnityEngine): the one-line desk note about feed pump A, derived from the snapshot only (KTD4: the UI never
// reads the intent result). It explains a refused START at the desk: the note says who tagged the pump out, that it is under
// test, or that it still needs repair, and it is empty while the pump is healthy. Linked into ReactorSim.Core.Tests.
public static class PumpDeskNoteModel
{
    public const string PumpName = "Pump A";

    public static string Note(PlantSnapshot s)
    {
        int a = FeedPumps.FaultablePumpIndex;
        if (s == null || s.PumpState == null || a >= s.PumpState.Length) return "";
        double raw = s.PumpState[a];
        if (double.IsNaN(raw) || double.IsInfinity(raw)) return "";
        var state = (FeedPumpState)(int)Math.Round(raw);

        if (state == FeedPumpState.Testing) return PumpName + " under test";
        if (PumpMaintenance.IsLockedOutState(state))
        {
            string holder = s.PumpLockoutHolder == null ? "" : s.PumpLockoutHolder.Trim();
            return holder.Length > 0 ? PumpName + " locked out by " + holder : PumpName + " locked out";
        }
        return NeedsRepair(s, a, state) ? PumpName + " needs repair" : "";
    }

    private static bool NeedsRepair(PlantSnapshot s, int a, FeedPumpState state)
    {
        if (state == FeedPumpState.Faulted) return true;
        bool faulted = s.PumpFaultActive != null && a < s.PumpFaultActive.Length && s.PumpFaultActive[a] > 0.5;
        bool tripped = s.PumpTripped != null && a < s.PumpTripped.Length && s.PumpTripped[a] > 0.5;
        return faulted || tripped;
    }
}
