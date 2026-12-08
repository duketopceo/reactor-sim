using System;
using System.Collections.Generic;
using ReactorSim;
using ReactorSim.Instruments;

// Pure offline mix of the plant soundscape (no UnityEngine; linked into ReactorSim.Core.Tests). It sums the cached clips
// (PlantSynth) at the level and pitch the voice table gives for a plant state, faded by the same logarithmic rolloff
// from a listener position, and fires the one-shots from the same trigger rules the game uses (ChimeRule, ScramEdgeRule,
// HornRule). The editor demo writes its output to WAV so the owner can listen without running the game.
public static class OfflineSoundscape
{
    public sealed class OneShot
    {
        public float Time;
        public string ClipKey;
        public bool Spatial;
        public AudioAnchor Anchor;
        public float Level;
    }

    public sealed class Scenario
    {
        public string Name;
        public float Seconds;
        public Func<float, PlantSnapshot> State;
        public List<OneShot> Shots = new List<OneShot>();
        /// <summary>Time ranges (start, end) during which the klaxon sounds.</summary>
        public List<float[]> KlaxonSpans = new List<float[]>();
    }

    /// <summary>Steady full power: turbine on line, primary pumps and two feed pumps running.</summary>
    public static PlantSnapshot AtPower()
    {
        return new PlantSnapshot
        {
            Power = 1.0, PrimaryFlowFrac = 1.0, TurbineRpm = 3000, TurbineSteamKW = Physics.RatedThermalKW * 0.95,
            FeedwaterDeliveredFrac = 0.9, VacuumPumpFrac = 1.0, CoolingWaterFrac = 1.0, GeneratorSynced = true, GridOutputFrac = 0.9,
            PumpState = new double[] { (double)(int)FeedPumpState.Running, (double)(int)FeedPumpState.Standby, (double)(int)FeedPumpState.Running }
        };
    }

    public static Scenario SteadyPower(float seconds)
    {
        return new Scenario { Name = "plant-at-power", Seconds = seconds, State = t => AtPower() };
    }

    /// <summary>
    /// Full power, then a SCRAM at scramAt: rods drop, power and turbine speed coast down, steam goes to the dump and the PORV
    /// lifts briefly, the klaxon sounds until the operator acknowledges at ackAt. One-shots come from the real trigger rules.
    /// </summary>
    public static Scenario ScramAfterPower(float seconds, float scramAt, float ackAt, AudioAnchor rodDrive)
    {
        Func<float, PlantSnapshot> state = t =>
        {
            PlantSnapshot s = AtPower();
            if (t < scramAt) return s;
            float u = t - scramAt;
            s.Scrammed = true;
            s.Power = 0.06 + 0.94 * Math.Exp(-u / 1.5);
            s.PrimaryFlowFrac = 0.55 + 0.45 * Math.Exp(-u / 6.0);
            s.TurbineTripped = true;
            s.TurbineRpm = 3000.0 * Math.Exp(-u / 9.0);
            s.TurbineSteamKW = 0.0;
            s.DumpSteamKW = Physics.RatedThermalKW * 0.3 * Math.Exp(-u / 6.0);
            s.ReliefOpen = u > 0.3f && u < 3.5f;
            s.GeneratorSynced = false;
            s.GridOutputFrac = 0.0;
            s.FeedwaterDeliveredFrac = 0.3 + 0.6 * Math.Exp(-u / 4.0);
            s.AlarmAckSeq = t >= ackAt ? 1 : 0;
            return s;
        };
        var sc = new Scenario { Name = "plant-scram", Seconds = seconds, State = state };
        var horn = new HornRule();
        var edge = new ScramEdgeRule();
        var chime = new ChimeRule();
        var annunciator = new AlarmTracker();
        var lamps = new[] { "scram" };
        PlantSnapshot current = null;
        Func<string, bool> lampRaised = n => current != null && current.Scrammed;
        bool klaxon = false;
        float spanStart = 0f;
        const float step = 0.02f;
        for (float t = 0f; t < seconds; t += step)
        {
            current = state(t);
            bool sounding = horn.Update(current);
            if (sounding && !klaxon) spanStart = t;
            if (!sounding && klaxon) sc.KlaxonSpans.Add(new[] { spanStart, t });
            klaxon = sounding;
            annunciator.Update(lamps, lampRaised, current.AlarmAckSeq);
            if (chime.Update(annunciator.Seeded, annunciator.RaisedCount))
                sc.Shots.Add(new OneShot { Time = t, ClipKey = PlantSynth.Keys.Chime, Spatial = false, Level = PlantAudioModel.ChimeLevel });
            if (edge.Update(current.Scrammed))
                sc.Shots.Add(new OneShot { Time = t, ClipKey = PlantSynth.Keys.RodDrop, Spatial = true, Anchor = rodDrive, Level = PlantAudioModel.RodDropLevel });
        }
        if (klaxon) sc.KlaxonSpans.Add(new[] { spanStart, seconds });
        return sc;
    }

