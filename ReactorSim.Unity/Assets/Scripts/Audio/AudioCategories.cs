using System;

// Pure audio group levels (no UnityEngine; linked into ReactorSim.Core.Tests). Five groups mirror the AudioMixer:
// Master, Plant, Alarms, Ambience and Voice. Each has a 0-1 slider (full by default) and a mute. Levels reach the
// speakers once, through the mixer's exposed volume parameters (decibels from ToDecibels); sources carry no category
// multiplier and nothing writes AudioListener.volume. Plant, Alarms, Ambience and Voice sit under Master in the mixer,
// so the Master level is not folded into the group values here. Stored values are independent PlayerPrefs keys, so an
// absent key means "default", never an error.
public enum AudioGroup
{
    Master = 0,
    Plant = 1,
    Alarms = 2,
    Ambience = 3,
    Voice = 4
}

public static class AudioGroups
{
    public static readonly AudioGroup[] All =
        { AudioGroup.Master, AudioGroup.Plant, AudioGroup.Alarms, AudioGroup.Ambience, AudioGroup.Voice };

    /// <summary>Mixer group name (also the pause-menu label).</summary>
    public static string Name(AudioGroup group) { return group.ToString(); }

    /// <summary>Exposed mixer parameter that carries the group's volume in decibels.</summary>
    public static string ExposedParameter(AudioGroup group) { return group + "Volume"; }

    /// <summary>Path passed to AudioMixer.FindMatchingGroups; Master is the root.</summary>
    public static string MixerPath(AudioGroup group)
    {
        return group == AudioGroup.Master ? "Master" : "Master/" + group;
    }

    public static string VolumeKey(AudioGroup group) { return "reactorsim.volume." + group.ToString().ToLowerInvariant(); }
    public static string MuteKey(AudioGroup group) { return "reactorsim.mute." + group.ToString().ToLowerInvariant(); }
}

public readonly struct AudioCategories
{
    public const float DefaultLevel = 1f;
    /// <summary>Decibel value that means silence (the bottom of the mixer's range).</summary>
    public const float SilenceDb = -80f;

    private readonly float[] levels;
    private readonly bool[] muted;

    public AudioCategories(float[] levels, bool[] muted)
    {
        this.levels = new float[AudioGroups.All.Length];
        this.muted = new bool[AudioGroups.All.Length];
        for (int i = 0; i < this.levels.Length; i++)
        {
            this.levels[i] = levels != null && i < levels.Length ? Clamp(levels[i]) : DefaultLevel;
            this.muted[i] = muted != null && i < muted.Length && muted[i];
        }
    }

    /// <summary>Every group at full level, nothing muted.</summary>
    public static AudioCategories Defaults { get { return new AudioCategories(null, null); } }

    /// <summary>Clamps to 0-1; NaN (a corrupt stored value) falls back to the default.</summary>
    public static float Clamp(float value)
    {
        if (float.IsNaN(value)) return DefaultLevel;
        return Math.Max(0f, Math.Min(1f, value));
    }

    /// <summary>The slider level 0-1 (ignores the mute); a default struct reads as full.</summary>
    public float Level(AudioGroup group)
    {
        return levels == null ? DefaultLevel : levels[(int)group];
    }

    public bool Muted(AudioGroup group)
    {
        return muted != null && muted[(int)group];
    }

    /// <summary>The level this group actually plays at: zero while muted.</summary>
    public float Gain(AudioGroup group)
    {
        return Muted(group) ? 0f : Level(group);
    }

    /// <summary>The mixer volume for the group: silence while muted, else ToDecibels of the slider level.</summary>
    public float Decibels(AudioGroup group)
    {
        return Muted(group) ? SilenceDb : ToDecibels(Level(group));
    }

    public AudioCategories WithLevel(AudioGroup group, float level)
    {
        var l = Copy(levels, DefaultLevel);
        l[(int)group] = level;
        return new AudioCategories(l, CopyMutes());
    }

    public AudioCategories WithMuted(AudioGroup group, bool mute)
    {
        var m = CopyMutes();
        m[(int)group] = mute;
        return new AudioCategories(Copy(levels, DefaultLevel), m);
    }

    /// <summary>
    /// Slider level 0-1 to mixer decibels: silence (SilenceDb) at 0 and below the bottom of the range, exactly 0 dB at 1,
    /// strictly increasing in between (20 log10 of the level). NaN reads as full.
    /// </summary>
    public static float ToDecibels(float level)
    {
        float v = Clamp(level);
        if (v <= 0.0001f) return SilenceDb;
        float db = (float)(20.0 * Math.Log10(v));
        return db < SilenceDb ? SilenceDb : db;
    }

    /// <summary>Levels and mutes from a key-value store; an absent key (null) gives the default.</summary>
    public static AudioCategories FromStore(Func<string, float?> read)
    {
        var l = new float[AudioGroups.All.Length];
        var m = new bool[AudioGroups.All.Length];
        for (int i = 0; i < l.Length; i++)
        {
            AudioGroup g = AudioGroups.All[i];
            float? v = read == null ? null : read(AudioGroups.VolumeKey(g));
            l[i] = v ?? DefaultLevel;
            float? mute = read == null ? null : read(AudioGroups.MuteKey(g));
            m[i] = mute.HasValue && mute.Value > 0.5f;
        }
        return new AudioCategories(l, m);
    }

    /// <summary>Writes every level and mute (mutes as 0 or 1) to a key-value store.</summary>
    public void ToStore(Action<string, float> write)
    {
        if (write == null) return;
        foreach (AudioGroup g in AudioGroups.All)
        {
            write(AudioGroups.VolumeKey(g), Level(g));
            write(AudioGroups.MuteKey(g), Muted(g) ? 1f : 0f);
        }
    }

    private bool[] CopyMutes()
    {
        var m = new bool[AudioGroups.All.Length];
        if (muted != null) Array.Copy(muted, m, m.Length);
        return m;
    }

    private static float[] Copy(float[] src, float fill)
    {
        var c = new float[AudioGroups.All.Length];
        for (int i = 0; i < c.Length; i++) c[i] = src != null ? src[i] : fill;
        return c;
    }
}
