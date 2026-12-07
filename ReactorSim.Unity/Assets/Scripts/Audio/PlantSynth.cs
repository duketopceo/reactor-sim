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
            Klaxon = "klaxon", RodClunk = "rod_clunk", Core = "core", Pool = "pool", Relief = "relief", ReliefSecondary = "relief_secondary",
            Bypass = "bypass", Cooling = "cooling", Generator = "generator", DetectorTick = "detector_tick";
    }

    private static readonly string[] SoundKeys =
    {
        Keys.RcpHum, Keys.SteamHiss, Keys.Turbine, Keys.FeedPump, Keys.Klaxon, Keys.RodClunk, Keys.Core, Keys.Pool, Keys.Relief, Keys.ReliefSecondary, Keys.Bypass, Keys.Cooling,
        Keys.Generator, Keys.DetectorTick
    };

    private static readonly HashSet<string> OneShots = new HashSet<string> { Keys.RodClunk, Keys.DetectorTick };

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
            case Keys.Turbine: return Tone(2, 110, false, 177 + 110);
            case Keys.FeedPump: return Tone(2, 90, false, 177 + 90);
            case Keys.Klaxon: return TwoToneKlaxon();
            case Keys.RodClunk: return RodClunkTone();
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

    // ---- control sounds ----

    // Alternating 520/700 Hz tones with a touch of 2nd harmonic; short fades at tone edges avoid clicks. Two seconds, loops cleanly.
    private static float[] TwoToneKlaxon()
    {
        int count = Rate * 2;
        var d = new float[count];
        double phase = 0;
        for (int i = 0; i < count; i++)
        {
            double t = i / (double)Rate;
            double seg = t % 1.0;
            double f = seg < 0.5 ? 520.0 : 700.0;
            phase += f / Rate;
            double segT = seg % 0.5;
            float fade = Math.Min(1f, (float)(Math.Min(segT, 0.5 - segT) / 0.01));
            float v = Sin(phase * 2.0 * Math.PI) * 0.55f + Sin(phase * 4.0 * Math.PI) * 0.2f;
            d[i] = v * fade * 0.8f;
        }
        return d;
    }

    // One control-rod bank step: a 140 Hz tone with a linear fade, 0.09 s.
    private static float[] RodClunkTone()
    {
        int count = (int)(Rate * 0.09f);
        var d = new float[count];
        double phase = 0;
        for (int i = 0; i < count; i++)
        {
            phase += 140.0 / Rate;
            float env = 1f - i / (float)(count - 1);
            d[i] = Sin(phase * 2.0 * Math.PI) * 0.8f * env;
        }
        return d;
    }
}