    /// <summary>
    /// Mixes the scenario heard from `listener` into mono samples at PlantSynth.Rate. place gives each voice's scene position
    /// (the game's anchors, with hall-space ones moved to the scene). Output is soft-limited and always finite.
    /// </summary>
    public static float[] Render(Scenario sc, AudioAnchor listener, Func<PlantVoiceDef, AudioAnchor> place)
    {
        int rate = PlantSynth.Rate;
        int total = (int)(sc.Seconds * rate);
        var mix = new float[total];
        const int block = 441;

        var voices = PlantAudioModel.Voices;
        int n = voices.Count;
        var clips = new float[n][];
        var gain = new float[n];
        var vol = new float[n];
        var pos = new double[n];
        for (int v = 0; v < n; v++)
        {
            clips[v] = PlantSynth.Get(voices[v].ClipKey);
            gain[v] = PlantAudioModel.Rolloff(listener.DistanceTo(place(voices[v])));
        }
        float[] klaxon = PlantSynth.Get(PlantSynth.Keys.Klaxon);
        double klaxonPos = 0;
        float klaxonVol = 0f;

        for (int start = 0; start < total; start += block)
        {
            float t = start / (float)rate;
            int len = Math.Min(block, total - start);
            PlantSnapshot s = sc.State(t);
            float dt = len / (float)rate;
            for (int v = 0; v < n; v++)
            {
                float target = voices[v].Level(s);
                float stepV = PlantAudioModel.VoiceFadePerSecond * dt;
                vol[v] = vol[v] < target ? Math.Min(target, vol[v] + stepV) : Math.Max(target, vol[v] - stepV);
                float pitch = voices[v].Pitch(s);
                float g = vol[v] * gain[v];
                float[] c = clips[v];
                if (g <= 0f)
                {
                    pos[v] = (pos[v] + pitch * len) % c.Length;
                    continue;
                }
                for (int i = 0; i < len; i++)
                {
                    int i0 = (int)pos[v];
                    int i1 = i0 + 1 == c.Length ? 0 : i0 + 1;
                    float frac = (float)(pos[v] - i0);
                    mix[start + i] += (c[i0] + (c[i1] - c[i0]) * frac) * g;
                    pos[v] += pitch;
                    if (pos[v] >= c.Length) pos[v] -= c.Length;
                }
            }
            bool klaxonOn = false;
            for (int k = 0; k < sc.KlaxonSpans.Count; k++)
                if (t >= sc.KlaxonSpans[k][0] && t < sc.KlaxonSpans[k][1]) klaxonOn = true;
            float klaxonTarget = klaxonOn ? PlantAudioModel.KlaxonLevel : 0f;
            for (int i = 0; i < len; i++)
            {
                klaxonVol += (klaxonTarget - klaxonVol) * 0.002f;
                int idx = (int)klaxonPos;
                mix[start + i] += klaxon[idx] * klaxonVol;
                klaxonPos += 1;
                if (klaxonPos >= klaxon.Length) klaxonPos -= klaxon.Length;
            }
        }

        foreach (OneShot shot in sc.Shots)
        {
            float[] c = PlantSynth.Get(shot.ClipKey);
            float g = shot.Level * (shot.Spatial ? PlantAudioModel.Rolloff(listener.DistanceTo(shot.Anchor)) : 1f);
            int s0 = (int)(shot.Time * rate);
            for (int i = 0; i < c.Length && s0 + i < total; i++) mix[s0 + i] += c[i] * g;
        }

        for (int i = 0; i < total; i++)
        {
            float x = mix[i] * 0.7f;
            if (float.IsNaN(x) || float.IsInfinity(x)) x = 0f;
            mix[i] = (float)Math.Tanh(x);
        }
        return mix;
    }

    /// <summary>Root-mean-square level of a sample range (a quick loudness number for a window of the render).</summary>
    public static double Rms(float[] data, int from, int count)
    {
        if (data == null || count <= 0 || from < 0 || from + count > data.Length) return 0.0;
        double sum = 0;
        for (int i = from; i < from + count; i++) sum += data[i] * (double)data[i];
        return Math.Sqrt(sum / count);
    }
}
