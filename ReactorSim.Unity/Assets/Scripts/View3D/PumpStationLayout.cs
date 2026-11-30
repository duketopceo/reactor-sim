using System;

namespace ReactorSim
{
    // Pump fault repair loop U4 (KTD2, KTD13): the pump station at feed pump A. Pure (no UnityEngine) so Core tests pin it.
    // EquipmentId is Core's FeedPumps.EquipmentIds[0]; the pivot names are the constants in Blender/scripts/make_turbine_hall.py;
    // EquipmentIdTests fails when any of them drifts. The station position is the local panel in route frame (x, y plan, h height).
    public static class PumpStationLayout
    {
        public const string EquipmentId = "equip.feed_pump_a";
        public const string RoutePointId = "route.feed_pump_a";

        /// <summary>Motor and casing of pump A, split out of the feed group so they can shake.</summary>
        public const string PumpPivot = "RS_THL_FeedPumpA_PIV";
        /// <summary>The local panel beside pump A, on the walk-lane side.</summary>
        public const string PanelPivot = "RS_THL_FeedPumpA_Panel_PIV";
        /// <summary>Amber beacon lens on top of the panel; off by default.</summary>
        public const string BeaconPivot = "RS_THL_FeedPumpA_Beacon_PIV";
        /// <summary>Lockout tag hanging on the panel face; hidden by default.</summary>
        public const string TagPivot = "RS_THL_FeedPumpA_Tag_PIV";

        public static readonly string[] AllPivots = { PumpPivot, PanelPivot, BeaconPivot, TagPivot };

        /// <summary>The pivots whose meshes move or switch at runtime, so they stay out of static batching.</summary>
        public static readonly string[] MovingPivots = { PumpPivot, BeaconPivot, TagPivot };

        public const float StationX = 51.6f, StationY = -1.1f, StationH = 1.2f;

        /// <summary>How near the station the operator must stand (plan distance, metres) for the E-key prompt to show.</summary>
        public const float InteractionRangeM = 2.5f;

        /// <summary>True when a route-frame plan position is within reach of the station. A non-finite position is never in range.</summary>
        public static bool InRange(float x, float y)
        {
            if (float.IsNaN(x) || float.IsNaN(y) || float.IsInfinity(x) || float.IsInfinity(y)) return false;
            float dx = x - StationX, dy = y - StationY;
            return dx * dx + dy * dy <= InteractionRangeM * InteractionRangeM;
        }
    }
}
