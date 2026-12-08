using System;
using System.Collections.Generic;
using ReactorSim;

// Pure spatial plant audio (no UnityEngine; linked into ReactorSim.Core.Tests): how loud each sound is for a plant state,
// where each source stands, and how distance fades it. One voice table feeds the game (ProceduralPlantAudio and
// ReactorSoundscape create a 3D source per row), the audio check and the offline demo render, so they cannot disagree.
// Anchors come from existing layout data: the turbine hall footprints (TurbineHallModel), the control-room rectangle
// (RouteGraph), and the reactor hall dimensions and relief spargers (HallDimensions, ReliefAnchors).

public struct AudioAnchor
{
    public float X, Y, Z;
    public AudioAnchor(float x, float y, float z) { X = x; Y = y; Z = z; }
    public double DistanceTo(AudioAnchor o)
    {
        double dx = X - o.X, dy = Y - o.Y, dz = Z - o.Z;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }
}

/// <summary>World: scene coordinates (the east wing and control room sit at the origin). Hall: local to the ReactorHall root.</summary>
public enum AnchorSpace { World, Hall }

/// <summary>Which component drives the voice: ProceduralPlantAudio (machinery) or ReactorSoundscape (hall layers).</summary>
public enum VoiceOwner { Machinery, Soundscape }

public sealed class PlantVoiceDef
{
    public string Name;
    public string ClipKey;
    public AudioGroup Group;
    public AnchorSpace Space;
    public AudioAnchor Anchor;
    public VoiceOwner Owner;
    /// <summary>True when the source stands in the control room itself, so "louder nearer" is not asked of it there.</summary>
    public bool InControlRoom;
    /// <summary>Source volume 0-1 for a plant state (null reads as nothing running).</summary>
    public Func<PlantSnapshot, float> Level;
    /// <summary>Playback pitch for a plant state.</summary>
    public Func<PlantSnapshot, float> Pitch;
}

public static class PlantAudioModel
{
    /// <summary>Log rolloff: full volume inside 2 m, fading to the 40 m floor.</summary>
    public const float RolloffMinM = 2f, RolloffMaxM = 40f;

    /// <summary>
    /// Reactor-hall layers sit far from the operator, so their source levels are raised to keep them audible at the
    /// window after the logarithmic fade (the levels below are the quiet design values times this).
    /// </summary>
    public const float HallMakeup = 2.5f;

    /// <summary>How fast a source volume follows its target level, per second (about 0.8 s from silence to full).</summary>
    public const float VoiceFadePerSecond = 1.2f;

    public const float KlaxonLevel = 0.8f, ChimeLevel = 0.7f, RodDropLevel = 1f, RodClunkLevel = 1f, HvacLevel = 0.12f, HallWaterLevel = 0.5f;

    /// <summary>
    /// Gain at a distance for a logarithmic rolloff (the Unity curve): 1 inside the minimum distance, minimum / distance
    /// beyond it, and no further fall past the maximum distance. A bad distance reads as inside the minimum.
    /// </summary>
    public static float Rolloff(double distance)
    {
        if (double.IsNaN(distance) || distance <= RolloffMinM) return 1f;
        double d = Math.Min(distance, RolloffMaxM);
        return (float)(RolloffMinM / d);
    }

    /// <summary>What a listener hears from one source: its volume times the distance gain.</summary>
    public static float Heard(float level, double distance) { return level * Rolloff(distance); }

    private static float Unit(double v)
    {
        if (double.IsNaN(v) || double.IsInfinity(v) || v <= 0) return 0f;
        return (float)Math.Min(1.0, v);
    }

    private static float Clamp01(float v) { return v < 0f ? 0f : (v > 1f ? 1f : v); }

    // ---- level models: silent when stopped, rising with speed or flow ----

    public static float RpmFrac(PlantSnapshot s) { return s == null ? 0f : Unit(s.TurbineRpm / 3000.0); }

    public static float TurbineLevel(PlantSnapshot s) { return Clamp01(0.6f * RpmFrac(s)); }
    public static float TurbinePitch(PlantSnapshot s) { return 0.5f + 0.9f * RpmFrac(s); }

    public static float PrimaryPumpLevel(PlantSnapshot s)
    {
        return s == null ? 0f : Clamp01(0.4f * Unit(s.PrimaryFlowFrac) * HallMakeup);
    }
    public static float PrimaryPumpPitch(PlantSnapshot s) { return 0.6f + 0.8f * (s == null ? 0f : Unit(s.PrimaryFlowFrac)); }

    public static float TurbineSteamLevel(PlantSnapshot s) { return Clamp01(0.7f * ReactorSoundMix.From(s).TurbineSteam); }
    public static float TurbineSteamPitch(PlantSnapshot s) { return 0.7f + 0.6f * ReactorSoundMix.From(s).TurbineSteam; }

    /// <summary>True when the snapshot has this feed pump running (with or without a bearing fault).</summary>
    public static bool FeedPumpRunning(PlantSnapshot s, int index)
    {
        if (s == null || s.PumpState == null || index < 0 || index >= s.PumpState.Length) return false;
        double v = s.PumpState[index];
        if (double.IsNaN(v) || double.IsInfinity(v)) return false;
        return FeedPumps.IsRunningState((FeedPumpState)(int)v);
    }

