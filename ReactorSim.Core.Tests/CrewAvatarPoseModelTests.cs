using System;
using System.Collections.Generic;
using System.Linq;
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

        // ---- control-room polish U6: crew model part classes, tint contract, budget ----

        [Theory]
        [InlineData("RS_CRW_Torso", CrewAvatarPoseModel.PartClass.Tinted)]
        [InlineData("RS_CRW_HardHat", CrewAvatarPoseModel.PartClass.Tinted)]
        [InlineData("RS_CRW_SleeveL", CrewAvatarPoseModel.PartClass.Tinted)]
        [InlineData("RS_CRW_ForearmR", CrewAvatarPoseModel.PartClass.Tinted)]
        [InlineData("RS_CRW_ThighL", CrewAvatarPoseModel.PartClass.Tinted)]
        [InlineData("RS_CRW_ShinR", CrewAvatarPoseModel.PartClass.Tinted)]
        [InlineData("RS_CRW_SeamTorso", CrewAvatarPoseModel.PartClass.Seam)]
        [InlineData("RS_CRW_SeamSleeveR", CrewAvatarPoseModel.PartClass.Seam)]
        [InlineData("RS_CRW_StripTorso", CrewAvatarPoseModel.PartClass.Strip)]
        [InlineData("RS_CRW_StripShinL", CrewAvatarPoseModel.PartClass.Strip)]
        [InlineData("RS_CRW_GloveL", CrewAvatarPoseModel.PartClass.Glove)]
        [InlineData("RS_CRW_BootR", CrewAvatarPoseModel.PartClass.Boot)]
        [InlineData("RS_CRW_SoleR", CrewAvatarPoseModel.PartClass.Sole)]
        [InlineData("RS_CRW_Head", CrewAvatarPoseModel.PartClass.Skin)]
        [InlineData("RS_CRW_HandL", CrewAvatarPoseModel.PartClass.Skin)]
        [InlineData("", CrewAvatarPoseModel.PartClass.Tinted)]
        [InlineData(null, CrewAvatarPoseModel.PartClass.Tinted)]
        public void PartsAreClassifiedByName(string name, CrewAvatarPoseModel.PartClass expected)
        {
            Assert.Equal(expected, CrewAvatarPoseModel.ClassifyPart(name));
        }

        [Fact]
        public void StripsAndGlovesAreNeverInTheRoleTintAndSeamsTakeItAtSeventyPercent()
        {
            foreach (string name in new[] { "RS_CRW_StripTorso", "RS_CRW_StripSleeveL", "RS_CRW_StripForearmR", "RS_CRW_StripShinL", "RS_CRW_GloveL", "RS_CRW_GloveR" })
            {
                CrewAvatarPoseModel.PartClass c = CrewAvatarPoseModel.ClassifyPart(name);
                Assert.NotEqual(CrewAvatarPoseModel.PartClass.Tinted, c);
                Assert.NotEqual(CrewAvatarPoseModel.PartClass.Seam, c);
            }
            for (int slot = 0; slot < CrewAvatarPoseModel.TintCount; slot++)
            {
                CrewAvatarPoseModel.Tint t = CrewAvatarPoseModel.TintFor(slot);
                CrewAvatarPoseModel.Tint s = CrewAvatarPoseModel.SeamTint(t);
                Assert.Equal(t.R * 0.7f, s.R, 5);
                Assert.Equal(t.G * 0.7f, s.G, 5);
                Assert.Equal(t.B * 0.7f, s.B, 5);
            }
            Assert.Equal(0.7f, CrewAvatarPoseModel.SeamLightness, 5);
        }

        [Fact]
        public void RoleColoursStayBlueAndYellowForTheCrewViewSlots()
        {
            CrewAvatarPoseModel.Tint blue = CrewAvatarPoseModel.TintFor(1);
            CrewAvatarPoseModel.Tint yellow = CrewAvatarPoseModel.TintFor(2);
            Assert.True(blue.B > blue.R + 0.4f && blue.B > blue.G, "slot 1 stays the operator blue");
            Assert.True(yellow.R > 0.7f && yellow.G > 0.7f && yellow.B < 0.3f, "slot 2 stays the partner yellow");
        }

        [Fact]
        public void LocalBodyHidesHeadHatAndEverythingOnTheTorso()
        {
            foreach (string name in new[] { "RS_CRW_Head", "RS_CRW_HardHat", "RS_CRW_Torso", "RS_CRW_SeamTorso", "RS_CRW_StripTorso" })
                Assert.True(CrewAvatarPoseModel.HiddenInLocalBody(name), name);
            foreach (string name in new[] { "RS_CRW_SleeveL", "RS_CRW_ForearmR", "RS_CRW_GloveL", "RS_CRW_StripForearmL", "RS_CRW_ThighR", "RS_CRW_BootL", "RS_CRW_SoleL", "RS_CRW_SeamSleeveR" })
                Assert.False(CrewAvatarPoseModel.HiddenInLocalBody(name), name);
            Assert.False(CrewAvatarPoseModel.HiddenInLocalBody(null));
        }

        [Fact]
        public void CrewManifestHasThePivotsTheTwoCrewMaterialsAndTheTriangleBudget()
        {
            string path = System.IO.Path.Combine(AppContext.BaseDirectory, "assets", "manifest.csv");
            string[] lines = System.IO.File.ReadAllLines(path);
            string[] header = lines[0].Split(',');
            int idCol = Array.IndexOf(header, "rs_id"), matCol = Array.IndexOf(header, "material"), trisCol = Array.IndexOf(header, "est_tris"), assetCol = Array.IndexOf(header, "asset");
            Assert.True(idCol >= 0 && matCol >= 0 && trisCol >= 0 && assetCol >= 0);
            var ids = new HashSet<string>();
            var materials = new HashSet<string>();
            int tris = 0;
            for (int i = 1; i < lines.Length; i++)
            {
                string[] f = lines[i].Split(',');
                if (f.Length <= assetCol || f[assetCol] != "Crew") continue;
                ids.Add(f[idCol]);
                if (f[matCol].Length > 0) materials.Add(f[matCol]);
                tris += int.Parse(f[trisCol], System.Globalization.CultureInfo.InvariantCulture);
            }
            foreach (string pivot in new[] { "Root", "Body", "Head", "ArmL", "ArmR", "LegL", "LegR", "KneeL", "KneeR" })
                Assert.Contains("RS_CRW_" + pivot + "_PIV", ids);
            Assert.Equal(new[] { "M_CrewCloth", "M_CrewReflective" }, new List<string>(materials).OrderBy(m => m, StringComparer.Ordinal).ToArray());
            Assert.InRange(tris, 1, 3000);
            // Four remote avatars and the local body at most: the worst case the crew budget allows (KTD9).
            Assert.True(5 * tris <= 15000, "five avatars of " + tris + " triangles exceed 15000");
        }

        // ---- control-room polish U7: local reach pose ----

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        [InlineData(-0.5f)]
        public void ReachBlendIsZeroWithNoHoveredControl(float distance)
        {
            Assert.Equal(0f, CrewAvatarPoseModel.ReachBlend(distance, OperatorMath.InteractionRange));
        }

        [Theory]
        [InlineData(1f, 0f)]
        [InlineData(1f, -2f)]
        [InlineData(1f, float.NaN)]
        public void ReachBlendIsZeroForAnUnusableRange(float distance, float range)
        {
            Assert.Equal(0f, CrewAvatarPoseModel.ReachBlend(distance, range));
        }

        [Fact]
        public void ReachBlendRisesSmoothlyToItsMaximumAtInteractionRange()
        {
            float range = OperatorMath.InteractionRange;
            float previous = -1f;
            for (int i = 0; i <= 40; i++)
            {
                float b = CrewAvatarPoseModel.ReachBlend(range * i / 40f, range);
                Assert.InRange(b, CrewAvatarPoseModel.ReachMinBlend - 1e-6f, 1f + 1e-6f);
                Assert.True(b >= previous - 1e-6f, "monotonic at step " + i);
                if (previous >= 0f) Assert.True(b - previous < 0.1f, "no jump at step " + i);
                previous = b;
            }
            Assert.Equal(1f, CrewAvatarPoseModel.ReachBlend(range, range), 5);
            Assert.Equal(1f, CrewAvatarPoseModel.ReachBlend(range * 3f, range), 5);
            Assert.Equal(CrewAvatarPoseModel.ReachMinBlend, CrewAvatarPoseModel.ReachBlend(0f, range), 5);
        }

        [Fact]
        public void ReachJointsAreClampedAndNeverNaN()
        {
            foreach (float blend in new[] { -3f, 0f, 0.4f, 1f, 7f, float.NaN, float.PositiveInfinity })
            {
                foreach (bool seated in new[] { false, true })
                {
                    float elbow = CrewAvatarPoseModel.ElbowDeg(seated, blend);
                    Assert.InRange(elbow, 0f, CrewAvatarPoseModel.MaxElbowDeg);
                    foreach (float rest in new[] { CrewAvatarPoseModel.StandingArmDeg, CrewAvatarPoseModel.SeatedArmDeg, float.NaN, 500f, -500f })
                    {
                        float arm = CrewAvatarPoseModel.ReachArmDeg(rest, blend);
                        Assert.False(float.IsNaN(arm));
                        Assert.InRange(arm, -CrewAvatarPoseModel.MaxArmDeg, CrewAvatarPoseModel.MaxArmDeg);
                    }
                }
                foreach (float azimuth in new[] { -270f, -30f, 0f, 30f, 270f, float.NaN, float.NegativeInfinity })
                    Assert.InRange(CrewAvatarPoseModel.ReachYawDeg(azimuth, blend), -CrewAvatarPoseModel.MaxReachYawDeg, CrewAvatarPoseModel.MaxReachYawDeg);
            }
        }

        [Fact]
        public void ReachAtZeroLeavesTheRelaxedRestPoses()
        {
            Assert.Equal(CrewAvatarPoseModel.StandingArmDeg, CrewAvatarPoseModel.ReachArmDeg(CrewAvatarPoseModel.StandingArmDeg, 0f), 5);
            Assert.Equal(CrewAvatarPoseModel.SeatedArmDeg, CrewAvatarPoseModel.ReachArmDeg(CrewAvatarPoseModel.SeatedArmDeg, 0f), 5);
            Assert.Equal(CrewAvatarPoseModel.RelaxedElbowStandingDeg, CrewAvatarPoseModel.ElbowDeg(false, 0f), 5);
            Assert.Equal(CrewAvatarPoseModel.RelaxedElbowSeatedDeg, CrewAvatarPoseModel.ElbowDeg(true, 0f), 5);
            Assert.Equal(0f, CrewAvatarPoseModel.ReachYawDeg(25f, 0f), 5);
            Assert.True(CrewAvatarPoseModel.ReachArmDeg(CrewAvatarPoseModel.SeatedArmDeg, 1f) > CrewAvatarPoseModel.SeatedArmDeg, "reaching raises the arm");
            Assert.True(CrewAvatarPoseModel.ElbowDeg(true, 1f) < CrewAvatarPoseModel.RelaxedElbowSeatedDeg, "reaching straightens the elbow");
            Assert.True(CrewAvatarPoseModel.ReachArmDeg(CrewAvatarPoseModel.SeatedArmDeg, 1f) <= CrewAvatarPoseModel.MaxReachPitchDeg + 1e-4f, "the hand stays low in the view");
        }

        [Fact]
        public void ReachApproachFollowsTheTargetAndSurvivesBadInput()
        {
            float v = 0f;
            for (int i = 0; i < 200; i++) v = CrewAvatarPoseModel.ReachApproach(v, 1f, 1f / 60f);
            Assert.InRange(v, 0.99f, 1f);
            float up = CrewAvatarPoseModel.ReachApproach(0f, 1f, 1f / 60f);
            Assert.InRange(up, 0.01f, 0.4f);
            Assert.Equal(0.4f, CrewAvatarPoseModel.ReachApproach(0.4f, 1f, 0f), 6);
            Assert.Equal(0.4f, CrewAvatarPoseModel.ReachApproach(0.4f, float.NaN, 0.02f), 6);
            Assert.Equal(0.4f, CrewAvatarPoseModel.ReachApproach(0.4f, 1f, float.NaN), 6);
            Assert.Equal(0f, CrewAvatarPoseModel.ReachApproach(float.NaN, float.NaN, 0.02f), 6);
            Assert.InRange(CrewAvatarPoseModel.ReachApproach(5f, 5f, 1f), 0f, 1f);
        }

        [Fact]
        public void ReachIsNotPartOfTheStateOrTheWireRow()
        {
            // The snapshot adapter reads CrewRow only, and the pose State is the same value with or without a reach, so nothing a peer receives can carry it.
            var rowFields = typeof(CrewAvatarPoseModel.CrewRow).GetFields().Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Assert.Equal(new[] { "LocationId", "PeerId", "Seated", "X", "Y", "YawDeg", "Z" }, rowFields);
            foreach (var f in typeof(CrewAvatarPoseModel.State).GetFields())
            {
                Assert.DoesNotContain("Reach", f.Name);
                Assert.DoesNotContain("Elbow", f.Name);
            }
            CrewAvatarPoseModel.State before = CrewAvatarPoseModel.Compute(OperatorPose.Seated, 0f, 0f);
            CrewAvatarPoseModel.ReachBlend(1f, OperatorMath.InteractionRange);
            CrewAvatarPoseModel.ReachArmDeg(before.ArmRestDeg, 1f);
            Assert.Equal(before, CrewAvatarPoseModel.Compute(OperatorPose.Seated, 0f, 0f));
        }

        private static CrewAvatarPoseModel.CrewRow Row(string peer, string location, float x, float y, float yaw)
        {
            return new CrewAvatarPoseModel.CrewRow { PeerId = peer, LocationId = location, X = x, Y = y, Z = 0f, YawDeg = yaw, Seated = false };
        }
    }
}
