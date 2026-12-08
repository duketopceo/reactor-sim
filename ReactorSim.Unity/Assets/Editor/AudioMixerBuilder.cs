#if UNITY_EDITOR
using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;

// Creates the AudioMixer behind all game audio (KTD9): Master with Plant, Alarms, Ambience and Voice groups under it, and an exposed volume
// parameter on each (MasterVolume, PlantVolume, AlarmsVolume, AmbienceVolume, VoiceVolume). Unity has no public API to author a mixer, so
// this drives the editor's own AudioMixerController by reflection. The result is checked in at Assets/Audio/Resources/ReactorMix.mixer (the
// fixed path MixerBus loads); AudioCheck loads it and reads every exposed parameter, so a stale or hand-edited asset fails CI.
//   "<Unity.exe>" -batchmode -nographics -projectPath ReactorSim.Unity -executeMethod AudioMixerBuilder.Rebuild -quit -logFile out/unity-AudioMixerBuilder.log
public static class AudioMixerBuilder
{
    public const string AssetPath = "Assets/Audio/Resources/" + MixerBus.ResourcePath + ".mixer";

    [MenuItem("Reactor/Audio/Rebuild mixer")]
    public static void Rebuild()
    {
        int code = 0;
        try
        {
            Create();
            Debug.Log("[AudioMixerBuilder] wrote " + AssetPath);
        }
        catch (Exception e)
        {
            Debug.LogError("[AudioMixerBuilder] FAIL " + e);
            code = 1;
        }
        if (Application.isBatchMode) EditorApplication.Exit(code);
    }

    private static void Create()
    {
        Assembly asm = typeof(Editor).Assembly;
        Type controllerType = Need(asm, "UnityEditor.Audio.AudioMixerController");
        Type groupType = Need(asm, "UnityEditor.Audio.AudioMixerGroupController");
        Type exposedType = Need(asm, "UnityEditor.Audio.ExposedAudioParameter");
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        Directory.CreateDirectory(Path.GetDirectoryName(AssetPath));
        if (File.Exists(AssetPath)) AssetDatabase.DeleteAsset(AssetPath);

        object controller = controllerType.GetMethod("CreateMixerControllerAtPath", all, null, new[] { typeof(string) }, null)
            .Invoke(null, new object[] { AssetPath });
        if (controller == null) throw new InvalidOperationException("CreateMixerControllerAtPath returned null");
        object master = controllerType.GetProperty("masterGroup", all).GetValue(controller);
        MethodInfo createGroup = controllerType.GetMethod("CreateNewGroup", all, null, new[] { typeof(string), typeof(bool) }, null);
        MethodInfo addChild = controllerType.GetMethod("AddChildToParent", all);
        MethodInfo volumeGuid = groupType.GetMethod("GetGUIDForVolume", all);

        var created = new System.Collections.Generic.List<object> { master };
        foreach (AudioGroup g in AudioGroups.All)
        {
            if (g == AudioGroup.Master) continue;
            object child = createGroup.Invoke(controller, new object[] { AudioGroups.Name(g), true });
            addChild.Invoke(controller, new[] { child, master });
            created.Add(child);
        }

        Array exposed = Array.CreateInstance(exposedType, AudioGroups.All.Length);
        for (int i = 0; i < AudioGroups.All.Length; i++)
        {
            AudioGroup g = AudioGroups.All[i];
            object item = Activator.CreateInstance(exposedType);
            exposedType.GetField("guid").SetValue(item, volumeGuid.Invoke(created[i], null));
            exposedType.GetField("name").SetValue(item, AudioGroups.ExposedParameter(g));
            exposed.SetValue(item, i);
        }
        controllerType.GetProperty("exposedParameters", all).SetValue(controller, exposed);

        EditorUtility.SetDirty((UnityEngine.Object)controller);
        AssetDatabase.SaveAssets();
        AssetDatabase.ImportAsset(AssetPath, ImportAssetOptions.ForceSynchronousImport);
    }

    private static Type Need(Assembly asm, string name)
    {
        Type t = asm.GetType(name);
        if (t == null) throw new InvalidOperationException(name + " not found in this editor version; the mixer must be authored by hand");
        return t;
    }
}
#endif
