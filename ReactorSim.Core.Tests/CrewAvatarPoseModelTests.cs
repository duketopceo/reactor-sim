using System;
using System.Collections.Generic;
using Xunit;

namespace ReactorSim.Core.Tests
{
    // World rework U4: pose, tint, placement and camera culling of the crew model and the local operator body (KTD7-KTD9).
    public class CrewAvatarPoseModelTests
    {
        [Fact]
        public void SnapshotIntervalIsTheTimeSincePreviousSnapshotAndZeroForTheFirst()
        {
            Assert.Equal(0f, CrewAvatarPoseModel.SnapshotInterval(false, 0f, 12.5f), 6);
            Assert.Equal(0.25f, CrewAvatarPoseModel.SnapshotInterval(true, 10f, 10.25f), 6);
            Assert.Equal(0f, CrewAvatarPoseModel.SnapshotInterval(true, 10f, 9f), 6);
            Assert.Equal(0f, CrewAvatarPoseModel.SnapshotInterval(true, 10f, float.NaN), 6);
        }

        [Fact]
        public void SeatedPoseHasItsHeadAtTheSeatedEyeHeight()
        {
            CrewAvatarPoseModel.State s = CrewAvatarPoseModel.Compute(OperatorPose.Seated, 0f, 0f);
            Assert.Equal(OperatorMath.SeatedEyeHeight, s.EyeHeight, 3);
            Assert.True(s.Seated);
            Assert.True(s.ThighDeg > 60f, "seated thighs point forward");
        }

        [Fact]
        public void StandingPoseHasItsHeadAtTheStandingEyeHeight()
        {
            CrewAvatarPoseModel.State s = CrewAvatarPoseModel.Compute(OperatorPose.Standing, 0f, 0f);
            Assert.Equal(OperatorMath.StandingEyeHeight, s.EyeHeight, 3);
            Assert.False(s.Seated);
            Assert.Equal(0f, s.ThighDeg, 3);
        }

        [Fact]
        public void WalkBobIsZeroAtRestAndBoundedAtFullSpeed()
        {
            Assert.Equal(0f, CrewAvatarPoseModel.WalkBob(0f), 6);
            float full = CrewAvatarPoseModel.FullSpeed;
            Assert.InRange(CrewAvatarPoseModel.WalkBob(full), 0.001f, CrewAvatarPoseModel.MaxBob);
            Assert.InRange(CrewAvatarPoseModel.WalkBob(full * 10f), 0f, CrewAvatarPoseModel.MaxBob);
            for (float t = 0f; t < 3f; t += 0.07f)
            {
                CrewAvatarPoseModel.State s = CrewAvatarPoseModel.Compute(OperatorPose.Standing, full, t);
                Assert.InRange(s.EyeHeight, OperatorMath.StandingEyeHeight - CrewAvatarPoseModel.MaxBob - 1e-4f, OperatorMath.StandingEyeHeight + 1e-4f);
                Assert.InRange(Math.Abs(s.ArmSwingDeg), 0f, CrewAvatarPoseModel.MaxSwingDeg + 1e-3f);
            }
            CrewAvatarPoseModel.State rest = CrewAvatarPoseModel.Compute(OperatorPose.Standing, 0f, 1.234f);
            Assert.Equal(OperatorMath.StandingEyeHeight, rest.EyeHeight, 5);
            Assert.Equal(0f, rest.LegSwingDeg, 5);
        }

        [Fact]
        public void SeatedBodyDoesNotBobWhateverTheSpeed()
        {
            CrewAvatarPoseModel.State a = CrewAvatarPoseModel.Compute(OperatorPose.Seated, 3f, 0.3f);
            CrewAvatarPoseModel.State b = CrewAvatarPoseModel.Compute(OperatorPose.Seated, 0f, 0f);
            Assert.Equal(b.EyeHeight, a.EyeHeight, 6);
            Assert.Equal(b.LegSwingDeg, a.LegSwingDeg, 6);
        }

        [Theory]
        [InlineData(float.NaN, 0f)]
        [InlineData(float.PositiveInfinity, 0f)]
        [InlineData(1f, float.NaN)]
        [InlineData(1f, float.NegativeInfinity)]
        [InlineData(-5f, 0f)]
        public void NonFiniteOrNegativeInputGivesTheRestPose(float speed, float time)
        {
            foreach (OperatorPose pose in new[] { OperatorPose.Standing, OperatorPose.Seated })
            {
                CrewAvatarPoseModel.State s = CrewAvatarPoseModel.Compute(pose, speed, time);
                CrewAvatarPoseModel.State rest = CrewAvatarPoseModel.Rest(pose);
                Assert.Equal(rest, s);
            }
        }

        [Fact]
        public void TintColoursAreDistinctPerSlotAndDeterministic()
        {
            for (int i = 0; i < CrewAvatarPoseModel.TintCount; i++)
            {
                Assert.Equal(CrewAvatarPoseModel.TintFor(i), CrewAvatarPoseModel.TintFor(i));
                for (int j = i + 1; j < CrewAvatarPoseModel.TintCount; j++)
                    Assert.True(CrewAvatarPoseModel.TintFor(i).DistanceTo(CrewAvatarPoseModel.TintFor(j)) > 0.2f, "tints " + i + " and " + j + " are too close");
            }
            Assert.Equal(CrewAvatarPoseModel.TintFor(0), CrewAvatarPoseModel.TintFor(CrewAvatarPoseModel.TintCount));
        }

