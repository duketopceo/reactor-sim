using System.Collections.Generic;
using ReactorSim;
using UnityEngine;

// The spatial layers that complement the pump, turbine, control, voice and alarm audio: the reactor core hum, pool water and the
// hall water ambience, the relief and bypass steam at their spargers, the condenser cooling machinery and the generator hum
// in the turbine hall. Each is a 3D source from the voice table (PlantAudioModel.Voices, anchors from the hall dimensions, the relief
// anchors and the turbine hall footprints), routed to its mixer group; the flux detector tick is a 2D desk sound. Clips are
// synthesised once (PlantSynth) and shared. Levels reach the speakers through the AudioMixer only.
public sealed class ReactorSoundscape : MonoBehaviour
{
    public PlantBridge bridge;
    private readonly List<SpatialVoice> voices = new List<SpatialVoice>();
    private AudioSource detector;
    private bool built;
    private bool positioned;
    private float tickCountdown = 1f;
    private readonly System.Random random = new System.Random(8127);

    /// <summary>Every spatial source this component owns, for the audio check.</summary>
    public IList<SpatialVoice> Voices { get { return voices; } }
    public AudioSource Detector { get { return detector; } }

    private void Awake()
    {
        if (bridge == null) bridge = FindAnyObjectByType<PlantBridge>();
        Build();
    }

    /// <summary>Creates the sources once (Awake calls it; the audio check calls it in edit mode). Safe to call again.</summary>
    public void Build()
    {
        if (built) return;
        built = true;
        MixerBus.ConfigureForAutomation();
        foreach (PlantVoiceDef def in PlantAudioModel.Voices)
            if (def.Owner == VoiceOwner.Soundscape) voices.Add(SpatialVoice.Create(transform, def));

        var go = new GameObject("FluxDetector");
        go.transform.SetParent(transform, false);
        detector = go.AddComponent<AudioSource>();
        detector.clip = ClipBank.Get(PlantSynth.Keys.DetectorTick);
        detector.loop = false;
        detector.playOnAwake = false;
        detector.spatialBlend = 0f;
        detector.volume = 0.35f;
        MixerBus.Route(detector, AudioGroup.Plant);
    }

    /// <summary>Stands the reactor-hall layers at their anchors in the ReactorHall frame; the layers stay silent until then.</summary>
    public void PlaceHall(Transform hall)
    {
        if (hall == null) return;
        foreach (var v in voices) v.PlaceInHall(hall);
        positioned = true;
    }

    private void Update()
    {
        if (!built) return;
        if (!positioned)
        {
            var hall = HallVisibility.FindHall();
            if (hall != null) PlaceHall(hall.transform);
        }
        PlantSnapshot s = bridge != null && bridge.Sim != null ? bridge.GetSnapshot() : null;
        float dt = Time.unscaledDeltaTime;
        foreach (var v in voices) v.Drive(s, dt);
        if (s == null) return;

        var mix = ReactorSoundMix.From(s);
        tickCountdown -= Time.deltaTime;
        if (!bridge.Paused && mix.DetectorRate > 0 && tickCountdown <= 0)
        {
            detector.PlayOneShot(detector.clip, 0.10f);
            tickCountdown = (0.75f + (float)random.NextDouble() * 0.5f) / mix.DetectorRate;
        }
    }
}
