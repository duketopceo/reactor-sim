using System;
using System.Collections.Generic;
using ReactorSim;

// Pure turbine-hall equipment model (no UnityEngine); linked into ReactorSim.Core.Tests. Rotor speed comes only from the snapshot,
// so a tripped turbine coasts down exactly as the simulation does: no decay or lag is added here. Plates reuse the Phase 1 readout
// rules of PlantWallMapModel (actual vs "% command", "kW heat", "N/M" for anything unmodeled). The plant model has only aggregate
// feed readings, so the feed pumps share one group plate and no plate is bound to a single pump.
public static class TurbineHallModel
{
    public const string Turbine = "equip.turbine";
    public const string Generator = "equip.generator";
    public const string Condenser = "equip.condenser";
    public const string FeedPumpGroup = "equip.feed_pump_group";

    public static readonly string[] EquipmentIds = { Turbine, Generator, Condenser, FeedPumpGroup };

    // Visual rotor speed 0..1 for the turbine rotor: the wall model's turbine speed, which already stops the rotor for a missing
    // or non-finite reading, so the hall and the wall can never disagree.
    public static double RotorSpeed(PlantSnapshot s)
    {
        return PlantWallMapModel.RotorSpeed(true, s);
    }

    // Status plate text for an equipment ID; null for an unknown ID, N/M for a missing snapshot.
    public static string Plate(string equipmentId, PlantSnapshot s)
    {
        switch (equipmentId)
        {
            case Turbine: return PlantWallMapModel.ComponentReadout("Turbine", s);
            case Generator: return PlantWallMapModel.ComponentReadout("Generator", s);
            case Condenser: return PlantWallMapModel.ComponentReadout("Condenser", s);
            case FeedPumpGroup: return PlantWallMapModel.ComponentReadout("FeedPump", s);
            default: return null;
        }
    }
    // Lamp state behind a plate: the wall's own component status, so the hall and the wall can never disagree. Unavailable for an unknown ID.
    public static PlantWallMapModel.Status PlateStatus(string equipmentId, PlantSnapshot s)
    {
        switch (equipmentId)
        {
            case Turbine: return PlantWallMapModel.Component("Turbine", s);
            case Generator: return PlantWallMapModel.Component("Generator", s);
            case Condenser: return PlantWallMapModel.Component("Condenser", s);
            case FeedPumpGroup: return PlantWallMapModel.Component("FeedPump", s);
            default: return PlantWallMapModel.Status.Unavailable;
        }
    }

    // ---- engine-side contract: names the Blender asset (Blender/scripts/make_turbine_hall.py) and TurbineHallBinder share ----

    // The hall's display cutaway already owns the name ROTOR_Turbine_PIV, and asset identities are unique across the manifest, so the
    // turbine-hall rotor is ROTOR_TurbineHall_PIV. Its axis marker follows the RS_ROD_RotorAxis_ convention the other rotors use.
    public const string RotorPivot = "ROTOR_TurbineHall_PIV";
    public const string RotorAxisMarker = "RS_ROD_RotorAxis_TurbineHall_PIV";

    // Same readable visual mapping as ReactorAssetMotion: full speed turns 240 degrees a second so a fast rotor never aliases to still.
    public const float RotorDegPerSecondAtRated = 240f;

    // The walk lane (route y) that stays free of equipment: the corridor axis the entrance and floor route points sit on.
    public const float LaneMinY = 0.5f, LaneMaxY = 3.5f;

    private static string Key(string equipmentId)
    {
        switch (equipmentId)
        {
            case Turbine: return "Turbine";
            case Generator: return "Generator";
            case Condenser: return "Condenser";
            case FeedPumpGroup: return "FeedPumpGroup";
            default: return null;
        }
    }

    /// <summary>Authored equipment pivot for an ID (RS_THL_Turbine_PIV and so on); null for an unknown ID.</summary>
    public static string EquipmentPivot(string equipmentId) { string k = Key(equipmentId); return k == null ? null : "RS_THL_" + k + "_PIV"; }
    /// <summary>Authored status-plate pivot for an ID; null for an unknown ID.</summary>
    public static string PlatePivot(string equipmentId) { string k = Key(equipmentId); return k == null ? null : "RS_THL_Plate" + k + "_PIV"; }
    /// <summary>Marker on the plate's front face where the live text is centred; its offset from the plate pivot is the face normal.</summary>
    public static string PlateTextMarker(string equipmentId) { string k = Key(equipmentId); return k == null ? null : "RS_THL_Plate" + k + "_Text_PIV"; }

    /// <summary>
    /// Signed rotor turn for one frame in degrees about the authored axis. Speed comes only from the snapshot, so a tripped turbine
    /// coasts down exactly as the simulation does. A missing snapshot, a non-finite reading or a bad frame time turns nothing.
    /// </summary>
    public static float RotorStepDeg(PlantSnapshot s, float deltaTime)
    {
        if (s == null || float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) || deltaTime <= 0f) return 0f;
        double speed = RotorSpeed(s);
        if (double.IsNaN(speed) || double.IsInfinity(speed)) return 0f;
        return (float)(-speed * RotorDegPerSecondAtRated * deltaTime);
    }

    /// <summary>Where the equipment stands, in route frame (x, y plan, h height). Colliders and the walk-lane test derive from it.</summary>
    public static RouteGraph.Box Footprint(string equipmentId)
    {
        switch (equipmentId)
        {
            case Turbine: return new RouteGraph.Box(equipmentId, 34.0f, 5.0f, 0.0f, 46.5f, 8.0f, 4.7f);
            case Generator: return new RouteGraph.Box(equipmentId, 46.5f, 5.0f, 0.0f, 55.5f, 8.0f, 4.4f);
            case Condenser: return new RouteGraph.Box(equipmentId, 37.0f, -5.0f, 0.0f, 49.0f, -1.3f, 3.4f);
            case FeedPumpGroup: return new RouteGraph.Box(equipmentId, 50.8f, -7.0f, 0.0f, 57.8f, -1.3f, 1.8f);
            default: throw new ArgumentException("unknown equipment id: " + equipmentId, "equipmentId");
        }
    }
}
