using System.Collections.Generic;
using UnityEngine;

// One AudioClip per synthesised sound, built from PlantSynth's cached samples the first time it is asked for and then shared,
// so repeated plays (a rod clunk per move) never allocate a clip.
public static class ClipBank
{
    private static readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();

    /// <summary>How many AudioClips this bank has created.</summary>
    public static int CreatedCount { get; private set; }

    public static AudioClip Get(string key)
    {
        AudioClip clip;
        if (clips.TryGetValue(key, out clip) && clip != null) return clip;
        float[] data = PlantSynth.Get(key);
        clip = AudioClip.Create("plant_" + key, data.Length, 1, PlantSynth.Rate, false);
        clip.SetData(data, 0);
        clips[key] = clip;
        CreatedCount++;
        return clip;
    }
}
