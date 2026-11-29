using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace ReactorSim.Core.Tests
{
    // World rework U5: the Blender wing generators copy a few numbers from the route contract and the built hall. Pin each one so a
    // generator cannot drift from the contract it builds to.
    public class WingGeneratorConstantsTests
    {
        private static string Lib() { return File.ReadAllText(TestRepo.Find("Blender", "scripts", "lib_wing.py")); }

        private static double Const(string text, string name)
        {
            var m = Regex.Match(text, @"^" + name + @"\s*=\s*(-?[0-9.]+)\s*$", RegexOptions.Multiline);
            Assert.True(m.Success, name + " not found in lib_wing.py");
            return double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        }

        [Fact]
        public void WallDeckAndOpeningMatchTheRouteContract()
        {
            string lib = Lib();
            Assert.Equal(RouteGraph.WallThickness, Const(lib, "WALL_T"), 6);
            Assert.Equal(RouteGraph.RoomCeiling, Const(lib, "ROOM_CEILING"), 6);
            Assert.Equal(RouteGraph.DeckFloorH, Const(lib, "DECK_H"), 4);
            Assert.Equal(RouteGraph.HallLiftOpening.Y, Const(lib, "OPEN_Y"), 6);
        }

        [Fact]
        public void HallAxisIsTheBuiltHallNotTheContractCopy()
        {
            // HallBuilder.Build(wx + VesselShiftX, ...) adds the vessel shift in Unity x, which is the room frame mirrored, so the built
            // axis is the window centre MINUS the shift. RouteGraph.HallCentreX adds it (4.0); the scene is measured at 2.0. This pins the
            // generators to the built value and records the difference until the contract is corrected.
            var m = Regex.Match(Lib(), @"^HALL_CX, HALL_CY, HALL_R = (-?[0-9.]+), (-?[0-9.]+), (-?[0-9.]+)\s*$", RegexOptions.Multiline);
            Assert.True(m.Success, "HALL_CX, HALL_CY, HALL_R not found in lib_wing.py");
            double cx = double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            double cy = double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
            double r = double.Parse(m.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(RouteGraph.WindowCentreX - HallDimensions.VesselShiftX, cx, 6);
            Assert.Equal(RouteGraph.HallCentreY, cy, 6);
            Assert.Equal(HallDimensions.HallRadius, r, 6);
            Assert.NotEqual(RouteGraph.HallCentreX, cx);
        }
    }
}
