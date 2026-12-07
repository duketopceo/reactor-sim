using System;
using System.Collections.Generic;
using ReactorSim;
using Xunit;

public class PlantAudioModelTests
{
    private static PlantSnapshot Stopped()
    {
        return new PlantSnapshot
        {
            Power = 0, PrimaryFlowFrac = 0, TurbineRpm = 0, TurbineSteamKW = 0, FeedwaterDeliveredFrac = 0,
            PumpState = new double[] { (double)(int)FeedPumpState.Stopped, (double)(int)FeedPumpState.Standby, (double)(int)FeedPumpState.Stopped }
        };
    }

    [Fact]
    public void EveryMachineIsSilentWhenStopped()
    {
        var s = Stopped();
        Assert.Equal(0f, PlantAudioModel.TurbineLevel(s));
        Assert.Equal(0f, PlantAudioModel.PrimaryPumpLevel(s));
        Assert.Equal(0f, PlantAudioModel.TurbineSteamLevel(s));
        for (int i = 0; i < 3; i++) Assert.Equal(0f, PlantAudioModel.FeedPumpLevel(s, i));
        Assert.Equal(0f, PlantAudioModel.TurbineLevel(null));
        Assert.Equal(0f, PlantAudioModel.PrimaryPumpLevel(null));
        Assert.Equal(0f, PlantAudioModel.FeedPumpLevel(null, 0));
    }

    [Fact]
    public void TurbineAndPrimaryPumpsRiseWithSpeedAndFlow()
    {
        float prevT = -1, prevP = -1, prevPitch = -1;
        for (int i = 0; i <= 10; i++)
        {
            var s = new PlantSnapshot { TurbineRpm = 300.0 * i, PrimaryFlowFrac = i / 10.0 };
            float t = PlantAudioModel.TurbineLevel(s), p = PlantAudioModel.PrimaryPumpLevel(s), pitch = PlantAudioModel.TurbinePitch(s);
            Assert.True(t >= prevT && p >= prevP && pitch >= prevPitch);
            if (i > 0) Assert.True(t > prevT && p > prevP && pitch > prevPitch);
            Assert.InRange(t, 0f, 1f);
            Assert.InRange(p, 0f, 1f);
            prevT = t; prevP = p; prevPitch = pitch;
        }
    }

    [Fact]
    public void FeedPumpsSoundOnlyWhileRunningAndRiseWithDeliveredFlow()
    {
        var s = new PlantSnapshot
        {
            FeedwaterDeliveredFrac = 0.2,
            PumpState = new double[] { (double)(int)FeedPumpState.Running, (double)(int)FeedPumpState.Standby, (double)(int)FeedPumpState.Faulted }
        };
        Assert.True(PlantAudioModel.FeedPumpLevel(s, 0) > 0f);
        Assert.Equal(0f, PlantAudioModel.FeedPumpLevel(s, 1));       // standby: not running
        Assert.True(PlantAudioModel.FeedPumpLevel(s, 2) > 0f);       // running with a bearing fault still sounds
        float low = PlantAudioModel.FeedPumpLevel(s, 0);
        s.FeedwaterDeliveredFrac = 0.9;
        Assert.True(PlantAudioModel.FeedPumpLevel(s, 0) > low);
        s.PumpState[0] = (double)(int)FeedPumpState.Stopped;
        Assert.Equal(0f, PlantAudioModel.FeedPumpLevel(s, 0));
        s.PumpState[0] = double.NaN;
        Assert.Equal(0f, PlantAudioModel.FeedPumpLevel(s, 0));
        Assert.Equal(0f, PlantAudioModel.FeedPumpLevel(s, 7));
        Assert.Equal(0f, PlantAudioModel.FeedPumpLevel(s, -1));
    }

    [Fact]
    public void BadReadingsNeverGiveNaNOrOutOfRangeLevels()
    {
        var s = new PlantSnapshot { TurbineRpm = double.NaN, PrimaryFlowFrac = double.PositiveInfinity, TurbineSteamKW = double.NaN, FeedwaterDeliveredFrac = double.NaN };
        foreach (var v in PlantAudioModel.Voices)
        {
            float level = v.Level(s);
            float pitch = v.Pitch(s);
            Assert.False(float.IsNaN(level) || float.IsNaN(pitch));
            Assert.InRange(level, 0f, 1f);
            Assert.True(pitch > 0f);
            Assert.InRange(v.Level(null), 0f, 1f);
        }
    }

    [Fact]
    public void RolloffRisesTowardTheSourceAndStaysBounded()
    {
        Assert.Equal(1f, PlantAudioModel.Rolloff(0));
        Assert.Equal(1f, PlantAudioModel.Rolloff(PlantAudioModel.RolloffMinM));
        Assert.Equal(1f, PlantAudioModel.Rolloff(double.NaN));
        Assert.Equal(0.5f, PlantAudioModel.Rolloff(4));
        float floor = PlantAudioModel.RolloffMinM / PlantAudioModel.RolloffMaxM;
        Assert.Equal(floor, PlantAudioModel.Rolloff(PlantAudioModel.RolloffMaxM), 5);
        Assert.Equal(floor, PlantAudioModel.Rolloff(500), 5);
        float previous = 2f;
        for (double d = 0; d <= 60; d += 0.5)
        {
            float g = PlantAudioModel.Rolloff(d);
            Assert.True(g <= previous);
            previous = g;
        }
    }