    public static float FeedPumpLevel(PlantSnapshot s, int index)
    {
        if (!FeedPumpRunning(s, index)) return 0f;
        return Clamp01(0.3f + 0.3f * Unit(s.FeedwaterDeliveredFrac));
    }
    public static float FeedPumpPitch(PlantSnapshot s, int index)
    {
        float trim = index == 0 ? 0.94f : (index == 1 ? 1.0f : 1.06f);
        return trim * (0.9f + 0.2f * (s == null ? 0f : Unit(s.FeedwaterDeliveredFrac)));
    }

    // ---- anchors ----

    /// <summary>Route frame (x, y plan, h height) to scene coordinates: (-x, h, -y), as the wing and room builders place things.</summary>
    public static AudioAnchor FromRoute(float x, float y, float h) { return new AudioAnchor(-x, h, -y); }

    private static AudioAnchor Centre(string equipmentId, float h)
    {
        RouteGraph.Box b = TurbineHallModel.Footprint(equipmentId);
        return FromRoute(0.5f * (b.MinX + b.MaxX), 0.5f * (b.MinY + b.MaxY), h);
    }

    public static AudioAnchor TurbineAnchor { get { return Centre(TurbineHallModel.Turbine, 2.4f); } }

    /// <summary>The steam admission end of the turbine casing (the end nearest the corridor), above the rotor line.</summary>
    public static AudioAnchor TurbineSteamAnchor
    {
        get
        {
            RouteGraph.Box b = TurbineHallModel.Footprint(TurbineHallModel.Turbine);
            return FromRoute(b.MinX + 0.6f, 0.5f * (b.MinY + b.MaxY), 3.4f);
        }
    }
    public static AudioAnchor GeneratorAnchor { get { return Centre(TurbineHallModel.Generator, 2.2f); } }
    public static AudioAnchor CondenserAnchor { get { return Centre(TurbineHallModel.Condenser, 1.7f); } }

    /// <summary>Feed pump A, B or C: three equal bays along the feed pump group footprint, in the equipment-ID order.</summary>
    public static AudioAnchor FeedPumpAnchor(int index)
    {
        RouteGraph.Box b = TurbineHallModel.Footprint(TurbineHallModel.FeedPumpGroup);
        int i = Math.Max(0, Math.Min(FeedPumps.Count - 1, index));
        float x = b.MinX + (i + 0.5f) / FeedPumps.Count * (b.MaxX - b.MinX);
        return FromRoute(x, 0.5f * (b.MinY + b.MaxY), 0.9f);
    }

    /// <summary>The control-room ceiling centre, where the air handling sits.</summary>
    public static AudioAnchor ControlRoomVentAnchor
    {
        get
        {
            RouteGraph.Box b = RouteGraph.Rooms[0].Interior;
            return FromRoute(0.5f * (b.MinX + b.MaxX), 0.5f * (b.MinY + b.MaxY), b.MaxH - 0.3f);
        }
    }

    private static AudioAnchor HallPoint(double[] p) { return new AudioAnchor((float)p[0], (float)p[1], (float)p[2]); }

    public static AudioAnchor CoreAnchor { get { return new AudioAnchor(0f, HallDimensions.VesselBase + 5.2f, HallDimensions.ModuleZ); } }
    public static AudioAnchor PoolWaterAnchor
    {
        get
        {
            return new AudioAnchor(-HallDimensions.VesselShiftX, HallDimensions.WaterDepth + HallDimensions.GalleryEyeAboveWater,
                -HallDimensions.PoolAxisFromWall + 1f);
        }
    }
    /// <summary>The primary coolant pumps, low on the vessel beside the core.</summary>
    public static AudioAnchor PrimaryPumpsAnchor { get { return new AudioAnchor(2.5f, HallDimensions.VesselBase + 3f, HallDimensions.ModuleZ); } }
    /// <summary>The control-rod drives, on the vessel head.</summary>
    public static AudioAnchor RodDriveAnchor { get { return new AudioAnchor(0f, HallDimensions.VesselTop, HallDimensions.ModuleZ); } }
    /// <summary>The pool surface towards the rim, where water laps the wall.</summary>
    public static AudioAnchor PoolRimAnchor { get { return new AudioAnchor(HallDimensions.PoolRadius - 1.5f, HallDimensions.WaterDepth, 0f); } }

    // ---- the voice table ----

    private static readonly List<PlantVoiceDef> voices = BuildVoices();

    public static IList<PlantVoiceDef> Voices { get { return voices; } }