        [Fact]
        public void NegativeSlotsWrapIntoThePalette()
        {
            Assert.Equal(CrewAvatarPoseModel.TintFor(CrewAvatarPoseModel.TintCount - 1), CrewAvatarPoseModel.TintFor(-1));
        }

        [Fact]
        public void CrewRowsWithUnknownOrUnplacedLocationsSpawnNoAvatar()
        {
            string known = RouteGraph.ControlRoomId;
            var rows = new List<CrewAvatarPoseModel.CrewRow>
            {
                Row("p-a", known, 6f, 4.5f, 0f),
                Row("p-b", "unplaced", 1f, 1f, 0f),
                Row("p-c", "no.such.room", 1f, 1f, 0f),
                Row("p-d", "", 1f, 1f, 0f),
                Row("p-e", null, 1f, 1f, 0f),
            };
            List<CrewAvatarPoseModel.Placement> plan = CrewAvatarPoseModel.Plan(rows, "p-me");
            Assert.Single(plan);
            Assert.Equal("p-a", plan[0].PeerId);
        }

        [Fact]
        public void PlanSkipsTheLocalPeerAndNonFiniteRowsAndMapsTheRouteFrame()
        {
            string known = RouteGraph.ControlRoomId;
            var rows = new List<CrewAvatarPoseModel.CrewRow>
            {
                Row("p-me", known, 1f, 2f, 0f),
                Row("p-nan", known, float.NaN, 2f, 0f),
                Row("p-ok", known, 6f, 4.5f, 10f),
            };
            List<CrewAvatarPoseModel.Placement> plan = CrewAvatarPoseModel.Plan(rows, "p-me");
            Assert.Single(plan);
            Assert.Equal(-6f, plan[0].UnityX, 4);
            Assert.Equal(0f, plan[0].UnityY, 4);
            Assert.Equal(-4.5f, plan[0].UnityZ, 4);
            Assert.Equal(190f, plan[0].UnityYawDeg, 3);
        }

        [Fact]
        public void PlanSlotsFollowSortedPeerIdsSoEveryClientAgrees()
        {
            string known = RouteGraph.ControlRoomId;
            var one = new List<CrewAvatarPoseModel.CrewRow> { Row("b", known, 1f, 1f, 0f), Row("a", known, 2f, 1f, 0f), Row("c", known, 3f, 1f, 0f) };
            var two = new List<CrewAvatarPoseModel.CrewRow> { one[2], one[0], one[1] };
            var p1 = CrewAvatarPoseModel.Plan(one, null);
            var p2 = CrewAvatarPoseModel.Plan(two, null);
            Assert.Equal(3, p1.Count);
            foreach (var x in p1)
                foreach (var y in p2)
                    if (x.PeerId == y.PeerId) Assert.Equal(x.Slot, y.Slot);
            var bySlot = new HashSet<int>();
            foreach (var x in p1) Assert.True(bySlot.Add(x.Slot));
        }

        [Fact]
        public void OperatorCameraMaskExcludesTheHiddenLayerAndKeepsTheLimbLayer()
        {
            int all = ~0;
            int mask = CrewAvatarPoseModel.OperatorCullingMask(all);
            Assert.Equal(0, mask & (1 << CrewAvatarPoseModel.LocalBodyHiddenLayer));
            Assert.NotEqual(0, mask & (1 << CrewAvatarPoseModel.LocalBodyLimbsLayer));
            Assert.NotEqual(0, mask & 1);
            int narrow = CrewAvatarPoseModel.OperatorCullingMask(0);
            Assert.NotEqual(0, narrow & (1 << CrewAvatarPoseModel.LocalBodyLimbsLayer));
            Assert.Equal(0, narrow & (1 << CrewAvatarPoseModel.LocalBodyHiddenLayer));
            Assert.NotEqual(CrewAvatarPoseModel.LocalBodyHiddenLayer, CrewAvatarPoseModel.LocalBodyLimbsLayer);
        }

        [Theory]
        [InlineData(9)]  // ControlRoomSceneBuilder.HallLayer: room lights cull it, hall lights light only it
        [InlineData(10)] // reserved for the Phase 2 Wing layer (phase-2 plan KTD4)
        public void BodyLayersNeverReuseAWorldLayer(int worldLayer)
        {
            Assert.NotEqual(CrewAvatarPoseModel.LocalBodyHiddenLayer, worldLayer);
            Assert.NotEqual(CrewAvatarPoseModel.LocalBodyLimbsLayer, worldLayer);
        }

        [Fact]
        public void OcclusionRaysIgnoreOnlyTheHiddenBodyLayer()
        {
            Assert.True(CrewAvatarPoseModel.OcclusionIgnores(CrewAvatarPoseModel.LocalBodyHiddenLayer));
            Assert.False(CrewAvatarPoseModel.OcclusionIgnores(0));
            Assert.False(CrewAvatarPoseModel.OcclusionIgnores(2));
        }

        [Fact]
        public void GaitRateIsZeroAtRestAndOneAtFullSpeed()
        {
            Assert.Equal(0f, CrewAvatarPoseModel.GaitRate(0f));
            Assert.Equal(0f, CrewAvatarPoseModel.GaitRate(float.NaN));
            Assert.Equal(1f, CrewAvatarPoseModel.GaitRate(CrewAvatarPoseModel.FullSpeed * 2f));
        }

        private static CrewAvatarPoseModel.CrewRow Row(string peer, string location, float x, float y, float yaw)
        {
            return new CrewAvatarPoseModel.CrewRow { PeerId = peer, LocationId = location, X = x, Y = y, Z = 0f, YawDeg = yaw, Seated = false };
        }
    }
}
