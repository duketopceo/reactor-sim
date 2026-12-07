using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

// The one AudioMixer behind all game audio. Loaded from a fixed Resources path (Assets/Audio/Resources/ReactorMix.mixer, made by
// AudioMixerBuilder), it has Master with Plant, Alarms, Ambience and Voice under it, each with an exposed volume parameter.
// Sources are routed to their group once; the persisted slider levels and mutes (UserSettings.Audio) reach the speakers only
// through those parameters, as decibels from the pure AudioCategories.ToDecibels. A missing mixer, a missing group or a SetFloat
// that returns false is logged once and never throws, so the game still runs (just without level control).
public static class MixerBus
{
    public const string ResourcePath = "ReactorMix";

    private static AudioMixer mixer;
    private static bool loaded;
    private static readonly HashSet<string> warned = new HashSet<string>();
    private static readonly Dictionary<AudioGroup, AudioMixerGroup> groups = new Dictionary<AudioGroup, AudioMixerGroup>();

    /// <summary>The mixer, or null when the asset is missing.</summary>
    public static AudioMixer Mixer
    {
        get
        {
            if (loaded) return mixer;   // a missing mixer is cached too: no Resources.Load on every Route
            loaded = true;
            groups.Clear();
            try { mixer = Resources.Load<AudioMixer>(ResourcePath); }
            catch (Exception e) { mixer = null; Warn("could not load the mixer: " + e.Message); }
            if (mixer == null) Warn("Resources/" + ResourcePath + " is missing; audio plays without group level control");
            return mixer;
        }
    }

    public static AudioMixerGroup Group(AudioGroup group)
    {
        AudioMixerGroup found;
        if (groups.TryGetValue(group, out found) && found != null) return found;
        AudioMixer m = Mixer;
        if (m == null) return null;
        try
        {
            AudioMixerGroup[] matches = m.FindMatchingGroups(AudioGroups.MixerPath(group));
            found = null;
            if (matches != null)
                foreach (AudioMixerGroup candidate in matches)
                    if (candidate != null && candidate.name == AudioGroups.Name(group)) { found = candidate; break; }
        }
        catch (Exception e) { found = null; Warn("group lookup failed: " + e.Message); }
        if (found == null) Warn("mixer group " + AudioGroups.MixerPath(group) + " not found");
        else groups[group] = found;
        return found;
    }

    /// <summary>Routes a source to the group's mixer group; with no mixer the source keeps its default output.</summary>
    public static void Route(AudioSource source, AudioGroup group)
    {
        if (source == null) return;
        AudioMixerGroup g = Group(group);
        if (g != null) source.outputAudioMixerGroup = g;
    }

    /// <summary>Writes every group's level (decibels, silence while muted) to the mixer; returns how many writes failed.</summary>
    public static int Apply(AudioCategories categories) { return Apply(Mixer, categories); }

    public static int Apply(AudioMixer target, AudioCategories categories)
    {
        if (target == null) return AudioGroups.All.Length;
        int failed = 0;
        foreach (AudioGroup g in AudioGroups.All)
        {
            try
            {
                if (!target.SetFloat(AudioGroups.ExposedParameter(g), categories.Decibels(g)))
                {
                    failed++;
                    Warn("mixer parameter " + AudioGroups.ExposedParameter(g) + " was not set (not exposed, or no audio engine running)");
                }
            }
            catch (Exception e)
            {
                failed++;
                Warn("could not set " + AudioGroups.ExposedParameter(g) + ": " + e.Message);
            }
        }
        return failed;
    }

    /// <summary>Automated (batchmode) runs are silent and need no audio device: the listener is paused, the sources keep running.</summary>
    public static void ConfigureForAutomation()
    {
        if (Application.isBatchMode) AudioListener.pause = true;
    }

    private static void Warn(string message)
    {
        if (!warned.Add(message)) return;
        Debug.LogWarning("[MixerBus] " + message);
    }
}