    private static List<PlantVoiceDef> BuildVoices()
    {
        var v = new List<PlantVoiceDef>();
        Func<PlantSnapshot, float> one = s => 1f;
        Func<float, Func<PlantSnapshot, float>> constant = c => s => c;

        v.Add(new PlantVoiceDef { Name = "PrimaryPumps", ClipKey = PlantSynth.Keys.RcpHum, Group = AudioGroup.Plant, Space = AnchorSpace.Hall,
            Anchor = PrimaryPumpsAnchor, Owner = VoiceOwner.Machinery, Level = PrimaryPumpLevel, Pitch = PrimaryPumpPitch });
        v.Add(new PlantVoiceDef { Name = "TurbineSteamInlet", ClipKey = PlantSynth.Keys.SteamHiss, Group = AudioGroup.Plant, Space = AnchorSpace.World,
            Anchor = TurbineSteamAnchor, Owner = VoiceOwner.Machinery, Level = TurbineSteamLevel, Pitch = TurbineSteamPitch });
        v.Add(new PlantVoiceDef { Name = "Turbine", ClipKey = PlantSynth.Keys.Turbine, Group = AudioGroup.Plant, Space = AnchorSpace.World,
            Anchor = TurbineAnchor, Owner = VoiceOwner.Machinery, Level = TurbineLevel, Pitch = TurbinePitch });
        for (int i = 0; i < FeedPumps.Count; i++)
        {
            int index = i;
            v.Add(new PlantVoiceDef { Name = "FeedPump" + (char)('A' + i), ClipKey = PlantSynth.Keys.FeedPump, Group = AudioGroup.Plant,
                Space = AnchorSpace.World, Anchor = FeedPumpAnchor(i), Owner = VoiceOwner.Machinery,
                Level = s => FeedPumpLevel(s, index), Pitch = s => FeedPumpPitch(s, index) });
        }
        v.Add(new PlantVoiceDef { Name = "ControlRoomHvac", ClipKey = PlantSynth.Keys.Hvac, Group = AudioGroup.Ambience, Space = AnchorSpace.World,
            Anchor = ControlRoomVentAnchor, Owner = VoiceOwner.Machinery, InControlRoom = true, Level = constant(HvacLevel), Pitch = one });

        v.Add(new PlantVoiceDef { Name = "ReactorCoreHum", ClipKey = PlantSynth.Keys.Core, Group = AudioGroup.Ambience, Space = AnchorSpace.Hall,
            Anchor = CoreAnchor, Owner = VoiceOwner.Soundscape, Level = s => Clamp01(ReactorSoundMix.From(s).Core * HallMakeup), Pitch = one });
        v.Add(new PlantVoiceDef { Name = "PoolWater", ClipKey = PlantSynth.Keys.Pool, Group = AudioGroup.Ambience, Space = AnchorSpace.Hall,
            Anchor = PoolWaterAnchor, Owner = VoiceOwner.Soundscape, Level = s => Clamp01(ReactorSoundMix.From(s).Water * HallMakeup), Pitch = one });
        v.Add(new PlantVoiceDef { Name = "HallWaterAmbience", ClipKey = PlantSynth.Keys.HallWater, Group = AudioGroup.Ambience, Space = AnchorSpace.Hall,
            Anchor = PoolRimAnchor, Owner = VoiceOwner.Soundscape, Level = constant(HallWaterLevel), Pitch = one });
        v.Add(new PlantVoiceDef { Name = "PrimaryReliefSteam", ClipKey = PlantSynth.Keys.Relief, Group = AudioGroup.Plant, Space = AnchorSpace.Hall,
            Anchor = HallPoint(ReliefAnchors.SpargerPrimary()), Owner = VoiceOwner.Soundscape,
            Level = s => Clamp01(ReactorSoundMix.From(s).PrimaryRelief * HallMakeup), Pitch = one });
        v.Add(new PlantVoiceDef { Name = "SecondaryReliefSteam", ClipKey = PlantSynth.Keys.ReliefSecondary, Group = AudioGroup.Plant, Space = AnchorSpace.Hall,
            Anchor = HallPoint(ReliefAnchors.SpargerSecondary()), Owner = VoiceOwner.Soundscape,
            Level = s => Clamp01(ReactorSoundMix.From(s).SecondaryRelief * HallMakeup), Pitch = one });
        v.Add(new PlantVoiceDef { Name = "BypassSteam", ClipKey = PlantSynth.Keys.Bypass, Group = AudioGroup.Plant, Space = AnchorSpace.Hall,
            Anchor = HallPoint(ReliefAnchors.SpargerBypass()), Owner = VoiceOwner.Soundscape,
            Level = s => Clamp01(ReactorSoundMix.From(s).DumpSteam * HallMakeup), Pitch = one });
        v.Add(new PlantVoiceDef { Name = "CoolingMachinery", ClipKey = PlantSynth.Keys.Cooling, Group = AudioGroup.Plant, Space = AnchorSpace.World,
            Anchor = CondenserAnchor, Owner = VoiceOwner.Soundscape, Level = s => Clamp01(ReactorSoundMix.From(s).Cooling * 3.5f), Pitch = one });
        v.Add(new PlantVoiceDef { Name = "GeneratorElectrical", ClipKey = PlantSynth.Keys.Generator, Group = AudioGroup.Plant, Space = AnchorSpace.World,
            Anchor = GeneratorAnchor, Owner = VoiceOwner.Soundscape, Level = s => Clamp01(ReactorSoundMix.From(s).Generator * 3.5f), Pitch = one });
        return v;
    }
}
