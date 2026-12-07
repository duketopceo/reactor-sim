#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using ReactorSim;

// Owner demo, not a gate and not committed output: renders the plant soundscape offline to WAV for two states, with no audio device and
// no play mode. It calls the same synthesis (PlantSynth), voice table, rolloff and trigger rules the game uses (OfflineSoundscape), with every
// source at its real position in the Bootstrap scene and the listener at the turbine hall floor route point.
//   out/audio/plant-at-power.wav   steady full power, 20 s
//   out/audio/plant-scram.wav      full power, SCRAM at 2 s (rod drop, chime, klaxon, turbine coasting down), klaxon acknowledged at 9 s, 20 s
//   "<Unity.exe>" -batchmode -nographics -projectPath ReactorSim.Unity -executeMethod AudioDemoRender.Run -quit -logFile out/unity-AudioDemoRender.Run.log
public static class AudioDemoRender
{
    private const string ScenePath = "Assets/Scenes/Bootstrap.unity";
    private const float Seconds = 20f, ScramAt = 2f, AckAt = 9f;

    [MenuItem("Reactor/Audio/Render demo WAVs")]
    public static void Run()
    {
        int code = 0;
        try { Render(); }
        catch (Exception e)
        {
            Debug.LogError("[AudioDemoRender] FAIL " + e);
            code = 1;
        }
        if (Application.isBatchMode) EditorApplication.Exit(code);
    }

    private static void Render()
    {
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        Transform hall = null;
        foreach (var t in Resources.FindObjectsOfTypeAll<Transform>())
            if (t.name == HallBuilder.RootName && t.parent == null && t.gameObject.scene.IsValid()) hall = t;
        if (hall == null) throw new InvalidOperationException("ReactorHall root not found in " + ScenePath);

        RouteGraph.RoutePoint spot = null;
        foreach (var p in RouteGraph.RoutePoints) if (p.Id == "route.turbine_floor") spot = p;
        if (spot == null) throw new InvalidOperationException("route.turbine_floor not found");
        AudioAnchor listener = PlantAudioModel.FromRoute(spot.X, spot.Y, spot.FloorH + spot.EyeHeight);

        Func<PlantVoiceDef, AudioAnchor> place = def =>
        {
            if (def.Space == AnchorSpace.World) return def.Anchor;
            Vector3 w = hall.TransformPoint(new Vector3(def.Anchor.X, def.Anchor.Y, def.Anchor.Z));
            return new AudioAnchor(w.x, w.y, w.z);
        };
        Vector3 rod = hall.TransformPoint(new Vector3(PlantAudioModel.RodDriveAnchor.X, PlantAudioModel.RodDriveAnchor.Y, PlantAudioModel.RodDriveAnchor.Z));
        var rodAnchor = new AudioAnchor(rod.x, rod.y, rod.z);

        string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../out/audio"));
        Directory.CreateDirectory(dir);
        var power = OfflineSoundscape.SteadyPower(Seconds);
        var scram = OfflineSoundscape.ScramAfterPower(Seconds, ScramAt, AckAt, rodAnchor);
        foreach (var sc in new[] { power, scram })
        {
            float[] samples = OfflineSoundscape.Render(sc, listener, place);
            string path = Path.Combine(dir, sc.Name + ".wav");
            WriteWav(path, samples, PlantSynth.Rate);
            int rate = PlantSynth.Rate;
            Debug.Log("[AudioDemoRender] " + path + " " + (samples.Length / (float)rate).ToString("0.0") + " s, rms 0-2 s "
                + OfflineSoundscape.Rms(samples, 0, 2 * rate).ToString("0.000") + ", 2-4 s " + OfflineSoundscape.Rms(samples, 2 * rate, 2 * rate).ToString("0.000")
                + ", 12-20 s " + OfflineSoundscape.Rms(samples, 12 * rate, 8 * rate).ToString("0.000"));
        }
    }

    private static void WriteWav(string path, float[] samples, int rate)
    {
        using (var w = new BinaryWriter(File.Create(path)))
        {
            int bytes = samples.Length * 2;
            w.Write(new[] { 'R', 'I', 'F', 'F' });
            w.Write(36 + bytes);
            w.Write(new[] { 'W', 'A', 'V', 'E', 'f', 'm', 't', ' ' });
            w.Write(16);
            w.Write((short)1);
            w.Write((short)1);
            w.Write(rate);
            w.Write(rate * 2);
            w.Write((short)2);
            w.Write((short)16);
            w.Write(new[] { 'd', 'a', 't', 'a' });
            w.Write(bytes);
            foreach (float s in samples) w.Write((short)Mathf.Clamp(Mathf.RoundToInt(s * 32767f), -32768, 32767));
        }
    }
}
#endif
