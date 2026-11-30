using System;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using ReactorSim;
using ReactorSim.Core.Tests;
using Xunit;

// Phase 2 U4 (CI slice): the turbine-hall equipment model reads only the snapshot and reuses the Phase 1 readout rules.
public class TurbineHallModelTests
{
    private static PlantSnapshot Snap(Action<PlantSnapshot> edit = null)
    {
        var s = new PlantSnapshot();
        if (edit != null) edit(s);
        return s;
    }

    [Fact]
    public void RotorSpeedEqualsTheWallRotorSpeedForEverySnapshot()
    {
        foreach (string name in ParityScenarios.Names)
        {
            var c = ParityScenarios.Generate(name);
            foreach (var s in c.Frames)
                Assert.Equal(PlantWallMapModel.RotorSpeed(true, s), TurbineHallModel.RotorSpeed(s));
        }
    }

    [Fact]
    public void NonFiniteOrMissingRpmStopsTheRotor()
    {
        Assert.Equal(0, TurbineHallModel.RotorSpeed(null));
        Assert.Equal(0, TurbineHallModel.RotorSpeed(Snap(s => s.TurbineRpm = double.NaN)));
        Assert.Equal(0, TurbineHallModel.RotorSpeed(Snap(s => s.TurbineRpm = double.PositiveInfinity)));
        Assert.Equal(0, TurbineHallModel.RotorSpeed(Snap(s => s.TurbineRpm = -50)));
        Assert.Equal(1, TurbineHallModel.RotorSpeed(Snap(s => s.TurbineRpm = Physics.TurbineRatedRpm * 2)));
    }

    [Fact]
    public void TrippedTurbineRotorFollowsTheSnapshotFrameByFrameWithNoAddedLag()
    {
        var c = ParityScenarios.Generate(ParityScenarios.TurbineTripBypass);
        int first = -1;
        for (int i = 0; i < c.Frames.Count; i++) if (c.Frames[i].TurbineTripped) { first = i; break; }
        Assert.True(first >= 0, "scenario never tripped the turbine");
        double prev = double.MaxValue;
        bool slowed = false;
        for (int i = first; i < c.Frames.Count; i++)
        {
            var s = c.Frames[i];
            double expected = Math.Max(0, Math.Min(1, s.TurbineRpm / Physics.TurbineRatedRpm));
            double speed = TurbineHallModel.RotorSpeed(s);
            Assert.Equal(expected, speed, 12);
            Assert.True(speed <= prev + 1e-9 || (s.TurbineRpm > 0 && !s.TurbineTripped), "rotor sped up while tripped, frame " + i);
            if (speed < prev - 1e-9 && prev != double.MaxValue) slowed = true;
            prev = speed;
            string plate = TurbineHallModel.Plate(TurbineHallModel.Turbine, s);
            Assert.Contains("TRIPPED", plate);
            Assert.Contains("SPEED " + PlantWallMapModel.Reading(s.TurbineRpm, "rpm", 0), plate);
        }
        Assert.True(slowed, "rotor never slowed after the trip");
    }

    [Fact]
    public void TrippedTurbinePlateShowsZeroKwHeatSteamOnceSteamStops()
    {
        var c = ParityScenarios.Generate(ParityScenarios.TurbineTripBypass);
        var s = c.Frames.First(f => f.TurbineTripped && f.TurbineSteamKW <= 0);
        string plate = TurbineHallModel.Plate(TurbineHallModel.Turbine, s);
        Assert.Contains("STEAM 0 kW heat", plate);
        Assert.Contains("TRIPPED", plate);
        Assert.DoesNotContain("NOT TRIPPED", plate);
    }