    [Fact]
    public void TurbineWhineGrowsLouderAsTheListenerWalksToIt()
    {
        var atPower = OfflineSoundscape.AtPower();
        float level = PlantAudioModel.TurbineLevel(atPower);
        AudioAnchor turbine = PlantAudioModel.TurbineAnchor;
        AudioAnchor controlRoom = PlantAudioModel.ControlRoomVentAnchor;
        double far = controlRoom.DistanceTo(turbine);
        Assert.True(far > 25.0);                                      // the control room is a long way from the turbine
        float previous = PlantAudioModel.Heard(level, far);
        for (double d = far - 3; d >= 1.0; d -= 3)
        {
            float heard = PlantAudioModel.Heard(level, d);
            Assert.True(heard >= previous);
            previous = heard;
        }
        Assert.True(PlantAudioModel.Heard(level, 3) > 3 * PlantAudioModel.Heard(level, far));
    }

    [Fact]
    public void VoiceTableHasUniqueNamesKnownClipsAndFiniteAnchors()
    {
        var names = new HashSet<string>();
        foreach (var v in PlantAudioModel.Voices)
        {
            Assert.True(names.Add(v.Name), "duplicate voice " + v.Name);
            Assert.True(PlantSynth.IsLoop(v.ClipKey), v.Name + " must use a looping clip");
            Assert.False(float.IsNaN(v.Anchor.X + v.Anchor.Y + v.Anchor.Z) || float.IsInfinity(v.Anchor.X + v.Anchor.Y + v.Anchor.Z));
            Assert.NotNull(v.Level);
            Assert.NotNull(v.Pitch);
        }
        foreach (var expected in new[] { "Turbine", "FeedPumpA", "FeedPumpB", "FeedPumpC", "PrimaryPumps", "TurbineSteamInlet", "ControlRoomHvac",
            "HallWaterAmbience", "ReactorCoreHum", "PoolWater", "PrimaryReliefSteam", "SecondaryReliefSteam", "BypassSteam", "CoolingMachinery", "GeneratorElectrical" })
            Assert.Contains(expected, names);
    }

    [Fact]
    public void FeedPumpAnchorsSitInsideTheFeedPumpGroupFootprintInDistinctBays()
    {
        var box = TurbineHallModel.Footprint(TurbineHallModel.FeedPumpGroup);
        var seen = new HashSet<float>();
        for (int i = 0; i < FeedPumps.Count; i++)
        {
            AudioAnchor a = PlantAudioModel.FeedPumpAnchor(i);
            Assert.InRange(-a.X, box.MinX, box.MaxX);
            Assert.InRange(-a.Z, box.MinY, box.MaxY);
            Assert.True(seen.Add(a.X));
        }
    }

    [Fact]
    public void TurbineHallAnchorsSitInsideTheirEquipmentFootprints()
    {
        void Inside(AudioAnchor a, string id)
        {
            var b = TurbineHallModel.Footprint(id);
            Assert.InRange(-a.X, b.MinX, b.MaxX);
            Assert.InRange(-a.Z, b.MinY, b.MaxY);
            Assert.InRange(a.Y, b.MinH, b.MaxH + 0.5f);
        }
        Inside(PlantAudioModel.TurbineAnchor, TurbineHallModel.Turbine);
        Inside(PlantAudioModel.TurbineSteamAnchor, TurbineHallModel.Turbine);
        Inside(PlantAudioModel.GeneratorAnchor, TurbineHallModel.Generator);
        Inside(PlantAudioModel.CondenserAnchor, TurbineHallModel.Condenser);
    }

    [Fact]
    public void ControlRoomVentSitsUnderTheControlRoomCeiling()
    {
        var room = RouteGraph.Rooms[0].Interior;
        AudioAnchor a = PlantAudioModel.ControlRoomVentAnchor;
        Assert.InRange(-a.X, room.MinX, room.MaxX);
        Assert.InRange(-a.Z, room.MinY, room.MaxY);
        Assert.InRange(a.Y, room.MinH, room.MaxH);
    }

    [Fact]
    public void ReactorHallSourcesComeFromTheReliefSpargersAndHallDimensions()
    {
        PlantVoiceDef Find(string n) { foreach (var v in PlantAudioModel.Voices) if (v.Name == n) return v; return null; }
        Assert.Equal(AnchorSpace.Hall, Find("PrimaryReliefSteam").Space);
        Assert.Equal((float)ReliefAnchors.SpargerPrimary()[0], Find("PrimaryReliefSteam").Anchor.X);
        Assert.Equal((float)ReliefAnchors.SpargerBypass()[1], Find("BypassSteam").Anchor.Y);
        Assert.Equal(HallDimensions.ModuleZ, Find("ReactorCoreHum").Anchor.Z);
        Assert.Equal(AnchorSpace.World, Find("Turbine").Space);
    }

    [Fact]
    public void LevelsRiseWithPlantStateForTheHallLayers()
    {
        PlantVoiceDef Find(string n) { foreach (var v in PlantAudioModel.Voices) if (v.Name == n) return v; return null; }
        var idle = new PlantSnapshot { Power = 0, PrimaryFlowFrac = 0, CoolingWaterFrac = 0, VacuumPumpFrac = 0, GeneratorSynced = false };
        var full = new PlantSnapshot { Power = 1, PrimaryFlowFrac = 1, CoolingWaterFrac = 1, VacuumPumpFrac = 1, GeneratorSynced = true, GridOutputFrac = 0.9, ReliefOpen = true };
        foreach (var n in new[] { "ReactorCoreHum", "PoolWater", "CoolingMachinery" })
            Assert.True(Find(n).Level(full) > Find(n).Level(idle), n);
        Assert.Equal(0f, Find("GeneratorElectrical").Level(idle));
        Assert.True(Find("GeneratorElectrical").Level(full) > 0f);
        Assert.Equal(0f, Find("PrimaryReliefSteam").Level(idle));
        Assert.True(Find("PrimaryReliefSteam").Level(full) > 0f);
    }
}
