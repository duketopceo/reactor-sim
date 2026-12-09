#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using ReactorSim;
using ReactorSim.View3D;

// Renders the control room from named viewpoints IN PLAY MODE (so PlantBridge, CRT pages and the operator have
// initialised) and writes <repo>/out/render/unity-<name>.png (1600x900, or ROOM_RENDER_SIZE=WxH / -roomRenderSize WxH). KTD7: this is the render the gates trust.
//   "<Unity.exe>" -batchmode -projectPath ReactorSim.Unity -executeMethod RoomRender.Run -logFile out/unity-RoomRender.log
// Needs a graphics device: do NOT pass -nographics. Do NOT pass -quit either: the work finishes asynchronously
// (play mode), and the method exits the editor itself with 0 (all PNGs good) or 1 (any failure).
// Views come from RenderViewCatalog: seat, stand, top, window-seat, window-stand and hall-deck (route.deck_rim), plus nine plant-state views (<base>-shutdown, -half-power, -scram); a view whose chunk
// root is missing fails the run. Anchors: CAM_Seat_A1, CAM_Stand_Center, CAM_Top. When NONE exist (today's room) fixed viewpoints computed from
// the ControlRoom renderers' bounds are used; when some exist and one is missing the run fails naming it.
// Log lines: "[RoomRender] OK <path> <bytes>" / "[RoomRender] FAIL ...".
[InitializeOnLoad]
public static class RoomRender
{
    private const string ScenePath = "Assets/Scenes/Bootstrap.unity";
    // Size defaults to 1600x900; ROOM_RENDER_SIZE=1920x1080 (or the flag -roomRenderSize 1920x1080) renders at another size, for review captures.
    private static readonly int Width = EnvSize(0, 1600), Height = EnvSize(1, 900);
    private const double WarmupSeconds = 2.0;
    private const double TimeoutSeconds = 180.0;

    // Entering/leaving play mode reloads the domain and drops the update subscription; SessionState survives it,
    // so the state machine is re-armed from the static constructor (same trick as TmpBootstrap).
    private const string StageKey = "ReactorSim_RoomRender_Stage";   // 0 idle, 1 wait for play + warm-up, 2 wait for exit from play
    private const string StartKey = "ReactorSim_RoomRender_Start";
    private const string CodeKey = "ReactorSim_RoomRender_Code";

    private static readonly string[] Anchors = { "CAM_Seat_A1", "CAM_Stand_Center", "CAM_Top" };
    private static readonly string[] Names = { "seat", "stand", "top" };

    private static bool playSeen;
    private static int startFrame;
    private static double startRealtime;

