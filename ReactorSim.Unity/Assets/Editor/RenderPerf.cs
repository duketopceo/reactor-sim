#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using Unity.Profiling;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using ReactorSim;
using ReactorSim.View3D;

// Render-cost probe (world rework KTD10). Enters play mode with graphics like RoomRender, and for every RenderViewCatalog view
// warms 60 frames then samples 300 while one camera renders that view. Writes <repo>/out/perf/perf-<view>.json (PerfReport):
// CPU frame time p50/p95 (FrameTimingManager, else Time.unscaledDeltaTime) and the Render ProfilerRecorder counters Batches,
// SetPass calls, Draw calls, Triangles and Vertices (median over the sampled frames). A counter that reads 0 or is invalid is
// written as unavailable, never as zero. Batches, SetPass calls and triangles are deterministic per scene and gate; frame time
// on a dev Mac is informational. Other cameras that draw to the screen are switched off for the run so a view measures itself.
//   "<Unity.exe>" -batchmode -projectPath ReactorSim.Unity -executeMethod RenderPerf.Run -logFile out/unity-RenderPerf.log
// Needs a graphics device (no -nographics) and no -quit: the method exits the editor itself with 0 (every JSON written) or 1.
// Log lines: "[RenderPerf] OK <path> ..." / "[RenderPerf] FAIL ...".
[InitializeOnLoad]
public static class RenderPerf
{
    private const string ScenePath = "Assets/Scenes/Bootstrap.unity";
    private const int WarmFrames = 60, SampleFrames = 300;
    private const int Width = 1600, Height = 900;
    private const double WarmupSeconds = 2.0;
    private const double TimeoutSeconds = 900.0;

    private const string StageKey = "ReactorSim_RenderPerf_Stage";   // 0 idle, 1 wait for play + run, 2 wait for exit from play
    private const string StartKey = "ReactorSim_RenderPerf_Start";
    private const string CodeKey = "ReactorSim_RenderPerf_Code";

    // Indices 0..4 are the reported counters; 5..9 feed the derived batch count when "Batches Count" is not offered (Unity 6 has no
    // such counter): batches = unbatched draw calls + static/dynamic/instanced batch groups, i.e. draw calls minus the calls that
    // batching saved. Every part must be valid in a frame, else the frame contributes no batch sample.
    private static readonly string[] CounterNames =
    {
        "Batches Count", "SetPass Calls Count", "Draw Calls Count", "Triangles Count", "Vertices Count",
        "Static Batched Draw Calls Count", "Dynamic Batched Draw Calls Count", "Instanced Batched Draw Calls Count",
        "Static Batches Count", "Dynamic Batches Count", "Instanced Batches Count",
    };
    private const int ColBatches = 0, ColSetPass = 1, ColDraw = 2, ColTris = 3, ColVerts = 4;

    private static bool playSeen;
    private static double startRealtime;
    private static string outDir;
    private static bool allOk = true;

    private static List<RoomRender.NamedView> views;
    private static Action activeCleanup, activeHold;
    private static int viewIndex;
    private static GameObject camGo;
    private static RenderTexture rt;
    private static ProfilerRecorder[] recorders;
    private static List<double>[] counterSamples;
    private static readonly List<double> frameMs = new List<double>(SampleFrames);
    private static readonly FrameTiming[] timing = new FrameTiming[1];
    private static int frameCount, lastFrame;
    private static bool sampling;
    private static readonly List<Camera> disabledCameras = new List<Camera>();
    private static List<Renderer> hiddenCeiling;
    private static HallVisibility hallGate;
    private static Camera hallGateCamera;
    private static bool hallGateWasEnabled, hallWasActive;
    private static GameObject hallRoot;

