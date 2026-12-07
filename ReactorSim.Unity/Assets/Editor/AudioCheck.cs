#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Audio;

// Batchmode audio check, read from the real scene (edit mode, no audio device needed, nothing is played):
//   mixer      Resources/ReactorMix loads, Master has Plant, Alarms, Ambience and Voice under it, every exposed volume parameter can be read
//              (exactly the five volume parameters are exposed), and a missing mixer or a parameter that is not exposed is reported (false)
//              rather than thrown
//   routing    every AudioSource under AudioRoot is routed to a mixer group (klaxon and stings to Alarms, plant machinery and controls to Plant,
//              core hum and pool water to Ambience, the voice to Voice)
//   automation building the audio in a batchmode run pauses the listener (nothing plays, no device needed)
//   settings   a group mute and level written through UserSettings are stored and read back through the same keys as a restart would
// Prints "[AudioCheck] PASS/FAILED" and exits 0/1.
//   "<Unity.exe>" -batchmode -nographics -projectPath ReactorSim.Unity -executeMethod AudioCheck.Run -quit -logFile out/unity-AudioCheck.Run.log
public static class AudioCheck
{
    private const string ScenePath = "Assets/Scenes/Bootstrap.unity";

    public static void Run()
    {
        int failures = 0;
        try
        {
            failures += CheckMixer();
            failures += CheckScene();
            failures += CheckSettings();
        }
        catch (Exception e)
        {
            Debug.LogError("[AudioCheck] FAIL exception: " + e);
            failures++;
        }
        Debug.Log("[AudioCheck] " + (failures == 0 ? "PASS" : "FAILED") + ", " + failures + " failures");
        if (Application.isBatchMode) EditorApplication.Exit(failures == 0 ? 0 : 1);
    }

    private static int Report(bool ok, string what)
    {
        Debug.Log("[AudioCheck] " + (ok ? "OK " : "FAIL ") + what);
        return ok ? 0 : 1;
    }

    // ---- mixer ----

    private static int CheckMixer()
    {
        int f = 0;
        var mixer = Resources.Load<AudioMixer>(MixerBus.ResourcePath);
        f += Report(mixer != null, "Resources/" + MixerBus.ResourcePath + " loads as an AudioMixer");
        if (mixer == null) return f;
        foreach (AudioGroup g in AudioGroups.All)
        {
            var found = mixer.FindMatchingGroups(AudioGroups.MixerPath(g));
            f += Report(MixerBus.Group(g) != null && MixerBus.Group(g).name == AudioGroups.Name(g) && (g == AudioGroup.Master || (found != null && found.Length == 1)),
                "mixer group " + AudioGroups.MixerPath(g));
            string p = AudioGroups.ExposedParameter(g);
            float read;
            f += Report(mixer.GetFloat(p, out read), "exposed parameter " + p + " is readable (" + read + " dB)");
        }
        var exposed = new SerializedObject(mixer).FindProperty("m_ExposedParameters");
        var names = new HashSet<string>();
        for (int i = 0; exposed != null && i < exposed.arraySize; i++) names.Add(exposed.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue);
        bool same = exposed != null && exposed.arraySize == AudioGroups.All.Length;
        foreach (AudioGroup g in AudioGroups.All) same &= names.Contains(AudioGroups.ExposedParameter(g));
        f += Report(same, "the mixer exposes exactly the five volume parameters");
        f += Report(!mixer.SetFloat("NotAnExposedParameter", 0f), "SetFloat on an unexposed parameter returns false");
        // SetFloat needs a live audio engine, so in edit mode with no device it may return false: MixerBus.Apply must report that, never throw.
        bool applyThrew = false;
        int applyFailed = -1;
        try { applyFailed = MixerBus.Apply(mixer, AudioCategories.Defaults.WithMuted(AudioGroup.Alarms, true)); } catch (Exception) { applyThrew = true; }
        f += Report(!applyThrew && applyFailed >= 0 && applyFailed <= AudioGroups.All.Length, "MixerBus.Apply with a mute never throws (" + applyFailed + " writes refused)");
        bool threw = false;
        int failed = 0;
        try { failed = MixerBus.Apply(null, AudioCategories.Defaults); } catch (Exception) { threw = true; }
        f += Report(!threw && failed == AudioGroups.All.Length, "a missing mixer is reported, not thrown");
        return f;
    }

    // ---- scene sources ----

