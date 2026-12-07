#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Audio;
using ReactorSim;

// Batchmode audio check, read from the real scene (edit mode, no audio device needed, nothing is played):
//   mixer      Resources/ReactorMix loads, Master has Plant, Alarms, Ambience and Voice under it, every exposed volume parameter can be set
//              and read (exactly the five volume parameters are exposed), and a missing mixer or a parameter that is not exposed is reported
//              (false) rather than thrown
//   sources    every voice-table row exists exactly once as a 3D source (log rolloff, 2 m to 40 m, no Doppler) routed to its mixer group, standing
//              at its anchor (hall-space ones in the ReactorHall frame) and, in the turbine hall, inside its equipment; every other source is routed
//              (klaxon and stings to Alarms, controls and rod drives to Plant, the voice to Voice) and every clip is built and non-empty
//   distance   each plant source is louder 3 m from its anchor than at the control-room stand, for a plant state that has it sounding
//   leak       200 rod-clunk plays create no clip and the live AudioClip count does not grow (AE5)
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

    private static Transform FindInactiveRoot(string name)
    {
        foreach (var t in Resources.FindObjectsOfTypeAll<Transform>())
            if (t.name == name && t.parent == null && t.gameObject.scene.IsValid()) return t;
        return null;
    }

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
        AudioListener.pause = false;
        MixerBus.ConfigureForAutomation();
        if (Application.isBatchMode)
            f += Report(AudioListener.pause, "a batchmode run pauses the listener, so nothing plays and no device is needed");
        else
            Debug.Log("[AudioCheck] SKIPPED listener pause check (not a batchmode run)");

        Transform hall = FindInactiveRoot("ReactorHall");
        f += Report(hall != null, "scene has the ReactorHall root");
        if (hall == null) return f;
        audio.PlaceHall(hall);
        soundscape.PlaceHall(hall);

        var room = ControlRoomSceneBuilder.FindRoot();
        Transform stand = room != null ? ControlRoomSceneBuilder.FindDeep(room.transform, "CAM_Stand_Center") : null;
        f += Report(stand != null, "control-room standing camera anchor exists");
        if (stand == null) return f;
        Vector3 listener = stand.position;

        f += CheckClips();
        f += CheckVoices(audio, soundscape, hall, listener);
        f += CheckOtherSources(root, audio, soundscape, voice);
        f += CheckRodClunk(audio);
        return f;
    }

    private static int CheckClips()
    {
        int f = 0;
        int bad = 0;
        foreach (string key in PlantSynth.All)
        {
            AudioClip clip = ClipBank.Get(key);
            if (clip == null || clip.samples <= 0 || clip.frequency != PlantSynth.Rate) { bad++; Debug.Log("[AudioCheck] bad clip " + key); }
        }
        f += Report(bad == 0, PlantSynth.All.Count + " synthesised clips are built, non-null and non-empty");
        return f;
    }

    private static PlantSnapshot LoudPlant()
    {
        PlantSnapshot s = OfflineSoundscape.AtPower();
        s.ReliefOpen = true;
        s.SecondaryReliefOpen = true;
        s.DumpSteamKW = ReactorSim.Physics.RatedThermalKW * 0.5;
        s.PumpState = new double[] { (double)(int)FeedPumpState.Running, (double)(int)FeedPumpState.Running, (double)(int)FeedPumpState.Running };
        return s;
    }

    private static readonly Dictionary<string, string> Equipment = new Dictionary<string, string>
    {
        { "Turbine", TurbineHallModel.Turbine }, { "TurbineSteamInlet", TurbineHallModel.Turbine },
        { "FeedPumpA", TurbineHallModel.FeedPumpGroup }, { "FeedPumpB", TurbineHallModel.FeedPumpGroup }, { "FeedPumpC", TurbineHallModel.FeedPumpGroup },
        { "CoolingMachinery", TurbineHallModel.Condenser }, { "GeneratorElectrical", TurbineHallModel.Generator }
    };

    private static int CheckVoices(ProceduralPlantAudio audio, ReactorSoundscape soundscape, Transform hall, Vector3 listener)
    {
        int f = 0;
        var byName = new Dictionary<string, SpatialVoice>();
        int duplicates = 0;
        foreach (var v in audio.Voices) if (!byName.ContainsKey(v.Def.Name)) byName[v.Def.Name] = v; else duplicates++;
        foreach (var v in soundscape.Voices) if (!byName.ContainsKey(v.Def.Name)) byName[v.Def.Name] = v; else duplicates++;
        f += Report(duplicates == 0, "no sound source is created twice");
        PlantSnapshot loud = LoudPlant();
        Transform wing = GameObject.Find(WingBuilder.TurbineRoot) != null ? GameObject.Find(WingBuilder.TurbineRoot).transform : null;
        f += Report(wing != null, "scene has Wing_TurbineHall");

        foreach (PlantVoiceDef def in PlantAudioModel.Voices)
        {
            SpatialVoice voice;
            if (!byName.TryGetValue(def.Name, out voice)) { f += Report(false, "voice " + def.Name + " exists"); continue; }
            AudioSource src = voice.Source;
            f += Report(src != null && src.clip != null && src.clip.length > 0f, def.Name + " has a non-empty clip");
            f += Report(src.spatialBlend == 1f && src.rolloffMode == AudioRolloffMode.Logarithmic
                        && Mathf.Approximately(src.minDistance, PlantAudioModel.RolloffMinM) && Mathf.Approximately(src.maxDistance, PlantAudioModel.RolloffMaxM)
                        && src.dopplerLevel == 0f, def.Name + " is 3D with log rolloff " + src.minDistance + " m to " + src.maxDistance + " m");
            f += Report(src.outputAudioMixerGroup != null && src.outputAudioMixerGroup.name == AudioGroups.Name(def.Group),
                def.Name + " is routed to mixer group " + def.Group + (src.outputAudioMixerGroup != null ? " (is " + src.outputAudioMixerGroup.name + ")" : " (no group)"));
            Vector3 expected = def.Space == AnchorSpace.Hall
                ? hall.TransformPoint(new Vector3(def.Anchor.X, def.Anchor.Y, def.Anchor.Z))
                : new Vector3(def.Anchor.X, def.Anchor.Y, def.Anchor.Z);
            f += Report(voice.Placed && Vector3.Distance(src.transform.position, expected) < 0.01f, def.Name + " stands at its anchor " + expected);

            string eq;
            if (wing != null && Equipment.TryGetValue(def.Name, out eq)) f += CheckInsideEquipment(def.Name, expected, wing, eq);

            float level = def.Level(loud);
            f += Report(level > 0f, def.Name + " sounds in a running plant (level " + level.ToString("0.00") + ")");
            if (def.InControlRoom) continue;
            double dControl = Vector3.Distance(listener, src.transform.position);
            float heardNear = PlantAudioModel.Heard(level, 3.0);
            float heardControl = PlantAudioModel.Heard(level, dControl);
            f += Report(dControl > 3.0 && heardNear > heardControl,
                def.Name + " is louder 3 m from its anchor (" + heardNear.ToString("0.000") + ") than at the control room, " + dControl.ToString("0.0") + " m away (" + heardControl.ToString("0.000") + ")");
        }
        return f;
    }

    // The anchor must lie within the equipment's built geometry (slightly grown): the pivot's renderers, or its own position when it has none.
    private static int CheckInsideEquipment(string voiceName, Vector3 anchor, Transform wing, string equipmentId)
    {
        Transform pivot = ControlRoomSceneBuilder.FindDeep(wing, TurbineHallModel.EquipmentPivot(equipmentId));
        if (pivot == null) return Report(false, voiceName + ": equipment pivot " + TurbineHallModel.EquipmentPivot(equipmentId) + " exists");
        bool any = false;
        Bounds b = new Bounds(pivot.position, Vector3.zero);
        foreach (var r in pivot.GetComponentsInChildren<Renderer>(true))
        {
            if (!any) { b = r.bounds; any = true; }
            else b.Encapsulate(r.bounds);
        }
        if (!any) return Report(false, voiceName + ": equipment " + equipmentId + " has built geometry");
        b.Expand(1.5f);
        return Report(b.Contains(anchor), voiceName + " lies within the built " + equipmentId + " geometry " + b);
    }

    private static int CheckOtherSources(GameObject root, ProceduralPlantAudio audio, ReactorSoundscape soundscape, VoiceAnnouncer voice)
    {
        int f = 0;
        var expectedGroup = new Dictionary<AudioSource, AudioGroup>();
        if (audio.scramKlaxon != null) expectedGroup[audio.scramKlaxon] = AudioGroup.Alarms;
        if (audio.sfxSource != null) expectedGroup[audio.sfxSource] = AudioGroup.Plant;
        if (audio.AlarmSfx != null) expectedGroup[audio.AlarmSfx] = AudioGroup.Alarms;
        if (audio.RodSource != null) expectedGroup[audio.RodSource] = AudioGroup.Plant;
        if (soundscape.Detector != null) expectedGroup[soundscape.Detector] = AudioGroup.Plant;
        if (voice.Source != null) expectedGroup[voice.Source] = AudioGroup.Voice;
        f += Report(expectedGroup.Count == 6, "klaxon, control sounds, alarm one-shots, rod drives, flux detector and voice sources all exist");
        foreach (var kv in expectedGroup)
            f += Report(kv.Key.outputAudioMixerGroup != null && kv.Key.outputAudioMixerGroup.name == AudioGroups.Name(kv.Value),
                kv.Key.gameObject.name + " (" + kv.Key.clip + ") is routed to " + kv.Value);
        f += Report(audio.scramKlaxon != null && audio.scramKlaxon.clip != null && audio.scramKlaxon.spatialBlend == 0f, "the klaxon has its clip and is 2D");
        f += Report(audio.RodSource != null && audio.RodSource.spatialBlend == 1f, "the rod drives are 3D");

        int unrouted = 0, total = 0;
        foreach (var s in root.GetComponentsInChildren<AudioSource>(true))
        {
            total++;
            if (s.outputAudioMixerGroup == null) { unrouted++; Debug.Log("[AudioCheck] unrouted source " + s.gameObject.name); }
        }
        f += Report(unrouted == 0, "all " + total + " audio sources under AudioRoot are routed to a mixer group");
        return f;
    }

    private static int CheckRodClunk(ProceduralPlantAudio audio)
    {
        int f = 0;
        audio.PlayRodClunk();
        int created = ClipBank.CreatedCount;
        int live = Resources.FindObjectsOfTypeAll<AudioClip>().Length;
        for (int i = 0; i < 200; i++) audio.PlayRodClunk();
        f += Report(ClipBank.CreatedCount == created, "200 rod moves create no new clip");
        f += Report(Resources.FindObjectsOfTypeAll<AudioClip>().Length == live, "200 rod moves leave the live AudioClip count at " + live);
        f += Report(PlantSynth.BuildCount(PlantSynth.Keys.RodClunk) == 1, "the rod clunk samples are synthesised once");
        return f;
    }

    // ---- settings ----

    private static int CheckSettings()
    {
        int f = 0;
        var saved = new Dictionary<string, float?>();
        foreach (AudioGroup g in AudioGroups.All)
            foreach (string key in new[] { AudioGroups.VolumeKey(g), AudioGroups.MuteKey(g) })
                saved[key] = PlayerPrefs.HasKey(key) ? PlayerPrefs.GetFloat(key) : (float?)null;
        AudioCategories original = UserSettings.Audio;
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
            foreach (AudioGroup g in AudioGroups.All)
            {
                UserSettings.SetAudioLevel(g, original.Level(g));
                UserSettings.SetAudioMuted(g, original.Muted(g));
            }
            foreach (var pair in saved)
            {
                if (pair.Value.HasValue) PlayerPrefs.SetFloat(pair.Key, pair.Value.Value);
                else PlayerPrefs.DeleteKey(pair.Key);
            }
            PlayerPrefs.Save();
        }
        return f;
    }
}
#endif
