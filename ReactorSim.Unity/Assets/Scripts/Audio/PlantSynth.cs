using System;
using System.Collections.Generic;

// Pure sample synthesis for every plant sound (no UnityEngine; linked into ReactorSim.Core.Tests). All audio is original
// and generated here from oscillators and filtered noise: no audio files ship for it. Get(key) builds a mono 22.05 kHz
// clip once and caches it (BuildCount proves it), so a sound that plays often, such as a rod clunk, never allocates a
// new clip per play. The Unity side wraps each array in one AudioClip (ClipBank); the offline demo render reads the same arrays.
// Loops are periodic (frequencies are whole multiples of 1 / length) or crossfaded, so they repeat without a click.
public static class PlantSynth
{
    public const int Rate = 22050;

    public static class Keys
    {
        public const string RcpHum = "rcp_hum", SteamHiss = "steam_hiss", Turbine = "turbine", FeedPump = "feed_pump",
            Klaxon = "klaxon", RodClunk = "rod_clunk", RodDrop = "rod_drop", Chime = "chime", Hvac = "hvac",
            HallWater = "hall_water", Core = "core", Pool = "pool", Relief = "relief", ReliefSecondary = "relief_secondary",
            Bypass = "bypass", Cooling = "cooling", Generator = "generator", DetectorTick = "detector_tick";
    }

    private static readonly string[] SoundKeys =
    {
        Keys.RcpHum, Keys.SteamHiss, Keys.Turbine, Keys.FeedPump, Keys.Klaxon, Keys.RodClunk, Keys.RodDrop, Keys.Chime,
        Keys.Hvac, Keys.HallWater, Keys.Core, Keys.Pool, Keys.Relief, Keys.ReliefSecondary, Keys.Bypass, Keys.Cooling,
        Keys.Generator, Keys.DetectorTick
    };

    private static readonly HashSet<string> OneShots = new HashSet<string> { Keys.RodClunk, Keys.RodDrop, Keys.Chime, Keys.DetectorTick };

    private static readonly Dictionary<string, float[]> cache = new Dictionary<string, float[]>();
    private static readonly Dictionary<string, int> builds = new Dictionary<string, int>();
    private static readonly object gate = new object();

    /// <summary>Every sound key.</summary>
    public static IList<string> All { get { return Array.AsReadOnly(SoundKeys); } }

    /// <summary>True for clips meant to repeat; the rest play once.</summary>
    public static bool IsLoop(string key) { return !OneShots.Contains(key) && Array.IndexOf(SoundKeys, key) >= 0; }

    /// <summary>How many times the clip for this key has been synthesised in this process (1 once built, never more).</summary>
    public static int BuildCount(string key)
    {
        lock (gate) { int n; return builds.TryGetValue(key, out n) ? n : 0; }
    }

    /// <summary>The clip's samples, synthesised on first use and cached; the caller must not modify the array. Unknown key throws.</summary>
    public static float[] Get(string key)
    {
        lock (gate)
        {
            float[] data;
            if (cache.TryGetValue(key, out data)) return data;
            data = Build(key);
            cache[key] = data;
            builds[key] = builds.ContainsKey(key) ? builds[key] + 1 : 1;
            return data;
        }
    }

    private static float[] Build(string key)
    {
        switch (key)
        {
            case Keys.RcpHum: return Tone(2, 85, false, 177 + 85);
            case Keys.SteamHiss: return Tone(2, 0, true, 177);
            case Keys.Turbine: return TurbineLoop();
            case Keys.FeedPump: return FeedPumpLoop();
            case Keys.Klaxon: return KlaxonLoop();
            case Keys.RodClunk: return RodClunk();
            case Keys.RodDrop: return RodDrop();
            case Keys.Chime: return Chime();
            case Keys.Hvac: return HvacLoop();
            case Keys.HallWater: return HallWaterLoop();
            case Keys.Core: return Scape(60, 0.06f, 21, 0.035f);
            case Keys.Pool: return Scape(13, 0.13f, 22, 0.035f);
            case Keys.Relief: return Scape(0, 0.65f, 23, 0.35f);
            case Keys.ReliefSecondary: return Scape(0, 0.65f, 26, 0.35f);
            case Keys.Bypass: return Scape(0, 0.5f, 27, 0.2f);
            case Keys.Cooling: return Scape(42, 0.09f, 24, 0.035f);
            case Keys.Generator: return Scape(60, 0.02f, 25, 0.035f);
            case Keys.DetectorTick: return DetectorTick();
            default: throw new ArgumentException("unknown sound: " + key, "key");
        }
    }

