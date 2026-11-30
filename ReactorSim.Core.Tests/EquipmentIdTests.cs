using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ReactorSim;
using Xunit;

// Pump fault repair loop U4 (KTD2): the pump station's identity lives in a pure Unity file, PumpStationLayout. Core owns the
// equipment IDs and the Blender script owns the pivot names; these tests fail when any of the three drifts.
public class EquipmentIdTests
{
    private static string Script()
    {
        return File.ReadAllText(TestRepo.Find("Blender", "scripts", "make_turbine_hall.py"));
    }

    private static string StringConst(string script, string name)
    {
        var m = Regex.Match(script, @"^" + name + @"[ \t]*=[ \t]*""([^""]+)""[ \t]*$", RegexOptions.Multiline);
        Assert.True(m.Success, name + " not found in make_turbine_hall.py");
        return m.Groups[1].Value;
    }

    [Fact]
    public void StationEquipmentIdIsFeedPumpAFromCore()
    {
        Assert.Equal(PumpStationLayout.EquipmentId, FeedPumps.EquipmentIds[0]);
        Assert.Equal("equip.feed_pump_a", PumpStationLayout.EquipmentId);
        Assert.Contains(PumpStationLayout.EquipmentId, FeedPumps.EquipmentIds);
    }

    [Fact]
    public void PivotNamesMatchTheBlenderScriptConstants()
    {
        string script = Script();
        Assert.Equal(PumpStationLayout.PumpPivot, StringConst(script, "PIV_PUMP_A"));
        Assert.Equal(PumpStationLayout.PanelPivot, StringConst(script, "PIV_PANEL"));
        Assert.Equal(PumpStationLayout.BeaconPivot, StringConst(script, "PIV_BEACON"));
        Assert.Equal(PumpStationLayout.TagPivot, StringConst(script, "PIV_TAG"));
        Assert.Equal(new[] { "RS_THL_FeedPumpA_PIV", "RS_THL_FeedPumpA_Panel_PIV", "RS_THL_FeedPumpA_Beacon_PIV", "RS_THL_FeedPumpA_Tag_PIV" },
            PumpStationLayout.AllPivots.ToArray());
    }

    [Fact]
    public void StationPositionMatchesThePanelInTheBlenderScript()
    {
        var m = Regex.Match(Script(), @"^PANEL_POS[ \t]*=[ \t]*\([ \t]*(-?[0-9.]+)[ \t]*,[ \t]*(-?[0-9.]+)[ \t]*,[ \t]*(-?[0-9.]+)[ \t]*\)[ \t]*$", RegexOptions.Multiline);
        Assert.True(m.Success, "PANEL_POS not found in make_turbine_hall.py");
        Assert.Equal(PumpStationLayout.StationX, double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), 4);
        Assert.Equal(PumpStationLayout.StationY, double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), 4);
    }

    [Fact]
    public void RoutePointIsTheCatalogPointAndInsideInteractionRange()
    {
        var p = RouteGraph.RoutePoints.First(r => r.Id == PumpStationLayout.RoutePointId);
        Assert.Equal("route.feed_pump_a", p.Id);
        Assert.True(PumpStationLayout.InRange(p.X, p.Y), "the route point must be within reach of the station");
        Assert.False(PumpStationLayout.InRange(p.X, p.Y + 3f), "three metres further along the lane is out of reach");
        Assert.False(PumpStationLayout.InRange(float.NaN, p.Y));
        Assert.Equal(2.5f, PumpStationLayout.InteractionRangeM);
    }

    [Fact]
    public void StationStandsOutsideTheWalkLaneAndEveryFootprint()
    {
        Assert.True(PumpStationLayout.StationY < TurbineHallModel.LaneMinY, "the panel must not block the walk lane");
        foreach (string id in TurbineHallModel.EquipmentIds)
        {
            var f = TurbineHallModel.Footprint(id);
            Assert.False(PumpStationLayout.StationX > f.MinX && PumpStationLayout.StationX < f.MaxX && PumpStationLayout.StationY > f.MinY && PumpStationLayout.StationY < f.MaxY,
                "the panel sits inside the footprint of " + id);
        }
    }
}