    [Fact]
    public void PlatesReuseThePhase1ComponentReadouts()
    {
        var s = ParityScenarios.Generate(ParityScenarios.SteadyLoad).Frames.Last();
        Assert.Equal(PlantWallMapModel.ComponentReadout("Turbine", s), TurbineHallModel.Plate(TurbineHallModel.Turbine, s));
        Assert.Equal(PlantWallMapModel.ComponentReadout("Generator", s), TurbineHallModel.Plate(TurbineHallModel.Generator, s));
        Assert.Equal(PlantWallMapModel.ComponentReadout("Condenser", s), TurbineHallModel.Plate(TurbineHallModel.Condenser, s));
        Assert.Equal(PlantWallMapModel.ComponentReadout("FeedPump", s), TurbineHallModel.Plate(TurbineHallModel.FeedPumpGroup, s));
    }

    [Fact]
    public void FeedPumpGroupPlateShowsDeliveredRatedAndDemandCommandAndNoSinglePump()
    {
        var s = Snap(x => { x.FeedwaterDeliveredFrac = 0.62; x.FeedwaterFlowFrac = 0.7; x.FeedwaterAvailabilityFrac = 1; });
        string plate = TurbineHallModel.Plate(TurbineHallModel.FeedPumpGroup, s);
        Assert.Contains("DELIVERED 62.0 % rated", plate);
        Assert.Contains("PUMP 70.0 % command", plate);
        Assert.Equal(1, TurbineHallModel.EquipmentIds.Count(id => id.Contains("feed_pump")));
        Assert.Null(TurbineHallModel.Plate("equip.feed_pump_1", s));
    }

    [Fact]
    public void UnmodeledReadingsShowNotMeasured()
    {
        Assert.Equal("N/M", TurbineHallModel.Plate(TurbineHallModel.Turbine, null));
        var s = Snap(x => { x.FeedwaterDeliveredFrac = double.NaN; x.FeedwaterFlowFrac = double.NaN; x.FeedwaterAvailabilityFrac = double.NaN;
            x.TurbineRpm = double.NaN; x.TurbineSteamKW = double.NaN; x.GeneratorKw = double.NaN; x.CondenserPressureBar = double.NaN; });
        foreach (string id in TurbineHallModel.EquipmentIds)
            Assert.Contains("N/M", TurbineHallModel.Plate(id, s));
        Assert.Null(TurbineHallModel.Plate("equip.nonexistent", s));
        Assert.Null(TurbineHallModel.Plate(null, s));
    }

    [Fact]
    public void EquipmentIdsAreUniqueAndDoNotCollideWithRouteIds()
    {
        var ids = TurbineHallModel.EquipmentIds.ToArray();
        Assert.Equal(4, ids.Length);
        Assert.Equal(ids.Length, ids.Distinct().Count());
        var routes = RouteGraph.AllIds().ToList();
        foreach (string id in ids) Assert.DoesNotContain(id, routes);
    }

    [Fact]
    public void EveryEquipmentIdIsListedInThePlantAndAssetsDesignDoc()
    {
        string doc = File.ReadAllText(TestRepo.Find("docs", "design", "plant-and-assets.md"));
        foreach (string id in TurbineHallModel.EquipmentIds) Assert.Contains("`" + id + "`", doc);
    }
    // ---- World rework U6: the engine-side contract (pivot names, rotor step, footprints) ----

    private static readonly string[] Keys = { "Turbine", "Generator", "Condenser", "FeedPumpGroup" };

    [Fact]
    public void RotorStepIsTheSignedVisualStepAndFollowsTheSnapshotSpeed()
    {
        var rated = Snap(s => s.TurbineRpm = Physics.TurbineRatedRpm);
        Assert.Equal(-TurbineHallModel.RotorDegPerSecondAtRated * 0.1, TurbineHallModel.RotorStepDeg(rated, 0.1f), 4);
        var half = Snap(s => s.TurbineRpm = Physics.TurbineRatedRpm * 0.5);
        Assert.Equal(-TurbineHallModel.RotorDegPerSecondAtRated * 0.05, TurbineHallModel.RotorStepDeg(half, 0.1f), 4);
        Assert.Equal(0, TurbineHallModel.RotorStepDeg(Snap(s => s.TurbineRpm = 0), 0.1f));
    }