    // ---- shared helpers ----

    private static float Sin(double x) { return (float)Math.Sin(x); }

    private static float Clamp1(float v) { return v < -1f ? -1f : (v > 1f ? 1f : v); }

    // One-pole low-passed white noise, count samples, repeating without a seam: a crossfaded tail is blended onto the head.
    private static float[] SeamlessNoise(int count, int seed, float coef)
    {
        int fade = Math.Min(count / 4, Rate / 4);
        var raw = new float[count + fade];
        var rng = new Random(seed);
        float f = 0f;
        for (int i = 0; i < raw.Length; i++)
        {
            float n = (float)(rng.NextDouble() * 2 - 1);
            f += (n - f) * coef;
            raw[i] = f;
        }
        var outp = new float[count];
        for (int i = 0; i < count; i++)
        {
            if (i < fade)
            {
                float w = i / (float)fade;
                outp[i] = raw[i] * w + raw[count + i] * (1f - w);
            }
            else outp[i] = raw[i];
        }
        // The one-pole filter shrinks noise heavily at low coefficients; bring it to a steady level.
        float peak = 1e-6f;
        for (int i = 0; i < count; i++) peak = Math.Max(peak, Math.Abs(outp[i]));
        float g = 1f / peak;
        for (int i = 0; i < count; i++) outp[i] *= g;
        return outp;
    }

    private static void Normalize(float[] d, float peak)
    {
        float m = 1e-6f;
        for (int i = 0; i < d.Length; i++) m = Math.Max(m, Math.Abs(d[i]));
        float g = peak / m;
        for (int i = 0; i < d.Length; i++) d[i] *= g;
    }

    private static void EdgeFade(float[] d, float seconds)
    {
        int n = Math.Max(1, (int)(Rate * seconds));
        for (int i = 0; i < d.Length; i++)
        {
            float f = Math.Min(1f, Math.Min(i, d.Length - 1 - i) / (float)n);
            d[i] *= f;
        }
    }

    // ---- the original plant loops (relocated from the Unity components) ----

    // The previous pump and steam loop: a sine with one harmonic, or low-passed noise; short edge fades.
    private static float[] Tone(int seconds, int frequency, bool noise, int seed)
    {
        int count = Rate * seconds;
        var data = new float[count];
        var rng = new Random(seed);
        float filtered = 0f;
        for (int i = 0; i < count; i++)
        {
            float t = i / (float)Rate;
            float sample;
            if (noise)
            {
                float n = (float)(rng.NextDouble() * 2 - 1);
                filtered += (n - filtered) * 0.35f;
                sample = filtered * 0.55f;
            }
            else sample = Sin(2.0 * Math.PI * frequency * t) * 0.4f + Sin(4.0 * Math.PI * frequency * t) * 0.1f;
            float fade = Math.Min(1f, Math.Min(i, count - 1 - i) / (Rate * 0.008f));
            data[i] = sample * fade;
        }
        return data;
    }

    // The soundscape layers: a hum plus filtered noise, three seconds.
    private static float[] Scape(int frequency, float noiseAmount, int seed, float coef)
    {
        const int seconds = 3;
        int count = Rate * seconds;
        var data = new float[count];
        var rng = new Random(seed);
        float filtered = 0f;
        for (int i = 0; i < count; i++)
        {
            float t = i / (float)Rate;
            float n = (float)(rng.NextDouble() * 2 - 1);
            filtered += (n - filtered) * coef;
            float hum = frequency == 0 ? 0f : Sin(2.0 * Math.PI * frequency * t) * 0.42f + Sin(2.0 * Math.PI * frequency * 2 * t) * 0.12f;
            float fade = Math.Min(1f, Math.Min(i, count - 1 - i) / (Rate * 0.025f));
            data[i] = Clamp1((hum + filtered * noiseAmount) * fade);
        }
        return data;
    }

    private static float[] DetectorTick()
    {
        var data = new float[(int)(Rate * 0.025f)];
        for (int i = 0; i < data.Length; i++)
        {
            float t = i / (float)Rate;
            data[i] = Sin(2.0 * Math.PI * 2200.0 * t) * (float)Math.Exp(-220.0 * t) * 0.45f;
        }
        return data;
    }

    // ---- U11: new and upgraded sounds ----

