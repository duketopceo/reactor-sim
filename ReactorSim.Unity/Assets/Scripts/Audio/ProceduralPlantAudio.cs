using UnityEngine;
using ReactorSim;
using ReactorSim.Controls;

// Procedural plant audio: every clip is synthesised in code (PlantSynth, cached once; no audio files). The machinery loops
// (primary pumps, turbine steam, turbine whine, feed pumps A/B/C, control-room HVAC) are 3D sources standing at their equipment
// (PlantAudioModel.Voices), routed to the mixer by group; the klaxon and the stings are 2D alarm sounds. Levels reach the speakers only
// through the AudioMixer (MixerBus): no source or listener volume carries a slider value.
public class ProceduralPlantAudio : MonoBehaviour
{
    public PlantBridge bridge;
    public AudioSource rcpLoop;
    public AudioSource steamLoop;
    public AudioSource scramKlaxon;
    public AudioSource sfxSource;
    public AudioSource turbineLoop;
    // Not serialized into the scene: created at runtime.
    private AudioSource alarmSfx;
    private AudioSource rodSource;

    /// <summary>2D one-shots in the Alarms group: stings and the annunciator chime.</summary>
    public AudioSource AlarmSfx { get { return alarmSfx; } }
    /// <summary>3D one-shots at the control-rod drives: the per-move clunk and the SCRAM rod drop.</summary>
    public AudioSource RodSource { get { return rodSource; } }

    /// <summary>The scene's audio, for control sounds (ControlRoom3DBinder plays them through PlayControl).</summary>
    public static ProceduralPlantAudio Instance { get; private set; }

    /// <summary>Every source this component owns, for the audio check.</summary>
    public System.Collections.Generic.IList<SpatialVoice> Voices { get { return voices; } }

    // The klaxon sounds while any AudioPriority.HornAlarms condition is raised and not yet acknowledged (tracked per condition).
    private readonly HornRule hornRule = new HornRule();
    private readonly ScramEdgeRule rodDropRule = new ScramEdgeRule();
    private readonly System.Collections.Generic.List<SpatialVoice> voices = new System.Collections.Generic.List<SpatialVoice>();
    private bool built;
    private bool hallPlaced;
    private int appliedVersion = -1;

    private double[] lastRodInsertion = new double[4] { 1, 1, 1, 1 };
    private float rodMoveCooldown;

    private void Awake()
    {
        Instance = this;
        if (bridge == null)
            bridge = FindAnyObjectByType<PlantBridge>();
        Build();
    }

    /// <summary>Creates the sources and clips once (Awake calls it; the audio check calls it in edit mode). Safe to call again.</summary>
    public void Build()
    {
        if (built) return;
        built = true;
        MixerBus.ConfigureForAutomation();
        if (scramKlaxon == null)
        {
            scramKlaxon = gameObject.AddComponent<AudioSource>();
            scramKlaxon.loop = true;
            scramKlaxon.playOnAwake = false;
            scramKlaxon.spatialBlend = 0f;
            scramKlaxon.clip = ClipBank.Get(PlantSynth.Keys.Klaxon);
            MixerBus.Route(scramKlaxon, AudioGroup.Alarms);
        }
        if (sfxSource == null)
        {
            sfxSource = gameObject.AddComponent<AudioSource>();
            sfxSource.playOnAwake = false;
            sfxSource.spatialBlend = 0f;
            MixerBus.Route(sfxSource, AudioGroup.Plant);
        }
        if (alarmSfx == null)
        {
            alarmSfx = gameObject.AddComponent<AudioSource>();
            alarmSfx.playOnAwake = false;
            alarmSfx.spatialBlend = 0f;
            MixerBus.Route(alarmSfx, AudioGroup.Alarms);
        }
        if (rodSource == null)
        {
            var go = new GameObject("RodDrive");
            go.transform.SetParent(transform, false);
            rodSource = go.AddComponent<AudioSource>();
            rodSource.playOnAwake = false;
            rodSource.spatialBlend = 1f;
            rodSource.rolloffMode = AudioRolloffMode.Logarithmic;
            rodSource.minDistance = PlantAudioModel.RolloffMinM;
            rodSource.maxDistance = PlantAudioModel.RolloffMaxM;
            rodSource.dopplerLevel = 0f;
            MixerBus.Route(rodSource, AudioGroup.Plant);
        }
        foreach (PlantVoiceDef def in PlantAudioModel.Voices)
        {
            if (def.Owner != VoiceOwner.Machinery) continue;
            var voice = SpatialVoice.Create(transform, def);
            voices.Add(voice);
            if (def.Name == "PrimaryPumps") rcpLoop = voice.Source;
            else if (def.Name == "TurbineSteamInlet") steamLoop = voice.Source;
            else if (def.Name == "Turbine") turbineLoop = voice.Source;
        }
        MixerBus.Apply(UserSettings.Audio);
    }

