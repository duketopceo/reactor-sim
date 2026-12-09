#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using ReactorSim;
using ReactorSim.Controls;
using ReactorSim.Instruments;
using ReactorSim.View3D;

// Panel link LED check (control-room polish U5, R4): in play mode, drives a plant state that lights one panel's alarm lamp and reads back the
// real LedLink_<section>_<panel> and LedLinkAmber_<section>_<panel> renderers the binder drives.
//   1. full-power preset, heater on: every panel shows what the PanelLamps oracle (built independently here from the runtime inventory) says for
//      the snapshot: green lit and amber dark where no alarm lamp is lit, the reverse where one is. The pressurizer panel is green.
//   2. heater power set to 0 (HEATER_OFF): the pressurizer panel shows amber lit and green dark; every other panel keeps the state it had in 1.
//   3. heater back on: the pressurizer panel returns to green lit, amber dark.
//   "<Unity.exe>" -batchmode -nographics -projectPath ReactorSim.Unity -executeMethod LedLinkCheck.Run -logFile out/unity-LedLinkCheck.Run.log
// Do NOT pass -quit: the work finishes asynchronously in play mode and the method exits the editor itself (0/1), the same pattern as RoundTripCheck.
// PlantBridge is disabled for the run and the sim is ticked by hand.
[InitializeOnLoad]
public static class LedLinkCheck
{
    private const string ScenePath = "Assets/Scenes/Bootstrap.unity";
    private const double WarmupSeconds = 2.0;
    private const double TimeoutSeconds = 180.0;
    private const int SettleFrames = 4;
    private const string Pressurizer = "primary_pressurizer";

    private const string StageKey = "ReactorSim_LedLink_Stage";
    private const string StartKey = "ReactorSim_LedLink_Start";
    private const string CodeKey = "ReactorSim_LedLink_Code";

    private static bool playSeen, routineStarted;
    private static double startRealtime;
    private static readonly Stack<IEnumerator> stack = new Stack<IEnumerator>();
    private static PlantBridge bridge;
    private static PanelLamps oracle;
    private static int failures;
    private static readonly Dictionary<string, bool> baseline = new Dictionary<string, bool>();

    static LedLinkCheck()
    {
        if (SessionState.GetInt(StageKey, 0) == 0) return;
        Arm();
    }

    private static void Arm()
    {
        EditorApplication.update -= Poll;
        EditorApplication.update += Poll;
    }