    // Turbine: a 110 Hz harmonic stack with a bright blade-pass whine (1760 and 2640 Hz). The source pitch follows rpm, so the
    // whine climbs from about 0.9 kHz to 2.5 kHz as the rotor spins up. Two seconds, every frequency a multiple of 0.5 Hz.
    private static float[] TurbineLoop()
    {
        int count = Rate * 2;
        var noise = SeamlessNoise(count, 4101, 0.12f);
        var d = new float[count];
        for (int i = 0; i < count; i++)
        {
            double t = i / (double)Rate;
            double tw = 2.0 * Math.PI * t;
            float v = 0.36f * Sin(tw * 110) + 0.16f * Sin(tw * 220 + 0.5) + 0.08f * Sin(tw * 330 + 1.1) + 0.05f * Sin(tw * 440 + 2.0);
            float whine = 0.07f * Sin(tw * 1760) * (1f + 0.3f * Sin(tw * 3)) + 0.04f * Sin(tw * 2640 + 0.7);
            d[i] = v + whine + noise[i] * 0.05f;
        }
        Normalize(d, 0.9f);
        return d;
    }

    // Feed pump: motor hum with its harmonics, an impeller vane-pass tone that wobbles, and a little turbulence.
    private static float[] FeedPumpLoop()
    {
        int count = Rate * 2;
        var noise = SeamlessNoise(count, 4102, 0.25f);
        var d = new float[count];
        for (int i = 0; i < count; i++)
        {
            double t = i / (double)Rate;
            double tw = 2.0 * Math.PI * t;
            float v = 0.30f * Sin(tw * 90) + 0.14f * Sin(tw * 180 + 0.3) + 0.06f * Sin(tw * 270 + 0.9);
            float vane = 0.07f * Sin(tw * 540) * (1f + 0.35f * Sin(tw * 2));
            d[i] = v + vane + noise[i] * 0.07f;
        }
        Normalize(d, 0.85f);
        return d;
    }

    // SCRAM klaxon: a two-tone whoop (about 520 and 700 Hz, each tone gliding up a little) with a hard, buzzy harmonic stack and a
    // soft clip. Two seconds, four half-second tones, short fades at the tone edges so it loops cleanly.
    private static float[] KlaxonLoop()
    {
        int count = Rate * 2;
        var d = new float[count];
        double phase = 0;
        for (int i = 0; i < count; i++)
        {
            double t = i / (double)Rate;
            double seg = t % 1.0;
            double within = seg % 0.5;
            double basef = seg < 0.5 ? 520.0 : 700.0;
            double f = basef * (1.0 + 0.05 * (within / 0.5));
            phase += f / Rate;
            double p = 2.0 * Math.PI * phase;
            float v = Sin(p) * 0.55f + Sin(2 * p) * 0.22f + Sin(3 * p) * 0.14f + Sin(5 * p) * 0.05f;
            v = (float)Math.Tanh(1.6 * v);
            float fade = Math.Min(1f, (float)(Math.Min(within, 0.5 - within) / 0.012));
            d[i] = v * fade * 0.8f;
        }
        return d;
    }

    // One control-rod bank step: a short low thump with a metallic tick on the front. About 0.14 s.
    private static float[] RodClunk()
    {
        int count = (int)(Rate * 0.14f);
        var d = new float[count];
        var rng = new Random(4103);
        double phase = 0;
        for (int i = 0; i < count; i++)
        {
            double t = i / (double)Rate;
            double f = 90.0 + 60.0 * Math.Exp(-30.0 * t);
            phase += f / Rate;
            float thump = Sin(2.0 * Math.PI * phase) * (float)Math.Exp(-26.0 * t);
            float tick = (float)(rng.NextDouble() * 2 - 1) * (float)Math.Exp(-420.0 * t) * 0.4f;
            float ring = Sin(2.0 * Math.PI * 420.0 * t) * (float)Math.Exp(-60.0 * t) * 0.18f;
            d[i] = thump * 0.85f + tick + ring;
        }
        Normalize(d, 0.9f);
        EdgeFade(d, 0.004f);
        return d;
    }

