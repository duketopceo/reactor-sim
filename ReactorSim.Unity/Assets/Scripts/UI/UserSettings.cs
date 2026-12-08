using UnityEngine;

/// <summary>
/// U17 player settings (text scale, field of view, mouse sensitivity), persisted with PlayerPrefs and applied live:
/// consumers read the properties each frame (or compare Version) so a change in the pause menu takes effect at once.
/// Ranges and clamping are pure (OperatorMath). A blocked or missing PlayerPrefs leaves the defaults.
/// </summary>
public static class UserSettings
{
    private const string TextKey = "reactorsim.textScale";
    private const string FovKey = "reactorsim.fov";
    private const string SensKey = "reactorsim.mouseSensitivity";
    private const string ShakeKey = "reactorsim.shakeIntensity";

    private const string ChecklistHiddenKey = "reactorsim.checklistHidden";
    private const string InvertYKey = "reactorsim.invertY";

    private static bool loaded;
    private static AudioCategories audio = AudioCategories.Defaults;
    private static bool invertY;
    private static ReactorSim.Controls.InputTuning tuning;
    private static bool checklistHidden;
    private static float textScale = OperatorMath.TextScaleDefault;
    private static float fov = OperatorMath.FovDefault;
    private static float sensitivity = OperatorMath.SensitivityDefault;
    private static float shakeIntensity = OperatorMath.ShakeIntensityDefault;

    /// <summary>Bumped on every change; cheap to poll.</summary>
    public static int Version { get; private set; }

    public static float TextScale
    {
        get { Load(); return textScale; }
        set { Load(); textScale = OperatorMath.ClampTextScale(value); Store(TextKey, textScale); }
    }

    public static float Fov
    {
        get { Load(); return fov; }
        set { Load(); fov = OperatorMath.ClampFov(value); Store(FovKey, fov); }
    }

    public static float MouseSensitivity
    {
        get { Load(); return sensitivity; }
        set { Load(); sensitivity = OperatorMath.ClampSensitivity(value); Store(SensKey, sensitivity); }
    }

    /// <summary>Camera-shake intensity 0 (off) to 1 (full); full when never set.</summary>
    public static float ShakeIntensity
    {
        get { Load(); return shakeIntensity; }
        set { Load(); shakeIntensity = OperatorMath.ClampShakeIntensity(value); Store(ShakeKey, shakeIntensity); }
    }

    /// <summary>
    /// Every audio group's slider level and mute as one pure value. The mixer applies it (MixerBus.Apply); full and unmuted when
    /// never set. Levels and mutes persist; an absent key reads as the default.
    /// </summary>
    public static AudioCategories Audio
    {
        get { Load(); return audio; }
    }

    /// <summary>Sets one group's 0-1 slider level and saves it.</summary>
    public static void SetAudioLevel(AudioGroup group, float level)
    {
        Load();
        audio = audio.WithLevel(group, level);
        Store(AudioGroups.VolumeKey(group), audio.Level(group));
    }

    /// <summary>Sets one group's mute and saves it.</summary>
    public static void SetAudioMuted(AudioGroup group, bool muted)
    {
        Load();
        audio = audio.WithMuted(group, muted);
        Store(AudioGroups.MuteKey(group), muted ? 1f : 0f);
    }

    /// <summary>True when mouse-look pitch is inverted (default: mouse up looks up).</summary>
    public static bool InvertY
    {
        get { Load(); return invertY; }
        set { Load(); invertY = value; Store(InvertYKey, value ? 1f : 0f); }
    }

    /// <summary>Dial-drag and walking tuning from StreamingAssets/input-tuning.json; a bad or missing file logs and uses the defaults.</summary>
    public static ReactorSim.Controls.InputTuning Tuning
    {
        get
        {
            if (tuning == null)
            {
                try
                {
                    string path = System.IO.Path.Combine(Application.streamingAssetsPath, "input-tuning.json");
                    tuning = System.IO.File.Exists(path)
                        ? ReactorSim.Controls.InputTuning.Parse(System.IO.File.ReadAllText(path))
                        : new ReactorSim.Controls.InputTuning();
                }
                catch (System.Exception ex)
                {
                    Debug.LogError("[UserSettings] input-tuning.json rejected, using defaults: " + ex.Message);
                    tuning = new ReactorSim.Controls.InputTuning();
                }
            }
            return tuning;
        }
    }

    /// <summary>True when the player turned the startup checklist panel off (default: shown).</summary>
    public static bool ChecklistHidden
    {
        get { Load(); return checklistHidden; }
        set { Load(); checklistHidden = value; Store(ChecklistHiddenKey, value ? 1f : 0f); }
    }

    /// <summary>Scales a font size (points) by the text-scale setting.</summary>
    public static int Scaled(int size)
    {
        return Mathf.Max(8, Mathf.RoundToInt(size * TextScale));
    }

    private static void Load()
    {
        if (loaded) return;
        loaded = true;
        textScale = OperatorMath.ClampTextScale(Read(TextKey, OperatorMath.TextScaleDefault));
        fov = OperatorMath.ClampFov(Read(FovKey, OperatorMath.FovDefault));
        sensitivity = OperatorMath.ClampSensitivity(Read(SensKey, OperatorMath.SensitivityDefault));
        shakeIntensity = OperatorMath.ClampShakeIntensity(Read(ShakeKey, OperatorMath.ShakeIntensityDefault));
        checklistHidden = Read(ChecklistHiddenKey, 0f) > 0.5f;
        invertY = Read(InvertYKey, 0f) > 0.5f;
        audio = AudioCategories.FromStore(ReadOptional);
    }

    // A key that was never written reads as null (the default), so older installs and a blocked PlayerPrefs stay full volume and unmuted.
    private static float? ReadOptional(string key)
    {
        try { return PlayerPrefs.HasKey(key) ? PlayerPrefs.GetFloat(key) : (float?)null; }
        catch (System.Exception) { return null; }
    }

    private static float Read(string key, float fallback)
    {
        try { return PlayerPrefs.GetFloat(key, fallback); }
        catch (System.Exception) { return fallback; }
    }

    private static void Store(string key, float v)
    {
        Version++;
        try
        {
            PlayerPrefs.SetFloat(key, v);
            PlayerPrefs.Save();
        }
        catch (System.Exception) { }
    }
}