    public static void Run()
    {
        try
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            SessionState.SetInt(CodeKey, 0);
            SessionState.SetFloat(StartKey, (float)EditorApplication.timeSinceStartup);
            SessionState.SetInt(StageKey, 1);
            playSeen = false;
            routineStarted = false;
            Arm();
            PlayModeGuard.Prepare();
            EditorApplication.isPlaying = true;
        }
        catch (Exception e)
        {
            Debug.LogError("[LedLinkCheck] FAIL could not enter play mode: " + e);
            Finish(1);
        }
    }

    private static void Poll()
    {
        int stage = SessionState.GetInt(StageKey, 0);
        if (stage == 0) { EditorApplication.update -= Poll; return; }
        double start = SessionState.GetFloat(StartKey, (float)EditorApplication.timeSinceStartup);
        if (EditorApplication.timeSinceStartup - start > TimeoutSeconds)
        {
            Debug.LogError("[LedLinkCheck] FAIL timed out (stage " + stage + ")");
            SessionState.SetInt(CodeKey, 1);
            if (stage == 1 && EditorApplication.isPlaying)
            {
                SessionState.SetInt(StageKey, 2);
                SessionState.SetFloat(StartKey, (float)EditorApplication.timeSinceStartup);
                EditorApplication.isPlaying = false;
            }
            else Finish(1);
            return;
        }
        if (stage == 1)
        {
            if (!EditorApplication.isPlaying) return;
            if (!playSeen) { playSeen = true; startRealtime = Time.realtimeSinceStartupAsDouble; return; }
            if (!routineStarted)
            {
                if (Time.realtimeSinceStartupAsDouble - startRealtime < WarmupSeconds) return;
                routineStarted = true;
                stack.Clear();
                stack.Push(Execute());
            }
            bool more;
            try { more = Advance(); }
            catch (Exception e)
            {
                Debug.LogError("[LedLinkCheck] FAIL exception: " + e);
                SessionState.SetInt(CodeKey, 1);
                more = false;
            }
            if (!more)
            {
                SessionState.SetInt(StageKey, 2);
                SessionState.SetFloat(StartKey, (float)EditorApplication.timeSinceStartup);
                EditorApplication.isPlaying = false;
            }
        }
        else if (stage == 2)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            Finish(SessionState.GetInt(CodeKey, 1));
        }
    }

    private static bool Advance()
    {
        while (stack.Count > 0)
        {
            var top = stack.Peek();
            if (!top.MoveNext()) { stack.Pop(); continue; }
            var nested = top.Current as IEnumerator;
            if (nested != null) { stack.Push(nested); continue; }
            return true;
        }
        return false;
    }

    private static void Finish(int code)
    {
        EditorApplication.update -= Poll;
        SessionState.EraseInt(StageKey);
        SessionState.EraseFloat(StartKey);
        SessionState.EraseInt(CodeKey);
        Debug.Log("[LedLinkCheck] exit " + code);
        if (Application.isBatchMode) EditorApplication.Exit(code);
    }

    private static void Fail(string msg)
    {
        failures++;
        Debug.LogError("[LedLinkCheck] FAIL " + msg);
    }

    private const double FrameWaitTimeoutSeconds = 30.0;

    // Waits for n player frames (Time.frameCount advances once per rendered frame, unlike EditorApplication.update callbacks) so
    // ControlRoom3DBinder.Update has run before the LED materials are read. The timeout keeps a stalled player from hanging the check.
    private static IEnumerator Frames(int n)
    {
        int target = Time.frameCount + n;
        double deadline = EditorApplication.timeSinceStartup + FrameWaitTimeoutSeconds;
        while (Time.frameCount < target)
        {
            if (EditorApplication.timeSinceStartup > deadline)
            {
                Fail("settle: Time.frameCount did not advance by " + n + " frames within " + FrameWaitTimeoutSeconds + " s");
                yield break;
            }
            yield return null;
        }
    }

    private static IEnumerator Execute()
    {
        failures = 0;
        baseline.Clear();
        bridge = UnityEngine.Object.FindAnyObjectByType<PlantBridge>();
        var binder = UnityEngine.Object.FindAnyObjectByType<ControlRoom3DBinder>();
        if (bridge == null || bridge.Sim == null || binder == null)
        {
            Fail("setup: PlantBridge " + (bridge != null) + " sim " + (bridge != null && bridge.Sim != null) + " binder " + (binder != null));
            SessionState.SetInt(CodeKey, 1);
            yield break;
        }
        bridge.enabled = false;
        oracle = PanelLamps.Build(RuntimeInventoryStore.Inventory);

        var green = new Dictionary<string, Renderer>();
        var amber = new Dictionary<string, Renderer>();
        foreach (var r in binder.GetComponentsInChildren<Renderer>(true))
        {
            string n = r.gameObject.name;
            if (n.StartsWith(ControlRoom3DBinder.LinkAmberPrefix, StringComparison.Ordinal)) amber[n.Substring(ControlRoom3DBinder.LinkAmberPrefix.Length)] = r;
            else if (n.StartsWith(ControlRoom3DBinder.LinkGreenPrefix, StringComparison.Ordinal)) green[n.Substring(ControlRoom3DBinder.LinkGreenPrefix.Length)] = r;
        }
        if (green.Count != oracle.Count || amber.Count != oracle.Count)
            Fail("link LED meshes: " + green.Count + " green, " + amber.Count + " amber, expected " + oracle.Count + " panels");
        for (int i = 0; i < oracle.Count; i++)
            if (!green.ContainsKey(oracle.KeyOf(i)) || !amber.ContainsKey(oracle.KeyOf(i))) Fail("no LED mesh pair for panel " + oracle.KeyOf(i));
        if (oracle.TryIndexOf(Pressurizer) < 0) Fail("setup: panel " + Pressurizer + " is missing from the runtime inventory, so the heater phases test nothing");

        lock (bridge.SimLock)
        {
            bridge.Sim.LoadScenarioPreset(RoundTripPlan.FullPower);
            if (bridge.Sim.Clock.Paused) bridge.Sim.EnqueueIntent(PlantIntent.ResumeClock("ledlink-setup"));
            bridge.Sim.EnqueueIntent(PlantIntent.SetHeaters(0.5, "ledlink-setup"));
            bridge.Sim.Tick();
        }
        yield return Frames(SettleFrames);
        Check("heater on", green, amber, false, true);

        lock (bridge.SimLock)
        {
            bridge.Sim.EnqueueIntent(PlantIntent.SetHeaters(0.0, "ledlink-heater-off"));
            bridge.Sim.Tick();
        }
        yield return Frames(SettleFrames);
        Check("heater off", green, amber, true, false);

        lock (bridge.SimLock)
        {
            bridge.Sim.EnqueueIntent(PlantIntent.SetHeaters(0.5, "ledlink-heater-on"));
            bridge.Sim.Tick();
        }
        yield return Frames(SettleFrames);
        Check("heater back on", green, amber, false, false);

        Debug.Log("[LedLinkCheck] " + (failures == 0 ? "OK" : "FAIL " + failures));
        SessionState.SetInt(CodeKey, failures != 0 ? 1 : 0);
    }

    private static bool IsLit(Renderer r, string litName)
    {
        return r != null && r.sharedMaterial != null && r.sharedMaterial.name == litName;
    }

    // pressurizerAlarm: whether the scenario must leave the pressurizer panel in alarm. recordBaseline: remember every panel's state; later phases
    // require every other panel to keep it (the heater touches only the pressurizer's lamp).
    private static void Check(string phase, Dictionary<string, Renderer> green, Dictionary<string, Renderer> amber, bool pressurizerAlarm, bool recordBaseline)
    {
        PlantSnapshot snap;
        lock (bridge.SimLock) { snap = bridge.Sim.CaptureSnapshot(); }
        var ctx = LampContext.Default;
        var sb = new StringBuilder();
        bool pressurizerChecked = false;
        for (int i = 0; i < oracle.Count; i++)
        {
            string key = oracle.KeyOf(i);
            bool alarm = oracle.AnyAlarm(i, snap, ctx);
            if (key == Pressurizer && alarm != pressurizerAlarm) Fail(phase + ": pressurizer alarm is " + alarm + ", expected " + pressurizerAlarm);
            if (recordBaseline) baseline[key] = alarm;
            else if (key != Pressurizer && baseline.ContainsKey(key) && baseline[key] != alarm) Fail(phase + ": panel " + key + " changed state though only the heater moved");
            Renderer g, a;
            if (!green.TryGetValue(key, out g) || !amber.TryGetValue(key, out a)) continue;
            bool gLit = IsLit(g, ControlRoom3DBinder.LedGreenLitName), aLit = IsLit(a, ControlRoom3DBinder.LedAmberLitName);
            if (key == Pressurizer) pressurizerChecked = true;
            if (gLit == alarm) Fail(phase + ": " + key + " green " + (gLit ? "lit" : "dark") + " but alarm=" + alarm);
            if (aLit != alarm) Fail(phase + ": " + key + " amber " + (aLit ? "lit" : "dark") + " but alarm=" + alarm);
            sb.Append(key).Append(alarm ? "=AMBER " : "=green ");
        }
        if (!pressurizerChecked) Fail(phase + ": the pressurizer LED pair was never checked");
        Debug.Log("[LedLinkCheck] " + phase + ": " + sb);
    }
}
#endif
