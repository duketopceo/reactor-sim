using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using ReactorSim.View3D;
using Xunit;

namespace ReactorSim.Core.Tests
{
    public class RoomLightingTests
    {
        [Fact]
        public void Key_IsWarmNeutral_AndTaskPoolsStayWarmerThanTheKey()
        {
            Assert.True(RoomLighting.KeyColor.R >= RoomLighting.KeyColor.B, "the ceiling key reads as warm white");
            Assert.True(RoomLighting.TaskColor.R > RoomLighting.TaskColor.B, "task pools are warm");
            Assert.True(RoomLighting.TaskColor.B <= RoomLighting.KeyColor.B, "task pools stay at least as warm as the key");
        }

        [Fact]
        public void Ambient_FillsTheRoom_AndIsOrderedSkyEquatorGround()
        {
            double sky = RoomLighting.Luma(RoomLighting.AmbientSky), eq = RoomLighting.Luma(RoomLighting.AmbientEquator),
                ground = RoomLighting.Luma(RoomLighting.AmbientGround), key = RoomLighting.Luma(RoomLighting.KeyColor);
            Assert.True(sky > eq && eq > ground);
            Assert.True(key >= sky, "the ceiling key outshines the ambient fill");
            Assert.True(sky >= 0.30, "a lit room: the ambient fill must not leave the walls dark (" + sky + ")");
            Assert.True(ground >= 0.08, "the floor takes fill too (" + ground + ")");
        }

        [Fact]
        public void KeyIntensityAndRange_StayInAnIndoorBand()
        {
            Assert.InRange(RoomLighting.KeyIntensity, 0.3f, 1.0f);
            Assert.InRange(RoomLighting.KeyRange, 5f, 14f);
            Assert.InRange(RoomLighting.AmbientIntensity, 0.5f, 1.2f);
        }

        [Fact]
        public void TaskLights_AreShortRanged_AndBelowABlownHighlight()
        {
            Assert.InRange(RoomLighting.TaskRange, 1.5f, 4f);
            Assert.True(RoomLighting.TaskIntensity > 0f);
            Assert.True(RoomLighting.TaskIntensity <= 1.2f, "pools stay below a blown highlight");
        }

        [Fact]
        public void WallAndCeiling_ExceedPanelFaceLuminance_ByTheContrastRatio()
        {
            double panel = RoomLighting.Luma(RoomLighting.PanelFaceAlbedo);
            double wall = RoomLighting.Luma(RoomLighting.WallAlbedo), ceiling = RoomLighting.Luma(RoomLighting.CeilingAlbedo);
            Assert.True(RoomLighting.MinSurfaceContrast >= 1.2, "the constant itself must stay a real contrast");
            Assert.True(wall / panel >= RoomLighting.MinSurfaceContrast, "wall/panel " + (wall / panel));
            Assert.True(ceiling / panel >= RoomLighting.MinSurfaceContrast, "ceiling/panel " + (ceiling / panel));
            Assert.True(ceiling >= wall, "the ceiling is the lightest surface");
            Assert.True(wall <= 0.92, "walls stay a warm light grey, not a blown white");
            Assert.True(RoomLighting.WallTint.R >= RoomLighting.WallTint.B, "walls lean warm");
        }

        [Fact]
        public void Floor_IsADarkVinylThatReadsClearlyDarkerThanTheWalls()
        {
            double floor = RoomLighting.Luma(RoomLighting.FloorAlbedo), wall = RoomLighting.Luma(RoomLighting.WallAlbedo);
            Assert.True(floor <= 0.25, "dark speckled vinyl (" + floor + ")");
            Assert.True(floor >= 0.06, "not a black hole (" + floor + ")");
            Assert.True(wall / floor >= 3.0, "wall/floor " + (wall / floor));
            Assert.InRange(RoomLighting.FloorTileM, 0.5f, 4f);
        }