    [Fact]
    public void RotorStepIsZeroNotNaNForUnavailableInput()
    {
        var rated = Snap(s => s.TurbineRpm = Physics.TurbineRatedRpm);
        Assert.Equal(0, TurbineHallModel.RotorStepDeg(null, 0.1f));
        Assert.Equal(0, TurbineHallModel.RotorStepDeg(Snap(s => s.TurbineRpm = double.NaN), 0.1f));
        Assert.Equal(0, TurbineHallModel.RotorStepDeg(rated, float.NaN));
        Assert.Equal(0, TurbineHallModel.RotorStepDeg(rated, float.PositiveInfinity));
        Assert.Equal(0, TurbineHallModel.RotorStepDeg(rated, -0.1f));
    }

    [Fact]
    public void TripSlowsTheRotorStepFrameByFrame()
    {
        var c = ParityScenarios.Generate(ParityScenarios.TurbineTripBypass);
        int first = c.Frames.FindIndex(f => f.TurbineTripped);
        Assert.True(first >= 0);
        double prev = double.MaxValue, before = Math.Abs(TurbineHallModel.RotorStepDeg(c.Frames[Math.Max(0, first - 1)], 0.02f));
        double last = before;
        for (int i = first; i < c.Frames.Count; i++)
        {
            double step = Math.Abs(TurbineHallModel.RotorStepDeg(c.Frames[i], 0.02f));
            Assert.True(step <= prev + 1e-9 || c.Frames[i].TurbineRpm > 0 && !c.Frames[i].TurbineTripped, "rotor step grew while tripped, frame " + i);
            prev = step;
            last = step;
        }
        Assert.True(last < before, "the rotor step never fell below its pre-trip value");
    }

    [Fact]
    public void PivotAndPlateNamesAreStableUniqueAndNeverTheHallDisplayRotor()
    {
        var all = new System.Collections.Generic.List<string> { TurbineHallModel.RotorPivot, TurbineHallModel.RotorAxisMarker };
        for (int i = 0; i < Keys.Length; i++)
        {
            string id = TurbineHallModel.EquipmentIds[i];
            Assert.Equal("RS_THL_" + Keys[i] + "_PIV", TurbineHallModel.EquipmentPivot(id));
            Assert.Equal("RS_THL_Plate" + Keys[i] + "_PIV", TurbineHallModel.PlatePivot(id));
            Assert.Equal("RS_THL_Plate" + Keys[i] + "_Text_PIV", TurbineHallModel.PlateTextMarker(id));
            all.Add(TurbineHallModel.EquipmentPivot(id));
            all.Add(TurbineHallModel.PlatePivot(id));
            all.Add(TurbineHallModel.PlateTextMarker(id));
        }
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.DoesNotContain("ROTOR_Turbine_PIV", all);
        Assert.StartsWith("RS_ROD_RotorAxis_", TurbineHallModel.RotorAxisMarker);
        Assert.Null(TurbineHallModel.EquipmentPivot("equip.nonexistent"));
        Assert.Null(TurbineHallModel.PlatePivot(null));
        Assert.Null(TurbineHallModel.PlateTextMarker("equip.feed_pump_1"));
    }