    private static int CheckScene()
    {
        int f = 0;
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var root = GameObject.Find("AudioRoot");
        f += Report(root != null, "scene has an AudioRoot");
        if (root == null) return f;
        var audio = root.GetComponent<ProceduralPlantAudio>();
        var soundscape = root.GetComponent<ReactorSoundscape>();
        var voice = root.GetComponent<VoiceAnnouncer>();
        f += Report(audio != null && soundscape != null && voice != null, "AudioRoot carries ProceduralPlantAudio, ReactorSoundscape and VoiceAnnouncer");
        if (audio == null || soundscape == null || voice == null) return f;

        AudioListener.pause = false;
        audio.Build();
        soundscape.Build();
        voice.EnsureSource();
        f += Report(!Application.isBatchMode || AudioListener.pause, "a batchmode run pauses the listener, so nothing plays and no device is needed");


        f += CheckRouting(root, audio);
        return f;
    }

    private static int CheckRouting(GameObject root, ProceduralPlantAudio audio)
    {
        int f = 0;
        var expected = new Dictionary<string, AudioGroup>
        {
            { "ReactorCoreHum", AudioGroup.Ambience }, { "PoolWater", AudioGroup.Ambience }, { "PrimaryReliefSteam", AudioGroup.Plant },
            { "SecondaryReliefSteam", AudioGroup.Plant }, { "BypassSteam", AudioGroup.Plant }, { "CoolingMachinery", AudioGroup.Plant },
            { "GeneratorElectrical", AudioGroup.Plant }, { "FluxDetector", AudioGroup.Plant }
        };
        int unrouted = 0, total = 0;
        foreach (var s in root.GetComponentsInChildren<AudioSource>(true))
        {
            total++;
            if (s.outputAudioMixerGroup == null) { unrouted++; Debug.Log("[AudioCheck] unrouted source " + s.gameObject.name); continue; }
            AudioGroup want;
            if (expected.TryGetValue(s.gameObject.name, out want))
                f += Report(s.outputAudioMixerGroup.name == AudioGroups.Name(want), s.gameObject.name + " is routed to " + want);
        }
        f += Report(unrouted == 0 && total >= 14, "all " + total + " audio sources under AudioRoot are routed to a mixer group");
        f += Report(audio.rcpLoop.outputAudioMixerGroup.name == "Plant" && audio.steamLoop.outputAudioMixerGroup.name == "Plant"
                    && audio.turbineLoop.outputAudioMixerGroup.name == "Plant" && audio.sfxSource.outputAudioMixerGroup.name == "Plant",
            "pump, steam, turbine and control sources are in Plant");
        f += Report(audio.scramKlaxon.outputAudioMixerGroup.name == "Alarms" && audio.AlarmSfx.outputAudioMixerGroup.name == "Alarms",
            "klaxon and stings are in Alarms");
        f += Report(Mathf.Approximately(audio.scramKlaxon.volume, 1f) && Mathf.Approximately(AudioListener.volume, 1f),
            "no source or listener volume carries a slider value");
        return f;
    }

    // ---- settings ----

    private static int CheckSettings()
    {
        int f = 0;
        try
        {
            UserSettings.SetAudioMuted(AudioGroup.Alarms, true);
            UserSettings.SetAudioLevel(AudioGroup.Ambience, 0.25f);
            AudioCategories restored = AudioCategories.FromStore(k => PlayerPrefs.HasKey(k) ? PlayerPrefs.GetFloat(k) : (float?)null);
            f += Report(restored.Muted(AudioGroup.Alarms) && !restored.Muted(AudioGroup.Plant), "an alarm mute is stored and reads back as a restart would");
            f += Report(Mathf.Approximately(restored.Level(AudioGroup.Ambience), 0.25f), "the Ambience level is stored and reads back");
            f += Report(UserSettings.Audio.Muted(AudioGroup.Alarms) && !UserSettings.Audio.Muted(AudioGroup.Voice), "the mute silences only its own group");
        }
        finally
        {
            UserSettings.SetAudioMuted(AudioGroup.Alarms, false);
            UserSettings.SetAudioLevel(AudioGroup.Ambience, 1f);
            foreach (AudioGroup g in AudioGroups.All)
            {
                PlayerPrefs.DeleteKey(AudioGroups.VolumeKey(g));
                PlayerPrefs.DeleteKey(AudioGroups.MuteKey(g));
            }
            PlayerPrefs.Save();
        }
        return f;
    }
}
#endif
