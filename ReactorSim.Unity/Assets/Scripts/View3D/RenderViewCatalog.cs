using System;
using System.Collections.Generic;

namespace ReactorSim
{
    // Pure catalog (no UnityEngine) of the named render views RoomRender and RenderPerf walk. Control-room views keep their scene
    // anchors (the editor reads the real pose from the scene); hall and wing views derive from RouteGraph route points.
    // Frame: room frame of RouteGraph (X, Y plan, H height; heading from +y toward +x). The built scene is that frame turned 180
    // degrees about the vertical axis (measured: STAND_Center, room frame (6.0, 4.5), sits at Unity (-6.0, 1.65, -4.5)), so
    //     Unity position = (-X, H, -Y)       and       Unity yaw = HeadingDeg + 180 (wrapped to 0..360).
    // For anchored views X/Y/H are a nominal reference (the control room centre at standing eye height), used for validation only.
    public static class RenderViewCatalog
    {
        public sealed class ViewDef
        {
            public string Name;
            /// <summary>Scene object whose transform is the camera pose, or null when the pose is derived.</summary>
            public string AnchorName;
            /// <summary>RouteGraph route point the pose derives from, or null for scene-anchored views.</summary>
            public string RoutePointId;
            public string RoomId;
            /// <summary>Name of the scene root that must exist for the view to mean anything.</summary>
            public string RootName;
            public float X, Y, H, HeadingDeg;
            /// <summary>For a plant-state view: the name of the base view whose pose it reuses; null for every other view.</summary>
            public string BaseName;
            /// <summary>For a plant-state view: one of StateShutdown, StateHalfPower, StateScram; null for every other view.</summary>
            public string State;
            public float UnityX { get { return -X; } }
            public float UnityY { get { return H; } }
            public float UnityZ { get { return -Y; } }
            public float UnityYawDeg { get { return (HeadingDeg + 180f) % 360f; } }
        }

        public const string StateShutdown = "shutdown";
        public const string StateHalfPower = "half-power";
        public const string StateScram = "scram";
        /// <summary>The plant states rendered for the window and deck views (KTD9), in catalog order.</summary>
        public static readonly string[] States = { StateShutdown, StateHalfPower, StateScram };
        /// <summary>The base views that also render at each plant state.</summary>
        public static readonly string[] StateBaseViews = { "window-seat", "window-stand", "hall-deck" };

        public static readonly IList<ViewDef> Views;