    [Fact]
    public void FootprintsStayInsideTheHallClearOfWallsAndOffTheWalkLane()
    {
        var hall = RouteGraph.FindRoom("room.turbine_hall").Interior;
        var routePoints = RouteGraph.RoutePoints.Where(p => p.RoomId == "room.turbine_hall").ToList();
        Assert.NotEmpty(routePoints);
        foreach (string id in TurbineHallModel.EquipmentIds)
        {
            var f = TurbineHallModel.Footprint(id);
            Assert.True(f.MinX >= hall.MinX + 0.5f && f.MaxX <= hall.MaxX - 0.5f, id + " too close to a side wall");
            Assert.True(f.MinY >= hall.MinY + 0.5f && f.MaxY <= hall.MaxY - 0.5f, id + " too close to the north or south wall");
            Assert.True(f.MinH >= 0f && f.MaxH <= hall.MaxH - 1.0f, id + " height outside the hall");
            Assert.False(f.MaxY > TurbineHallModel.LaneMinY && f.MinY < TurbineHallModel.LaneMaxY, id + " blocks the walk lane");
            foreach (var p in routePoints)
                Assert.False(p.X > f.MinX - 0.5f && p.X < f.MaxX + 0.5f && p.Y > f.MinY - 0.5f && p.Y < f.MaxY + 0.5f, id + " covers " + p.Id);
        }
        var entrance = routePoints.First(p => p.Id == "route.turbine_entrance");
        var floor = routePoints.First(p => p.Id == "route.turbine_floor");
        Assert.InRange(entrance.Y, TurbineHallModel.LaneMinY, TurbineHallModel.LaneMaxY);
        Assert.InRange(floor.Y, TurbineHallModel.LaneMinY, TurbineHallModel.LaneMaxY);
    }

    [Fact]
    public void FeedPumpARoutePointIsInTheWalkLaneFacingThePumpAndOutsideEveryFootprint()
    {
        var p = RouteGraph.RoutePoints.First(r => r.Id == "route.feed_pump_a");
        Assert.Equal("room.turbine_hall", p.RoomId);
        Assert.InRange(p.Y, TurbineHallModel.LaneMinY, TurbineHallModel.LaneMaxY);
        // Heading runs from +y toward +x. The point must face pump A (x 52.3, y -4.6 centre) to within 5 degrees.
        double toPump = Math.Atan2(52.3 - p.X, -4.6 - p.Y) * 180.0 / Math.PI;
        if (toPump < 0) toPump += 360.0;
        Assert.InRange(Math.Abs(toPump - p.HeadingDeg), 0.0, 5.0);
        Assert.InRange(Math.Abs(p.X - 52.3f), 0f, 2.0f);   // within two metres of level with pump A
        foreach (string id in TurbineHallModel.EquipmentIds)
        {
            var f = TurbineHallModel.Footprint(id);
            Assert.False(p.X > f.MinX - 0.5f && p.X < f.MaxX + 0.5f && p.Y > f.MinY - 0.5f && p.Y < f.MaxY + 0.5f, id + " covers route.feed_pump_a");
        }
    }

    [Fact]
    public void FootprintsDoNotOverlapEachOther()
    {
        var ids = TurbineHallModel.EquipmentIds;
        for (int i = 0; i < ids.Length; i++)
            for (int j = i + 1; j < ids.Length; j++)
            {
                var a = TurbineHallModel.Footprint(ids[i]);
                var b = TurbineHallModel.Footprint(ids[j]);
                bool overlap = a.MinX < b.MaxX && b.MinX < a.MaxX && a.MinY < b.MaxY && b.MinY < a.MaxY;
                Assert.False(overlap, ids[i] + " overlaps " + ids[j]);
            }
        Assert.Throws<ArgumentException>(() => TurbineHallModel.Footprint("equip.nonexistent"));
    }

    [Fact]
    public void BlenderScriptFootprintsMatchTheModel()
    {
        string script = File.ReadAllText(TestRepo.Find("Blender", "scripts", "make_turbine_hall.py"));
        string[] consts = { "FOOT_TURBINE", "FOOT_GENERATOR", "FOOT_CONDENSER", "FOOT_FEED_PUMPS" };
        for (int i = 0; i < consts.Length; i++)
        {
            const string num = @"(-?[0-9.]+)";
            const string sep = @"[ \t]*,[ \t]*";
            var m = Regex.Match(script, @"^" + consts[i] + @"[ \t]*=[ \t]*\([ \t]*" + string.Join(sep, Enumerable.Repeat(num, 6)) + @"[ \t]*\)[ \t]*$", RegexOptions.Multiline);
            Assert.True(m.Success, consts[i] + " not found in make_turbine_hall.py");
            double[] v = Enumerable.Range(1, 6).Select(k => double.Parse(m.Groups[k].Value, CultureInfo.InvariantCulture)).ToArray();
            var f = TurbineHallModel.Footprint(TurbineHallModel.EquipmentIds[i]);
            Assert.Equal(new double[] { f.MinX, f.MinY, f.MinH, f.MaxX, f.MaxY, f.MaxH }, v.Select(x => x).ToArray(), new DoubleClose());
        }
    }