        [Fact]
        public void CeilingFixtures_AreTheBrightestSelfLitSurface_OfTheRoomShell()
        {
            Assert.True(RoomLighting.FixtureEmissionScale >= 0.8f, "emissive ceiling panels carry the fill");
            Assert.True(RoomLighting.Luma(RoomLighting.FixtureEmissionTint) >= 0.9);
            Assert.InRange(RoomLighting.WallFill, 0.04f, 0.16f);   // R1: the fill really emits now, so it stays a lift and not a second light
            Assert.InRange(RoomLighting.CeilingFill, RoomLighting.WallFill, 0.16f);   // the ceiling is the source side of the room
            Assert.True(RoomLighting.CeilingFill < RoomLighting.FixtureEmissionScale * RoomLighting.ExportedFixtureEmission, "the ceiling fill is dimmer than the fixture panels");
        }

        // Control-room polish U2 (KTD3, KTD4): drama from emissive fixtures, spot pools, ambient falloff and a post-only vignette.
        private const double BloomThreshold = 1.0;   // UrpSetup.BloomThreshold; only HDR emission blooms

        [Fact]
        public void ControlRoomFixtures_CarryHdrEmission_ThatBlooms_WhileTheWingKeepsItsOwnScale()
        {
            double peak = RoomLighting.Luma(RoomLighting.FixtureEmissionTint) * RoomLighting.ExportedFixtureEmission * RoomLighting.ControlRoomFixtureEmissionScale;
            Assert.True(peak > BloomThreshold, "fixture emission " + peak + " must exceed the bloom threshold");
            Assert.InRange(RoomLighting.ExportedFixtureEmission * RoomLighting.ControlRoomFixtureEmissionScale, 1.8f, 3.5f);
            string blender = File.ReadAllText(TestRepo.Find("Blender", "scripts", "make_control_room.py"));
            Assert.Contains("emission_strength=4.0)", blender);   // the exported level ExportedFixtureEmission is measured against
            Assert.Equal(1.0f, RoomLighting.FixtureEmissionScale);   // WingBuilder reads this one; it does not move
            string bloom = File.ReadAllText(TestRepo.Find("ReactorSim.Unity", "Assets", "Editor", "UrpSetup.cs"));
            Assert.Contains("BloomThreshold = 1.0f", bloom);
            Assert.InRange(double.Parse(Regex.Match(bloom, @"BloomIntensity = ([0-9.]+)f").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), 0.6, 1.1);
        }

        [Fact]
        public void KeyLights_AreSpotPools_WithAConeThatLeavesTheEdgesDarker()
        {
            Assert.InRange(RoomLighting.KeySpotOuterDeg, 60f, 120f);
            Assert.InRange(RoomLighting.KeySpotInnerDeg, 30f, RoomLighting.KeySpotOuterDeg - 15f);
            string builder = File.ReadAllText(TestRepo.Find("ReactorSim.Unity", "Assets", "Editor", "ControlRoomSceneBuilder.cs"));
            Assert.Contains("RoomLighting.KeySpotOuterDeg", builder);
            Assert.Contains("KeyLightCount = 6", builder);   // the light count is exactly today's: no new realtime lights
            string blender = File.ReadAllText(TestRepo.Find("Blender", "scripts", "make_control_room.py"));
            Assert.Contains("lights.new(\"RoomLight_%d\" % i, \"SPOT\")", blender);
        }

        [Fact]
public void AmbientStaysAtTheFlatRoomLevel_ForHallAndWing_WhileTheFillsDrop()
        {
            // Ambient is global (RenderSettings), so scaling it darkened the hall, corridor and turbine views by 18 to 23 percent; the room's
            // falloff comes from the lower fills, the spot pools and the room-only vignette instead.
            Assert.Equal(1.0f, RoomLighting.AmbientIntensity);
            Assert.InRange(RoomLighting.WallFill, 0.04f, 0.16f);
            Assert.True(RoomLighting.CeilingFill <= 0.16f && RoomLighting.CeilingFill >= RoomLighting.WallFill - 0.001f);
        }

