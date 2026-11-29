using System.Collections.Generic;

// Pure numbers (no UnityEngine) for the reactor hall: the true-scale integral small modular reactor module standing in a deep
// pool, seen from a gallery. Every height is in metres above the pool floor unless it says otherwise; the editor builders read
// these constants and ReactorSim.Core.Tests checks them, so the scale claims are tested on any box and the builder cannot
// drift from them. Public engineering figures for the class of module (about 2.7 m vessel, about 18 m tall, 4.5 m containment).
namespace ReactorSim
{
    public static class HallDimensions
    {
        // ---- pool and gallery (aquarium window: the eye sits underwater, the room stays a dry pressure hull) ----
        public static readonly float WaterDepth = 22.0f;            // water surface above the pool floor
        public static readonly float DeckAboveWater = 0.15f;         // hall deck (pool rim) above the water: a low coaming, so it hides as little of the module as it can
        public static readonly float PoolRadius = 13.0f;             // large enough that the pool edge crosses the window-wall plane: water reaches the glass
        public static readonly float HallRadius = 15.0f;             // circular hall, concrete wall
        // Put the window at the fuel array's depth so the core sits mid-pane (eye 7.7 m over the pool floor, fuel glow about 7 m).
        public static readonly float GalleryEyeAboveWater = -14.3f;
        /// <summary>Standing eye over the control-room floor. One number with <see cref="StandEyeHeight"/> (a const, so the order of the initialisers cannot matter).</summary>
        public static float EyeAboveRoomFloor { get { return StandEyeHeight; } }
        /// <summary>Control-room floor above the pool floor.</summary>
        public static readonly float RoomFloorAbovePoolFloor = WaterDepth + GalleryEyeAboveWater - EyeAboveRoomFloor;
        /// <summary>Horizontal distance from the window wall to the pool axis.</summary>
        public static readonly float PoolAxisFromWall = 12.0f;
        /// <summary>Horizontal distance from the window wall to the reactor module's axis. The module stands in the pool near the glass,
        /// not on the pool axis, so it fills the pane (a module 12 m back filled a third of it).</summary>
        public static readonly float ModuleFromWall = 3.6f;
        /// <summary>Hall-space z of the module axis (the hall origin is the pool axis; negative is towards the window).</summary>
        public static float ModuleZ { get { return -(PoolAxisFromWall - ModuleFromWall); } }

        // ---- observation window (south wall) and the control-room anchors that look through it ----
        public static readonly float WindowWidth = 3.0f;
        public static readonly float WindowSill = 0.3f;              // sill high enough to keep the pane centred on the submerged eye
        public static readonly float WindowHeight = 2.3f;
        public static readonly float WindowOffsetFromDoor = 3.0f;    // opening centre, along the wall from the door centre
        public static readonly float HeaderMinWall = 0.3f;           // wall the builder keeps above the opening
        public static readonly float VesselShiftX = 1.0f;            // balance the window view between the stand and seat: the module crosses the glass 0.8 m either side of centre
        public const float StandEyeHeight = OperatorMath.StandingEyeHeight;   // one source: the eye the walking operator really has
        public const float SeatEyeHeight = OperatorMath.SeatedEyeHeight;      // the eye the player really has in the chair
        public static readonly float StandBackFromWall = 4.5f;       // STAND_Center distance from the window wall
        public static readonly float SeatBackFromWall = 6.1f;        // seat distance from the window wall (the seat view uses the seated eye height)
        public static readonly float StandAlongWall = -3.0f;         // stand position along the wall, from the window centre
        public static readonly float SeatAlongWall = 0.49f;          // seat position along the wall, from the window centre
        public static readonly float SightMarginDeg = 3.0f;          // the module must sit this far inside the opening's vertical reach
        public static readonly float SightEdgeMargin = 0.25f;        // and this far (m) inside the opening's side edges
        public static readonly float HeadDomeHeight = 1.2f;          // height of the containment head's dome above its shoulder line
        public static readonly float HeadVisibleMargin = 0.3f;       // the module must show this much more than the dome above the pool rim, from the stand and the seat

        // ---- reactor module (vessel inside containment, both standing on the pool floor) ----
        public static readonly float VesselDiameter = 2.7f;
        public static readonly float VesselBase = 1.4f;              // lower head sits on a skirt this high
        public static readonly float VesselHeight = 18.8f;           // overall, lower head to upper head
        public static readonly float ContainmentDiameter = 4.5f;
        public static readonly float ContainmentBase = 0.6f;
        public static readonly float ContainmentHeight = 20.85f;      // overall, base to head
        public static readonly int PumpHousingCount = 4;             // canned recirculation pump motors on the vessel (pumped integral design)