    private sealed class DoubleClose : System.Collections.Generic.IEqualityComparer<double>
    {
        public bool Equals(double a, double b) { return Math.Abs(a - b) < 1e-6; }
        public int GetHashCode(double d) { return 0; }
    }

    [Fact]
    public void ManifestListsEveryPivotAndBindsOnlyTheRotorToTurbineSpeed()
    {
        var rows = File.ReadAllLines(TestRepo.Find("assets", "manifest.csv")).Skip(1).Select(l => l.Split(',')).ToList();
        string BindOf(string id) { var r = rows.FirstOrDefault(x => x[0] == id); Assert.True(r != null, id + " missing from assets/manifest.csv"); return r[3]; }
        Assert.Equal("plant.turb.speed", BindOf(TurbineHallModel.RotorPivot));
        Assert.Equal("", BindOf(TurbineHallModel.RotorAxisMarker));
        foreach (string id in TurbineHallModel.EquipmentIds)
        {
            Assert.Equal("", BindOf(TurbineHallModel.EquipmentPivot(id)));
            Assert.Equal("", BindOf(TurbineHallModel.PlatePivot(id)));
            Assert.Equal("", BindOf(TurbineHallModel.PlateTextMarker(id)));
        }
        Assert.Equal(1, rows.Count(r => r[3] == "plant.turb.speed" && r[12] == "TurbineHall"));
    }

    [Fact]
    public void PlateStatusIsTheWallComponentStatusAndTripIsAnAlarm()
    {
        var c = ParityScenarios.Generate(ParityScenarios.TurbineTripBypass);
        foreach (var s in c.Frames)
        {
            Assert.Equal(PlantWallMapModel.Component("Turbine", s), TurbineHallModel.PlateStatus(TurbineHallModel.Turbine, s));
            Assert.Equal(PlantWallMapModel.Component("FeedPump", s), TurbineHallModel.PlateStatus(TurbineHallModel.FeedPumpGroup, s));
            if (s.TurbineTripped) Assert.Equal(PlantWallMapModel.Status.Alarm, TurbineHallModel.PlateStatus(TurbineHallModel.Turbine, s));
        }
        Assert.Equal(PlantWallMapModel.Status.Unavailable, TurbineHallModel.PlateStatus("equip.nonexistent", c.Frames[0]));
    }

    [Fact]
    public void OneUnavailableReadingShowsNotMeasuredNeverZero()
    {
        var turbine = TurbineHallModel.Plate(TurbineHallModel.Turbine, Snap(s => s.TurbineRpm = double.NaN));
        Assert.Contains("SPEED N/M", turbine);
        Assert.DoesNotContain("SPEED 0", turbine);
        var inf = TurbineHallModel.Plate(TurbineHallModel.Generator, Snap(s => s.GeneratorKw = double.PositiveInfinity));
        Assert.Contains("OUTPUT N/M", inf);
        var cond = TurbineHallModel.Plate(TurbineHallModel.Condenser, Snap(s => s.CondenserPressureBar = double.NaN));
        Assert.Contains("PRESS N/M", cond);
        var feed = TurbineHallModel.Plate(TurbineHallModel.FeedPumpGroup, Snap(s => s.FeedwaterDeliveredFrac = double.NaN));
        Assert.Contains("DELIVERED N/M", feed);
    }
}
