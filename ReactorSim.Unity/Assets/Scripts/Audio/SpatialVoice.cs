using UnityEngine;

// One looping 3D source built from a row of the voice table (PlantAudioModel.Voices): it stands at the row's anchor, plays the
// row's cached clip, routes to the row's mixer group and follows the row's level and pitch for the plant state.
// Logarithmic rolloff, 2 m minimum and 40 m maximum, no Doppler (the operator walks, the pitch must not smear).
public sealed class SpatialVoice
{
    public readonly PlantVoiceDef Def;
    public readonly AudioSource Source;
    public bool Placed { get; private set; }

    private SpatialVoice(PlantVoiceDef def, AudioSource source)
    {
        Def = def;
        Source = source;
    }

    public static SpatialVoice Create(Transform parent, PlantVoiceDef def)
    {
        var go = new GameObject(def.Name);
        go.transform.SetParent(parent, false);
        AudioSource source = go.AddComponent<AudioSource>();
        source.clip = ClipBank.Get(def.ClipKey);
        source.loop = true;
        source.playOnAwake = false;
        source.volume = 0f;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.minDistance = PlantAudioModel.RolloffMinM;
        source.maxDistance = PlantAudioModel.RolloffMaxM;
        source.dopplerLevel = 0f;
        MixerBus.Route(source, def.Group);
        var voice = new SpatialVoice(def, source);
        if (def.Space == AnchorSpace.World) voice.PlaceAt(new Vector3(def.Anchor.X, def.Anchor.Y, def.Anchor.Z));
        return voice;
    }

    public void PlaceAt(Vector3 world)
    {
        Source.transform.position = world;
        Placed = true;
        if (Application.isPlaying && !Source.isPlaying) Source.Play();
    }

    /// <summary>Hall-space voices stand at the anchor in the ReactorHall root's frame.</summary>
    public void PlaceInHall(Transform hall)
    {
        if (Def.Space != AnchorSpace.Hall || hall == null) return;
        PlaceAt(hall.TransformPoint(new Vector3(Def.Anchor.X, Def.Anchor.Y, Def.Anchor.Z)));
    }

    /// <summary>Follows the plant state; a voice that is not placed yet stays silent. A null snapshot reads as nothing running.</summary>
    public void Drive(ReactorSim.PlantSnapshot s, float deltaSeconds)
    {
        float target = Placed ? Def.Level(s) : 0f;
        Source.volume = Mathf.MoveTowards(Source.volume, target, PlantAudioModel.VoiceFadePerSecond * Mathf.Max(0f, deltaSeconds));
        if (s != null) Source.pitch = Mathf.Max(0.05f, Def.Pitch(s));
    }
}