        public static float VesselTop { get { return VesselBase + VesselHeight; } }
        public static float ContainmentTop { get { return ContainmentBase + ContainmentHeight; } }
        /// <summary>Height at which the steam and feedwater stubs run sideways to the pool wall (just under the surface).</summary>
        public static float PipeRunHeight { get { return WaterDepth - 0.45f; } }
        /// <summary>Module-space x where the steam and feedwater lines leave the containment head.</summary>
        public const float SteamLineStartX = 0.85f;
        /// <summary>Module-space z of the steam line (the thicker one, nearer the glass) and of the feedwater line.</summary>
        public const float SteamLineZ = -0.55f, FeedLineZ = 0.55f;
        /// <summary>Module-space x of the pool-wall penetration the steam and feedwater lines run to (the pool wall is nearer the module axis than the pool radius, as the module is off the pool axis).</summary>
        public static float SteamLineWallX { get { return (float)System.Math.Sqrt(System.Math.Max(1.0, PoolRadius * PoolRadius - System.Math.Pow(-ModuleZ + 0.6, 2.0))) - 0.1f; } }
        /// <summary>The fuel and lower rod-drive band, measured above the pool floor.</summary>
        public static readonly float VesselBandLow = VesselBase + 4.5f;
        public static readonly float VesselBandHigh = VesselBase + 7.5f;
        /// <summary>Half-width (m) of the fuel array seen from the window: the 3 x 3 assemblies at 0.37 m pitch that Blender/scripts/make_vessel_internals.py builds (3 x 0.37 / 2). Nothing the relief lines add may cross its projected footprint (R9).</summary>
        public const float FuelArrayHalfWidth = 0.555f;
        /// <summary>The fuel array and its glow, rather than the empty vessel mid-body.</summary>
        public static float SightTargetHeight { get { return VesselBase + 5.2f; } }
        /// <summary>Eye height over the pool floor for a viewpoint at the given eye height over the room floor.</summary>
        public static float EyeAbovePoolFloor(float eyeAboveRoomFloor) { return RoomFloorAbovePoolFloor + eyeAboveRoomFloor; }

        // ---- spent-fuel racks (on a ledge on the far wall, shallow enough to read from the gallery) ----
        public static readonly float RackLedgeHeight = 14.5f;        // ledge top above the pool floor
        public static readonly int RackArrays = 3;
        public static readonly int RackRows = 6;
        public static readonly int RackColumns = 10;
        public static readonly float RackCellHeight = 3.2f;
        public static readonly float RackHazeLength = 3.6f;          // haze cone above the rack top, kept under the surface

        // ---- crane (parked behind the pool, out of the sight line to the module) ----
        public static readonly float CraneBridgeZ = 10.0f;           // bridge centre in hall space (+z is away from the window)
        public static readonly float CraneRailAboveDeck = 5.2f;      // rail height over the hall deck
        public static readonly float HallCeilingAboveDeck = 10.0f;   // hall ceiling over the deck: clears the trolley and motor on the crane

        // ---- budgets (KTD9). The graded copies live in scripts/check-captures.sh; these are the build-time sanity limits ----
        public static readonly int MaxRealtimeLights = 4;            // realtime lights on the hall layer: 2 pixel lights plus 2 vertex lights (WingCheck pins the split; QualitySettings caps pixel lights at 3)
        public static readonly int RackLights = 1;                   // one shared real light for all rack arrays; the glow cue is emissive first
        public static readonly int MaxHallTriangles = 120000;

        /// <summary>Everything that must hold for the module to be the size the plan promises. Empty means all true.</summary>
        public static List<string> Validate()
        {
            var bad = new List<string>();
            if (VesselDiameter < 2.6f || VesselDiameter > 2.8f) bad.Add("vessel diameter " + VesselDiameter + " m is not about 2.7 m");
            if (VesselHeight < 18.0f || VesselHeight > 20.0f) bad.Add("vessel height " + VesselHeight + " m is not 18 to 20 m");
            if (ContainmentDiameter < 4.4f || ContainmentDiameter > 4.6f) bad.Add("containment diameter " + ContainmentDiameter + " m is not about 4.5 m");
            if (ContainmentDiameter - VesselDiameter < 1.0f) bad.Add("no room for pump housings between the vessel and the containment");
            if (VesselBase < ContainmentBase) bad.Add("the vessel starts below the containment floor");
            if (VesselTop >= ContainmentTop) bad.Add("the vessel top pokes through the containment head");
            if (ContainmentTop >= WaterDepth - 0.5f) bad.Add("the containment head is not under the water");
            if (PipeRunHeight <= ContainmentTop) bad.Add("the steam stubs would run below the containment head");
            if (PipeRunHeight >= WaterDepth) bad.Add("the steam stubs would run above the water");
            if (SteamLineWallX <= SteamLineStartX + 4.0f) bad.Add("the steam line is too short to carry the relief and bypass anchors");
            if (ContainmentDiameter * 0.5f + 1.0f > PoolRadius) bad.Add("the containment does not fit in the pool");
            if (PoolRadius + 1.0f > HallRadius) bad.Add("the pool does not fit in the hall");
            if (RackLedgeHeight >= WaterDepth - 3.0f) bad.Add("the rack ledge is too shallow to be under water");
            if (RackLedgeHeight < ContainmentBase + 4.0f) bad.Add("the rack ledge is too deep to read from the gallery");
            if (RackLedgeHeight + RackCellHeight + RackHazeLength >= WaterDepth) bad.Add("the rack haze would poke above the water");
            if (RackLights < 1 || RackLights > 2) bad.Add("the racks need one or two real lights");
            if (MaxRealtimeLights > 4) bad.Add("more than 4 real lights on the hall layer exceeds the default pixel-light count");
            if (HallCeilingAboveDeck < CraneRailAboveDeck + 3.5f) bad.Add("the hall ceiling is lower than the top of the crane trolley");
            if (WindowSill >= StandEyeHeight) bad.Add("the window sill is above the standing eye");
            if (WindowSill >= SeatEyeHeight) bad.Add("the window sill is above the seated eye");
            if (ModuleFromWall < ContainmentDiameter * 0.5f + 1.0f) bad.Add("the module is closer to the glass than its containment and a 1 m walkway allow");
            if (-ModuleZ + ContainmentDiameter * 0.5f + 1.0f > PoolRadius) bad.Add("the module does not fit in the pool at its offset");
            if (PoolRadius - PoolAxisFromWall < 0.5f) bad.Add("the pool edge does not reach the window wall: no water at the glass");
            bad.AddRange(HallSightline.CheckWindowReach());
            return bad;
        }
    }
}