    static RenderPerf()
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
            if (!File.Exists(ScenePath)) { Fail("scene not found: " + ScenePath); return; }
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            SessionState.SetInt(CodeKey, 0);
            SessionState.SetFloat(StartKey, (float)EditorApplication.timeSinceStartup);
            SessionState.SetInt(StageKey, 1);
            playSeen = false;
            Arm();
            PlayModeGuard.Prepare();
            EditorApplication.isPlaying = true;
        }
        catch (Exception e)
        {
            Fail("could not enter play mode: " + e);
        }
    }

    private static void Poll()
    {
        int stage = SessionState.GetInt(StageKey, 0);
        if (stage == 0) { EditorApplication.update -= Poll; return; }

        double start = SessionState.GetFloat(StartKey, (float)EditorApplication.timeSinceStartup);
        if (EditorApplication.timeSinceStartup - start > TimeoutSeconds)
        {
            Debug.LogError("[RenderPerf] FAIL timed out (stage " + stage + ")");
            EndPlay(1);
            return;
        }

        if (stage == 1)
        {
            if (!EditorApplication.isPlaying) return;
            if (!playSeen)
            {
                playSeen = true;
                startRealtime = Time.realtimeSinceStartupAsDouble;
                return;
            }
            if (views == null)
            {
                if (Time.realtimeSinceStartupAsDouble - startRealtime < WarmupSeconds) return;   // let PlantBridge and the operator initialise
                try { if (!Begin()) { EndPlay(1); return; } }
                catch (Exception e) { Debug.LogError("[RenderPerf] FAIL exception: " + e); EndPlay(1); return; }
            }
            try
            {
                if (!Step()) return;
            }
            catch (Exception e)
            {
                Debug.LogError("[RenderPerf] FAIL exception: " + e);
                allOk = false;
            }
            TearDownView();
            EndPlay(allOk ? 0 : 1);
        }
        else if (stage == 2)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            Finish(SessionState.GetInt(CodeKey, 1));
        }
    }

    private static bool Begin()
    {
        views = new List<RoomRender.NamedView>();
        if (!RoomRender.BuildViews(views)) return false;
        string repoRoot = DesignData.RepoRoot;
        outDir = Path.Combine(repoRoot, "out", "perf");
        Directory.CreateDirectory(outDir);
        foreach (string stale in Directory.GetFiles(outDir, "perf-*.json")) File.Delete(stale);
        viewIndex = 0;
        allOk = true;
        return true;
    }

    // Advances one editor tick. Returns true once every view is done.
    private static bool Step()
    {
        if (viewIndex >= views.Count) return true;
        if (camGo == null) { SetUpView(views[viewIndex]); return false; }
        if (Time.frameCount == lastFrame) return false;   // the player loop has not produced a new frame yet
        lastFrame = Time.frameCount;
        frameCount++;
        if (activeHold != null) activeHold();   // plant-state views keep their state through warm-up and sampling
        if (!sampling)
        {
            if (frameCount >= WarmFrames) { sampling = true; frameCount = 0; frameMs.Clear(); }
            return false;
        }
        frameMs.Add(CpuFrameMs());
        for (int i = 0; i < recorders.Length; i++)
            counterSamples[i].Add(recorders[i].Valid ? recorders[i].LastValue : -1.0);
        if (frameCount < SampleFrames) return false;

        WriteReport(views[viewIndex].name);
        TearDownView();
        viewIndex++;
        return viewIndex >= views.Count;
    }

    private static void SetUpView(RoomRender.NamedView nv)
    {
        Debug.Log("[RenderPerf] view " + nv.name);
        // Only cameras that draw to the screen are switched off; render-texture cameras (CRT pages, mimic panels) keep running.
        disabledCameras.Clear();
        foreach (var c in Camera.allCameras)
            if (c.enabled && c.targetTexture == null) { c.enabled = false; disabledCameras.Add(c); }

        hallRoot = HallVisibility.FindHall();
        hallGate = UnityEngine.Object.FindAnyObjectByType<HallVisibility>();
        hallWasActive = hallRoot != null && hallRoot.activeSelf;
        hallGateWasEnabled = hallGate != null && hallGate.enabled;
        hallGateCamera = hallGate != null ? hallGate.viewCamera : null;

        camGo = new GameObject("RenderPerf_Cam_" + nv.name);
        camGo.transform.SetPositionAndRotation(nv.view.pos, nv.view.rot);
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.05f, 0.05f, 0.08f, 1f);
        cam.nearClipPlane = 0.05f;
        cam.farClipPlane = 500f;
        cam.orthographic = nv.view.ortho;
        if (nv.view.ortho) cam.orthographicSize = nv.view.orthoSize; else cam.fieldOfView = nv.view.fov;
        cam.aspect = (float)Width / Height;
        CameraSetup.Configure(cam);
        // The top view hides the ceiling renderers; the baked occlusion still treats the ceiling as an occluder, so it would cull the room.
        cam.useOcclusionCulling = !nv.hideCeiling;
        rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
        cam.targetTexture = rt;

        // The hall gate decides from the camera it follows; a view that does not look through the window (the deck) forces the hall on.
        if (hallGate != null)
        {
            if (nv.name == "hall-deck" || nv.name.StartsWith("hall-deck-", StringComparison.Ordinal)) { hallGate.enabled = false; if (hallRoot != null) hallRoot.SetActive(true); }
            else hallGate.viewCamera = cam;
        }
        hiddenCeiling = nv.hideCeiling ? HideCeiling() : null;
        activeCleanup = nv.cleanup;   // assigned first so a prepare that throws part-way still gets its cleanup
        if (nv.prepare != null) nv.prepare();   // the crew view places its avatars so their cost is measured
        activeHold = nv.hold;

        recorders = new ProfilerRecorder[CounterNames.Length];
        counterSamples = new List<double>[CounterNames.Length];
        for (int i = 0; i < CounterNames.Length; i++)
        {
            counterSamples[i] = new List<double>(SampleFrames);
            try { recorders[i] = ProfilerRecorder.StartNew(ProfilerCategory.Render, CounterNames[i]); }
            catch (Exception) { }
        }
        frameCount = 0;
        lastFrame = Time.frameCount;
        sampling = false;
    }

    private static void TearDownView()
    {
        if (recorders != null) foreach (var r in recorders) if (r.Valid) r.Dispose();
        recorders = null;
        if (hiddenCeiling != null) foreach (var r in hiddenCeiling) if (r != null) r.enabled = true;
        hiddenCeiling = null;
        activeHold = null;
        if (activeCleanup != null) { activeCleanup(); activeCleanup = null; }
        if (hallGate != null)
        {
            hallGate.enabled = hallGateWasEnabled;
            hallGate.viewCamera = hallGateCamera;
            if (hallRoot != null) hallRoot.SetActive(hallWasActive);
        }
        foreach (var c in disabledCameras) if (c != null) c.enabled = true;
        disabledCameras.Clear();
        if (camGo != null)
        {
            var c = camGo.GetComponent<Camera>();
            if (c != null) c.targetTexture = null;
            UnityEngine.Object.Destroy(camGo);
            camGo = null;
        }
        if (rt != null) { rt.Release(); UnityEngine.Object.Destroy(rt); rt = null; }
        sampling = false;
    }

    private static List<Renderer> HideCeiling()
    {
        return CeilingPart.HideRenderers();
    }

    private static double CpuFrameMs()
    {
        FrameTimingManager.CaptureFrameTimings();
        if (FrameTimingManager.GetLatestTimings(1, timing) > 0 && timing[0].cpuFrameTime > 0.0) return timing[0].cpuFrameTime;
        return Time.unscaledDeltaTime * 1000.0;
    }

    // Median of the sampled frames; a counter that never reported, or whose median is not positive, is unavailable.
    private static PerfValue Counter(List<double> samples)
    {
        var valid = new List<double>();
        foreach (double s in samples) if (s >= 0.0) valid.Add(s);
        if (valid.Count == 0) return PerfValue.Unavailable;
        double median = CaptureMath.Percentile(valid, 50);
        return median > 0.0 ? PerfValue.Of(median) : PerfValue.Unavailable;
    }

    // Per-frame batch count: the native counter when it reports, else the derived figure described at CounterNames.
    private static List<double> BatchSamples()
    {
        var result = new List<double>(counterSamples[0].Count);
        for (int f = 0; f < counterSamples[0].Count; f++)
        {
            double native = counterSamples[ColBatches][f];
            if (native > 0.0) { result.Add(native); continue; }
            double draw = counterSamples[ColDraw][f];
            bool ok = draw >= 0.0;
            for (int i = 5; i < CounterNames.Length && ok; i++) ok = counterSamples[i][f] >= 0.0;
            if (!ok) { result.Add(-1.0); continue; }
            double saved = counterSamples[5][f] + counterSamples[6][f] + counterSamples[7][f];
            double groups = counterSamples[8][f] + counterSamples[9][f] + counterSamples[10][f];
            result.Add(draw - saved + groups);
        }
        return result;
    }

    // One line per view with the raw recorder evidence behind the batch figure: frames, frames whose recorders were all valid,
    // frames where the native counter reported, frames whose derived figure was not positive, and the draw/saved/groups ranges.
    private static void LogDiagnostics(string name)
    {
        int n = counterSamples[0].Count, invalid = 0, native = 0, collapsed = 0;
        double dMin = double.MaxValue, dMax = -1, sMin = double.MaxValue, sMax = -1, gMin = double.MaxValue, gMax = -1;
        for (int f = 0; f < n; f++)
        {
            if (counterSamples[ColBatches][f] > 0.0) native++;
            double draw = counterSamples[ColDraw][f];
            bool ok = draw >= 0.0;
            for (int i = 5; i < CounterNames.Length && ok; i++) ok = counterSamples[i][f] >= 0.0;
            if (!ok) { invalid++; continue; }
            double saved = counterSamples[5][f] + counterSamples[6][f] + counterSamples[7][f];
            double groups = counterSamples[8][f] + counterSamples[9][f] + counterSamples[10][f];
            if (draw - saved + groups <= 0.0) collapsed++;
            dMin = Math.Min(dMin, draw); dMax = Math.Max(dMax, draw);
            sMin = Math.Min(sMin, saved); sMax = Math.Max(sMax, saved);
            gMin = Math.Min(gMin, groups); gMax = Math.Max(gMax, groups);
        }
        Debug.Log("[RenderPerf] diag " + name + " frames=" + n + " invalid=" + invalid + " native=" + native + " derivedNonPositive=" + collapsed
            + " draw=" + dMin + ".." + dMax + " saved=" + sMin + ".." + sMax + " groups=" + gMin + ".." + gMax);
    }

    private static void WriteReport(string name)
    {
        var report = new PerfReport
        {
            View = name,
            Frames = frameMs.Count,
            FrameMsP50 = frameMs.Count > 0 ? PerfValue.Of(Math.Round(CaptureMath.Percentile(frameMs, 50), 3)) : PerfValue.Unavailable,
            FrameMsP95 = frameMs.Count > 0 ? PerfValue.Of(Math.Round(CaptureMath.Percentile(frameMs, 95), 3)) : PerfValue.Unavailable,
            Batches = Counter(BatchSamples()),
            SetPassCalls = Counter(counterSamples[ColSetPass]),
            DrawCalls = Counter(counterSamples[ColDraw]),
            Triangles = Counter(counterSamples[ColTris]),
            Vertices = Counter(counterSamples[ColVerts]),
        };
        LogDiagnostics(name);
        string path = Path.Combine(outDir, "perf-" + name + ".json");
        File.WriteAllText(path, report.ToJson());
        // The gating counters must exist, or the baseline would compare against nothing. A counter the baseline lists as report_only
        // for this view is informational: it is still written, but its absence cannot fail the run.
        var missing = PerfBudget.GatingUnavailable(report, PerfBudgetCheck.ReportOnlyFor(name));
        if (missing.Count > 0)
        {
            Debug.LogError("[RenderPerf] FAIL " + name + ": a gating counter (" + string.Join(", ", missing) + ") is unavailable");
            allOk = false;
            return;
        }
        Debug.Log("[RenderPerf] OK " + path + " batches=" + report.Batches.Value + " setpass=" + report.SetPassCalls.Value
            + " tris=" + report.Triangles.Value + " p95ms=" + (report.FrameMsP95.Available ? report.FrameMsP95.Value.ToString("F2") : "n/a"));
    }

    private static void EndPlay(int code)
    {
        SessionState.SetInt(CodeKey, code);
        if (EditorApplication.isPlaying)
        {
            SessionState.SetInt(StageKey, 2);
            SessionState.SetFloat(StartKey, (float)EditorApplication.timeSinceStartup);
            EditorApplication.isPlaying = false;
        }
        else Finish(code);
    }

    private static void Fail(string msg)
    {
        Debug.LogError("[RenderPerf] FAIL " + msg);
        Finish(1);
    }

    private static void Finish(int code)
    {
        EditorApplication.update -= Poll;
        SessionState.EraseInt(StageKey);
        SessionState.EraseFloat(StartKey);
        SessionState.EraseInt(CodeKey);
        Debug.Log("[RenderPerf] exit " + code);
        if (Application.isBatchMode) EditorApplication.Exit(code);
    }
}
#endif
