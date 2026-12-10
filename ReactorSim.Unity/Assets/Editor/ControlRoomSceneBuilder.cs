using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using ReactorSim;
using ReactorSim.Controls;
using ReactorSim.Instruments;
using ReactorSim.Ui;
using ReactorSim.View3D;
using System.Collections.Generic;

// Control-room scene builder: installs the Blender FBX, camera, audio and CRT renderer components into
// Bootstrap.unity. Run from menu:  ReactorSim > Build Phase-2 Scene
// KTD12: every build deletes and re-instances the ControlRoom (and any old PlantEquipment) so a regenerated room
// always replaces the previous one. PlantEquipment is not part of this scene any more; the only plant geometry is the
// procedural "ReactorHall" (HallBuilder: an integral SMR module in a deep pool) seen through the south-wall window, a separate scene root so it never joins the
// room's bounds, lights or colliders.
//   - OperatorController + CameraShake on the main camera (tagged MainCamera), AlarmFeedback on the room
//   - a CrtScreenRenderer on every CRT_* screen mesh (not the *_Glow strip)
//   - a DiegeticInteractable + fitted BoxCollider on every INT_* control pivot (not its _Knob/_Pointer/_Control
//     meshes), carrying the inventory row's label and guard flag; out-of-service rows get a hover-only interactable
//   - COL_* collision proxies become BoxColliders on the Ignore Raycast layer with their renderer disabled: they
//     block the CharacterController but not the OnMouse* ray
//   - the imported CAM_* cameras are disabled (RoomRender reads their pose only)
public static class ControlRoomSceneBuilder
{
    private const string ScenePath = "Assets/Scenes/Bootstrap.unity";
    private const string FbxDir = "Assets/Blender";

    public const string CrewRootName = "CrewAvatars";

