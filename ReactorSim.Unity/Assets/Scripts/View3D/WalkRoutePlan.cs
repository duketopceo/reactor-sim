using System;
using System.Collections.Generic;

// Pure logic (no UnityEngine): the room-frame to Unity-scene mapping, and the legs the walk check drives (Phase 2 U3, World rework
// U5). A leg goes from one route point to the next through a doorway: the room's route point, a point one stride before the door,
// the door centre, a point one stride after it, and the next room's route point. The lift is a leg of its own between the two
// landings. Everything derives from RouteGraph, so a contract change cannot leave the check stale. Linked into ReactorSim.Core.Tests.
namespace ReactorSim
{
    /// <summary>
    /// The built scene is the room frame turned 180 degrees about the vertical axis (RenderViewCatalog; measured at STAND_Center):
    /// Unity position = (-x, h, -y), Unity yaw = heading + 180. A plate or prop authored front-toward--Y turns by 180 - heading.
    /// </summary>
    public static class RouteFrame
    {
        public static float UnityX(float x) { return -x; }
        public static float UnityZ(float y) { return -y; }
        public static float UnityYawDeg(float headingDeg) { return Wrap(headingDeg + 180f); }
        public static float HeadingFromUnityYaw(float unityYawDeg) { return Wrap(unityYawDeg - 180f); }
        /// <summary>Blender Z rotation (counter-clockwise from above) that turns a prop authored with its front toward -Y to face a heading.</summary>
        public static float PlateYawDeg(float faceHeadingDeg) { return Wrap(180f - faceHeadingDeg); }

        private static float Wrap(float deg)
        {
            float d = deg % 360f;
            return d < 0f ? d + 360f : d;
        }
    }

    public static class WalkRoutePlan
    {
        public enum LegKind { Walk, Lift }

        public struct Point
        {
            public float X, Y;
            public Point(float x, float y) { X = x; Y = y; }
        }

        public sealed class Leg
        {
            public LegKind Kind;
            public string DoorwayId, LandingId, FromRoomId, ToRoomId, FromPointId, ToPointId;
            public float FromFloorH, ToFloorH;
            /// <summary>Plan points to walk through, first the start route point, last the end route point.</summary>
            public List<Point> Points = new List<Point>();
        }

        /// <summary>How far before and after a doorway the leg's approach and exit points are (m): inside the rooms, clear of the jamb.</summary>
        public const float StrideM = 0.8f;

        public static List<Leg> Legs()
        {
            var legs = new List<Leg>();
            foreach (var d in RouteGraph.Doorways)
            {
                legs.Add(WalkLeg(d, true));
                legs.Add(WalkLeg(d, false));
            }
            RouteGraph.RoutePoint lower = PointFor("room.lift", RouteGraph.FindLanding("landing.lift_lower").FloorH);
            RouteGraph.RoutePoint upper = PointFor("room.lift", RouteGraph.FindLanding("landing.lift_upper").FloorH);
            legs.Add(LiftLeg("landing.lift_lower", lower, upper));
            legs.Add(LiftLeg("landing.lift_upper", upper, lower));
            return legs;
        }

        private static Leg WalkLeg(RouteGraph.Doorway d, bool forward)
        {
            string from = forward ? d.FromRoomId : d.ToRoomId, to = forward ? d.ToRoomId : d.FromRoomId;
            // A doorway of the lift room is walked on the floor it opens at: the lower landing's door on floor 0, the upper one on the deck.
            RouteGraph.RoutePoint a = PointFor(from, d.FloorH), b = PointFor(to, d.FloorH);
            float heading = d.HeadingFromTo(forward) * (float)Math.PI / 180f;
            float dirX = (float)Math.Sin(heading), dirY = (float)Math.Cos(heading);
            var leg = new Leg { Kind = LegKind.Walk, DoorwayId = d.Id, FromRoomId = from, ToRoomId = to, FromPointId = a.Id, ToPointId = b.Id, FromFloorH = a.FloorH, ToFloorH = b.FloorH };
            leg.Points.Add(new Point(a.X, a.Y));
            leg.Points.Add(new Point(d.X - dirX * StrideM, d.Y - dirY * StrideM));
            leg.Points.Add(new Point(d.X, d.Y));
            leg.Points.Add(new Point(d.X + dirX * StrideM, d.Y + dirY * StrideM));
            leg.Points.Add(new Point(b.X, b.Y));
            return leg;
        }

        private static Leg LiftLeg(string landingId, RouteGraph.RoutePoint a, RouteGraph.RoutePoint b)
        {
            var leg = new Leg { Kind = LegKind.Lift, DoorwayId = null, LandingId = landingId, FromRoomId = a.RoomId, ToRoomId = b.RoomId,
                                FromPointId = a.Id, ToPointId = b.Id, FromFloorH = a.FloorH, ToFloorH = b.FloorH };
            leg.Points.Add(new Point(a.X, a.Y));
            leg.Points.Add(new Point(b.X, b.Y));
            return leg;
        }

        /// <summary>The route point of a room on a floor height; a room with one route point returns it whatever the height.</summary>
        private static RouteGraph.RoutePoint PointFor(string roomId, float floorH)
        {
            RouteGraph.RoutePoint first = null, best = null;
            foreach (var p in RouteGraph.RoutePoints)
            {
                if (p.RoomId != roomId) continue;
                if (first == null) first = p;
                if (best == null || Math.Abs(p.FloorH - floorH) < Math.Abs(best.FloorH - floorH)) best = p;
            }
            if (best == null) throw new InvalidOperationException("no route point in " + roomId);
            return best;
        }
    }
}
