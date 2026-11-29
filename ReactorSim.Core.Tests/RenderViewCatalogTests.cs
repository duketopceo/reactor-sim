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
        public void CrewViewIsRegisteredOnTheCrewAvatarRoot()
        {
            var v = RenderViewCatalog.Find("crew");
            Assert.NotNull(v);
            Assert.Equal("CrewAvatars", v.RootName);
            Assert.Equal("STAND_Center", v.AnchorName);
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

        [Fact]
        public void ResolveReturnsMissingViewNames()
        {
            var missing = RenderViewCatalog.Resolve(root => root != "ReactorHall");
            Assert.Equal(new[] { "hall-deck" }, missing.ToArray());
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
