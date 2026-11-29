using System.Linq;
using Xunit;

namespace ReactorSim.Core.Tests
{
    // The walk route (Phase 2 U3, World rework U5): the legs WalkRouteCheck drives are a pure function of RouteGraph, so a
    // contract change cannot leave the check stale and every leg can be validated without Unity.
    public class WalkRoutePlanTests
    {
        [Fact]
        public void EveryDoorwayIsWalkedBothWaysAndTheLiftBothWays()
        {
            var legs = WalkRoutePlan.Legs();
            foreach (var d in RouteGraph.Doorways)
            {
                Assert.Single(legs, l => l.DoorwayId == d.Id && l.FromRoomId == d.FromRoomId && l.ToRoomId == d.ToRoomId);
                Assert.Single(legs, l => l.DoorwayId == d.Id && l.FromRoomId == d.ToRoomId && l.ToRoomId == d.FromRoomId);
            }
            Assert.Equal(2, legs.Count(l => l.Kind == WalkRoutePlan.LegKind.Lift));
            Assert.Equal(RouteGraph.Doorways.Count * 2 + 2, legs.Count);
        }

        [Fact]
        public void LegsStartAndEndOnRoutePointsOfTheirRooms()
        {
            foreach (var l in WalkRoutePlan.Legs())
            {
                var a = RouteGraph.RoutePoints.First(p => p.Id == l.FromPointId);
                var b = RouteGraph.RoutePoints.First(p => p.Id == l.ToPointId);
                Assert.Equal(l.FromRoomId, a.RoomId);
                Assert.Equal(l.ToRoomId, b.RoomId);
                Assert.Equal(a.X, l.Points.First().X, 4);
                Assert.Equal(a.Y, l.Points.First().Y, 4);
                Assert.Equal(b.X, l.Points.Last().X, 4);
                Assert.Equal(b.Y, l.Points.Last().Y, 4);
                Assert.Equal(a.FloorH, l.FromFloorH, 4);
                Assert.Equal(b.FloorH, l.ToFloorH, 4);
            }
        }

        [Fact]
        public void WalkLegsPassThroughTheDoorwayCentreAndStayInsideTheTwoRooms()
        {
            foreach (var l in WalkRoutePlan.Legs().Where(l => l.Kind == WalkRoutePlan.LegKind.Walk))
            {
                var d = RouteGraph.FindDoorway(l.DoorwayId);
                var a = RouteGraph.FindRoom(l.FromRoomId);
                var b = RouteGraph.FindRoom(l.ToRoomId);
                Assert.Contains(l.Points, p => System.Math.Abs(p.X - d.X) < 1e-4f && System.Math.Abs(p.Y - d.Y) < 1e-4f);
                for (int i = 0; i + 1 < l.Points.Count; i++)
                    for (int k = 0; k <= 10; k++)
                    {
                        float t = k / 10f;
                        float x = l.Points[i].X + (l.Points[i + 1].X - l.Points[i].X) * t;
                        float y = l.Points[i].Y + (l.Points[i + 1].Y - l.Points[i].Y) * t;
                        bool inGap = System.Math.Abs(x - d.X) <= RouteGraph.WallThickness * 0.5f + 1e-3f && System.Math.Abs(y - d.Y) <= d.Width * 0.5f
                                  || System.Math.Abs(y - d.Y) <= RouteGraph.WallThickness * 0.5f + 1e-3f && System.Math.Abs(x - d.X) <= d.Width * 0.5f;
                        // The deck room is the tunnel; its route point is on the rim walkway inside the hall (the existing Hall_Deck).
                        bool onRim = (l.FromRoomId == "room.reactor_deck" || l.ToRoomId == "room.reactor_deck") && RouteGraph.OnDeckRim(x, y);
                        Assert.True(RouteGraph.Inside(a, x, y, 0f) || RouteGraph.Inside(b, x, y, 0f) || inGap || onRim,
                            l.DoorwayId + " leg leaves its rooms at (" + x + ", " + y + ")");
                    }
            }
        }

        [Fact]
        public void LiftLegsStayOnOnePlanPointAndChangeFloors()
        {
            foreach (var l in WalkRoutePlan.Legs().Where(l => l.Kind == WalkRoutePlan.LegKind.Lift))
            {
                Assert.Equal("room.lift", l.FromRoomId);
                Assert.Equal("room.lift", l.ToRoomId);
                Assert.NotNull(l.LandingId);
                Assert.NotEqual(l.FromFloorH, l.ToFloorH);
                Assert.Equal(l.Points.First().X, l.Points.Last().X, 4);
                Assert.Equal(l.Points.First().Y, l.Points.Last().Y, 4);
            }
        }

        [Fact]
        public void LegsChainIntoOneWalkableTour()
        {
            // Every leg's end point is the start point of some other leg, so the tour can be driven without a teleport.
            var legs = WalkRoutePlan.Legs();
            foreach (var l in legs) Assert.Contains(legs, o => o != l && o.FromPointId == l.ToPointId);
        }

        [Fact]
        public void RouteFrameMapsToTheBuiltScene()
        {
            Assert.Equal(-6.0f, RouteFrame.UnityX(6.0f));
            Assert.Equal(-4.5f, RouteFrame.UnityZ(4.5f));
            Assert.Equal(270f, RouteFrame.UnityYawDeg(90f));
            Assert.Equal(90f, RouteFrame.UnityYawDeg(270f));
            Assert.Equal(0f, RouteFrame.UnityYawDeg(180f));
            Assert.Equal(90f, RouteFrame.HeadingFromUnityYaw(270f), 3);
            Assert.Equal(180f, RouteFrame.HeadingFromUnityYaw(0f), 3);
            Assert.Equal(0f, RouteFrame.PlateYawDeg(180f), 3);
            Assert.Equal(270f, RouteFrame.PlateYawDeg(270f), 3);
        }
    }
}