    // Rods dropping on a SCRAM: spacer rattles that quicken as the rods fall (gravity), then a heavy thud and a metallic ring.
    private static float[] RodDrop()
    {
        int count = (int)(Rate * 1.3f);
        var d = new float[count];
        var rng = new Random(4104);
        const int rattles = 14;
        const double fall = 0.7;
        for (int k = 1; k <= rattles; k++)
        {
            double t0 = fall * Math.Sqrt(k / (double)rattles);
            float amp = 0.25f + 0.5f * (k / (float)rattles);
            int start = (int)(t0 * Rate);
            for (int j = 0; j < (int)(Rate * 0.03) && start + j < count; j++)
            {
                double t = j / (double)Rate;
                float n = (float)(rng.NextDouble() * 2 - 1);
                d[start + j] += amp * (Sin(2.0 * Math.PI * (850.0 + 40.0 * k) * t) * 0.6f + n * 0.4f) * (float)Math.Exp(-170.0 * t);
            }
        }
        int thud = (int)(0.74 * Rate);
        for (int i = thud; i < count; i++)
        {
            double t = (i - thud) / (double)Rate;
            float body = Sin(2.0 * Math.PI * 52.0 * t) * (float)Math.Exp(-8.0 * t) + 0.5f * Sin(2.0 * Math.PI * 110.0 * t) * (float)Math.Exp(-16.0 * t);
            float crack = (float)(rng.NextDouble() * 2 - 1) * (float)Math.Exp(-90.0 * t) * 0.4f;
            float ring = Sin(2.0 * Math.PI * 340.0 * t) * (float)Math.Exp(-6.0 * t) * 0.14f;
            d[i] += body * 1.1f + crack + ring;
        }
        Normalize(d, 0.95f);
        EdgeFade(d, 0.004f);
        return d;
    }

    // Annunciator chime: a bell-like two-note ding-dong (partials at 1, 2.76 and 5.4 times each note), about 1.2 s.
    private static float[] Chime()
    {
        int count = (int)(Rate * 1.2f);
        var d = new float[count];
        double[] notes = { 1046.5, 783.99 };
        double[] starts = { 0.0, 0.22 };
        double[] ratios = { 1.0, 2.76, 5.4 };
        float[] amps = { 1f, 0.35f, 0.12f };
        for (int n = 0; n < notes.Length; n++)
        {
            int s0 = (int)(starts[n] * Rate);
            for (int i = s0; i < count; i++)
            {
                double t = (i - s0) / (double)Rate;
                float env = (float)Math.Exp(-4.2 * t) * Math.Min(1f, (float)(t / 0.003));
                float v = 0f;
                for (int p = 0; p < ratios.Length; p++) v += amps[p] * Sin(2.0 * Math.PI * notes[n] * ratios[p] * t) * (float)Math.Exp(-2.0 * p * t);
                d[i] += v * env * 0.5f;
            }
        }
        Normalize(d, 0.8f);
        EdgeFade(d, 0.004f);
        return d;
    }

    // Control-room HVAC: a low rumble, a faint vent hiss and a 100/200 Hz fan hum that breathes slowly. Six seconds, seamless.
    private static float[] HvacLoop()
    {
        int count = Rate * 6;
        var rumble = SeamlessNoise(count, 4105, 0.03f);
        var hiss = SeamlessNoise(count, 4106, 0.45f);
        var d = new float[count];
        for (int i = 0; i < count; i++)
        {
            double t = i / (double)Rate;
            double tw = 2.0 * Math.PI * t;
            float breath = 0.85f + 0.15f * Sin(tw * 0.5);
            float hum = 0.10f * Sin(tw * 100) + 0.04f * Sin(tw * 200 + 0.8);
            d[i] = (rumble[i] * 0.45f + hiss[i] * 0.08f + hum) * breath;
        }
        Normalize(d, 0.8f);
        return d;
    }

    // Hall water: slow lapping noise (two beating swells) with sparse drips, every drip fully inside the loop. Eight seconds.
    private static float[] HallWaterLoop()
    {
        int count = Rate * 8;
        var lap = SeamlessNoise(count, 4107, 0.10f);
        var d = new float[count];
        for (int i = 0; i < count; i++)
        {
            double t = i / (double)Rate;
            double tw = 2.0 * Math.PI * t;
            float swell = 0.55f + 0.25f * Sin(tw * 0.5) + 0.2f * Sin(tw * 0.375 + 1.0);
            d[i] = lap[i] * 0.5f * swell;
        }
        double[] drops = { 0.6, 1.9, 2.7, 3.8, 4.4, 5.6, 6.5, 7.3 };
        for (int k = 0; k < drops.Length; k++)
        {
            int s0 = (int)(drops[k] * Rate);
            float f0 = 650f + 110f * k;
            for (int j = 0; j < (int)(Rate * 0.08) && s0 + j < count; j++)
            {
                double t = j / (double)Rate;
                double f = f0 * (1.0 + 1.6 * t * 10.0);
                d[s0 + j] += 0.22f * Sin(2.0 * Math.PI * f * t) * (float)Math.Exp(-48.0 * t);
            }
        }
        Normalize(d, 0.85f);
        return d;
    }
}