    /// <summary>Stands the hall-space sources (primary pumps, rod drives) at their anchors in the ReactorHall frame.</summary>
    public void PlaceHall(Transform hall)
    {
        if (hall == null) return;
        foreach (var v in voices) v.PlaceInHall(hall);
        var rod = PlantAudioModel.RodDriveAnchor;
        if (rodSource != null) rodSource.transform.position = hall.TransformPoint(new Vector3(rod.X, rod.Y, rod.Z));
        hallPlaced = true;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ---- control feel (U17): detent tick on a dial, clunk on a switch or button, thunk on the generator breaker ----

    private readonly System.Collections.Generic.Dictionary<ControlSound, AudioClip> controlClips =
        new System.Collections.Generic.Dictionary<ControlSound, AudioClip>();

    /// <summary>One-shot control sound (clips are synthesised on first use).</summary>
    public void PlayControl(ControlSound kind)
    {
        if (sfxSource == null) return;
        AudioClip clip;
        if (!controlClips.TryGetValue(kind, out clip) || clip == null)
        {
            clip = MakeControlClip(kind);
            controlClips[kind] = clip;
        }
        float scale = kind == ControlSound.Breaker ? 1f : (kind == ControlSound.Tick ? 0.35f : (kind == ControlSound.Reject ? 0.5f : 0.6f));
        sfxSource.PlayOneShot(clip, scale);
    }

    // Tick: a 4 ms click. Clunk: a short low thump with a noisy edge. Breaker: a deep, longer thud with a metallic ring.
    private AudioClip MakeControlClip(ControlSound kind)
    {
        const int rate = 22050;
        float duration = kind == ControlSound.Tick ? 0.025f : (kind == ControlSound.Clunk ? 0.12f : (kind == ControlSound.Reject ? 0.16f : 0.45f));
        float f = kind == ControlSound.Tick ? 1800f : (kind == ControlSound.Clunk ? 120f : (kind == ControlSound.Reject ? 82f : 55f));
        float decay = kind == ControlSound.Tick ? 160f : (kind == ControlSound.Clunk ? 30f : (kind == ControlSound.Reject ? 22f : 9f));
        int samples = Mathf.Max(1, (int)(rate * duration));
        AudioClip clip = AudioClip.Create("proc_control_" + kind, samples, 1, rate, false);
        float[] data = new float[samples];
        System.Random rng = new System.Random(17 + (int)kind);
        float phase = 0f;
        for (int i = 0; i < samples; i++)
        {
            float t = i / (float)rate;
            float env = Mathf.Exp(-decay * t);
            phase += f / rate;
            float v = Mathf.Sin(phase * Mathf.PI * 2f);
            float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
            if (kind == ControlSound.Tick) v = v * 0.5f + noise * 0.5f;
            else if (kind == ControlSound.Clunk) v = v * 0.8f + noise * 0.25f * Mathf.Exp(-300f * t);
            else if (kind == ControlSound.Reject)
            {
                // Dull refusal: two soft thuds, lower and duller than a real clunk.
                float gate = t < 0.07f ? 1f : (t < 0.11f ? 0.15f : 0.85f);
                v = v * 0.55f + noise * 0.45f * Mathf.Exp(-200f * t);
                v *= gate;
            }
            else v = v * 0.9f + Mathf.Sin(t * 880f * Mathf.PI * 2f) * 0.18f * Mathf.Exp(-14f * t) + noise * 0.3f * Mathf.Exp(-120f * t);
            data[i] = v * env * 0.9f;
        }
        clip.SetData(data, 0);
        return clip;
    }

    public enum StingKind { Trip, Relief, SecondaryRelief, Alarm, Chaos }

    private readonly System.Collections.Generic.Dictionary<StingKind, AudioClip> stings =
        new System.Collections.Generic.Dictionary<StingKind, AudioClip>();

    /// <summary>One-shot stinger for a trip, a primary or secondary relief lift, new alarm or chaos event (clips built on first use). Alarms group.</summary>
    public void PlaySting(StingKind kind)
    {
        if (alarmSfx == null) return;
        AudioClip clip;
        if (!stings.TryGetValue(kind, out clip) || clip == null)
        {
            clip = MakeSting(kind);
            stings[kind] = clip;
        }
        alarmSfx.PlayOneShot(clip, kind == StingKind.Trip ? 1f : 0.7f);
    }

    private AudioClip MakeSting(StingKind kind)
    {
        const int rate = 22050;
        float duration, f0, f1;
        switch (kind)
        {
            case StingKind.Trip: duration = 1.4f; f0 = 900f; f1 = 140f; break;      // falling siren
            case StingKind.Relief: duration = 0.35f; f0 = 300f; f1 = 520f; break;    // primary relief: short rising blip
            case StingKind.SecondaryRelief: duration = 0.35f; f0 = 520f; f1 = 300f; break; // secondary relief: the falling counterpart
            case StingKind.Alarm: duration = 0.5f; f0 = 660f; f1 = 660f; break;
            default: duration = 0.45f; f0 = 180f; f1 = 620f; break;                   // chaos: springy "boing"
        }
        int samples = Mathf.Max(1, (int)(rate * duration));
        AudioClip clip = AudioClip.Create("proc_sting_" + kind, samples, 1, rate, false);
        float[] data = new float[samples];
        float phase = 0f;
        for (int i = 0; i < samples; i++)
        {
            float u = i / (float)(samples - 1);
            float f = Mathf.Lerp(f0, f1, kind == StingKind.Chaos ? Mathf.Sin(u * Mathf.PI * 3f) * 0.5f + 0.5f : u);
            phase += f / rate;
            float env = Mathf.Clamp01(u / 0.03f) * (1f - u);
            data[i] = Mathf.Sin(phase * Mathf.PI * 2f) * 0.7f * env;
        }
        clip.SetData(data, 0);
        return clip;
    }

    /// <summary>The per-move rod clunk, one shared cached clip: playing it any number of times allocates no clip.</summary>
    public void PlayRodClunk()
    {
        if (rodSource == null) return;
        rodSource.PlayOneShot(ClipBank.Get(PlantSynth.Keys.RodClunk), PlantAudioModel.RodClunkLevel);
    }

    /// <summary>The rods dropping on a SCRAM; the caller plays it on the SCRAM rising edge only.</summary>
    public void PlayRodDrop()
    {
        if (rodSource == null) return;
        rodSource.PlayOneShot(ClipBank.Get(PlantSynth.Keys.RodDrop), PlantAudioModel.RodDropLevel);
    }

    /// <summary>The annunciator chime for a new unacknowledged alarm (AlarmFeedback decides when).</summary>
    public void PlayChime()
    {
        if (alarmSfx == null) return;
        alarmSfx.PlayOneShot(ClipBank.Get(PlantSynth.Keys.Chime), PlantAudioModel.ChimeLevel);
    }

    private void Update()
    {
        if (!built) return;
        if (appliedVersion != UserSettings.Version)
        {
            appliedVersion = UserSettings.Version;
            MixerBus.Apply(UserSettings.Audio);
        }
        if (!hallPlaced)
        {
            var hall = HallVisibility.FindHall();
            if (hall != null) PlaceHall(hall.transform);
        }
        PlantSnapshot s = bridge != null && bridge.Sim != null ? bridge.GetSnapshot() : null;
        float dt = Time.unscaledDeltaTime;
        foreach (var v in voices) v.Drive(s, dt);
        if (s == null)
        {
            if (scramKlaxon != null && scramKlaxon.isPlaying) scramKlaxon.Stop();
            return;
        }

        bool sound = hornRule.Update(s);
        scramKlaxon.volume = PlantAudioModel.KlaxonLevel;
        if (sound && !scramKlaxon.isPlaying) scramKlaxon.Play();
        if (!sound && scramKlaxon.isPlaying) scramKlaxon.Stop();

        if (rodDropRule.Update(s.Scrammed)) PlayRodDrop();

        // Rod clunk when any bank moves; a SCRAM drops every bank at once and has its own sound.
        rodMoveCooldown -= Time.deltaTime;
        if (s.BankInsertion != null && rodMoveCooldown <= 0f)
        {
            bool moved = false;
            for (int i = 0; i < 4 && i < s.BankInsertion.Length; i++)
            {
                if (System.Math.Abs(s.BankInsertion[i] - lastRodInsertion[i]) > 0.001) moved = true;
                lastRodInsertion[i] = s.BankInsertion[i];
            }
            if (moved && !s.Scrammed)
            {
                PlayRodClunk();
                rodMoveCooldown = 0.15f;
            }
        }
    }
}
