using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace ReactorSim.Core.Tests
{
    // World rework U1: the named render views are data. Every view has a unique name, a finite position and a chunk root.
    public class RenderViewCatalogTests
    {
        [Fact]
        public void ExistingViewNamesAreKeptAndHallDeckIsAdded()
        {
            var names = RenderViewCatalog.Views.Select(v => v.Name).ToList();
            foreach (var n in new[] { "seat", "stand", "top", "window-seat", "window-stand", "hall-deck" })
                Assert.Contains(n, names);
        }

        [Fact]
        public void NineStateViewsReuseTheirBaseViewPose()
        {
            int count = 0;
            foreach (var baseName in new[] { "window-seat", "window-stand", "hall-deck" })
            {
                var b = RenderViewCatalog.Find(baseName);
                Assert.NotNull(b);
                foreach (var state in new[] { "shutdown", "half-power", "scram" })
                {
                    var v = RenderViewCatalog.Find(baseName + "-" + state);
                    Assert.NotNull(v);
                    count++;
                    Assert.Equal(baseName, v.BaseName);
                    Assert.Equal(state, v.State);
                    Assert.Equal(b.AnchorName, v.AnchorName);
                    Assert.Equal(b.RoutePointId, v.RoutePointId);
                    Assert.Equal(b.RoomId, v.RoomId);
                    Assert.Equal(b.RootName, v.RootName);
                    Assert.Equal(b.X, v.X);
                    Assert.Equal(b.Y, v.Y);
                    Assert.Equal(b.H, v.H);
                    Assert.Equal(b.HeadingDeg, v.HeadingDeg);
                }
            }
            Assert.Equal(9, count);
            Assert.Equal(9, RenderViewCatalog.Views.Count(v => v.State != null));
            Assert.All(RenderViewCatalog.Views.Where(v => v.State == null), v => Assert.Null(v.BaseName));
        }

        [Fact]
        public void EveryCatalogViewIsGatedOrExplicitlyReportOnly()
        {
            var gated = new HashSet<string>(PerfBudget.RoomViews.Concat(PerfBudget.WingViews));
            var reportOnly = new HashSet<string>(PerfBudget.ReportOnlyViews);
            Assert.Empty(gated.Intersect(reportOnly));
            foreach (var v in RenderViewCatalog.Views)
                Assert.True(gated.Contains(v.Name) ^ reportOnly.Contains(v.Name), v.Name + " must be exactly one of gated or report-only");
            var names = RenderViewCatalog.Views.Select(v => v.Name).ToList();
            foreach (var n in gated.Concat(reportOnly)) Assert.Contains(n, names);
        }

        [Fact]
        public void CrewViewIsRegisteredOnTheCrewAvatarRoot()
        {
            var v = RenderViewCatalog.Find("crew");
            Assert.NotNull(v);
            Assert.Equal("CrewAvatars", v.RootName);
            Assert.Equal("STAND_Center", v.AnchorName);
        }

        [Theory]
        [InlineData("crew-back")]
        [InlineData("hands-seat")]
        [InlineData("hands-down")]
        [InlineData("hands-reach")]
        [InlineData("hands-reach-left")]
        [InlineData("hands-reach-right")]
        public void CrewInspectionViewsAreRegisteredAndReportOnly(string name)
        {
            var v = RenderViewCatalog.Find(name);
            Assert.NotNull(v);
            Assert.Equal("CrewAvatars", v.RootName);
            Assert.Contains(name, PerfBudget.ReportOnlyViews);
            Assert.DoesNotContain(name, PerfBudget.RoomViews);
        }

        [Fact]
        public void EveryViewHasUniqueNameAndFinitePosition()
        {
            var seen = new HashSet<string>();
            foreach (var v in RenderViewCatalog.Views)
            {
                Assert.False(string.IsNullOrWhiteSpace(v.Name));
                Assert.True(seen.Add(v.Name), "duplicate view name " + v.Name);
                Assert.False(string.IsNullOrWhiteSpace(v.RootName), v.Name + " has no chunk root");
                Assert.True(float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.H), v.Name + " position is not finite");
                Assert.True(float.IsFinite(v.HeadingDeg), v.Name + " heading is not finite");
            }
        }

        [Fact]
        public void RouteDerivedViewsSitInsideTheirRoom()
        {
            int derived = 0;
            foreach (var v in RenderViewCatalog.Views.Where(v => v.RoutePointId != null))
            {
                derived++;
                var room = RouteGraph.FindRoom(v.RoomId);
                Assert.NotNull(room);
                // The deck rim point lies on the pool rim walkway inside the hall (the existing Hall_Deck), as RouteGraphTests pins it.
                if (v.RoutePointId == "route.deck_rim") Assert.True(RouteGraph.OnDeckRim(v.X, v.Y), v.Name + " is off the deck rim");
                else Assert.True(RouteGraph.Inside(room, v.X, v.Y, 0f), v.Name + " plan position is outside " + v.RoomId);
                Assert.InRange(v.H, room.FloorH, room.CeilingH);
            }
            Assert.True(derived >= 1);
        }

        [Fact]
        public void HallDeckUsesTheDeckRimRoutePointInUnityFrame()
        {
            var v = RenderViewCatalog.Find("hall-deck");
            Assert.NotNull(v);
            var p = RouteGraph.RoutePoints.First(r => r.Id == "route.deck_rim");
            Assert.Equal("route.deck_rim", v.RoutePointId);
            Assert.Equal(p.X, v.X, 4);
            Assert.Equal(p.Y, v.Y, 4);
            Assert.Equal(p.FloorH + p.EyeHeight, v.H, 4);
            Assert.Equal(p.HeadingDeg, v.HeadingDeg, 4);
            Assert.Equal("ReactorHall", v.RootName);
        }

        [Fact]
        public void UnityFrameIsTheRoomFrameTurned180Degrees()
        {
            // Measured in the built scene: STAND_Center, room frame (6.0, 4.5), is at Unity (-6.0, -4.5) in plan.
            var v = new RenderViewCatalog.ViewDef { X = 6.0f, Y = 4.5f, H = 1.65f, HeadingDeg = 90f };
            Assert.Equal(-6.0f, v.UnityX);
            Assert.Equal(-4.5f, v.UnityZ);
            Assert.Equal(1.65f, v.UnityY);
            Assert.Equal(270f, v.UnityYawDeg);
            v.HeadingDeg = 270f;
            Assert.Equal(90f, v.UnityYawDeg);
        }

        [Theory]
        [InlineData("corridor", "route.corridor_mid", "Wing_Corridor", "room.corridor")]
        [InlineData("lift-lobby", "route.lift_lobby", "Wing_Lift", "room.lift_lobby")]
        [InlineData("lift", "route.lift_lower", "Wing_Lift", "room.lift")]
        [InlineData("deck", "route.lift_upper", "Wing_Deck", "room.lift")]
        [InlineData("turbine-entrance", "route.turbine_entrance", "Wing_TurbineHall", "room.turbine_hall")]
        [InlineData("turbine-floor", "route.turbine_floor", "Wing_TurbineHall", "room.turbine_hall")]
        [InlineData("turbine-pump", "route.feed_pump_a", "Wing_TurbineHall", "room.turbine_hall")]
        public void WingViewsDeriveFromRoutePointsOnTheirWingRoot(string view, string point, string root, string room)
        {
            var v = RenderViewCatalog.Find(view);
            Assert.NotNull(v);
            var p = RouteGraph.RoutePoints.First(r => r.Id == point);
            Assert.Equal(point, v.RoutePointId);
            Assert.Equal(root, v.RootName);
            Assert.Equal(room, v.RoomId);
            Assert.Equal(p.FloorH + p.EyeHeight, v.H, 4);
            Assert.Equal(p.HeadingDeg, v.HeadingDeg, 4);
            Assert.True(RouteGraph.FindSpace(RouteGraph.FindRoom(room).SpaceId).RootName == root || room == "room.lift");
        }

        [Fact]
        public void EveryWingRootNamedByAViewIsASpaceRoot()
        {
            var roots = RouteGraph.Spaces.Select(s => s.RootName).ToList();
            foreach (var v in RenderViewCatalog.Views.Where(v => v.RootName.StartsWith("Wing_")))
                Assert.Contains(v.RootName, roots);
        }

        [Fact]
        public void ResolveFailsAViewWhoseWingRootIsMissing()
        {
            var missing = RenderViewCatalog.Resolve(root => root != "Wing_Lift");
            Assert.Equal(new[] { "lift-lobby", "lift" }, missing.ToArray());
            Assert.Equal(new[] { "corridor" }, RenderViewCatalog.Resolve(root => root != "Wing_Corridor").ToArray());
            Assert.Equal(new[] { "deck" }, RenderViewCatalog.Resolve(root => root != "Wing_Deck").ToArray());
            Assert.Equal(new[] { "turbine-entrance", "turbine-floor", "turbine-pump" }, RenderViewCatalog.Resolve(root => root != "Wing_TurbineHall").ToArray());
        }

        [Fact]
        public void ResolveReturnsMissingViewNames()
        {
            var missing = RenderViewCatalog.Resolve(root => root != "ReactorHall");
            Assert.Equal(new[] { "hall-deck", "hall-deck-shutdown", "hall-deck-half-power", "hall-deck-scram" }, missing.ToArray());
        }

        [Fact]
        public void ResolveReturnsNoneWhenAllRootsExist()
        {
            Assert.Empty(RenderViewCatalog.Resolve(root => true));
        }

        [Fact]
        public void ResolveRejectsNullPredicate()
        {
            Assert.Throws<ArgumentNullException>(() => RenderViewCatalog.Resolve(null));
        }
    }
}