    // World rework U4: the crew model (Blender Crew.fbx) as an inactive template under the crew spawner. The local operator body and
    // every remote crew avatar are copies of it, so one mesh family serves both (KTD9). Nothing renders or collides until copied.
    private static void BuildCrewTemplate(UnityEngine.SceneManagement.Scene scene)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FbxDir + "/Crew.fbx");
        if (prefab == null)
        {
            Debug.LogWarning("[Phase2SceneBuilder] Crew.fbx not found; the scene has no crew model (run the Blender sync).");
            return;
        }
        var root = new GameObject(CrewRootName);
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);
        var template = new GameObject("CrewModel");
        template.transform.SetParent(root.transform, false);
        PrefabUtility.InstantiatePrefab(prefab, template.transform);
        template.SetActive(false);
        root.AddComponent<CrewAvatarSpawner>().template = template;
    }

    [MenuItem("ReactorSim/Build Phase-2 Scene")]
    public static void BuildPhase2Scene()
    {
        Build(true);
    }

    /// <summary>Builds the scene hierarchy; when save is false the result stays in memory (used by the checks).</summary>
    public static UnityEngine.SceneManagement.Scene Build(bool save)
    {
        var scene = EditorSceneManager.GetActiveScene();
        bool needOpen = string.IsNullOrEmpty(scene.path)
            || (scene.path != ScenePath && !scene.name.Contains("Bootstrap"));
        if (needOpen)
        {
            scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                Debug.LogError("[Phase2SceneBuilder] Bootstrap.unity not found.");
                return scene;
            }
        }

        // The CeilingPart marker comes from the importer; force the import so it is present without a fresh Library.
        AssetDatabase.ImportAsset(FbxDir + "/ControlRoom.fbx", ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        var crPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(FbxDir + "/ControlRoom.fbx");

        // Fail before anything is deleted or cut if a wing FBX is missing (a throw leaves the scene unsaved).
        WingBuilder.RequireFbxes();

        // KTD12: replace, never reuse. (Old PlantEquipment instances go too; the room has no plant geometry.)
        foreach (var root in scene.GetRootGameObjects())
            if (root.name == "ControlRoom" || root.name == "PlantEquipment" || root.name == HallBuilder.RootName || root.name == HallBuilder.GateName || root.name == CrewRootName
                || System.Array.IndexOf(WingBuilder.RootNames, root.name) >= 0)
                Object.DestroyImmediate(root);
        RemoveMissingScripts(scene);
        ApplyRoomAmbient();

        GameObject bridgeGo = GameObject.Find("PlantSim");
        if (bridgeGo == null)
        {
            bridgeGo = new GameObject("PlantSim");
            bridgeGo.AddComponent<PlantBridge>();
        }
        var bridge = bridgeGo.GetComponent<PlantBridge>();
        // U14: handheld operator tablet (Tab). Lives on the PlantSim object beside PlantBridge.
        if (bridgeGo.GetComponent<OperatorTablet>() == null) bridgeGo.AddComponent<OperatorTablet>();

        var crRoot = new GameObject("ControlRoom");
        if (crPrefab != null)
            PrefabUtility.InstantiatePrefab(crPrefab, crRoot.transform);
        else
            Debug.LogError("[Phase2SceneBuilder] " + FbxDir + "/ControlRoom.fbx not found.");
        var binder = crRoot.AddComponent<ControlRoom3DBinder>();
        binder.bridge = bridge;
        crRoot.AddComponent<AlarmFeedback>().bridge = bridge;
        crRoot.AddComponent<ControlTooltip>().binder = binder;   // U17 hover info

        var rows = new Dictionary<string, DesignData.Row>();
        try
        {
            foreach (var r in DesignData.LoadInventory()) rows[r.Id] = r;
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning("[Phase2SceneBuilder] inventory.csv unreadable, controls get no row metadata: " + ex.Message);
        }

        int collisionBoxes = 0;
        foreach (Transform t in crRoot.GetComponentsInChildren<Transform>(true))
        {
            var importedCam = t.GetComponent<Camera>();
            if (importedCam != null) importedCam.enabled = false; // imported CAM_* viewpoints must not render over the operator
            var importedLight = t.GetComponent<Light>();
            if (importedLight != null) NormaliseRoomLight(importedLight);

            if (t.name.StartsWith("COL_"))
            {
                if (MakeCollisionProxy(t)) collisionBoxes++;
                continue;
            }
            if (t.name.StartsWith("CRT_"))
            {
                var existing = t.GetComponent<CrtScreenRenderer>();
                if (t.name.EndsWith("_Glow"))
                {
                    if (existing != null) Object.DestroyImmediate(existing);
                }
                else if (t.GetComponent<MeshRenderer>() != null)
                {
                    if (existing == null) existing = t.gameObject.AddComponent<CrtScreenRenderer>();
                    existing.bridge = bridge;
                    existing.screenName = t.name;
                    ApplyScreenMaterial(t.GetComponent<MeshRenderer>());
                }
            }
            if (!t.name.StartsWith("INT_")) continue;

            var parsed = PivotNameParser.Parse(t.name);
            if (parsed.Status == ParseStatus.VisualChild) continue; // a mesh under a control pivot, not a control
            // Ok controls and malformed names both get an interactable so a malformed name is reported at play.
            // Hit area: at least HitArea.MinPixels on screen at the default field of view and the playtest window height (R7).
            FitCollider(t, (float)HitArea.MinSideMetres(OperatorMath.FovDefault, 900.0));
            ExpandColliderToAux(t);
            var inter = t.gameObject.AddComponent<DiegeticInteractable>();
            inter.binder = binder;
            DesignData.Row row;
            var ctl = FindCtlRoot(t);
            if (ctl != null && rows.TryGetValue(ctl.name.Substring(4), out row))
            {
                inter.rowId = row.Id;
                inter.rowLabel = row.Label;
                inter.guarded = row["kit"] == "K11" && parsed.Status == ParseStatus.Ok && parsed.Spec.Style == ControlStyle.Button;
            }
        }

        // Out-of-service rows (KTD6): placed with a tag and no INT_ pivot. A hover-only interactable on the kit root
        // says why and refuses clicks.
        int oos = 0;
        foreach (var kv in rows)
        {
            if (!kv.Value.IsOutOfService) continue;
            var ctlRoot = FindDeep(crRoot.transform, "CTL_" + kv.Key);
            if (ctlRoot == null) continue;
            FitCollider(ctlRoot, 0.04f);
            var oosInter = ctlRoot.gameObject.AddComponent<DiegeticInteractable>();
            oosInter.outOfService = true;
            oosInter.rowId = kv.Key;
            oosInter.rowLabel = kv.Value.Label;
            oosInter.outOfServiceReason = kv.Value["readiness"] == "needs_core_model"
                ? "needs a new plant model (" + kv.Value["phase"] + ")"
                : "backend binding pending (" + kv.Value["phase"] + ")";
            oos++;
        }
        AttachStandbyScreens(crRoot, bridge);   // before the darkening: it finds the faces by their exported screen material
        DarkenGlowingScreens(crRoot);
        ApplyRoomLooks(crRoot);
        PlaceDressing(crRoot);
        Debug.Log("[Phase2SceneBuilder] " + collisionBoxes + " collision proxies, " + oos + " out-of-service rows tagged.");

        // U14: indicators have no collider of their own. Each bound gauge row's CTL_ root gets a hover-only collider
        // and a pinnable DiegeticInteractable so OperatorTablet's right-click ray can find it (binding gauge:<Name>[:<index>]).
        int pinnable = 0;
        foreach (var kv in rows)
        {
            var row = kv.Value;
            if (row.IsOutOfService || row["role"] != "indicator") continue;
            string[] bind = row["binding"].Split(':');
            if (bind.Length < 2 || bind[0] != "gauge" || GaugeSources.Find(bind[1]) == null) continue;
            var ctlRoot = FindDeep(crRoot.transform, "CTL_" + kv.Key);
            if (ctlRoot == null || ctlRoot.GetComponent<DiegeticInteractable>() != null) continue;
            FitCollider(ctlRoot, 0.04f);
            var pin = ctlRoot.gameObject.AddComponent<DiegeticInteractable>();
            pin.pinnable = true;
            pin.rowId = kv.Key;
            pin.rowLabel = row.Label;
            pin.pinSelector = bind[1];
            int idx;
            pin.pinIndex = bind.Length > 2 && int.TryParse(bind[2], out idx) ? idx : -1;
            pinnable++;
        }
        Debug.Log("[Phase2SceneBuilder] " + pinnable + " indicator rows made pinnable.");

        // U6: window in the south wall beside the door, and the reactor hall beyond it (primitives, no Blender asset).
        BuildReactorWindow(crRoot.transform);

        // World rework U5: the east doorway into the wing, and the wing itself (needs the hall's Hall_Deck for the deck walkway collider).
        BuildEastDoorway(crRoot.transform);
        WingBuilder.Build(scene, crRoot);

        // The overview is a separate read-only surface, rebuilt with the room.
        var wallMapPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(FbxDir + "/PlantOverview.fbx");
        var door = FindDeep(crRoot.transform, "Door_Leaf");
        var doorRenderer = door != null ? door.GetComponent<Renderer>() : null;
        var glass = FindDeep(crRoot.transform, "Window_Glass");
        var glassRenderer = glass != null ? glass.GetComponent<Renderer>() : null;
        var floor = FindDeep(crRoot.transform, "Floor");
        var floorRenderer = floor != null ? floor.GetComponent<Renderer>() : null;
        if (wallMapPrefab != null && doorRenderer != null && glassRenderer != null && floorRenderer != null)
        {
            // Keep the FBX's imported axis conversion on its child; orient only a wrapper.
            var map = new GameObject("WholePlantOverview");
            map.transform.SetParent(crRoot.transform, false);
            PrefabUtility.InstantiatePrefab(wallMapPrefab, map.transform);
            map.transform.localScale = Vector3.one * 0.4f;
            var windowBounds = glassRenderer.bounds;
            float inward = floorRenderer.bounds.center.z > windowBounds.center.z ? 1f : -1f;
            // From inside, left of the door has the same X sign as the inward Z direction.
            map.transform.rotation = inward > 0f ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f);
            float roomFloor = windowBounds.min.y - HallDimensions.WindowSill;
            map.transform.position = new Vector3(doorRenderer.bounds.center.x + inward * 2.8f,
                roomFloor + 0.85f, windowBounds.center.z + inward * 0.18f);
            map.AddComponent<PlantWallMapView>().bridge = bridge;
            // U2: every wall component node is a click target that selects it for the detail plate (read-only, no control).
            foreach (string component in WallDetailModel.Components)
            {
                var node = FindDeep(map.transform, "System_" + component);
                if (node == null || node.GetComponent<DiegeticInteractable>() != null) continue;
                FitCollider(node, 0.1f);
                var pick = node.gameObject.AddComponent<DiegeticInteractable>();
                pick.wallComponent = component;
                pick.rowId = "wall:" + component;
                pick.rowLabel = WallDetailModel.Title(component);
            }
        }
        else Debug.LogWarning("[Phase2SceneBuilder] Plant overview asset, door, window, or floor missing.");

        // U16: procedure clipboards on the bench in front of each chair (children of crRoot, so a rebuild replaces them).
        PlaceClipboard(crRoot.transform, "SEAT_A1", "CLIPBOARD_A1", "Startup checklist", new[] { "cold-start-to-grid" });
        PlaceClipboard(crRoot.transform, "SEAT_A2", "CLIPBOARD_A2", "Startup checklist", new[] { "cold-start-to-grid" });

        MarkStaticBatching(crRoot);

        // RoomCam: reuse imported camera if present, else create one.
        BuildCrewTemplate(scene);

        Camera cam = Camera.main;
        if (cam == null)
        {
            var found = Object.FindAnyObjectByType<Camera>();
            Transform t = found != null ? found.transform : null;
            if (t != null && t.name.Contains("RoomCam")) cam = found as Camera;
        }
        if (cam == null)
        {
            var camGo = new GameObject("RoomCam");
            cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.07f, 0.09f, 1f);
            cam.transform.position = new Vector3(0f, 5f, 14f);
            cam.transform.rotation = Quaternion.Euler(82f, 0f, 0f);
            cam.fieldOfView = 24f;
        }
        // Camera.main (OperatorController, CRT raycasts, InstrumentCheck) needs the tag.
        cam.gameObject.tag = "MainCamera";
        // Post-processing follows the active quality tier at runtime (CameraPostProcessing) and the Volume carries bloom and tonemapping (U5).
        CameraSetup.Configure(cam);
        if (cam.GetComponent<CameraPostProcessing>() == null)
            cam.gameObject.AddComponent<CameraPostProcessing>();
        UrpSetup.AddGlobalVolume();
        // ProceduralPlantAudio loops need a listener or Unity spams "no audio listeners".
        if (cam.GetComponent<AudioListener>() == null)
            cam.gameObject.AddComponent<AudioListener>();
        // Operator (walk, sit, mouse look, zoom to panel, recentre) and the shake it composes.
        if (cam.GetComponent<CameraShake>() == null)
            cam.gameObject.AddComponent<CameraShake>();
        if (cam.GetComponent<OperatorController>() == null)
            cam.gameObject.AddComponent<OperatorController>();
        if (cam.GetComponent<ReactorInspectionView>() == null)
            cam.gameObject.AddComponent<ReactorInspectionView>();

        // Audio root
        var audioGo = GameObject.Find("AudioRoot");
        if (audioGo == null) audioGo = new GameObject("AudioRoot");
        var audio = audioGo.GetComponent<ProceduralPlantAudio>() ?? audioGo.AddComponent<ProceduralPlantAudio>();
        audio.bridge = bridge;
        var voice = audioGo.GetComponent<VoiceAnnouncer>() ?? audioGo.AddComponent<VoiceAnnouncer>();
        voice.bridge = bridge;
        if (voice.clips == null || voice.clips.Length == 0) voice.clips = LoadVoiceClips();
        var soundscape = audioGo.GetComponent<ReactorSoundscape>() ?? audioGo.AddComponent<ReactorSoundscape>();
        soundscape.bridge = bridge;

        // U11: mission readout (HUD + runner). Idempotent; the HUD shows the live hint in the sandbox too.
        if (GameObject.Find("MissionUI") == null)
        {
            var missionGo = new GameObject("MissionUI");
            var runner = missionGo.AddComponent<MissionRunner>();
            runner.bridge = bridge;
            var hud = missionGo.AddComponent<MissionHud>();
            hud.bridge = bridge;
            hud.runner = runner;
        }

        // U5: always-on startup checklist (sandbox only at runtime; the pause menu can hide it). Idempotent.
        if (GameObject.Find("StartupChecklistUI") == null)
            new GameObject("StartupChecklistUI").AddComponent<StartupChecklistHud>();

        ApplyOcclusionFlags(scene);
        if (save)
        {
            BakeOcclusion();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveOpenScenes();
        }
        Debug.Log("[Phase2SceneBuilder] Phase-2 scene hierarchy built" + (save ? " and saved." : " (not saved)."));
        return scene;
    }

    // ---- helpers ---------------------------------------------------------------------------------------------

    /// <summary>The root-level ControlRoom object (the wrapper that carries the binder), not the FBX root inside it.</summary>
    public static GameObject FindRoot()
    {
        var scene = EditorSceneManager.GetActiveScene();
        foreach (var root in scene.GetRootGameObjects())
            if (root.name == "ControlRoom") return root;
        return GameObject.Find("ControlRoom");
    }

    public static Transform FindDeep(Transform root, string name)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }

    // Bench slope (layout.json): front edge 0.76 m, 15 deg rise, 0.58 m deep, its front edge about 0.6 m ahead of the seat
    // anchor. The clipboard lies on the slope 0.85 m ahead and 0.55 m to the operator's right, top edge toward the board.
    private static void PlaceClipboard(Transform parent, string seatName, string objName, string label, string[] procedureIds)
    {
        var seat = FindDeep(parent, seatName);
        if (seat == null)
        {
            Debug.LogWarning("[Phase2SceneBuilder] " + seatName + " not found, no clipboard placed.");
            return;
        }
        // Toward the board: outward from the board centre through the seat (the same geometric rule OperatorController
        // and LayoutCheck use). Anchors keep Blender's local frame after the FBX export, so seat.forward points up;
        // their local up is the board-facing axis and serves as the fallback.
        var centre = FindDeep(parent, "STAND_Center");
        Vector3 fwd = centre != null
            ? Vector3.ProjectOnPlane(seat.position - centre.position, Vector3.up).normalized
            : Vector3.ProjectOnPlane(seat.up, Vector3.up).normalized;
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        const float ahead = 0.85f, side = 0.55f;
        float h = 0.76f + (ahead - 0.6f) / 0.58f * (0.915f - 0.76f) + 0.004f;
        var go = new GameObject(objName);
        go.transform.SetParent(parent, true);
        go.transform.position = new Vector3(seat.position.x, 0f, seat.position.z) + fwd * ahead + right * side + Vector3.up * h;
        go.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Euler(-15f, 0f, 0f);
        var cb = go.AddComponent<ProcedureClipboard>();
        cb.procedureIds = procedureIds;
        cb.label = label;
    }

    public static Transform FindCtlRoot(Transform t)
    {
        for (; t != null; t = t.parent)
            if (t.name.StartsWith("CTL_")) return t;
        return null;
    }

    // ---- U6: reactor window and hall -------------------------------------------------------------------------
    // Room frame in Unity (FBX maps Blender (x,y,z) to Unity (x,z,y)): x west-east, z south-north, y up. The south wall is
    // a box whose room-side face is the interior. Wall_South and COL_Wall_South are hidden and replaced by framed pieces
    // (left, right, sill, header) around a window opening, plus a glass pane. The door is in the same wall at the middle
    // (door frame +-0.6 m), so the opening is offset 3.0 m toward the longer side of the wall, leaving 1.4 m of wall
    // between the door frame and the opening. Pieces are children of the ControlRoom root so LayoutCheck sees their
    // colliders; the hall itself is a separate root with no colliders at all.
    // The opening is sized by HallDimensions (HallSightline checks the stand and seat can see the pool through it): wide, with the
    // glass nearly down to the floor so the standing eye can look steeply enough down.
    private static readonly float WindowWidth = HallDimensions.WindowWidth, WindowSill = HallDimensions.WindowSill,
        WindowHeight = HallDimensions.WindowHeight, WindowOffsetFromDoor = HallDimensions.WindowOffsetFromDoor;
    // The standing viewpoint (STAND_Center) and the seat sit 3.5 m apart along the wall, so a pool straight behind the
    // window looks well off to one side from the stand. The pool is moved toward the stand sightline (VesselShiftX, from the
    // window centre) and set back by HallDimensions.PoolAxisFromWall so one position reads reasonably centred from both.
    private static readonly float VesselShiftX = HallDimensions.VesselShiftX;
    public const int IgnoreRaycastLayer = 2;
    // Unnamed user layer for the reactor hall (culling only; no TagManager change). Hall lights light only this layer,
    // room lights skip it.
    public const int HallLayer = 9;
    // The wing layer (TagManager "Wing"): wing lights light only it, and the room lights skip it as they skip the hall.
    public const int WingLayer = WingBuilder.WingLayer;
    /// <summary>Culling mask of every control-room light: everything except the hall and the wing.</summary>
    public const int RoomLightMask = ~((1 << HallLayer) | (1 << WingLayer));


    private static void BuildReactorWindow(Transform crRoot)
    {
        Transform wallT = FindDeep(crRoot, "Wall_South");
        var wallR = wallT != null ? wallT.GetComponent<Renderer>() : null;
        if (wallR == null)
        {
            Debug.LogWarning("[Phase2SceneBuilder] Wall_South not found, no window or reactor hall built.");
            return;
        }
        Bounds wb = wallR.bounds;
        Transform ceil = FindDeep(crRoot, "Ceiling");
        var ceilR = ceil != null ? ceil.GetComponent<Renderer>() : null;
        float roomCentreZ = ceilR != null ? ceilR.bounds.center.z : wb.center.z + 1f;
        float inward = roomCentreZ >= wb.center.z ? 1f : -1f;   // +1: the room lies at larger z than the wall
        float zInner = inward > 0f ? wb.max.z : wb.min.z;       // room-side face of the wall
        float zOuter = inward > 0f ? wb.min.z : wb.max.z;       // hall-side face
        float zMid = 0.5f * (zInner + zOuter);
        float thick = Mathf.Max(0.05f, wb.size.z);
        float y0 = wb.min.y, yTop = wb.max.y;

        Transform door = FindDeep(crRoot, "Door_Leaf");
        var doorR = door != null ? door.GetComponent<Renderer>() : null;
        float doorX = doorR != null ? doorR.bounds.center.x : wb.center.x;
        // The window goes on the side of the door that the south-wall detail (WallMimic_Plate, authored in Blender on the other side)
        // does not use. With the door at the middle of the wall the two sides tie, so comparing wall extents was a floating-point
        // coin toss; the detail itself says which side is taken. Without it, fall back to the roomier side, ties going to +x.
        Transform detail = FindDeep(crRoot, "WallMimic_Plate");
        var detailR = detail != null ? detail.GetComponent<Renderer>() : null;
        float windowSide;
        if (detailR != null && Mathf.Abs(detailR.bounds.center.x - doorX) > 0.5f) windowSide = detailR.bounds.center.x > doorX ? -1f : 1f;
        else windowSide = (wb.max.x - doorX) >= (doorX - wb.min.x) - 0.01f ? 1f : -1f;
        float wx = doorX + windowSide * WindowOffsetFromDoor;
        bool usedDetail = detailR != null && Mathf.Abs(detailR.bounds.center.x - doorX) > 0.5f;
        Debug.Log($"[Phase2SceneBuilder] window side {(windowSide > 0f ? "+x" : "-x")} of the door ({(usedDetail ? "opposite the wall detail" : "fallback: roomier side")}).");
        if (usedDetail && Mathf.Abs(detailR.bounds.center.z - zInner) > 0.6f)
            Debug.LogWarning("[Phase2SceneBuilder] WallMimic_Plate is not on the window wall; the window side may not match the detail side.");
        float xl = wx - WindowWidth * 0.5f, xr = wx + WindowWidth * 0.5f;
        // keep the wider opening inside the wall, with a little masonry left at the corner
        if (xr > wb.max.x - 0.25f) { float d = xr - (wb.max.x - 0.25f); wx -= d; xl -= d; xr -= d; }
        if (xl < wb.min.x + 0.25f) { float d = (wb.min.x + 0.25f) - xl; wx += d; xl += d; xr += d; }
        if (Mathf.Abs(wx - doorX) - WindowWidth * 0.5f < 0.9f)
            Debug.LogWarning($"[Phase2SceneBuilder] the window edge is {Mathf.Abs(wx - doorX) - WindowWidth * 0.5f:0.00} m from the door centre (door frame is 0.6 m).");
        float ySill = y0 + WindowSill, yHead = ySill + WindowHeight;
        if (yHead > yTop - HallDimensions.HeaderMinWall)
        {
            Debug.LogWarning($"[Phase2SceneBuilder] the window head {yHead - y0:0.00} m leaves under {HallDimensions.HeaderMinWall} m of wall (wall is {yTop - y0:0.00} m); lowered.");
            yHead = yTop - HallDimensions.HeaderMinWall;
        }

        // The old wall box and its collision proxy go dark; they belong to the FBX instance so they are hidden, not destroyed.
        wallR.enabled = false;
        wallT.gameObject.SetActive(false);
        Transform colWall = FindDeep(crRoot, "COL_Wall_South");
        if (colWall != null) colWall.gameObject.SetActive(false);
        else Debug.LogWarning("[Phase2SceneBuilder] COL_Wall_South not found, the old wall collider may still block the window.");

        Material wallMat = wallR.sharedMaterial;
        Transform frameSrc = FindDeep(crRoot, "Door_FrameL");
        var frameR = frameSrc != null ? frameSrc.GetComponent<Renderer>() : null;
        Material frameMat = frameR != null ? frameR.sharedMaterial : MakeMaterial("M_WindowFrame", new Color(0.55f, 0.57f, 0.6f), false, false);

        var win = new GameObject("ReactorWindow");
        win.transform.SetParent(crRoot, true);

        // Wall pieces: visible, and solid for the CharacterController (Ignore Raycast, like every COL_ proxy).
        WindowBox(win.transform, "Window_WallLeft", wb.min.x, xl, y0, yTop, zMid, thick, wallMat, true);
        WindowBox(win.transform, "Window_WallRight", xr, wb.max.x, y0, yTop, zMid, thick, wallMat, true);
        WindowBox(win.transform, "Window_WallSill", xl, xr, y0, ySill, zMid, thick, wallMat, true);
        WindowBox(win.transform, "Window_WallHeader", xl, xr, yHead, yTop, zMid, thick, wallMat, true);
        // Steel frame proud of the room face (visual only; the wall pieces already block).
        const float ft = 0.08f, fz = 0.07f;
        float zFrame = zInner - inward * (fz * 0.5f - 0.02f);
        WindowBox(win.transform, "Window_FrameSill", xl - ft, xr + ft, ySill - ft * 0.5f, ySill + ft * 0.5f, zFrame, fz, frameMat, false);
        WindowBox(win.transform, "Window_FrameHead", xl - ft, xr + ft, yHead - ft * 0.5f, yHead + ft * 0.5f, zFrame, fz, frameMat, false);
        WindowBox(win.transform, "Window_FrameL", xl - ft, xl, ySill, yHead, zFrame, fz, frameMat, false);
        WindowBox(win.transform, "Window_FrameR", xr, xr + ft, ySill, yHead, zFrame, fz, frameMat, false);

        // Cool accent strip just outside the frame (emissive geometry, no light; control-room polish U2).
        {
            float sw = 0.03f, zs = zInner + inward * 0.011f;
            Color cool = ThemeColors.ToColor(RoomLighting.WindowStripColor);
            Material emissiveSrc = null;
            foreach (var rr in crRoot.GetComponentsInChildren<MeshRenderer>(true))
                if (rr.gameObject.name.StartsWith("DeskEdge_")) { emissiveSrc = rr.sharedMaterial; break; }
            Material strip = emissiveSrc != null ? new Material(emissiveSrc) { name = "M_WindowStrip" } : MakeMaterial("M_WindowStrip", cool * 0.5f, false, true);
            SetBaseColour(strip, cool * 0.5f);
            strip.SetColor("_EmissionColor", cool * DisplayGlow.GainF(GlowClass.WindowStrip, false));
            float xo0 = xl - ft - sw, xo1 = xr + ft + sw, yo0 = ySill - ft * 0.5f - sw, yo1 = yHead + ft * 0.5f + sw;
            WindowBox(win.transform, "Window_StripL", xo0, xl - ft, yo0, yo1, zs, 0.02f, strip, false);
            WindowBox(win.transform, "Window_StripR", xr + ft, xo1, yo0, yo1, zs, 0.02f, strip, false);
            WindowBox(win.transform, "Window_StripB", xl - ft, xr + ft, yo0, ySill - ft * 0.5f, zs, 0.02f, strip, false);
            WindowBox(win.transform, "Window_StripT", xl - ft, xr + ft, yHead + ft * 0.5f, yo1, zs, 0.02f, strip, false);
        }

        // Glass: translucent, solid for movement, never a click target (Ignore Raycast, so OnMouse rays pass to controls).
        var glass = WindowBox(win.transform, "Window_Glass", xl, xr, ySill, yHead, zMid, 0.04f,
                              MakeMaterial("M_WindowGlass", new Color(0.10f, 0.55f, 0.80f, 0.20f), true, false), true);
        glass.GetComponent<BoxCollider>().size = new Vector3(1f, 1f, 1.5f); // a little thicker than the pane so nothing slips past

        // No rail on the hall side of the glass: a rail across the pane was a gallery leftover and only cut the view of the module.

        // The hall is only seen through this opening, so the frustum gate tests the opening (padded a little).
        var gateBounds = new Bounds(new Vector3(wx, 0.5f * (ySill + yHead), zMid), new Vector3(WindowWidth + 0.6f, WindowHeight + 0.6f, 1.2f));
        GameObject hallRoot = HallBuilder.Build(wx + VesselShiftX, y0, zOuter, -inward, gateBounds, MakeMaterial);
        BuildStatusPlates(crRoot, win.transform, hallRoot, wb, windowSide, xl, xr, ft, y0, zInner, inward);
        Debug.Log($"[Phase2SceneBuilder] reactor window built: opening x {xl:0.00}..{xr:0.00} (door x {doorX:0.00}), sill {WindowSill:0.00} m, "
                  + $"{WindowWidth:0.00} x {WindowHeight:0.00} m, wall z {zInner:0.00}/{zOuter:0.00}; hall built.");
    }

    // View-legibility U6: the reactor status plates. The window plate is a dark backing on the wall between the window frame and the corner
    // (room side, under the control-room root, never under ReactorHall, so the hall visibility gate cannot hide it) and an anchor for the
    // live text. It reuses the room's own panel-slate material so static batching merges it with the sign plates (no extra draw call).
    // One ReactorStatusPlates on the window object drives it and the deck plate (anchor built by HallBuilder).
    private const float StatusPlateEdgeMargin = 0.04f, StatusPlateBackingPad = 0.08f, StatusPlateBackingDepth = 0.03f, StatusPlateCentreAboveFloor = 1.80f, StatusPlateTextLift = 0.004f;

    private static void BuildStatusPlates(Transform crRoot, Transform win, GameObject hallRoot, Bounds wb, float windowSide,
                                          float xl, float xr, float frameThickness, float floorY, float zInner, float inward)
    {
        // The wall box includes the adjoining wall's thickness, so the corner is the room's interior edge (Unity x = -room x).
        RouteGraph.Room control = RouteGraph.FindRoom(RouteGraph.ControlRoomId);
        float cornerHi = control != null ? Mathf.Min(wb.max.x, -control.Interior.MinX) : wb.max.x;
        float cornerLo = control != null ? Mathf.Max(wb.min.x, -control.Interior.MaxX) : wb.min.x;
        float segLo = windowSide > 0f ? xr + frameThickness + StatusPlateEdgeMargin : cornerLo + StatusPlateEdgeMargin;
        float segHi = windowSide > 0f ? cornerHi - StatusPlateEdgeMargin : xl - frameThickness - StatusPlateEdgeMargin;
        float segWidth = segHi - segLo;
        float width = Mathf.Min(segWidth, ReactorStatusPlates.WindowTextWidthM + StatusPlateBackingPad);
        if (width < 0.5f) { Debug.LogError($"[Phase2SceneBuilder] no room for the window status plate: {segWidth:0.00} m of wall beside the window."); return; }
        float cx = 0.5f * (segLo + segHi);
        float height = ReactorStatusPlates.WindowTextHeightM + StatusPlateBackingPad;
        float cy = floorY + StatusPlateCentreAboveFloor;
        float zBack = zInner, zFront = zInner + inward * StatusPlateBackingDepth;

        Material slate = null;
        foreach (var r in crRoot.GetComponentsInChildren<MeshRenderer>(true))
        {
            foreach (var m in r.sharedMaterials) if (m != null && m.name.StartsWith("M_PanelSlate")) { slate = m; break; }
            if (slate != null) break;
        }
        if (slate == null)
        {
            Debug.LogWarning("[Phase2SceneBuilder] M_PanelSlate not found in the room; the status plate gets its own material.");
            slate = MakeMaterial("M_StatusPlate", new Color(0.12f, 0.14f, 0.17f), false, false);
        }
        var plate = new GameObject("StatusPlate_Window");
        plate.transform.SetParent(win, true);
        WindowBox(plate.transform, "StatusPlate_WindowBacking", cx - width * 0.5f, cx + width * 0.5f, cy - height * 0.5f, cy + height * 0.5f,
                  0.5f * (zBack + zFront), StatusPlateBackingDepth, slate, false);
        var anchor = new GameObject("StatusPlate_WindowAnchor");
        anchor.transform.SetParent(plate.transform, true);
        anchor.transform.position = new Vector3(cx, cy, zFront + inward * StatusPlateTextLift);
        anchor.transform.rotation = Quaternion.LookRotation(new Vector3(0f, 0f, -inward), Vector3.up);   // +Z into the wall: the text reads from the room

        Transform deckAnchor = hallRoot != null ? FindDeep(hallRoot.transform, HallBuilder.DeckPlateAnchorName) : null;
        if (deckAnchor == null) Debug.LogError("[Phase2SceneBuilder] deck status plate anchor missing from the hall.");
        var plates = win.gameObject.AddComponent<ReactorStatusPlates>();
        plates.windowAnchor = anchor.transform;
        plates.deckAnchor = deckAnchor;
        Debug.Log($"[Phase2SceneBuilder] status plates: window plate {width:0.00} x {height:0.00} m on {segWidth:0.00} m of wall at x {cx:0.00}; deck plate wired.");
    }

    // ---- World rework U5: the east doorway (RouteGraph door.control_east) ----
    // Wall_East (visual) and COL_Wall_East (collision) go dark and are replaced by pieces: south and north of the opening at full height,
    // and a header over it. The visual pieces keep the room's tinted wall material; the collision is split into two BoxColliders on the
    // Ignore Raycast layer, like every COL_ proxy. The corridor, its threshold and the door frame come from WingBuilder.
    private static void BuildEastDoorway(Transform crRoot)
    {
        Transform wallT = FindDeep(crRoot, "Wall_East");
        var wallR = wallT != null ? wallT.GetComponent<Renderer>() : null;
        if (wallR == null)
        {
            Debug.LogWarning("[Phase2SceneBuilder] Wall_East not found, no east doorway cut.");
            return;
        }
        var door = RouteGraph.FindDoorway("door.control_east");
        Bounds wb = wallR.bounds;
        float zLo = wb.min.z, zHi = wb.max.z, yBot = wb.min.y, yTop = wb.max.y;
        // The opening in Unity: route y maps to -y, so the aperture is z -(door.Y + w/2) .. -(door.Y - w/2).
        float oLo = RouteFrame.UnityZ(door.Y + door.Width * 0.5f), oHi = RouteFrame.UnityZ(door.Y - door.Width * 0.5f);
        float yHead = yBot + door.Height;
        wallR.enabled = false;
        wallT.gameObject.SetActive(false);
        Transform colWall = FindDeep(crRoot, "COL_Wall_East");
        if (colWall != null) colWall.gameObject.SetActive(false);
        else Debug.LogWarning("[Phase2SceneBuilder] COL_Wall_East not found, the old wall collider may still block the doorway.");

        Material wallMat = wallR.sharedMaterial;
        var group = new GameObject("EastDoorway");
        group.transform.SetParent(crRoot, true);
        float xMid = wb.center.x, thick = Mathf.Max(0.05f, wb.size.x);
        EastPiece(group.transform, "EastDoor_WallSouth", xMid, thick, zLo, oLo, yBot, yTop, wallMat);
        EastPiece(group.transform, "EastDoor_WallNorth", xMid, thick, oHi, zHi, yBot, yTop, wallMat);
        EastPiece(group.transform, "EastDoor_Header", xMid, thick, oLo, oHi, yHead, yTop, wallMat);
        EastCollider(group.transform, "COL_Wall_East_South", xMid, thick, zLo, oLo, yBot, yTop);
        EastCollider(group.transform, "COL_Wall_East_North", xMid, thick, oHi, zHi, yBot, yTop);
        Debug.Log($"[Phase2SceneBuilder] east doorway cut: aperture z {oLo:0.00}..{oHi:0.00}, head {yHead - yBot:0.00} m.");
    }

    private static void EastPiece(Transform parent, string name, float x, float thick, float z0, float z1, float y0, float y1, Material mat)
    {
        if (z1 - z0 < 0.001f || y1 - y0 < 0.001f) return;
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, true);
        go.transform.position = new Vector3(x, 0.5f * (y0 + y1), 0.5f * (z0 + z1));
        go.transform.localScale = new Vector3(thick, y1 - y0, z1 - z0);
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        Object.DestroyImmediate(go.GetComponent<Collider>());
    }

    private static void EastCollider(Transform parent, string name, float x, float thick, float z0, float z1, float y0, float y1)
    {
        if (z1 - z0 < 0.001f) return;
        var go = new GameObject(name);
        go.transform.SetParent(parent, true);
        go.transform.position = new Vector3(x, 0.5f * (y0 + y1), 0.5f * (z0 + z1));
        go.AddComponent<BoxCollider>().size = new Vector3(thick, y1 - y0, z1 - z0);
        go.layer = IgnoreRaycastLayer;
    }

    // A box spanning x0..x1, y0..y1, centred on z with the given thickness. Solid pieces keep a collider on the Ignore Raycast
    // layer; visual pieces lose the collider the primitive carries.
    private static GameObject WindowBox(Transform parent, string name, float x0, float x1, float y0, float y1, float z, float thick,
                                        Material mat, bool solid)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, true);
        go.transform.position = new Vector3(0.5f * (x0 + x1), 0.5f * (y0 + y1), z);
        go.transform.localScale = new Vector3(Mathf.Max(0.001f, x1 - x0), Mathf.Max(0.001f, y1 - y0), thick);
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        if (solid) go.layer = IgnoreRaycastLayer;
        else Object.DestroyImmediate(go.GetComponent<Collider>());
        return go;
    }

    // URP Lit material (KTD4); Standard only when URP Lit is not found (a non-URP context). Transparent ones use the URP
    // transparent surface with alpha blending, no depth write and no shadow pass, and keep render queue 3000/3001 so the
    // queue-based see-through rule (IsOpaque, WingCheck) holds.
    internal const string UrpLitShader = "Universal Render Pipeline/Lit";

    internal static bool IsUrpLit(Material m)
    {
        return m != null && m.shader != null && m.shader.name == UrpLitShader;
    }

    // Colour through whichever of _BaseColor / _Color the shader has (URP Lit: _BaseColor; Standard and legacy: _Color).
    internal static void SetBaseColour(Material m, Color colour)
    {
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", colour);
        if (m.HasProperty("_Color")) m.SetColor("_Color", colour);
    }

    // Metal and gloss with the shader's own property names, guarded so other shaders are left alone.
    internal static void SetMetalGloss(Material m, float metallic, float smoothness)
    {
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
        else if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smoothness);
    }

    // Turns the highlight and reflection terms off the way each shader defines them (URP: _SpecularHighlights / _EnvironmentReflections
    // plus their OFF keywords; Standard: _SpecularHighlights / _GlossyReflections).
    internal static void SetNoReflections(Material m)
    {
        if (m.HasProperty("_SpecularHighlights")) m.SetFloat("_SpecularHighlights", 0f);
        if (m.HasProperty("_EnvironmentReflections")) m.SetFloat("_EnvironmentReflections", 0f);
        if (m.HasProperty("_GlossyReflections")) m.SetFloat("_GlossyReflections", 0f);
        if (m.HasProperty("_SpecularHighlights") && IsUrpLit(m)) m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
        if (m.HasProperty("_EnvironmentReflections") && IsUrpLit(m)) m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
    }

    internal static Material MakeMaterial(string name, Color colour, bool fade, bool emissive)
    {
        Shader sh = Shader.Find(UrpLitShader);
        if (sh == null) sh = Shader.Find("Standard");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        var m = new Material(sh) { name = name };
        m.color = colour;
        SetBaseColour(m, colour);
        if (fade) { MakeTransparent(m, emissive); SetNoReflections(m); SetMetalGloss(m, 0f, 0f); }   // glass and water do not mirror the room (the keyword alone leaves the sheen; Linear made it read as white fog)
        if (emissive && m.HasProperty("_EmissionColor"))
        {
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            m.SetColor("_EmissionColor", new Color(0.25f, 0.55f, 1f) * 0.4f);
        }
        return m;
    }

    private static void MakeTransparent(Material m, bool emissive)
    {
        if (m.HasProperty("_Surface"))
        {
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetFloat("_AlphaClip", 0f);
            m.SetFloat("_ZWrite", 0f);
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.DisableKeyword("_ALPHATEST_ON");
            m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetShaderPassEnabled("ShadowCaster", false);
            m.renderQueue = emissive ? 3001 : 3000;
        }
        else if (m.HasProperty("_Mode"))
        {
            m.SetFloat("_Mode", 2f);
            m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetInt("_ZWrite", 0);
            m.DisableKeyword("_ALPHATEST_ON");
            m.EnableKeyword("_ALPHABLEND_ON");
            m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            m.renderQueue = emissive ? 3001 : 3000;
        }
    }

    // One emissive screen material shared by every CRT_* face (KTD4). Black albedo means room lights and shadows add
    // nothing; the emission carries the dark screen colour, so the phosphor text on top keeps its contrast in any light.
    private static Material screenMaterial;

    private static void ApplyScreenMaterial(MeshRenderer r)
    {
        if (r == null) return;
        r.sharedMaterial = ScreenMaterial();
    }

    private static Material ScreenMaterial()
    {
        if (screenMaterial == null)
        {
            // Copied from the imported emissive screen master when it exists: a keyword set from script alone does not survive a scene save on a fresh
            // Lit material, which left the glass with no emission at all. The copy keeps the _EMISSION keyword; its relief and colour maps are cleared.
            Material master = null;
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(FbxDir + "/ControlRoom.fbx"))
                if (o is Material mm && mm.name == "M_CrtScreen") { master = mm; break; }
            if (master != null)
            {
                screenMaterial = new Material(master) { name = "CRT_Screen" };
                foreach (string tex in new[] { "_BaseMap", "_MainTex", "_BumpMap", "_OcclusionMap", "_MetallicGlossMap", "_EmissionMap" })
                    if (screenMaterial.HasProperty(tex)) screenMaterial.SetTexture(tex, null);
                screenMaterial.mainTextureScale = Vector2.one;
                SetBaseColour(screenMaterial, Color.black);
            }
            else screenMaterial = MakeMaterial("CRT_Screen", Color.black, false, false);
            SetMetalGloss(screenMaterial, 0f, 0f);
            SetNoReflections(screenMaterial);
            if (screenMaterial.HasProperty("_EmissionColor"))
            {
                screenMaterial.EnableKeyword("_EMISSION");
                screenMaterial.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;   // None would switch the _EMISSION keyword back off
                screenMaterial.SetColor("_EmissionColor", ThemeColors.CrtPhosphor * RoomLighting.CrtFaceGlow);   // a faint phosphor tint so the glass reads lit
            }
        }
        return screenMaterial;
    }

    // The old SeatCamera component is gone; scenes saved with it carry a missing-script component.
    // Blender point lights are authored in watts (350 W per ceiling fixture so the Blender render reads well). The FBX
    // carries that number into Unity's built-in pipeline as a unitless intensity of hundreds, which blows every lit
    // surface out to white. Ceiling fixtures get a fixed indoor-office level instead.
    public const float RoomLightIntensity = RoomLighting.KeyIntensity;
    public const float RoomLightRange = RoomLighting.KeyRange;

    // A monitor face that no CRT_ page owns (an out-of-service screen kit: its mesh keeps the exported screen material but
    // is named OOS_Part_crt_*) would be an empty dark pane: it gets a renderer on the standby page instead, so every screen in
    // the room shows something deliberate.
    // Each face gets its own name (STANDBY_01, STANDBY_02, ...): ScreenFocus registers and picks by screenName, and the capture shots are
    // named after it, so two faces sharing one name collide. Every STANDBY_nn shows the same default page.
    public const string StandbyScreenName = "STANDBY";
    private static void AttachStandbyScreens(GameObject root, PlantBridge bridge)
    {
        int n = 0;
        foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            string nm = r.gameObject.name;
            // Only the out-of-service screen kits (OOS_Part_crt_*): counter windows and lamps share the screen material.
            if (!nm.StartsWith("OOS_Part_crt_")) continue;
            if (r.GetComponentInParent<CrtScreenRenderer>() != null) continue;
            bool screen = false;
            foreach (var m in r.sharedMaterials)
                if (m != null && m.name.IndexOf("CrtScreen", System.StringComparison.OrdinalIgnoreCase) >= 0) { screen = true; break; }
            if (!screen) continue;
            var crt = r.gameObject.AddComponent<CrtScreenRenderer>();
            crt.bridge = bridge;
            n++;
            crt.screenName = StandbyScreenName + "_" + n.ToString("00");
        }
        Debug.Log("[Phase2SceneBuilder] " + n + " unassigned monitor faces set to the standby page.");
    }

    // Cool, dim ambient under the warm ceiling key (RoomLighting). The hall keeps its own layer-masked lights.
    // Any mesh still carrying the exported glowing screen material (a monitor face that is not a CRT_ page, a counter window)
    // gets the dark screen material, so no screen can render as a flat blown-out rectangle.
    private static void DarkenGlowingScreens(GameObject root)
    {
        int n = 0;
        foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            var mats = r.sharedMaterials;
            bool glowing = false;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null || mats[i].name.IndexOf("CrtScreen", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                mats[i] = ScreenMaterial();
                glowing = true;
            }
            if (!glowing) continue;
            r.sharedMaterials = mats;
            n++;
        }
        Debug.Log("[Phase2SceneBuilder] " + n + " screen faces set to the dark screen material.");
    }

    // Warm task lights over each console bench and value steps between console, wall, ceiling and floor (RoomLighting).
    private static void ApplyRoomLooks(GameObject root)
    {
        var bounds = new Bounds(root.transform.position, Vector3.zero);
        bool any = false;
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (!any) { bounds = r.bounds; any = true; } else bounds.Encapsulate(r.bounds);
        }
        Vector3 centre = bounds.center;
        stripMaterials.Clear();
        fixtureMaterials.Clear();
        int tasks = 0, tinted = 0, fixtures = 0, deskStrips = 0;
        foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            string n = r.gameObject.name;
            if (n.StartsWith("Console_"))
            {
                Vector3 towards = new Vector3(centre.x - r.bounds.center.x, 0f, centre.z - r.bounds.center.z).normalized;
                var go = new GameObject("TaskLight_" + n.Substring("Console_".Length));
                go.transform.SetParent(root.transform, false);
                go.transform.position = r.bounds.center + Vector3.up * (r.bounds.extents.y + RoomLighting.TaskHeightM)
                    + towards * RoomLighting.TaskTowardRoomM;
                var l = go.AddComponent<Light>();
                l.type = LightType.Point;
                l.color = ThemeColors.ToColor(RoomLighting.TaskColor);
                l.intensity = RoomLighting.TaskIntensity;
                l.range = RoomLighting.TaskRange;
                l.shadows = LightShadows.None;
                l.cullingMask = RoomLightMask;
                tasks++;
                continue;
            }
            if (n.StartsWith("Fixture_"))
            {
                // Ceiling fixture panels: the exported emission is a bright warm white; cool and lower it to match the mood.
                var fm = r.sharedMaterials;
                for (int i = 0; i < fm.Length; i++)
                {
                    if (fm[i] == null || !fm[i].HasProperty("_EmissionColor")) continue;
                    Material copy;
                    if (!fixtureMaterials.TryGetValue(fm[i].name, out copy))
                    {
                        copy = new Material(fm[i]) { name = fm[i].name + "_Fixture" };
                        copy.SetColor("_EmissionColor", copy.GetColor("_EmissionColor") * ThemeColors.ToColor(RoomLighting.FixtureEmissionTint) * RoomLighting.ControlRoomFixtureEmissionScale);
                        fixtureMaterials[fm[i].name] = copy;
                    }
                    fm[i] = copy;
                    fixtures++;
                }
                r.sharedMaterials = fm;
                continue;
            }
            if (n.StartsWith("DeskEdge_"))
            {
                SetStripEmission(r, n, RoomLighting.DeskStripColor);
                deskStrips++;
                continue;
            }
            if (n == "Floor")
            {
                ApplyFloorFinish(r);
                tinted++;
                continue;
            }
            Rgba? tint = null;
            if (n.StartsWith("Wall_")) tint = RoomLighting.WallTint;
            else if (n == "Ceiling") tint = RoomLighting.CeilingTint;
            if (!tint.HasValue) continue;
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null || !mats[i].HasProperty("_Color")) continue;
                var copy = new Material(mats[i]) { name = mats[i].name + "_" + n };
                ApplyShellDetail(copy, n);
                copy.color = copy.color * ThemeColors.ToColor(tint.Value);
                float fill = n.StartsWith("Wall_") ? RoomLighting.WallFill : n == "Ceiling" ? RoomLighting.CeilingFill : 0f;
                if (fill > 0f && copy.HasProperty("_EmissionColor"))
                {
                    copy.EnableKeyword("_EMISSION");
                    copy.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                    copy.SetColor("_EmissionColor", copy.color * fill);
                }
                mats[i] = copy;
                tinted++;
            }
            r.sharedMaterials = mats;
        }
        Debug.Log("[Phase2SceneBuilder] " + tasks + " task lights, " + tinted + " room surfaces stepped, " + fixtures + " fixture emissions cooled, " + deskStrips + " desk strips lit.");
        AddRoomVolume(root);
        CheckKeyLights(root);
        ApplyDetailPolicy(root);
    }

    // The six ceiling key lights are the room's only fixture lights: all downward spots (control-room polish U2), and no more of them than
    // before, so the per-tier additional-light caps and the hall and wing budgets hold.
    // The room vignette lives on a local volume over the room interior, so hall, wing and corridor views are not darkened by it.
    private static void AddRoomVolume(GameObject root)
    {
        Bounds b = default; bool any = false;
        foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            string n = r.gameObject.name;
            if (n != "Floor" && n != "Ceiling" && !n.StartsWith("Wall_")) continue;
            if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
        }
        if (!any) { Debug.LogWarning("[Phase2SceneBuilder] no room shell found; no room volume."); return; }
        UrpSetup.AddRoomVolume(root.transform, b);
        Debug.Log("[Phase2SceneBuilder] control-room vignette volume " + b.size);
    }

    public const int KeyLightCount = 6;
    private static void CheckKeyLights(GameObject root)
    {
        int spots = 0;
        foreach (var l in root.GetComponentsInChildren<Light>(true))
        {
            if (!l.name.StartsWith("RoomLight_")) continue;
            if (l.type != LightType.Spot || l.transform.forward.y > -0.95f)
                throw new System.InvalidOperationException("[Phase2SceneBuilder] key light " + l.name + " is " + l.type + " facing " + l.transform.forward + ", expected a downward spot.");
            spots++;
        }
        if (spots != KeyLightCount)
            throw new System.InvalidOperationException("[Phase2SceneBuilder] " + spots + " key spot lights, expected " + KeyLightCount + ".");
        Debug.Log("[Phase2SceneBuilder] " + spots + " downward key spot lights (outer " + RoomLighting.KeySpotOuterDeg + ", inner " + RoomLighting.KeySpotInnerDeg + ").");
    }

    // Surface detail at real-world scale (SurfaceDetailPolicy, KTD1/KTD2): the control-room meshes carry one UV unit per metre, so each master
    // is tiled by its tile size on a per-renderer material copy (shared by every renderer of that master, so batching is unchanged) and the
    // shared FBX masters that hall, wing, plant and crew meshes use keep their own tiling. Shell surfaces take the soft class.
    private static void ApplyShellDetail(Material copy, string objectName)
    {
        var d = SurfaceDetailPolicy.ForShell(objectName);
        copy.mainTextureScale = new Vector2(d.Tiling, d.Tiling);
        if (copy.HasProperty("_BumpScale")) copy.SetFloat("_BumpScale", d.BumpScale);
        if (copy.HasProperty("_OcclusionStrength")) copy.SetFloat("_OcclusionStrength", d.OcclusionStrength);
    }

    private static void ApplyDetailPolicy(GameObject root)
    {
        var tiled = new Dictionary<string, Material>();
        int renderers = 0, door = 0;
        foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            var mats = r.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < mats.Length; i++)
            {
                var m = mats[i];
                if (m == null || !SurfaceDetailPolicy.IsTiledMaster(m.name)) continue;
                if (r.gameObject.name == "Door_Leaf")
                {
                    var leaf = new Material(m) { name = m.name + "_Door_Leaf" };
                    ApplyShellDetail(leaf, "Door_Leaf");
                    mats[i] = leaf;
                    door++;
                }
                else
                {
                    Material copy;
                    if (!tiled.TryGetValue(m.name, out copy))
                    {
                        var d = SurfaceDetailPolicy.ForMaterial(m.name);
                        copy = new Material(m) { name = m.name + "_Tiled" };
                        copy.mainTextureScale = new Vector2(d.Tiling, d.Tiling);
                        tiled[m.name] = copy;
                        if (m.mainTextureScale != Vector2.one)
                            throw new System.InvalidOperationException("[Phase2SceneBuilder] shared master " + m.name + " is not at its default tiling; hall, wing, plant and crew meshes would change.");
                    }
                    mats[i] = copy;
                }
                changed = true;
            }
            if (!changed) continue;
            r.sharedMaterials = mats;
            renderers++;
        }
        Debug.Log("[Phase2SceneBuilder] surface detail policy: " + tiled.Count + " tiled master copies on " + renderers + " renderers, " + door + " soft door leaf.");
    }

    // Accent strip: an emissive copy of the strip's material baked at gain 1.0, the no-post value, so the hue cannot clip to white; ControlRoom3DBinder raises it to the DisplayGlow strip target on post tiers.
    private static readonly Dictionary<string, Material> stripMaterials = new Dictionary<string, Material>();
    private static readonly Dictionary<string, Material> fixtureMaterials = new Dictionary<string, Material>();

    private static void SetStripEmission(MeshRenderer r, string name, Rgba colour)
    {
        var mats = r.sharedMaterials;
        for (int i = 0; i < mats.Length; i++)
        {
            if (mats[i] == null || !mats[i].HasProperty("_EmissionColor")) continue;
            // One shared copy per source material and strip class, so the strips (and the fixtures) keep the SRP batcher's batch count.
            string key = mats[i].name + "|" + colour.R + "," + colour.G + "," + colour.B;
            Material shared;
            if (stripMaterials.TryGetValue(key, out shared)) { mats[i] = shared; continue; }
            // Copied from the imported emissive material, which already carries the _EMISSION keyword; only the colour levels change.
            var copy = new Material(mats[i]) { name = mats[i].name + "_Strip" };
            Color c = ThemeColors.ToColor(colour);
            SetBaseColour(copy, c * 0.5f);
            copy.SetColor("_EmissionColor", c * DisplayGlow.GainF(GlowClass.DeskStrip, false));
            stripMaterials[key] = copy;
            mats[i] = copy;
        }
        r.sharedMaterials = mats;
    }

    // Dark speckled vinyl: the baked speckle map (Blender/scripts/bake_trim_sheets.py) tiled over the floor's metre-based UVs.
    private static void ApplyFloorFinish(MeshRenderer r)
    {
        var speckle = AssetDatabase.LoadAssetAtPath<Texture2D>(FbxDir + "/Textures/T_FloorSpeckle_BaseColor.png");
        if (speckle == null) Debug.LogWarning("[Phase2SceneBuilder] T_FloorSpeckle_BaseColor.png missing; the floor stays a flat colour.");
        var mats = r.sharedMaterials;
        for (int i = 0; i < mats.Length; i++)
        {
            if (mats[i] == null) continue;
            var copy = new Material(mats[i]) { name = mats[i].name + "_Floor" };
            copy.color = ThemeColors.ToColor(RoomLighting.FloorTint);
            if (speckle != null)
            {
                copy.mainTexture = speckle;
                copy.mainTextureScale = new Vector2(1f / RoomLighting.FloorTileM, 1f / RoomLighting.FloorTileM);
            }
            SetBaseColour(copy, copy.color);
            SetMetalGloss(copy, 0f, 0.25f);
            if (speckle != null) BlenderAssetPostprocessor.RequireDetailMaps(copy, "FloorSpeckle", "Phase2SceneBuilder");
            mats[i] = copy;
        }
        r.sharedMaterials = mats;
    }

    // Set dressing (KTD6): small shared props from SetDressing.fbx, placed from design/control-room/dressing.json in the room
    // frame. A route-frame point (x, y, h) is Unity (-x, h, -y), and a Blender yaw is a Unity yaw of -yaw (the importer mirrors X).
    // Props carry no colliders (only the shell collides), reuse the room's own master materials so static batching merges them,
    // and add no lights.
    private static void PlaceDressing(GameObject crRoot)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FbxDir + "/SetDressing.fbx");
        if (prefab == null) { Debug.LogError("[Phase2SceneBuilder] " + FbxDir + "/SetDressing.fbx not found; no dressing placed."); return; }
        var data = DesignData.LoadDressing();
        var placements = DesignData.Get(data, "placements") as List<object>;
        if (placements == null) { Debug.LogError("[Phase2SceneBuilder] dressing.json has no placements."); return; }

        var shared = new Dictionary<string, Material>();
        foreach (var rr in crRoot.GetComponentsInChildren<MeshRenderer>(true))
            foreach (var m in rr.sharedMaterials)
            {
                // The tiled master copies (ApplyDetailPolicy) answer to the master's name: the dressing meshes also carry one UV unit per metre,
                // so they take the room's tiling and read at the same scale as the surfaces around them.
                if (m == null) continue;
                string key = m.name.EndsWith("_Tiled") ? m.name.Substring(0, m.name.Length - "_Tiled".Length) : m.name;
                if (!shared.ContainsKey(key)) shared[key] = m;
            }

        var root = new GameObject("Dressing");
        root.transform.SetParent(crRoot.transform, false);
        int props = 0, renderers = 0;
        foreach (object o in placements)
        {
            string id = DesignData.Get(o, "prop") as string;
            Transform src = FindDeep(prefab.transform, "RS_DRS_" + id + "_PIV");
            if (src == null) { Debug.LogError("[Phase2SceneBuilder] dressing prop " + id + " not in SetDressing.fbx."); continue; }
            var pos = DesignData.Get(o, "pos") as List<object>;
            var step = DesignData.Get(o, "step") as List<object>;
            float h = DesignData.Num(o, 0f, "h"), yaw = DesignData.Num(o, 0f, "yaw_deg");
            int count = Mathf.Max(1, Mathf.RoundToInt(DesignData.Num(o, 1f, "count")));
            for (int i = 0; i < count; i++)
            {
                float x = (float)(double)pos[0] + (step != null ? (float)(double)step[0] * i : 0f);
                float y = (float)(double)pos[1] + (step != null ? (float)(double)step[1] * i : 0f);
                var go = Object.Instantiate(src.gameObject, root.transform);
                go.name = id + (count > 1 ? "_" + (i + 1).ToString("00") : "");
                go.transform.localPosition = new Vector3(-x, h, -y);
                go.transform.localRotation = Quaternion.Euler(0f, -yaw, 0f) * src.localRotation;
                foreach (var c in go.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
                foreach (var rr in go.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var mats = rr.sharedMaterials;
                    for (int k = 0; k < mats.Length; k++)
                        if (mats[k] != null && shared.TryGetValue(mats[k].name, out var room)) mats[k] = room;
                    rr.sharedMaterials = mats;
                    rr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    rr.receiveShadows = false;
                    renderers++;
                }
                props++;
            }
        }
        Debug.Log("[Phase2SceneBuilder] " + props + " dressing props placed (" + renderers + " renderers, no colliders, shared room materials).");
    }

    private static void ApplyRoomAmbient()
    {
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
        // Trilight ambient ignores ambientIntensity (that scales a skybox), so the falloff level scales the three colours.
        RenderSettings.ambientSkyColor = ThemeColors.ToColor(RoomLighting.AmbientSky) * RoomLighting.AmbientIntensity;
        RenderSettings.ambientEquatorColor = ThemeColors.ToColor(RoomLighting.AmbientEquator) * RoomLighting.AmbientIntensity;
        RenderSettings.ambientGroundColor = ThemeColors.ToColor(RoomLighting.AmbientGround) * RoomLighting.AmbientIntensity;
        RenderSettings.ambientIntensity = RoomLighting.AmbientIntensity;
        RenderSettings.defaultReflectionMode = UnityEngine.Rendering.DefaultReflectionMode.Custom;
        RenderSettings.customReflection = BuildRoomReflection();
        RenderSettings.reflectionIntensity = 0.8f;
    }

    // Linear colour space (U13): the default sky is a bright blue procedural sky, so smooth metal and gauge faces mirrored a blue
    // daylight that does not exist inside the plant, and read dark navy up close. The room reflects its own ambient gradient instead.
    private const string RoomReflectionPath = "Assets/Scenes/Bootstrap/RoomReflection.asset";
    private const int RoomReflectionSize = 16;

    private static Cubemap BuildRoomReflection()
    {
        Color sky = ThemeColors.ToColor(RoomLighting.AmbientSky), equator = ThemeColors.ToColor(RoomLighting.AmbientEquator), ground = ThemeColors.ToColor(RoomLighting.AmbientGround);
        var cube = new Cubemap(RoomReflectionSize, TextureFormat.RGBA32, true, false) { name = "RoomReflection" };
        for (int f = 0; f < 6; f++)
        {
            for (int y = 0; y < RoomReflectionSize; y++)
            {
                for (int x = 0; x < RoomReflectionSize; x++)
                {
                    float u = (x + 0.5f) / RoomReflectionSize * 2f - 1f, v = (y + 0.5f) / RoomReflectionSize * 2f - 1f;
                    CubemapFace face = (CubemapFace)f;
                    float dy = face == CubemapFace.PositiveY ? 1f : face == CubemapFace.NegativeY ? -1f : v;
                    float t = dy / Mathf.Sqrt(1f + u * u + v * v);
                    Color c = t >= 0f ? Color.Lerp(equator, sky, t) : Color.Lerp(equator, ground, -t);
                    c.a = 1f;
                    cube.SetPixel((CubemapFace)f, x, y, c);
                }
            }
        }
        cube.Apply(true, false);
        var existing = AssetDatabase.LoadAssetAtPath<Cubemap>(RoomReflectionPath);
        if (existing == null) AssetDatabase.CreateAsset(cube, RoomReflectionPath);
        else { EditorUtility.CopySerialized(cube, existing); EditorUtility.SetDirty(existing); }   // the asset keeps its guid across rebuilds
        AssetDatabase.SaveAssets();
        return AssetDatabase.LoadAssetAtPath<Cubemap>(RoomReflectionPath);
    }

    private static void NormaliseRoomLight(Light light)
    {
        Debug.Log($"[Phase2SceneBuilder] light {light.name}: imported {light.type} intensity={light.intensity:0.###} range={light.range:0.##} -> {RoomLightIntensity} / {RoomLightRange}");
        light.intensity = RoomLightIntensity;
        light.color = ThemeColors.ToColor(RoomLighting.KeyColor);
        if (light.type == LightType.Point || light.type == LightType.Spot) light.range = RoomLightRange;
        light.shadows = LightShadows.None;
        light.cullingMask = RoomLightMask;
        if (light.type == LightType.Spot)
        {
            // A downward pool under the fixture; the FBX axis conversion is not trusted for the aim.
            light.spotAngle = RoomLighting.KeySpotOuterDeg;
            light.innerSpotAngle = RoomLighting.KeySpotInnerDeg;
            light.transform.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
        }
    }

    private static void RemoveMissingScripts(UnityEngine.SceneManagement.Scene scene)
    {
        foreach (var root in scene.GetRootGameObjects())
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject);
    }

    // COL_* meshes: a BoxCollider sized to the mesh, no renderer, Ignore Raycast layer (blocks the CharacterController,
    // skipped by the OnMouse* ray so the shell never steals clicks).
    private static bool MakeCollisionProxy(Transform t)
    {
        var mf = t.GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null)
        {
            Debug.LogWarning("[Phase2SceneBuilder] " + t.name + " has no mesh to size a collider from.");
            return false;
        }
        var box = t.GetComponent<BoxCollider>();
        if (box == null) box = t.gameObject.AddComponent<BoxCollider>();
        box.center = mf.sharedMesh.bounds.center;
        box.size = mf.sharedMesh.bounds.size;
        box.isTrigger = false;
        var mr = t.GetComponent<MeshRenderer>();
        if (mr != null) mr.enabled = false;
        t.gameObject.layer = LayerMask.NameToLayer("Ignore Raycast");
        return true;
    }

    // Bounds of every mesh at or below `root`, in root's local space (exact for yawed and pitched panels).
    private static bool TryLocalBounds(Transform root, out Bounds bounds)
    {
        bool has = false;
        bounds = new Bounds();
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            var mr = mf.GetComponent<MeshRenderer>();
            if (mr == null || !mr.enabled) continue;
            Bounds mb = mf.sharedMesh.bounds;
            Vector3 c = mb.center, e = mb.extents;
            for (int i = 0; i < 8; i++)
            {
                var corner = c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
                Vector3 p = root.InverseTransformPoint(mf.transform.TransformPoint(corner));
                if (!has) { bounds = new Bounds(p, Vector3.zero); has = true; }
                else bounds.Encapsulate(p);
            }
        }
        return has;
    }

    // Draw-call budget: every renderer of the room that never moves is flagged for static batching, so the many small kit
    // meshes (shared materials) combine at build/enter-play instead of costing a draw each. Not flagged: anything under a
    // moving or bound pivot (INT_, BIND_, CRT_, PART_ covers, out-of-service parts), the reactor hall (HallBuilder flags its
    // own), procedure clipboards, the plant-overview wall (its view drives it), screens and counter windows (their materials
    // are swapped at runtime), anything with its own behaviour (the CeilingPart marker is not one), and disabled renderers (collision proxies).
    // Any behaviour disqualifies a renderer except the CeilingPart marker, which only tags a part for the top-view hide and the fixture scan.
    static bool HasBehaviour(GameObject go)
    {
        foreach (var mb in go.GetComponents<MonoBehaviour>())
            if (mb != null && !(mb is CeilingPart)) return true;
        return false;
    }

    public static int MarkStaticBatching(GameObject crRoot)
    {
        int flagged = 0;
        foreach (var r in crRoot.GetComponentsInChildren<MeshRenderer>(true))
        {
            var go = r.gameObject;
            if (!r.enabled || go.layer == HallLayer || HasBehaviour(go)) continue;
            if (StaticExcluded(go.transform, crRoot.transform)) continue;
            bool screenMaterial = false;
            foreach (var m in r.sharedMaterials)
                if (m != null && m.name.IndexOf("CrtScreen", System.StringComparison.OrdinalIgnoreCase) >= 0) { screenMaterial = true; break; }
            if (screenMaterial) continue;
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
            flagged++;
        }
        Debug.Log("[Phase2SceneBuilder] " + flagged + " room renderers flagged for static batching.");
        return flagged;
    }

    // Occlusion (world rework KTD11): every renderer that is already static for batching is also an occludee, and every large opaque
    // one is an occluder (never in the reactor hall: its pool water and glow volumes sit among the geometry, and the hall is only ever an occludee), so the baked volume hides the control room and hall behind the wing walls (and the wing behind the room).
    // Moving objects carry no static flag and so stay out; they are still culled dynamically against the baked occluders. The wing
    // doorways are permanent openings (no door leaf), so there are no OcclusionPortals.
    public const float OccluderMinSizeM = 1.5f;
    public static int ApplyOcclusionFlags(UnityEngine.SceneManagement.Scene scene)
    {
        int occludees = 0, occluders = 0;
        foreach (var root in scene.GetRootGameObjects())
        {
            if (root.name != "ControlRoom" && root.name != HallBuilder.RootName && System.Array.IndexOf(WingBuilder.RootNames, root.name) < 0) continue;
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                var go = r.gameObject;
                var flags = GameObjectUtility.GetStaticEditorFlags(go);
                if ((flags & StaticEditorFlags.BatchingStatic) == 0 || !r.enabled) continue;
                flags |= StaticEditorFlags.OccludeeStatic;
                occludees++;
                var size = r.bounds.size;
                if (root.name != HallBuilder.RootName && IsOpaque(r) && Mathf.Max(size.x, Mathf.Max(size.y, size.z)) >= OccluderMinSizeM) { flags |= StaticEditorFlags.OccluderStatic; occluders++; }
                GameObjectUtility.SetStaticEditorFlags(go, flags);
            }
        }
        Debug.Log("[Phase2SceneBuilder] occlusion flags: " + occludees + " occludees, " + occluders + " occluders.");
        return occluders;
    }

    // True only for a fully opaque surface: queue below 2450 and, for a material that has a Surface type (URP) or Rendering Mode (Standard), opaque. Transparent, fade and
    // cutout surfaces (water, glass, glow cones, haze) never occlude.
    public static bool IsOpaque(Renderer r)
    {
        foreach (var m in r.sharedMaterials)
        {
            if (m == null || m.renderQueue >= 2450) return false;
            if (m.HasProperty("_Surface") && m.GetFloat("_Surface") != 0f) return false;
            if (m.HasProperty("_Mode") && m.GetFloat("_Mode") != 0f) return false;
        }
        return true;
    }

    // Bakes the occlusion volume for the open scene (stored beside it as Assets/Scenes/Bootstrap/OcclusionCullingData.asset).
    private static void BakeOcclusion()
    {
        StaticOcclusionCulling.smallestOccluder = OccluderMinSizeM;
        StaticOcclusionCulling.smallestHole = 0.25f;
        StaticOcclusionCulling.backfaceThreshold = 100f;
        if (!StaticOcclusionCulling.Compute()) Debug.LogError("[Phase2SceneBuilder] occlusion bake failed.");
        else Debug.Log("[Phase2SceneBuilder] occlusion baked (" + StaticOcclusionCulling.umbraDataSize + " bytes).");
    }

    private static bool StaticExcluded(Transform t, Transform stop)
    {
        for (; t != null && t != stop; t = t.parent)
        {
            string n = t.name;
            if (n.StartsWith("INT_") || n.StartsWith("BIND_") || n.StartsWith("CRT_") || n.StartsWith("OOS_Part_")
                || n.IndexOf("_PART_", System.StringComparison.OrdinalIgnoreCase) >= 0
                || n.StartsWith("CLIPBOARD_") || n == "WholePlantOverview" || n.StartsWith("TaskLight_")
                || n.StartsWith("Window_") || n.StartsWith("Door_"))
                return true;
        }
        return false;
    }

    // The kit's auxiliary cover pivots (PART_Guard / PART_ScramCover) are siblings of the INT_ pivot, so the fitted
    // box would miss clicks on the guard or SCRAM cover. Grow the box to include their meshes (local space of `t`).
    private static void ExpandColliderToAux(Transform t)
    {
        var ctl = FindCtlRoot(t);
        var box = t.GetComponent<BoxCollider>();
        if (ctl == null || box == null) return;
        Bounds b = new Bounds(box.center, box.size);
        bool any = false;
        foreach (Transform aux in ctl.GetComponentsInChildren<Transform>(true))
        {
            if (aux == t || aux.IsChildOf(t)) continue;
            string n = aux.name;
            if (!n.EndsWith("_PART_Guard", System.StringComparison.OrdinalIgnoreCase)
                && !n.EndsWith("_PART_ScramCover", System.StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var mf in aux.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || !mr.enabled) continue;
                Bounds mb = mf.sharedMesh.bounds;
                Vector3 c = mb.center, e = mb.extents;
                for (int i = 0; i < 8; i++)
                {
                    var corner = c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
                    Vector3 p = t.InverseTransformPoint(mf.transform.TransformPoint(corner));
                    b.Encapsulate(p);
                    any = true;
                }
            }
        }
        if (!any) return;
        box.center = b.center;
        box.size = b.size;
    }

    // Sizes a BoxCollider on `t` to the meshes at or below it (an empty pivot has none of its own); never thinner than
    // minSide metres so a small control stays clickable.
    private static void FitCollider(Transform t, float minSide)
    {
        var box = t.GetComponent<BoxCollider>();
        if (box == null) box = t.gameObject.AddComponent<BoxCollider>();
        Bounds b;
        float s = Mathf.Max(1e-4f, (Mathf.Abs(t.lossyScale.x) + Mathf.Abs(t.lossyScale.y) + Mathf.Abs(t.lossyScale.z)) / 3f);
        float min = minSide / s;
        if (!TryLocalBounds(t, out b))
        {
            box.center = Vector3.zero;
            box.size = new Vector3(min, min, min);
        }
        else
        {
            box.center = b.center;
            box.size = new Vector3(Mathf.Max(b.size.x, min), Mathf.Max(b.size.y, min), Mathf.Max(b.size.z, min));
        }
        box.isTrigger = false;
    }

    // The Kokoro voice lines (tools/voice): every AudioClip under Assets/Audio/Voice, named by file stem.
    private static AudioClip[] LoadVoiceClips()
    {
        var clips = new List<AudioClip>();
        foreach (var guid in AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/Audio/Voice" }))
        {
            var c = AssetDatabase.LoadAssetAtPath<AudioClip>(AssetDatabase.GUIDToAssetPath(guid));
            if (c != null) clips.Add(c);
        }
        return clips.ToArray();
    }
}
