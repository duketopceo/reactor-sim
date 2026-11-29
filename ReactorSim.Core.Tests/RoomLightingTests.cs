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
            Assert.InRange(RoomLighting.WallFill, 0.05f, 0.4f);
            Assert.InRange(RoomLighting.CeilingFill, RoomLighting.WallFill, 0.5f);   // the ceiling is the source side of the room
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

        [Fact]
        public void NoRoomLightCastsShadows_AndTheLightCountDoesNotRise()
        {
            string scene = File.ReadAllText(TestRepo.Find("ReactorSim.Unity", "Assets", "Scenes", "Bootstrap.unity"));
            var lights = Regex.Matches(scene, @"^--- !u!108 &\d+\r?\nLight:.*?(?=^--- !u!|\z)", RegexOptions.Multiline | RegexOptions.Singleline);
            Assert.True(lights.Count <= PreReworkSceneLights, "scene lights " + lights.Count + " > " + PreReworkSceneLights);
            Assert.True(lights.Count > 0);
            foreach (Match l in lights)
                Assert.Matches(@"m_Shadows:\r?\n\s+m_Type: 0\b", l.Value);
            var overrides = Regex.Matches(scene, @"propertyPath: m_Shadows\.m_Type\r?\n\s+value: (\d+)");
            Assert.True(overrides.Count <= PreReworkPrefabLights, "prefab lights " + overrides.Count + " > " + PreReworkPrefabLights);
            foreach (Match o in overrides) Assert.Equal("0", o.Groups[1].Value);
        }

        [Fact]
        public void EmissionLadder_PutsLampsAboveScreens()
        {
            Assert.True(RoomLighting.LampEmission > RoomLighting.ScreenEmission);
            Assert.True(RoomLighting.ScreenEmission > 0.0);
        }
    }
}