        [Fact]
        public void Vignette_IsOnlyOnTheControlRoomVolume()
        {
            Assert.InRange(RoomLighting.VignetteIntensity, 0.1f, 0.5f);
            string urp = File.ReadAllText(TestRepo.Find("ReactorSim.Unity", "Assets", "Editor", "UrpSetup.cs"));
            Assert.Contains("vignette.intensity.Override(RoomLighting.VignetteIntensity)", urp);
            Assert.Contains("profile.components.RemoveAll(c => c is Vignette)", urp);   // never on the global profile
            Assert.Contains("RemoveObjectFromAsset(sub)", urp);   // and no orphan sub-asset left behind
            Assert.Contains("go.layer = 2;", urp);   // the volume trigger never swallows click rays
            Assert.Contains("volume.isGlobal = false;", urp);
            // The no-post renderer has no post data, so only the post renderer (Medium and up) ever applies the volume.
            Assert.Contains("data.postProcessData = postProcessing ?", urp);
        }

        [Fact]
        public void AccentStrips_BloomOnPostTiers_AndWarmVersusCool()
        {
            Assert.True(DisplayGlow.Gain(GlowClass.WindowStrip, true) > 1.0 && DisplayGlow.Gain(GlowClass.DeskStrip, true) > 1.0, "strips bloom on post tiers");
            Assert.True(RoomLighting.DeskStripColor.R > RoomLighting.DeskStripColor.B, "the desk strip is warm");
            Assert.True(RoomLighting.WindowStripColor.B > RoomLighting.WindowStripColor.R, "the window strip is cool");
        }

        private static readonly string[] SectionHex =
        {
            "reactor=#f2a900", "primary=#d64545", "safety=#e8e8e8", "steam=#5bc0eb", "turbine=#2e86c1", "electrical=#8e5bd1",
        };

        [Fact]
        public void SectionMimicColours_EqualTheDocumentedHex()
        {
            string layout = File.ReadAllText(TestRepo.Find("design", "control-room", "layout.json"));
            using var doc = JsonDocument.Parse(layout);
            var got = new List<string>();
            foreach (var s in doc.RootElement.GetProperty("sections").EnumerateArray())
                got.Add(s.GetProperty("id").GetString() + "=" + s.GetProperty("mimic_colour").GetString().ToLowerInvariant());
            Assert.Equal(SectionHex, got);
            string design = File.ReadAllText(TestRepo.Find("docs", "design", "main-control-room.md"));
            foreach (string pair in SectionHex)
                Assert.Contains("`" + pair.Split('=')[1] + "`", design);
        }

        [Fact]
        public void LampColours_KeepTheirDocumentedMeaning()
        {
            // Lamp semantics (docs/design/plant-and-assets.md): red alarm, amber caution, green normal. The art pass may not move them.
            string binder = File.ReadAllText(TestRepo.Find("ReactorSim.Unity", "Assets", "Scripts", "View3D", "ControlRoom3DBinder.cs"));
            Assert.Contains("LampAmber = new Color(1f, 0.62f, 0.1f, 1f)", binder);
            Assert.Contains("LampRed = new Color(1f, 0.12f, 0.08f, 1f)", binder);
            Assert.Contains("LampGreen = new Color(0.15f, 1f, 0.3f, 1f)", binder);
            string mats = File.ReadAllText(TestRepo.Find("Blender", "scripts", "lib_materials.py"));
            Assert.Contains("emission_color=(0.95, 0.68, 0.12)", mats);
            Assert.Contains("emission_color=(0.16, 0.78, 0.42)", mats);
            Assert.Contains("emission_color=(0.95, 0.20, 0.20)", mats);
        }