        static RenderViewCatalog()
        {
            var list = new List<ViewDef>();
            RouteGraph.Room control = RouteGraph.FindRoom(RouteGraph.ControlRoomId);
            float cx = control != null ? 0.5f * (control.Interior.MinX + control.Interior.MaxX) : RouteGraph.RoomWidth * 0.5f;
            float cy = control != null ? 0.5f * (control.Interior.MinY + control.Interior.MaxY) : RouteGraph.RoomDepth * 0.5f;
            float eye = OperatorMath.StandingEyeHeight;

            list.Add(Anchored("seat", "CAM_Seat_A1", cx, cy, eye));
            list.Add(Anchored("stand", "CAM_Stand_Center", cx, cy, eye));
            list.Add(Anchored("top", "CAM_Top", cx, cy, RouteGraph.RoomCeiling));
            list.Add(Anchored("window-seat", "Window_Glass", cx, cy, eye));
            list.Add(Anchored("window-stand", "Window_Glass", cx, cy, eye));
            list.Add(Routed("hall-deck", "route.deck_rim", "ReactorHall"));
            // World rework U5: the wing views. The lift views stand in the car (lower landing facing the lobby door; upper landing facing the tunnel to the deck).
            list.Add(Routed("corridor", "route.corridor_mid", "Wing_Corridor"));
            list.Add(Routed("lift-lobby", "route.lift_lobby", "Wing_Lift"));
            list.Add(Routed("lift", "route.lift_lower", "Wing_Lift"));
            list.Add(Routed("deck", "route.lift_upper", "Wing_Deck"));
            // World rework U6: the turbine hall, from just inside the entrance and from the floor point nearer the equipment.
            list.Add(Routed("turbine-entrance", "route.turbine_entrance", "Wing_TurbineHall"));
            list.Add(Routed("turbine-floor", "route.turbine_floor", "Wing_TurbineHall"));
            // Pump fault repair loop U4: the pump station, from the walk lane in front of feed pump A looking at it and its panel.
            list.Add(Routed("turbine-pump", "route.feed_pump_a", "Wing_TurbineHall"));
            // World rework U4: two tinted crew avatars at two STAND_ points facing the camera; the pose is derived from the scene's stand anchors.
            // Plant-state views: the same pose as the base view, rendered with the plant loaded to a state (RoomRender prepare).
            foreach (string baseName in StateBaseViews)
                foreach (string state in States)
                    list.Add(DerivedState(list, baseName, state));
            list.Add(new ViewDef { Name = "crew", AnchorName = "STAND_Center", RoomId = RouteGraph.ControlRoomId, RootName = "CrewAvatars", X = cx, Y = cy, H = eye, HeadingDeg = 0f });
            // Control-room polish U6 and U7: the crew from behind, and the local operator's hands at the seat (rest, looking down, reaching).
            list.Add(new ViewDef { Name = "crew-back", AnchorName = "STAND_Center", RoomId = RouteGraph.ControlRoomId, RootName = "CrewAvatars", X = cx, Y = cy, H = eye, HeadingDeg = 0f });
            foreach (string hands in new[] { "hands-seat", "hands-down", "hands-reach", "hands-reach-left", "hands-reach-right" })
                list.Add(new ViewDef { Name = hands, AnchorName = "CAM_Seat_A1", RoomId = RouteGraph.ControlRoomId, RootName = "CrewAvatars", X = cx, Y = cy, H = eye, HeadingDeg = 0f });
            Views = list;
        }

        private static ViewDef Anchored(string name, string anchor, float x, float y, float h)
        {
            return new ViewDef { Name = name, AnchorName = anchor, RoomId = RouteGraph.ControlRoomId, RootName = "ControlRoom", X = x, Y = y, H = h, HeadingDeg = 0f };
        }

        private static ViewDef Routed(string name, string routePointId, string rootName)
        {
            foreach (var p in RouteGraph.RoutePoints)
                if (p.Id == routePointId)
                    return new ViewDef { Name = name, RoutePointId = p.Id, RoomId = p.RoomId, RootName = rootName, X = p.X, Y = p.Y, H = p.FloorH + p.EyeHeight, HeadingDeg = p.HeadingDeg };
            throw new InvalidOperationException("unknown route point " + routePointId);
        }

        /// <summary>Name of the plant-state view for a base view and a state, for example "window-seat-scram".</summary>
        public static string StateViewName(string baseName, string state)
        {
            return baseName + "-" + state;
        }

        // Copies every pose field of the base view already in the list; only the name, the base link and the state differ.
        private static ViewDef DerivedState(IList<ViewDef> existing, string baseName, string state)
        {
            foreach (var b in existing)
            {
                if (b.Name != baseName) continue;
                return new ViewDef
                {
                    Name = StateViewName(baseName, state), AnchorName = b.AnchorName, RoutePointId = b.RoutePointId, RoomId = b.RoomId,
                    RootName = b.RootName, X = b.X, Y = b.Y, H = b.H, HeadingDeg = b.HeadingDeg, BaseName = baseName, State = state,
                };
            }
            throw new InvalidOperationException("unknown base view " + baseName);
        }

        public static ViewDef Find(string name)
        {
            foreach (var v in Views) if (v.Name == name) return v;
            return null;
        }

        /// <summary>Names of the views whose chunk root does not exist in the scene. Empty when every view can render.</summary>
        public static List<string> Resolve(Func<string, bool> rootExists)
        {
            if (rootExists == null) throw new ArgumentNullException("rootExists");
            var missing = new List<string>();
            foreach (var v in Views) if (!rootExists(v.RootName)) missing.Add(v.Name);
            return missing;
        }
    }
}
