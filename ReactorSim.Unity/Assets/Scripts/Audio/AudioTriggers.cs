using ReactorSim;
using ReactorSim.Instruments;

// Pure trigger rules for the one-shot and alarm sounds (no UnityEngine; linked into ReactorSim.Core.Tests). Each rule
// watches a signal and says when to fire, so the engine side only plays the clip.

/// <summary>
/// Annunciator chime: fires when the count of newly raised (unacknowledged) alarms goes up. Never fires for an alarm that
/// is already showing, for an acknowledge, for a clear, or for the alarms present when the tracker first reports.
/// </summary>
public sealed class ChimeRule
{
    private int last;
    private bool primed;

    /// <summary>seeded is AlarmTracker.Seeded; raisedCount is AlarmTracker.RaisedCount. True when the chime should sound.</summary>
    public bool Update(bool seeded, int raisedCount)
    {
        if (!seeded) return false;
        if (!primed)
        {
            primed = true;
            last = raisedCount;
            return false;
        }
        bool fire = raisedCount > last;
        last = raisedCount;
        return fire;
    }
}

/// <summary>
/// Rising edge of the SCRAM flag: true on the one update where it goes false to true. Holding the SCRAM, resetting it
/// and tripping it again each count once; a plant that is already scrammed when first seen (a loaded state) fires nothing.
/// The rod-drop clunk plays on this edge, so it sounds once per SCRAM.
/// </summary>
public sealed class ScramEdgeRule
{
    private bool last;
    private bool primed;

    public bool Update(bool scrammed)
    {
        if (!primed)
        {
            primed = true;
            last = scrammed;
            return false;
        }
        bool edge = scrammed && !last;
        last = scrammed;
        return edge;
    }
}

/// <summary>
/// The klaxon: sounds while any AudioPriority.HornAlarms condition is raised and unacknowledged. Each condition is
/// tracked on its own, so a SCRAM sounds the klaxon once when it rises; acknowledging silences it and it stays silent
/// while the SCRAM holds; only a reset and a new SCRAM (or another new condition) sounds it again.
/// </summary>
public sealed class HornRule
{
    private readonly AlarmTracker tracker = new AlarmTracker();
    private readonly System.Func<string, bool> raised;
    private PlantSnapshot snapshot;

    public HornRule()
    {
        raised = name => AudioPriority.HornConditionRaised(name, snapshot);
    }

    /// <summary>Advances with the latest snapshot (null reads as nothing raised); true while the klaxon should sound.</summary>
    public bool Update(PlantSnapshot s)
    {
        snapshot = s;
        tracker.Update(AudioPriority.HornAlarms, raised, s != null ? s.AlarmAckSeq : 0);
        return tracker.AnyUnacked;
    }
}