        // The room's light budget before U2 (Bootstrap.unity at the world-rework baseline): 18 scene Light components
        // (12 console task lights and the hall's lights) plus 6 ceiling lights inside the ControlRoom prefab instance.
        private const int PreReworkSceneLights = 18, PreReworkPrefabLights = 6;
        // World rework U5: the east wing adds its own lights (RouteGraph caps: corridor 2, lift 2, deck 1, turbine hall 2). They light only
        // the Wing layer (culling mask 1 << 10), so the room and the hall do not see them. This test guards the ROOM's budget, so it counts
        // every scene light except those wing-only lights; the wing's own count is held separately below. (Reason recorded for the change
        // of what is counted: the original count was written before the wing existed and could only ever mean the room and the hall.)
        private const long WingOnlyCullingBits = 1L << 10;

        private static List<Match> SceneLights(out List<Match> wingOnly)
        {
            string scene = File.ReadAllText(TestRepo.Find("ReactorSim.Unity", "Assets", "Scenes", "Bootstrap.unity"));
            var all = Regex.Matches(scene, @"^--- !u!108 &\d+\r?\nLight:.*?(?=^--- !u!|\z)", RegexOptions.Multiline | RegexOptions.Singleline);
            var room = new List<Match>();
            wingOnly = new List<Match>();
            foreach (Match l in all)
            {
                var bits = Regex.Match(l.Value, @"m_CullingMask:\r?\n\s+serializedVersion: 2\r?\n\s+m_Bits: (\d+)");
                Assert.True(bits.Success, "light without a culling mask");
                (long.Parse(bits.Groups[1].Value) == WingOnlyCullingBits ? wingOnly : room).Add(l);
            }
            return room;
        }

        [Fact]
        public void NoRoomLightCastsShadows_AndTheLightCountDoesNotRise()
        {
            string scene = File.ReadAllText(TestRepo.Find("ReactorSim.Unity", "Assets", "Scenes", "Bootstrap.unity"));
            List<Match> wing;
            var lights = SceneLights(out wing);
            Assert.True(lights.Count <= PreReworkSceneLights, "scene lights " + lights.Count + " > " + PreReworkSceneLights);
            Assert.True(lights.Count > 0);
            foreach (Match l in lights)
                Assert.Matches(@"m_Shadows:\r?\n\s+m_Type: 0\b", l.Value);
            var overrides = Regex.Matches(scene, @"propertyPath: m_Shadows\.m_Type\r?\n\s+value: (\d+)");
            Assert.True(overrides.Count <= PreReworkPrefabLights, "prefab lights " + overrides.Count + " > " + PreReworkPrefabLights);
            foreach (Match o in overrides) Assert.Equal("0", o.Groups[1].Value);
        }

        [Fact]
        public void WingLightsLightOnlyTheWing_AndStayWithinTheirRouteGraphCaps()
        {
            List<Match> wing;
            SceneLights(out wing);
            int capLights = 0;
            foreach (var s in RouteGraph.Spaces) if (!s.Existing) capLights += s.Caps.Lights;
            Assert.True(wing.Count <= capLights, "wing lights " + wing.Count + " > " + capLights);
            foreach (Match l in wing) Assert.Matches(@"m_Shadows:\r?\n\s+m_Type: 0\b", l.Value);
        }

        [Fact]
        public void NoRoomLightReachesTheWingLayer()
        {
            List<Match> wing;
            foreach (Match l in SceneLights(out wing))
            {
                long bits = long.Parse(Regex.Match(l.Value, @"m_Bits: (\d+)").Groups[1].Value);
                // Hall lights are hall-only; room lights are everything but hall and wing. Neither may include layer 10.
                Assert.True((bits & WingOnlyCullingBits) == 0, "a room or hall light includes the wing layer (mask " + bits + ")");
            }
        }

        [Fact]
        public void EmissionLadder_PutsLampsAboveScreens()
        {
            Assert.True(RoomLighting.LampEmission > RoomLighting.ScreenEmission);
            Assert.True(RoomLighting.ScreenEmission > 0.0);
        }
    }
}