    private static int EnvSize(int part, int fallback)
    {
        string text = Environment.GetEnvironmentVariable("ROOM_RENDER_SIZE") ?? "";
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "-roomRenderSize") text = args[i + 1];   // same thing as a player-style flag
        string[] wh = text.Split('x');
        return wh.Length == 2 && int.TryParse(wh[part], out int n) && n >= 320 && n <= 4096 ? n : fallback;
    }

    static RoomRender()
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
            if (!File.Exists(ScenePath))
            {
                Fail("scene not found: " + ScenePath);
                return;
            }
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            SessionState.SetInt(CodeKey, 0);
            SessionState.SetFloat(StartKey, (float)EditorApplication.timeSinceStartup);
            SessionState.SetInt(StageKey, 1);
            playSeen = false;
            Arm();
            PlayModeGuard.Prepare();   // no script compile / domain reload after Awake (it would null runtime state)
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
            Debug.LogError("[RoomRender] FAIL timed out (stage " + stage + ")");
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
            // Only "playing" gates the run: PlayModeGuard defers recompiles until play ends, so a pending compile can
            // no longer reload the domain mid-check, but it keeps isCompiling true for the whole session.
            if (!EditorApplication.isPlaying) return;
            if (!playSeen)
            {
                playSeen = true;
                startFrame = Time.frameCount;
                startRealtime = Time.realtimeSinceStartupAsDouble;
                return;
            }
            // Wall-clock warmup only: in batchmode play mode the player loop may tick slowly or not at all,
            // so the frame count is logged as a diagnostic rather than waited on.
            if (Time.realtimeSinceStartupAsDouble - startRealtime < WarmupSeconds)
                return;
            var bridge = UnityEngine.Object.FindAnyObjectByType<PlantBridge>();
            Debug.Log("[RoomRender] play mode frames=" + (Time.frameCount - startFrame)
                + " sim=" + (bridge != null && bridge.Sim != null ? "ticks " + bridge.Sim.SessionTick : "none"));

            int code;
            try { code = RenderAll() ? 0 : 1; }
            catch (Exception e) { Debug.LogError("[RoomRender] FAIL exception: " + e); code = 1; }
            SessionState.SetInt(CodeKey, code);
            SessionState.SetInt(StageKey, 2);
            SessionState.SetFloat(StartKey, (float)EditorApplication.timeSinceStartup);
            EditorApplication.isPlaying = false;
        }
        else if (stage == 2)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            Finish(SessionState.GetInt(CodeKey, 1));
        }
    }

    private static void Fail(string msg)
    {
        Debug.LogError("[RoomRender] FAIL " + msg);
        Finish(1);
    }

    private static void Finish(int code)
    {
        EditorApplication.update -= Poll;
        SessionState.EraseInt(StageKey);
        SessionState.EraseFloat(StartKey);
        SessionState.EraseInt(CodeKey);
        Debug.Log("[RoomRender] exit " + code);
        if (Application.isBatchMode) EditorApplication.Exit(code);
    }

    internal struct View
    {
        public Vector3 pos;
        public Quaternion rot;
        public bool ortho;
        public float orthoSize;
        public float fov;
    }

    internal struct NamedView
    {
        public string name;
        public View view;
        public bool hideCeiling;
        public int cullingMask;           // 0 = the operator camera's mask (no head or torso of the local body)
        public Action prepare, cleanup;   // runs around the render of this view (the crew view places its avatars)
        public Action hold;               // plant-state views: re-applies the state each sampled frame (RenderPerf); null otherwise
    }

    // The scene root a catalog view needs (ControlRoom, ReactorHall, later wing roots). Inactive roots count: HallVisibility
    // switches the hall off whenever the window is out of frame.
    internal static bool RootExists(string rootName)
    {
        var scene = SceneManager.GetActiveScene();
        foreach (var root in scene.GetRootGameObjects())
            if (root.name == rootName) return true;
        return false;
    }

    // Resolves every RenderViewCatalog view to a camera pose. False (with an error logged) when a chunk root or anchor is missing,
    // so a render never silently produces an empty image. Order: control-room views, then window views, then route-derived views.
    internal static bool BuildViews(List<NamedView> result)
    {
        var missingRoots = RenderViewCatalog.Resolve(RootExists);
        if (missingRoots.Count > 0)
        {
            Debug.LogError("[RoomRender] FAIL missing chunk root for view(s): " + string.Join(", ", missingRoots.ToArray()));
            return false;
        }

        var anchors = new Transform[Anchors.Length];
        var present = new List<string>();
        var missing = new List<string>();
        for (int i = 0; i < Anchors.Length; i++)
        {
            anchors[i] = FindInScene(Anchors[i]);
            if (anchors[i] != null) present.Add(Anchors[i]); else missing.Add(Anchors[i]);
        }
        if (present.Count > 0 && missing.Count > 0)
        {
            Debug.LogError("[RoomRender] FAIL missing camera anchor(s): " + string.Join(", ", missing.ToArray()));
            return false;
        }
        bool fallback = present.Count == 0;
        if (fallback)
            Debug.Log("[RoomRender] no CAM_* anchors in the scene; using fixed viewpoints from the ControlRoom bounds");

        bool ok = true;
        var baseViews = new View?[2];
        for (int i = 0; i < Anchors.Length; i++)
        {
            View view;
            if (fallback)
            {
                if (!TryFallbackView(Names[i], out view))
                {
                    Debug.LogError("[RoomRender] FAIL " + Names[i] + ": no ControlRoom renderers to frame");
                    ok = false;
                    continue;
                }
            }
            else
            {
                view = new View { pos = anchors[i].position, rot = anchors[i].rotation, fov = 60f };
                var ac = anchors[i].GetComponent<Camera>();
                if (ac != null) { view.fov = ac.fieldOfView; view.ortho = ac.orthographic; view.orthoSize = ac.orthographicSize; }
            }
            if (i < 2) baseViews[i] = view;   // seat and stand positions seed the window views below
            Debug.Log($"[RoomRender] view {Names[i]} pos={view.pos} forward={view.rot * Vector3.forward} fov={view.fov} ortho={view.ortho}");
            // The top view looks down through the roof: hide the ceiling slab and fixtures the way render_room.py does.
            result.Add(new NamedView { name = Names[i], view = view, hideCeiling = Names[i] == "top" });
        }
        if (!AddWindowViews(baseViews, result)) ok = false;
        if (!AddRouteViews(result)) ok = false;
        if (!AddCrewView(result)) ok = false;
        if (!AddHandsViews(baseViews, result)) ok = false;
        if (!AddStateViews(result)) ok = false;
        return ok;
    }

    private static bool RenderAll()
    {
        var views = new List<NamedView>();
        bool ok = BuildViews(views);

        string repoRoot = DesignData.RepoRoot;
        string outDir = Path.Combine(repoRoot, "out", "render");
        Directory.CreateDirectory(outDir);

        foreach (var nv in views)
        {
            string path = Path.Combine(outDir, "unity-" + nv.name + ".png");
            var hidden = nv.hideCeiling ? HideCeiling() : null;
            try
            {
                if (nv.prepare != null) nv.prepare();
                if (!RenderView(nv.view, path, nv.name, nv.cullingMask, !nv.hideCeiling)) ok = false;
            }
            finally
            {
                if (hidden != null) foreach (var r in hidden) r.enabled = true;
                if (nv.cleanup != null) nv.cleanup();
            }
        }
        if (!LowTierLitCheck(views)) ok = false;
        return ok;
    }

    // Every scene light is a Point light, so a tier that disables additional lights renders ambient only. Renders the seat view at the
    // top and the bottom quality level and fails when the bottom one is much darker. Floor is a ratio to the Ultra frame, so it tracks the
    // scene rather than a magic number; the measured ratio is logged on every run. Measured: 1.01 to 1.03 with per-vertex lights, 0.80 with additional lights Disabled, so 0.9 separates them.
    internal const double MinLowTierLuminanceRatio = 0.9;
    private static double lastMeanLuminance;

    private static bool LowTierLitCheck(List<NamedView> views)
    {
        NamedView? seat = null;
        foreach (var nv in views) if (nv.name == "seat") { seat = nv; break; }
        if (seat == null) { Debug.LogError("[RoomRender] FAIL low-tier lit check: no seat view"); return false; }
        NamedView? win = null;
        foreach (var nv in views) if (nv.name == "window-seat") { win = nv; break; }
        if (win == null) { Debug.LogError("[RoomRender] FAIL low-tier strip check: no window-seat view"); return false; }
        var deskEdge = FindInScene("DeskEdge_reactor_nuclear_boron");
        var deskR = deskEdge != null ? deskEdge.GetComponent<Renderer>() : null;
        if (deskR == null) { Debug.LogError("[RoomRender] FAIL low-tier strip check: no DeskEdge_reactor_nuclear_boron in the scene"); return false; }
        View deskView = seat.Value.view;
        Vector3 toDesk = deskR.bounds.center - deskView.pos;
        deskView.rot = toDesk.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(toDesk.normalized, Vector3.up) : deskView.rot;
        deskView.ortho = false;
        deskView.fov = 60f;
        int prev = QualitySettings.GetQualityLevel();
        int top = QualitySettings.names.Length - 1;
        string dir = Path.Combine(DesignData.RepoRoot, "out", "render");
        double hi, lo;
        try
        {
            QualitySettings.SetQualityLevel(top, true);
            if (!RenderView(seat.Value.view, Path.Combine(dir, "unity-seat-tier-top.png"), "seat-tier-top", seat.Value.cullingMask)) return false;
            hi = lastMeanLuminance;
            QualitySettings.SetQualityLevel(0, true);
            if (!RenderView(seat.Value.view, Path.Combine(dir, "unity-seat-tier-low.png"), "seat-tier-low", seat.Value.cullingMask)) return false;
            lo = lastMeanLuminance;
            // The seat frame holds neither the window nor a desk edge, so the strip hue check (R2, AE1) renders the window-seat view for the window strip and
            // a seat view aimed at a desk edge for the desk strip, each on both no-post tiers (Very Low, Low).
            for (int level = 0; level <= 1; level++)
            {
                QualitySettings.SetQualityLevel(level, true);
                string suffix = level == 0 ? "verylow" : "low";
                if (!RenderView(win.Value.view, Path.Combine(dir, "unity-window-seat-tier-" + suffix + ".png"), "window-seat-tier-" + suffix, win.Value.cullingMask)) return false;
                if (!RenderView(deskView, Path.Combine(dir, "unity-desk-seat-tier-" + suffix + ".png"), "desk-seat-tier-" + suffix, seat.Value.cullingMask)) return false;
            }
        }
        finally { QualitySettings.SetQualityLevel(prev, true); }
        double ratio = hi > 0 ? lo / hi : 0;
        bool ok = hi > 0.02 && ratio >= MinLowTierLuminanceRatio;
        Debug.Log("[RoomRender] lowtier seat meanLuma " + QualitySettings.names[0] + "=" + lo.ToString("F4") + " " + QualitySettings.names[top] + "=" + hi.ToString("F4")
            + " ratio=" + ratio.ToString("F3") + " min=" + MinLowTierLuminanceRatio.ToString("F2") + (ok ? " OK" : " FAIL"));
        if (!ok) Debug.LogError("[RoomRender] FAIL lowest quality tier renders the seat view unlit (ratio " + ratio.ToString("F3") + ")");
        return ok;
    }

    // One frame's pixels, read once per render: RGB24 bytes, bottom row first, with the size they were rendered at.
    private struct Frame
    {
        public byte[] rgb; public int width, height;
        public static Frame Read(Texture2D tex)
        {
            return new Frame { rgb = tex.GetRawTextureData(), width = tex.width, height = tex.height };
        }
        public int PixelCount { get { return width * height; } }
    }

    private static double MeanLuminance(Frame f)
    {
        int n = f.PixelCount;
        double sum = 0;
        for (int i = 0; i < n; i++) sum += (0.2126 * f.rgb[i * 3] + 0.7152 * f.rgb[i * 3 + 1] + 0.0722 * f.rgb[i * 3 + 2]) / 255.0;
        return n > 0 ? sum / n : 0;
    }

    // Views derived from RouteGraph route points (KTD12). The scene is the room frame turned 180 degrees about the vertical axis (see RenderViewCatalog): Unity position = (-x, h, -y); yaw = heading + 180.
    private static bool AddRouteViews(List<NamedView> result)
    {
        foreach (var def in RenderViewCatalog.Views)
        {
            if (def.RoutePointId == null || def.State != null) continue;
            var v = new View
            {
                pos = new Vector3(def.UnityX, def.UnityY, def.UnityZ),
                rot = Quaternion.Euler(0f, def.UnityYawDeg, 0f),
                fov = 60f,
            };
            Debug.Log($"[RoomRender] view {def.Name} pos={v.pos} forward={v.rot * Vector3.forward} fov={v.fov} route={def.RoutePointId}");
            result.Add(new NamedView { name = def.Name, view = v });
        }
        return true;
    }

    // Plant-state views (KTD9): each reuses the pose of its base view already in the list and loads the plant to its state in prepare.
    private static bool AddStateViews(List<NamedView> result)
    {
        bool ok = true;
        var bases = new List<NamedView>(result);
        foreach (var def in RenderViewCatalog.Views)
        {
            if (def.State == null) continue;
            NamedView? source = null;
            foreach (var b in bases) if (b.name == def.BaseName) source = b;
            if (!source.HasValue)
            {
                Debug.LogError("[RoomRender] FAIL " + def.Name + ": base view " + def.BaseName + " was not built");
                ok = false;
                continue;
            }
            var nv = source.Value;
            nv.name = def.Name;
            ReactorViewRender.Attach(ref nv, def.State);
            Debug.Log($"[RoomRender] view {def.Name} pos={nv.view.pos} forward={nv.view.rot * Vector3.forward} fov={nv.view.fov} state={def.State}");
            result.Add(nv);
        }
        return ok;
    }

    // World rework U4: the crew view. Two avatars (tint slots 1 and 2) stand at STAND_primary and STAND_safety, turned toward a
    // camera that looks at them from inside the stand arc, eye height 1.5 m. The avatars exist only while this view renders.
    // Control-room polish U6: crew-back is the same camera with both avatars turned away, so the back of the model is inspected too.
    private static bool AddCrewView(List<NamedView> result)
    {
        var spawner = CrewAvatarSpawner.Find();
        var centre = FindInScene("STAND_Center");
        var a = FindInScene(OperatorMath.StandAnchorForKey(2));
        var b = FindInScene(OperatorMath.StandAnchorForKey(3));
        if (spawner == null || spawner.template == null || centre == null || a == null || b == null)
        {
            Debug.LogError("[RoomRender] FAIL crew view: needs the CrewAvatars template and the STAND_Center, STAND_primary and STAND_safety anchors (rebuild with ReactorSim > Build Phase-2 Scene)");
            return false;
        }
        Vector3 mid = (a.position + b.position) * 0.5f;
        Vector3 outward = mid - centre.position;
        outward.y = 0f;
        outward = outward.sqrMagnitude > 1e-4f ? outward.normalized : Vector3.forward;
        Vector3 camPos = mid - outward * 3.2f;
        camPos.y = a.position.y + 1.5f;
        Vector3 target = mid + Vector3.up * 0.95f;
        var v = new View { pos = camPos, rot = Quaternion.LookRotation((target - camPos).normalized, Vector3.up), fov = 60f };
        Debug.Log($"[RoomRender] view crew pos={v.pos} forward={v.rot * Vector3.forward} fov={v.fov} stands={a.name},{b.name}");
        result.Add(CrewViewOf("crew", v, spawner, a, b, camPos, 0f));
        result.Add(CrewViewOf("crew-back", v, spawner, a, b, camPos, 180f));
        return true;
    }

    private static NamedView CrewViewOf(string name, View v, CrewAvatarSpawner spawner, Transform a, Transform b, Vector3 camPos, float extraYawDeg)
    {
        var placed = new List<GameObject>();
        return new NamedView
        {
            name = name,
            view = v,
            // Remote avatars sit on the default layer; the local body (both its layers) stays out of this picture.
            cullingMask = ~((1 << CrewAvatarPoseModel.LocalBodyHiddenLayer) | (1 << CrewAvatarPoseModel.LocalBodyLimbsLayer)),
            prepare = () =>
            {
                Transform[] stands = { a, b };
                for (int i = 0; i < 2; i++)
                {
                    Vector3 toCam = camPos - stands[i].position;
                    float yaw = Mathf.Atan2(toCam.x, toCam.z) * Mathf.Rad2Deg + extraYawDeg;
                    var avatar = spawner.Place("RenderCrew_" + name + "_" + i, stands[i].position, yaw, i + 1);
                    if (avatar != null) placed.Add(avatar.gameObject);
                }
            },
            cleanup = () =>
            {
                foreach (var go in placed) if (go != null) { go.SetActive(false); UnityEngine.Object.Destroy(go); }
                placed.Clear();
            },
        };
    }

    // Control-room polish U7: first-person hands. A local-body avatar (head, hat and torso on the hidden layer, hands and forearms on the limbs layer)
    // is placed at the seat with the seat camera, so the render shows exactly what the operator sees. hands-seat is the seat view itself, hands-down
    // looks 30 degrees lower, and hands-reach raises the right arm toward the view centre. The live operator body is hidden meanwhile so the two never overlap.
    // The side reach views turn the camera and the reach target by the same azimuth (the runtime clamp CrewAvatarPoseModel.MaxReachYawDeg is 40 degrees).
    private static readonly (string name, float pitchDeg, float reach, float azimuthDeg)[] HandsViews =
    {
        ("hands-seat", 0f, 0f, 0f), ("hands-down", 30f, 0f, 0f), ("hands-reach", 12f, 1f, 0f),
        ("hands-reach-left", 12f, 1f, -40f), ("hands-reach-right", 12f, 1f, 40f),
    };

    private static bool AddHandsViews(View?[] baseViews, List<NamedView> result)
    {
        var spawner = CrewAvatarSpawner.Find();
        if (!baseViews[0].HasValue || spawner == null || spawner.template == null)
        {
            Debug.LogError("[RoomRender] FAIL hands views: needs the CrewAvatars template and the seat view");
            return false;
        }
        View seat = baseViews[0].Value;
        foreach (var def in HandsViews)
        {
            var v = seat;
            v.rot = seat.rot * Quaternion.Euler(def.pitchDeg, def.azimuthDeg, 0f);
            GameObject body = null;
            var hiddenLive = new List<GameObject>();
            float reach = def.reach;
            float azimuth = def.azimuthDeg;
            string label = def.name;
            Debug.Log($"[RoomRender] view {label} pos={v.pos} forward={v.rot * Vector3.forward} fov={v.fov} reach={reach} azimuth={azimuth}");
            result.Add(new NamedView
            {
                name = label,
                view = v,
                prepare = () =>
                {
                    foreach (var live in UnityEngine.Object.FindObjectsByType<CrewAvatar>(FindObjectsSortMode.None))
                        if (live.name == "OperatorBodyModel" && live.gameObject.activeSelf) { live.gameObject.SetActive(false); hiddenLive.Add(live.gameObject); }
                    var avatar = CrewAvatar.Create(spawner.template, "RenderBody_" + label, spawner.transform);
                    if (avatar == null) return;
                    body = avatar.gameObject;
                    avatar.SetTint(CrewAvatarPoseModel.TintFor(0));
                    avatar.AssignLocalBodyLayers();
                    body.transform.position = new Vector3(seat.pos.x, seat.pos.y - OperatorMath.SeatedEyeHeight, seat.pos.z);
                    body.transform.rotation = Quaternion.Euler(0f, seat.rot.eulerAngles.y, 0f);
                    avatar.SetReach(reach, azimuth);
                    avatar.Show(OperatorPose.Seated, 0f, 0f);
                },
                cleanup = () =>
                {
                    if (body != null) { body.SetActive(false); UnityEngine.Object.Destroy(body); body = null; }
                    foreach (var live in hiddenLive) if (live != null) live.SetActive(true);
                    hiddenLive.Clear();
                },
            });
        }
        return true;
    }

    // U6: two views of the reactor window (the glass pane named Window_Glass). A seated operator cannot turn to the window
    // (it is behind the chair, outside SeatedYawRange), so "window-seat" is a camera at the seat position at the real SEATED eye
    // height (the eye HallSightline.Seat() checks) aimed at the glass; "window-stand" is taken from STAND_Center.
    private static bool AddWindowViews(View?[] baseViews, List<NamedView> result)
    {
        var glass = FindInScene("Window_Glass");
        var glassR = glass != null ? glass.GetComponent<Renderer>() : null;
        if (glassR == null)
        {
            Debug.LogError("[RoomRender] FAIL window views: no Window_Glass in the scene (rebuild with ReactorSim > Build Phase-2 Scene)");
            return false;
        }
        Vector3 target = glassR.bounds.center;
        string[] names = { "window-seat", "window-stand" };
        bool ok = true;
        for (int i = 0; i < 2; i++)
        {
            if (!baseViews[i].HasValue)
            {
                Debug.LogError("[RoomRender] FAIL " + names[i] + ": base viewpoint missing");
                ok = false;
                continue;
            }
            View v = baseViews[i].Value;
            Vector3 dir = target - v.pos;
            v.rot = dir.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(dir.normalized, Vector3.up) : Quaternion.identity;
            v.ortho = false;
            v.fov = 60f;
            Debug.Log($"[RoomRender] view {names[i]} pos={v.pos} forward={v.rot * Vector3.forward} fov={v.fov}");
            result.Add(new NamedView { name = names[i], view = v });
        }
        return ok;
    }

    private static System.Collections.Generic.List<Renderer> HideCeiling()
    {
        var hidden = CeilingPart.HideRenderers();
        Debug.Log("[RoomRender] top view: hid " + hidden.Count + " ceiling renderers");
        return hidden;
    }

    // A view fails when more than this share of its pixels is the pipeline's error magenta (a material whose shader cannot draw).
    internal const double MaxPinkFraction = 0.001;

    // Share of pixels near pure magenta (255,0,255); the pure test lives in ErrorColourScan so xUnit covers it too.
    internal static double PinkFraction(Texture2D tex)
    {
        return ReactorSim.Instruments.ErrorColourScan.Fraction(tex.GetRawTextureData(), tex.format == TextureFormat.RGB24 ? 3 : 4);
    }

    private static double PinkFraction(Frame f)
    {
        return ReactorSim.Instruments.ErrorColourScan.Fraction(f.rgb, 3);
    }

    // Negative control for the scan (ci.sh runs it): a synthetic all-magenta frame must FAIL the limit, a normal frame must pass.
    public static void PinkSelfTest()
    {
        int rc = 0;
        try
        {
            var bad = new Texture2D(32, 32, TextureFormat.RGB24, false);
            var good = new Texture2D(32, 32, TextureFormat.RGB24, false);
            for (int y = 0; y < 32; y++)
                for (int x = 0; x < 32; x++)
                {
                    bad.SetPixel(x, y, new Color(1f, 0f, 1f));
                    good.SetPixel(x, y, new Color(x / 31f, 0.5f, 0.2f));
                }
            bad.Apply(); good.Apply();
            double badFrac = PinkFraction(bad), goodFrac = PinkFraction(good);
            Debug.Log("[PinkSelfTest] magenta fraction=" + badFrac.ToString("F5") + " normal fraction=" + goodFrac.ToString("F5") + " limit=" + MaxPinkFraction.ToString("F5"));
            if (!(badFrac > MaxPinkFraction)) { Debug.LogError("[PinkSelfTest] FAIL: a magenta frame was not flagged"); rc = 1; }
            if (goodFrac > MaxPinkFraction) { Debug.LogError("[PinkSelfTest] FAIL: a normal frame was flagged"); rc = 1; }
            if (rc == 0) Debug.Log("[PinkSelfTest] OK magenta frame fails the scan, normal frame passes");
        }
        catch (Exception e)
        {
            Debug.LogError("[PinkSelfTest] FAIL " + e);
            rc = 1;
        }
        EditorApplication.Exit(rc);
    }

    private static bool RenderView(View v, string path, string label, int cullingMask, bool occlusion = true)
    {
        var go = new GameObject("RoomRender_Cam_" + label);
        // HallVisibility gates the hall on Camera.main (the operator's camera, which may face away from the window); this camera is
        // a different one, so without this the hall root is off and the window renders the clear colour.
        GameObject hall = HallVisibility.FindHall();
        bool hallWasOn = hall != null && hall.activeSelf;
        if (hall != null) hall.SetActive(true);
        var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
        Texture2D tex = null;
        var prev = RenderTexture.active;
        try
        {
            go.transform.SetPositionAndRotation(v.pos, v.rot);
            var cam = go.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.05f, 0.08f, 1f);
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 500f;
            // Same layers as the player's camera: the local body's head and torso are never drawn, its arms and legs are.
            cam.cullingMask = cullingMask != 0 ? cullingMask : CrewAvatarPoseModel.OperatorCullingMask(~0);
            cam.orthographic = v.ortho;
            if (v.ortho) cam.orthographicSize = v.orthoSize; else cam.fieldOfView = v.fov;
            cam.aspect = (float)Width / Height;
            CameraSetup.Configure(cam);
            cam.useOcclusionCulling = occlusion;   // the top view hides the ceiling renderers, which the baked occlusion would still honour
            cam.targetTexture = rt;
            var binder = UnityEngine.Object.FindAnyObjectByType<ControlRoom3DBinder>();
            if (binder != null) binder.RefreshStrips();   // a quality-level switch in this frame has not reached the binder's Update yet
            cam.Render();

            RenderTexture.active = rt;
            tex = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            tex.Apply();
            byte[] png = tex.EncodeToPNG();
            if (png == null || png.Length < 1024)
            {
                Debug.LogError("[RoomRender] FAIL " + label + ": PNG empty or tiny (" + (png == null ? 0 : png.Length) + " bytes)");
                return false;
            }
            if (IsFlat(tex))
            {
                Debug.LogError("[RoomRender] FAIL " + label + ": image is a single flat colour");
                return false;
            }
            File.WriteAllBytes(path, png);
            Frame frame = Frame.Read(tex);
            lastMeanLuminance = MeanLuminance(frame);
            // Every scan runs and logs its own result; the view passes only when all of them did.
            bool ok = true;
            ok &= PinkScan(frame, label);
            ok &= SmearScan(frame, label);
            ok &= CrtContrastScan(cam, frame, label);
            ok &= NearWhiteScan(frame, label);
            ok &= StripHueScan(cam, frame, label);
            ok &= FixtureScan(cam, frame, label);
            if (!ok) return false;
            Debug.Log("[RoomRender] OK " + path + " " + png.Length);
            return true;
        }
        catch (Exception e)
        {
            Debug.LogError("[RoomRender] FAIL " + label + ": " + e.Message);
            return false;
        }
        finally
        {
            if (hall != null) hall.SetActive(hallWasOn);
            RenderTexture.active = prev;
            var c = go.GetComponent<Camera>();
            if (c != null) c.targetTexture = null;
            rt.Release();
            UnityEngine.Object.Destroy(rt);
            UnityEngine.Object.Destroy(go);
            if (tex != null) UnityEngine.Object.Destroy(tex);
        }
    }

    private static bool PinkScan(Frame f, string label)
    {
        double pink = PinkFraction(f);
        bool pinkOk = pink <= MaxPinkFraction;
        Debug.Log("[RoomRender] pink " + label + " fraction=" + pink.ToString("F5") + " limit=" + MaxPinkFraction.ToString("F5") + (pinkOk ? " OK" : " FAIL"));
        if (!pinkOk) Debug.LogError("[RoomRender] FAIL " + label + ": " + (pink * 100.0).ToString("F3") + "% of pixels are the error colour (a pink, unsupported-shader surface)");
        return pinkOk;
    }

    // Smear scan (control-room polish U1, AE1): the ceiling and upper back wall must show no cloud-like blotches. Regions are fractions of the
    // frame (x, y from the top-left, width, height) placed on clear ceiling and wall in the seat and stand views, away from fixtures, signs and clocks.
    private struct ScanRegion
    {
        public string name; public float x, y, w, h;
        public ScanRegion(string name, float x, float y, float w, float h) { this.name = name; this.x = x; this.y = y; this.w = w; this.h = h; }
    }

    private static readonly Dictionary<string, ScanRegion[]> SmearRegions = new Dictionary<string, ScanRegion[]>
    {
        { "stand", new[] { new ScanRegion("ceiling", 0.80f, 0.0f, 0.169f, 0.067f), new ScanRegion("wall", 0.3375f, 0.278f, 0.3125f, 0.156f) } },
        { "seat", new[] { new ScanRegion("ceiling", 0.5f, 0.0f, 0.2f, 0.06f) } },
    };

    private static bool SmearScan(Frame f, string label)
    {
        ScanRegion[] regions;
        if (!SmearRegions.TryGetValue(label, out regions)) return true;
        byte[] rgb = f.rgb;   // RGB24, bottom row first
        bool ok = true;
        foreach (var r in regions)
        {
            int x = Mathf.RoundToInt(r.x * Width), w = Mathf.RoundToInt(r.w * Width), h = Mathf.RoundToInt(r.h * Height);
            int yTop = Mathf.RoundToInt(r.y * Height);
            if (!ReactorSim.Instruments.SurfaceNoiseScan.IsMeasurable(Width, Height, x, Height - yTop - h, w, h))
            {
                Debug.LogError("[RoomRender] FAIL " + label + "." + r.name + ": smear region " + w + "x" + h + " px is under 3x3 blocks of " + ReactorSim.Instruments.SurfaceNoiseScan.DefaultBlock + " px at " + Width + "x" + Height + ", so it cannot be scored; use a larger ROOM_RENDER_SIZE");
                ok = false;
                continue;
            }
            double score = ReactorSim.Instruments.SurfaceNoiseScan.Score(rgb, 3, Width, Height, x, Height - yTop - h, w, h);
            double limit = r.name == "ceiling" ? ReactorSim.Instruments.SurfaceNoiseScan.CeilingSmearLimit : ReactorSim.Instruments.SurfaceNoiseScan.SmearLimit;
            bool pass = score <= limit;
            Debug.Log("[RoomRender] smear " + label + "." + r.name + " score=" + score.ToString("F5") + " limit=" + limit.ToString("F5") + (pass ? " OK" : " FAIL"));
            if (!pass) { Debug.LogError("[RoomRender] FAIL " + label + "." + r.name + ": surface smear score " + score.ToString("F5") + " over the limit"); ok = false; }
        }
        return ok;
    }

    // Near-white share (control-room polish U2, KTD4): bloom and HDR fixtures must not wash the seat and stand frames out. A pixel is near-white when
    // all three channels are at least NearWhiteChannel of 255. Measured at 0.00000 before and after the lighting pass in both views; the limit is that plus a margin.
    internal const byte NearWhiteChannel = 230;
    internal const double MaxNearWhiteShare = 0.005;

    private static bool NearWhiteScan(Frame f, string label)
    {
        if (label != "seat" && label != "stand" && label != "seat-tier-top") return true;
        double share = ReactorSim.Instruments.BlobScan.NearWhiteShare(f.rgb, 3, f.width, f.height, 0, 0, f.width, f.height, NearWhiteChannel);
        bool ok = share <= MaxNearWhiteShare;
        Debug.Log("[RoomRender] nearwhite " + label + " share=" + share.ToString("F5") + " limit=" + MaxNearWhiteShare.ToString("F5") + (ok ? " OK" : " FAIL"));
        if (!ok) Debug.LogError("[RoomRender] FAIL " + label + ": " + (share * 100.0).ToString("F2") + "% of pixels are near-white (washed out)");
        return ok;
    }

    // Accent strip hue on the no-post tiers (control-room polish U2, R2, AE1). Strip pixels are exactly the pixels that change when the strip renderers of the
    // checked class are switched off and the view is rendered again (so occlusion and angle cost nothing). The window strip must stay blue-dominant and the
    // desk strip warm (red over blue), and neither may reach near-white: the failure this guards is an HDR emission clipping toward white on a tier without
    // post-processing. The log line per class carries the measured values.
    internal const int StripChangeChannel = 24;
    internal const int MinStripPixels = 200;
    internal const double MinWindowBlueOverRed = 1.6;
    internal const double MinDeskRedOverBlue = 1.55;
    internal const double MaxWindowGreenOverBlue = 0.70;
    internal const double MaxStripNearWhiteShare = 0.02;

    private static bool IsStripHueLabel(string label)
    {
        return label.StartsWith("window-seat-tier-") || label.StartsWith("desk-seat-tier-");
    }

    private static bool StripHueScan(Camera cam, Frame frame, string label)
    {
        if (!IsStripHueLabel(label)) return true;
        bool window = label.StartsWith("window-seat-tier-");
        var strips = new List<Renderer>();
        foreach (var mr in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            string name = mr.gameObject.name;
            if (mr.enabled && (window ? name.StartsWith(RoomLighting.WindowStripPrefix) : name.StartsWith(RoomLighting.DeskStripPrefix))) strips.Add(mr);
        }
        string cls = window ? "window strip" : "desk strip";
        if (strips.Count == 0) { Debug.LogError("[RoomRender] FAIL " + label + ": no " + cls + " renderers in the scene"); return false; }
        byte[] with = frame.rgb;
        byte[] without;
        var off = new Texture2D(Width, Height, TextureFormat.RGB24, false);
        try
        {
            foreach (var r in strips) r.enabled = false;
            cam.Render();
            off.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            without = off.GetRawTextureData();   // a second frame (strips hidden), read once
        }
        finally
        {
            foreach (var r in strips) r.enabled = true;
            UnityEngine.Object.DestroyImmediate(off);
        }
        long n = 0, sr = 0, sg = 0, sb = 0, white = 0;
        for (int i = 0, count = frame.PixelCount; i < count; i++)
        {
            int o = i * 3;
            int pr = with[o], pg = with[o + 1], pb = with[o + 2];
            if (Math.Abs(pr - without[o]) < StripChangeChannel && Math.Abs(pg - without[o + 1]) < StripChangeChannel && Math.Abs(pb - without[o + 2]) < StripChangeChannel) continue;
            n++; sr += pr; sg += pg; sb += pb;
            if (pr >= NearWhiteChannel && pg >= NearWhiteChannel && pb >= NearWhiteChannel) white++;
        }
        if (n < MinStripPixels)
        {
            Debug.LogError("[RoomRender] FAIL " + label + ": " + cls + " covers " + n + " pixels in frame, under " + MinStripPixels + " (the check measured nothing)");
            return false;
        }
        double meanR = sr / (double)n, meanG = sg / (double)n, meanB = sb / (double)n;
        double ratio = window ? meanB / Math.Max(1.0, meanR) : meanR / Math.Max(1.0, meanB);
        double min = window ? MinWindowBlueOverRed : MinDeskRedOverBlue;
        double whiteShare = (double)white / n;
        double gOverB = meanG / Math.Max(1.0, meanB);
        bool pass = ratio >= min && whiteShare <= MaxStripNearWhiteShare && (!window || gOverB <= MaxWindowGreenOverBlue);
        Debug.Log("[RoomRender] strip hue " + label + " " + cls + " pixels=" + n + " mean=(" + meanR.ToString("F0") + "," + meanG.ToString("F0") + "," + meanB.ToString("F0") + ") dominance=" + ratio.ToString("F2") + " min=" + min.ToString("F2")
            + " nearwhite=" + whiteShare.ToString("F4") + " limit=" + MaxStripNearWhiteShare.ToString("F4") + (pass ? " OK" : " FAIL"));
        if (!pass) Debug.LogError("[RoomRender] FAIL " + label + ": " + cls + " lost its hue (dominance " + ratio.ToString("F2") + ", g/b " + gOverB.ToString("F2") + ", near-white " + whiteShare.ToString("F4") + ")");
        return pass;
    }

    // Fixture separation (control-room polish): in the half-power window-seat view two fixtures are in frame; each must read as its own bright panel
    // with darker ceiling between (BlobScan), and the stand view's upper third must not be washed out. Thresholds from the measured render:
    // panels at luma 0.8 and up, ceiling under 0.3; the stand upper third measured near-white 0.0.
    internal const double FixtureLumaThreshold = 0.6;
    internal const int FixtureMinAreaPx = 1500;
    internal const int MinSeparatedFixtures = 2;
    internal const float FixtureRectExpand = 0.1f;
    internal const double MaxUpperThirdNearWhite = 0.01;

    private static bool FixtureScan(Camera cam, Frame f, string label)
    {
        if (label != "window-seat-half-power" && label != "stand") return true;
        byte[] rgb = f.rgb;   // bottom row first; the top 40 percent of the frame are the last rows
        bool ok = true;
        if (label == "window-seat-half-power")
        {
            int top = Mathf.RoundToInt(Height * 0.6f), h = Height - top;
            // Only blobs centred inside a projected Fixture_<digits> panel count: the window strip, the glass and the hall cannot satisfy it.
            var rects = CeilingPart.FixtureScreenRects(cam, Width, Height, FixtureRectExpand);
            int blobs = ReactorSim.Instruments.BlobScan.CountInRects(rgb, 3, Width, Height, 0, top, Width, h, FixtureLumaThreshold, FixtureMinAreaPx, rects.ToArray());
            ok = blobs >= MinSeparatedFixtures;
            Debug.Log("[RoomRender] fixtures " + label + " separate bright panels=" + blobs + " fixture rects=" + rects.Count + " min=" + MinSeparatedFixtures + (ok ? " OK" : " FAIL"));
            if (!ok) Debug.LogError("[RoomRender] FAIL " + label + ": only " + blobs + " separate fixture panels (merged glow)");
        }
        else
        {
            int top = Mathf.RoundToInt(Height * (2f / 3f)), h = Height - top;
            double share = ReactorSim.Instruments.BlobScan.NearWhiteShare(rgb, 3, Width, Height, 0, top, Width, h, NearWhiteChannel);
            ok = share <= MaxUpperThirdNearWhite;
            Debug.Log("[RoomRender] upper-third nearwhite " + label + " share=" + share.ToString("F5") + " limit=" + MaxUpperThirdNearWhite.ToString("F5") + (ok ? " OK" : " FAIL"));
            if (!ok) Debug.LogError("[RoomRender] FAIL " + label + ": upper third is washed out (" + (share * 100.0).ToString("F2") + "% near-white)");
        }
        return ok;
    }

    // CRT text contrast on the rendered pixels (control-room polish U3, AE4/R6): for every live CRT face that lies wholly in the frame and is
    // at least MinCrtPixels tall, the WCAG contrast ratio between the bright text (99th percentile luminance) and the screen background
    // (median) must stay at or above CrtContrastMin, the same 4.5 that scripts/check-captures.sh holds for capture runs.
    internal const double CrtContrastMin = 4.5;
    private const int MinCrtPixels = 40;

    private static double RelLuma(byte r, byte g, byte b)
    {
        return 0.2126 * Lin(r) + 0.7152 * Lin(g) + 0.0722 * Lin(b);
    }

    private static double Lin(byte v)
    {
        double s = v / 255.0;
        return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

    private static bool CrtContrastScan(Camera cam, Frame frame, string label)
    {
        if (label != "seat" && label != "stand" && label != "seat-tier-top" && label != "seat-tier-low") return true;
        bool ok = true;
        int measured = 0;
        double worst = double.MaxValue;
        foreach (var crt in UnityEngine.Object.FindObjectsByType<CrtScreenRenderer>(FindObjectsSortMode.None))
        {
            if (!crt.HasFace || crt.screenName.StartsWith("STANDBY") || !crt.gameObject.activeInHierarchy) continue;
            Vector3 right = Vector3.Cross(crt.FaceUp, crt.FaceNormal).normalized;
            Vector3 hw = right * (crt.FaceWidth * 0.5f), hh = crt.FaceUp * (crt.FaceHeight * 0.5f);
            Vector3[] corners = { crt.FaceCenter - hw - hh, crt.FaceCenter + hw - hh, crt.FaceCenter + hw + hh, crt.FaceCenter - hw + hh };
            if (Vector3.Dot(crt.FaceNormal, cam.transform.position - crt.FaceCenter) <= 0f) continue;
            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
            bool behind = false;
            foreach (var corner in corners)
            {
                Vector3 sp = cam.WorldToScreenPoint(corner);
                if (sp.z <= 0f) { behind = true; break; }
                minX = Mathf.Min(minX, sp.x); maxX = Mathf.Max(maxX, sp.x);
                minY = Mathf.Min(minY, sp.y); maxY = Mathf.Max(maxY, sp.y);
            }
            if (behind) continue;
            int x0 = Mathf.RoundToInt(minX), x1 = Mathf.RoundToInt(maxX);
            int y0 = Mathf.RoundToInt(minY), y1 = Mathf.RoundToInt(maxY);
            if (x0 < 0 || y0 < 0 || x1 >= Width || y1 >= Height || y1 - y0 < MinCrtPixels) continue;
            var lums = new List<double>((x1 - x0) * (y1 - y0));
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    int o = (y * Width + x) * 3;
                    lums.Add(RelLuma(frame.rgb[o], frame.rgb[o + 1], frame.rgb[o + 2]));
                }
            lums.Sort();
            double lo = lums[lums.Count / 2], hi = lums[(int)(lums.Count * 0.99)];
            double ratio = (hi + 0.05) / (lo + 0.05);
            measured++;
            worst = Math.Min(worst, ratio);
            bool pass = ratio >= CrtContrastMin;
            Debug.Log("[RoomRender] crt contrast " + label + " " + crt.screenName + " ratio=" + ratio.ToString("F2") + " min=" + CrtContrastMin.ToString("F1") + (pass ? " OK" : " FAIL"));
            if (!pass) { Debug.LogError("[RoomRender] FAIL " + label + " " + crt.screenName + ": CRT text contrast " + ratio.ToString("F2") + " under " + CrtContrastMin); ok = false; }
        }
        Debug.Log("[RoomRender] crt contrast " + label + " screens=" + measured + (measured > 0 ? " worst=" + worst.ToString("F2") : ""));
        if (measured == 0 && label == "stand")   // the seat view measures no screen (none is in frame there), so only stand can be required to measure one
        {
            Debug.LogError("[RoomRender] FAIL " + label + ": no live CRT screen measured, so the contrast gate checked nothing");
            return false;
        }
        return ok;
    }

    // Samples a 40x24 grid; flat when every sample is within 2/255 of the first.
    private static bool IsFlat(Texture2D tex)
    {
        Color32 first = tex.GetPixel(0, 0);
        for (int y = 0; y < Height; y += Height / 24)
            for (int x = 0; x < Width; x += Width / 40)
            {
                Color32 c = tex.GetPixel(x, y);
                if (Mathf.Abs(c.r - first.r) > 2 || Mathf.Abs(c.g - first.g) > 2 || Mathf.Abs(c.b - first.b) > 2)
                    return false;
            }
        return true;
    }

    internal static Transform FindInScene(string name)
    {
        var scene = SceneManager.GetActiveScene();
        foreach (var root in scene.GetRootGameObjects())
        {
            var t = ControlRoomSceneBuilder.FindDeep(root.transform, name);
            if (t != null) return t;
        }
        return null;
    }

    private static bool TryFallbackView(string key, out View view)
    {
        view = default(View);
        var room = GameObject.Find("ControlRoom");
        if (room == null) return false;
        Bounds b = default(Bounds);
        bool any = false;
        float floorTop = float.NaN;
        foreach (var r in room.GetComponentsInChildren<Renderer>())
        {
            if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            if (r.name == "Floor") floorTop = r.bounds.max.y;
        }
        if (!any) return false;
        if (float.IsNaN(floorTop)) floorTop = b.min.y;

        var wallT = FindInScene("MimicWall");
        var wallR = wallT != null ? wallT.GetComponentInChildren<Renderer>() : null;
        Vector3 wall = wallR != null ? wallR.bounds.center : b.center;

        if (key == "top")
        {
            view.pos = new Vector3(b.center.x, b.max.y + 5f, b.center.z);
            view.rot = Quaternion.Euler(90f, 0f, 0f);
            view.ortho = true;
            view.orthoSize = Mathf.Max(b.size.z * 0.5f, b.size.x * 0.5f * Height / Width) * 1.05f;
            view.fov = 60f;
            return true;
        }

        Vector3 eye;
        if (key == "seat")
        {
            var chair = FindInScene("Station_A1_Reactor_Chair");
            var chairR = chair != null ? chair.GetComponentInChildren<Renderer>() : null;
            eye = chairR != null ? chairR.bounds.center + Vector3.up * 0.6f
                                 : new Vector3(b.center.x, floorTop + 1.2f, b.center.z);
        }
        else
        {
            eye = new Vector3(b.center.x, floorTop + 1.7f, b.center.z);
        }
        Vector3 dir = wall - eye;
        view.pos = eye;
        view.rot = dir.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(dir.normalized, Vector3.up) : Quaternion.identity;
        view.fov = 60f;
        return true;
    }
}
#endif
