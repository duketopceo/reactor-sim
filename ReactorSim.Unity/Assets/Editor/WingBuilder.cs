using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using ReactorSim;
using ReactorSim.View3D;

// World rework U5: builds the east wing from the RouteGraph contract and the three Blender FBX files (WingCorridor, WingTurbineHall,
// WingDeck). Four scene roots, one per RouteGraph space: Wing_Corridor, Wing_Lift (lobby and the two cabins), Wing_Deck (the tunnel to
// the pool-rim walkway) and Wing_TurbineHall (the shell and, from TurbineHall.fbx, the turbine, generator, condenser and feed-pump group with
// their status plates; TurbineHallBinder drives the rotor and the plates). Everything sits on the Wing layer, which the
// room lights and the hall lights both skip; the wing's own lights light only this layer, so the control room's look and light count
// are unchanged. The two exceptions are the control-room doorway frame and its name plate, which stand in the control room's east wall
// and keep the default layer so the room lights read them.
// Route frame to Unity: (x, y, h) is (-x, h, -y), yaw = heading + 180 (RouteFrame). The FBX files import in the same frame, so each
// FBX instance sits at the origin and only its pivots are moved to their parent roots.
// Colliders are box proxies on Ignore Raycast, like the control room's COL_ proxies: walls and floors only, no ceilings. The deck's
// walkway uses the existing Hall_Deck mesh as a MeshCollider on a Wing_Deck object (no second deck mesh, and the hall keeps none).
public static class WingBuilder
{
    public const int WingLayer = 10;
    public const string CorridorRoot = "Wing_Corridor", LiftRoot = "Wing_Lift", DeckRoot = "Wing_Deck", TurbineRoot = "Wing_TurbineHall";
    public static readonly string[] RootNames = { CorridorRoot, LiftRoot, DeckRoot, TurbineRoot };

    private const string FbxDir = "Assets/Blender";
    private const int IgnoreRaycastLayer = ControlRoomSceneBuilder.IgnoreRaycastLayer;

    // Plate pivots authored in WingCorridor.blend (make_wing_corridor.py), by RouteGraph plate ID.
    private static readonly Dictionary<string, string> PlatePivots = new Dictionary<string, string>
    {
        { "plate.control_door", "RS_WNG_PlateControlDoor_PIV" },
        { "plate.lift_lobby", "RS_WNG_PlateLiftLobby_PIV" },
        { "plate.turbine_entrance", "RS_WNG_PlateTurbineEntrance_PIV" },
    };

    private sealed class Look
    {
        public Material floorVinyl, floorConcrete, wall, carWall, ceiling, turbineWall, turbineCeiling, light, stripe;
    }

    private static readonly string[] RequiredFbx = { "WingCorridor", "WingTurbineHall", "WingDeck", "TurbineHall" };

    /// <summary>Throws when a required wing FBX is missing. The scene builder calls this before it deletes the old wing or cuts the doorway, so a failed build never saves a half-built scene.</summary>
    public static void RequireFbxes()
    {
        var missing = new List<string>();
        foreach (string n in RequiredFbx)
            if (AssetDatabase.LoadAssetAtPath<GameObject>(FbxDir + "/" + n + ".fbx") == null) missing.Add(n + ".fbx");
        if (missing.Count > 0)
            throw new System.InvalidOperationException("[WingBuilder] wing FBX missing under " + FbxDir + ": " + string.Join(", ", missing)
                + " (run the Blender export and sync); scene not rebuilt.");
    }

    /// <summary>Builds every wing root in the scene (the caller has already deleted the old ones).</summary>
    public static void Build(UnityEngine.SceneManagement.Scene scene, GameObject controlRoom)
    {
        RequireFbxes();
        var corridorFbx = AssetDatabase.LoadAssetAtPath<GameObject>(FbxDir + "/WingCorridor.fbx");
        var turbineFbx = AssetDatabase.LoadAssetAtPath<GameObject>(FbxDir + "/WingTurbineHall.fbx");
        var deckFbx = AssetDatabase.LoadAssetAtPath<GameObject>(FbxDir + "/WingDeck.fbx");
        var equipmentFbx = AssetDatabase.LoadAssetAtPath<GameObject>(FbxDir + "/TurbineHall.fbx");

        var roots = new Dictionary<string, GameObject>();
        foreach (string n in RootNames)
        {
            var go = new GameObject(n);
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, scene);
            roots[n] = go;
        }

        // Pivots out of each FBX into their space roots (world transforms kept: the FBX roots sit at the origin).
        Adopt(corridorFbx, new Dictionary<string, string> { { "RS_WNG_Corridor_PIV", CorridorRoot }, { "RS_WNG_ControlDoorFrame_PIV", CorridorRoot },
            { "RS_WNG_PlateControlDoor_PIV", CorridorRoot }, { "RS_WNG_PlateLiftLobby_PIV", CorridorRoot }, { "RS_WNG_PlateTurbineEntrance_PIV", CorridorRoot } }, roots);
        Adopt(turbineFbx, new Dictionary<string, string> { { "RS_WNG_LiftLobby_PIV", LiftRoot }, { "RS_WNG_LiftCar_PIV", LiftRoot },
            { "RS_WNG_TurbineShell_PIV", TurbineRoot } }, roots);
        var equipmentPivots = new Dictionary<string, string>();
        foreach (string id in TurbineHallModel.EquipmentIds)
        {
            equipmentPivots[TurbineHallModel.EquipmentPivot(id)] = TurbineRoot;
            equipmentPivots[TurbineHallModel.PlatePivot(id)] = TurbineRoot;
        }
        equipmentPivots[PumpStationLayout.PumpPivot] = TurbineRoot;
        equipmentPivots[PumpStationLayout.PanelPivot] = TurbineRoot;   // the beacon and tag pivots are its children
        Adopt(equipmentFbx, equipmentPivots, roots);
        Adopt(deckFbx, new Dictionary<string, string> { { "RS_WNG_DeckTunnel_PIV", DeckRoot }, { "RS_WNG_DeckRails_PIV", DeckRoot } }, roots);

        PlacePlates(roots[CorridorRoot].transform);
        Look look = MakeLook(roots[CorridorRoot].transform);
        ApplyLook(roots, look);
        PlaceDressing(roots, controlRoom);
        BuildLights(roots);
        BuildColliders(roots);

        // Layers: every wing object on the Wing layer, then the room-side pieces back on the default layer and the proxies on Ignore Raycast.
        foreach (var root in roots.Values)
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = WingLayer;
        foreach (string pivot in new[] { "RS_WNG_ControlDoorFrame_PIV", "plate.control_door" })
        {
            var t = ControlRoomSceneBuilder.FindDeep(roots[CorridorRoot].transform, pivot);
            if (t != null) foreach (var c in t.GetComponentsInChildren<Transform>(true)) c.gameObject.layer = 0;
        }
        foreach (var root in roots.Values)
        {
            foreach (var c in root.GetComponentsInChildren<Collider>(true)) c.gameObject.layer = IgnoreRaycastLayer;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
            ControlRoomSceneBuilder.MarkStaticBatching(root);
        }
        // Everything is static for batching except the moving rotor (it turns every frame).
        var rotor = ControlRoomSceneBuilder.FindDeep(roots[TurbineRoot].transform, TurbineHallModel.RotorPivot);
        if (rotor != null)
            foreach (var t in rotor.GetComponentsInChildren<Transform>(true)) GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
        else Debug.LogError("[WingBuilder] " + TurbineHallModel.RotorPivot + " not found; the turbine rotor will not turn.");
        // Pump A shakes and its beacon and lockout tag switch on and off, so their meshes stay out of static batching too.
        foreach (string pivot in PumpStationLayout.MovingPivots)
        {
            var moving = ControlRoomSceneBuilder.FindDeep(roots[TurbineRoot].transform, pivot);
            if (moving != null)
                foreach (var t in moving.GetComponentsInChildren<Transform>(true)) GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
            else Debug.LogError("[WingBuilder] " + pivot + " not found; the pump station will not move.");
        }
        roots[TurbineRoot].AddComponent<TurbineHallBinder>();
        roots[TurbineRoot].AddComponent<PumpVisuals>();
        roots[TurbineRoot].AddComponent<PumpStationInteraction>();

        var lift = roots[LiftRoot].AddComponent<LiftInteraction>();
        var carLight = ControlRoomSceneBuilder.FindDeep(roots[LiftRoot].transform, "Light_LiftCar");
        lift.carLight = carLight != null ? carLight.GetComponent<Light>() : null;
        Debug.Log("[WingBuilder] wing built: " + string.Join(", ", RootNames));
    }

    private static void Adopt(GameObject fbx, Dictionary<string, string> pivotToRoot, Dictionary<string, GameObject> roots)
    {
        var inst = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
        // Pivots move to other parents, which a prefab instance does not allow; the meshes and materials stay the FBX's.
        PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        foreach (var kv in pivotToRoot)
        {
            var pivot = ControlRoomSceneBuilder.FindDeep(inst.transform, kv.Key);
            if (pivot == null) { Debug.LogError("[WingBuilder] " + kv.Key + " missing from " + fbx.name + ".fbx"); continue; }
            pivot.SetParent(roots[kv.Value].transform, true);
        }
        Object.DestroyImmediate(inst);
    }

    // ---- name plates ----

    private static void PlacePlates(Transform corridor)
    {
        foreach (var plate in RouteGraph.NamePlates)
        {
            string pivotName;
            if (!PlatePivots.TryGetValue(plate.Id, out pivotName)) { Debug.LogError("[WingBuilder] no pivot for " + plate.Id); continue; }
            var pivot = ControlRoomSceneBuilder.FindDeep(corridor, pivotName);
            if (pivot == null) { Debug.LogError("[WingBuilder] " + pivotName + " not found"); continue; }
            // Same rule as the control room's dressing: a Blender yaw is a Unity yaw of -yaw, on top of the pivot's imported rotation.
            float yaw = RouteFrame.PlateYawDeg(plate.FaceHeadingDeg);
            pivot.position = new Vector3(RouteFrame.UnityX(plate.X), plate.CentreH, RouteFrame.UnityZ(plate.Y));
            pivot.rotation = Quaternion.Euler(0f, -yaw, 0f) * pivot.localRotation;
            pivot.name = plate.Id;
        }
    }

    // ---- look ----

    private static Look MakeLook(Transform corridor)
    {
        var look = new Look();
        var speckle = AssetDatabase.LoadAssetAtPath<Texture2D>(FbxDir + "/Textures/T_FloorSpeckle_BaseColor.png");
        var concreteMap = AssetDatabase.LoadAssetAtPath<Texture2D>(FbxDir + "/Textures/T_HallConcrete_BaseColor.png");
        if (speckle == null) Debug.LogWarning("[WingBuilder] T_FloorSpeckle_BaseColor.png missing; wing floors stay a flat colour.");
        if (concreteMap == null) Debug.LogWarning("[WingBuilder] T_HallConcrete_BaseColor.png missing; the turbine hall stays a flat grey.");

        look.floorVinyl = Make("M_WingFloorVinyl", ThemeColors.ToColor(RoomLighting.FloorTint), 0f, 0.25f);
        if (speckle != null)
        {
            look.floorVinyl.mainTexture = speckle;
            look.floorVinyl.mainTextureScale = new Vector2(1f / RoomLighting.FloorTileM, 1f / RoomLighting.FloorTileM);
            BlenderAssetPostprocessor.RequireDetailMaps(look.floorVinyl, "FloorSpeckle", "WingBuilder");
        }
        look.wall = Make("M_WingWall", ThemeColors.ToColor(RoomLighting.WallAlbedo), 0f, 0.15f, RoomLighting.WallFill);
        look.carWall = Make("M_WingCarWall", ThemeColors.ToColor(RoomLighting.PanelFaceAlbedo) * new Color(1.15f, 1.15f, 1.15f, 1f), 0.1f, 0.3f, 0.18f);
        look.ceiling = Make("M_WingCeiling", ThemeColors.ToColor(RoomLighting.CeilingAlbedo), 0f, 0.1f, RoomLighting.CeilingFill);

        bool mapped = concreteMap != null;
        look.floorConcrete = Make("M_WingTurbineFloor", HallBuilder.ConcreteTint(HallPalette.Deck, mapped), 0f, 0.12f);
        look.turbineWall = Make("M_WingTurbineWall", HallBuilder.ConcreteTint(HallPalette.Concrete, mapped), 0f, 0.1f);
        look.turbineCeiling = Make("M_WingTurbineCeiling", HallBuilder.ConcreteTint(new[] { 0.34f, 0.37f, 0.41f }, mapped), 0f, 0.1f);
        if (mapped)
        {
            foreach (var m in new[] { look.floorConcrete, look.turbineWall, look.turbineCeiling })
            {
                m.mainTexture = concreteMap;
                m.mainTextureScale = new Vector2(1f / HallBuilder.HallConcreteTileM, 1f / HallBuilder.HallConcreteTileM);
                BlenderAssetPostprocessor.RequireDetailMaps(m, "HallConcrete", "WingBuilder");
            }
        }
        foreach (var m in new[] { look.turbineWall, look.turbineCeiling }) SetEmission(m, m.color * 0.12f);

        look.light = Make("M_WingLightPanel", Color.white, 0f, 0.1f);
        SetEmission(look.light, ThemeColors.ToColor(RoomLighting.FixtureEmissionTint) * RoomLighting.FixtureEmissionScale * 1.1f);
        look.stripe = Make("M_WingHazardStripe", new Color(HallPalette.CranePaint[0], HallPalette.CranePaint[1], HallPalette.CranePaint[2]), 0f, 0.3f);
        return look;
    }

    private static Material Make(string name, Color colour, float metallic, float smoothness, float fill = 0f)
    {
        var m = ControlRoomSceneBuilder.MakeMaterial(name, colour, false, false);
        ControlRoomSceneBuilder.SetMetalGloss(m, metallic, smoothness);
        if (fill > 0f) SetEmission(m, colour * fill);
        return m;
    }

    private static void SetEmission(Material m, Color colour)
    {
        if (!m.HasProperty("_EmissionColor")) return;
        m.EnableKeyword("_EMISSION");
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        m.SetColor("_EmissionColor", colour);
    }

    // Role from the mesh name (RS_WNG_<Space>_<Role>_LOD0): floors, walls, ceilings, light panels and the hazard stripe get the wing
    // look; trim, baseboards, call panels, rails and plates keep the exported master materials.
    private static void ApplyLook(Dictionary<string, GameObject> roots, Look look)
    {
        int restyled = 0;
        foreach (var kv in roots)
        {
            bool turbine = kv.Key == TurbineRoot;
            foreach (var r in kv.Value.GetComponentsInChildren<MeshRenderer>(true))
            {
                string n = r.gameObject.name;
                Material m = null;
                if (n.Contains("_Floor_")) m = turbine ? look.floorConcrete : look.floorVinyl;
                else if (n.Contains("_CarWall_")) m = look.carWall;
                else if (n.Contains("_Wall_")) m = turbine ? look.turbineWall : look.wall;
                else if (n.Contains("_Ceiling_")) m = turbine ? look.turbineCeiling : look.ceiling;
                else if (n.Contains("_Light_")) m = look.light;
                else if (n.Contains("_Stripe_")) m = look.stripe;
                if (m == null) continue;
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = m;
                r.sharedMaterials = mats;
                restyled++;
            }
        }
        Debug.Log("[WingBuilder] " + restyled + " wing surfaces restyled.");
    }

    // ---- dressing: a few shared props from SetDressing.fbx, no colliders, the room's own materials ----

    private struct Prop
    {
        public string id, root; public float x, y, h, yaw;
        public Prop(string id, string root, float x, float y, float h, float yaw) { this.id = id; this.root = root; this.x = x; this.y = y; this.h = h; this.yaw = yaw; }
    }

    private static void PlaceDressing(Dictionary<string, GameObject> roots, GameObject controlRoom)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FbxDir + "/SetDressing.fbx");
        if (prefab == null) { Debug.LogError("[WingBuilder] SetDressing.fbx not found; no wing dressing placed."); return; }
        var shared = new Dictionary<string, Material>();
        foreach (var rr in controlRoom.GetComponentsInChildren<MeshRenderer>(true))
            foreach (var m in rr.sharedMaterials)
                if (m != null && !shared.ContainsKey(m.name)) shared[m.name] = m;

        // Cable trays run along the corridor's north side; an extinguisher in the corridor and one in the lobby. Yaw 0 faces south (-y), 90 east (+x).
        var props = new List<Prop>
        {
            new Prop("CableTray", CorridorRoot, 14.2f, 2.70f, 3.00f, 0f), new Prop("CableTray", CorridorRoot, 18.2f, 2.70f, 3.00f, 0f),
            new Prop("CableTray", CorridorRoot, 22.2f, 2.70f, 3.00f, 0f), new Prop("CableTray", CorridorRoot, 26.2f, 2.70f, 3.00f, 0f),
            new Prop("FireExtinguisher", CorridorRoot, 24.0f, 2.98f, 0.90f, 0f),
            new Prop("FireExtinguisher", LiftRoot, 14.82f, 0.00f, 0.90f, 90f),
        };
        int placed = 0;
        foreach (var p in props)
        {
            Transform src = ControlRoomSceneBuilder.FindDeep(prefab.transform, "RS_DRS_" + p.id + "_PIV");
            if (src == null) { Debug.LogError("[WingBuilder] dressing prop " + p.id + " not in SetDressing.fbx"); continue; }
            var go = Object.Instantiate(src.gameObject, roots[p.root].transform);
            go.name = p.id + "_" + placed.ToString("00");
            go.transform.localPosition = new Vector3(RouteFrame.UnityX(p.x), p.h, RouteFrame.UnityZ(p.y));
            go.transform.localRotation = Quaternion.Euler(0f, -p.yaw, 0f) * src.localRotation;
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            foreach (var rr in go.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mats = rr.sharedMaterials;
                for (int k = 0; k < mats.Length; k++)
                    if (mats[k] != null && shared.TryGetValue(mats[k].name, out var room)) mats[k] = room;
                rr.sharedMaterials = mats;
            }
            placed++;
        }
        Debug.Log("[WingBuilder] " + placed + " dressing props placed.");
    }

    // ---- lights: wing layer only, no shadows; counts are RouteGraph caps (corridor 2, lift 2: lobby + car, deck 1, turbine hall 2) ----

    private static void BuildLights(Dictionary<string, GameObject> roots)
    {
        AddLight(roots[CorridorRoot], "Light_Corridor_A", 16.0f, 2.0f, 2.9f, 11f, 0.9f, ThemeColors.ToColor(RoomLighting.KeyColor));
        AddLight(roots[CorridorRoot], "Light_Corridor_B", 25.0f, 2.0f, 2.9f, 11f, 0.9f, ThemeColors.ToColor(RoomLighting.KeyColor));
        AddLight(roots[LiftRoot], "Light_LiftLobby", 17.3f, 0.0f, 2.8f, 8f, 0.9f, ThemeColors.ToColor(RoomLighting.KeyColor));
        // The car's light travels with the operator: LiftInteraction moves it to the landing being arrived at.
        AddLight(roots[LiftRoot], "Light_LiftCar", 18.3f, RouteGraph.HallLiftOpening.Y, 2.8f, 6f, 0.9f, ThemeColors.ToColor(RoomLighting.KeyColor));
        AddLight(roots[DeckRoot], "Light_DeckTunnel", 15.2f, RouteGraph.HallLiftOpening.Y, RouteGraph.DeckFloorH + 2.0f, 7f, 0.9f, ThemeColors.ToColor(RoomLighting.KeyColor));
        var cool = new Color(0.90f, 0.93f, 1.00f);
        AddLight(roots[TurbineRoot], "Light_Turbine_A", 38.0f, 2.0f, 8.6f, 26f, 1.0f, cool);
        AddLight(roots[TurbineRoot], "Light_Turbine_B", 50.0f, 2.0f, 8.6f, 26f, 1.0f, cool);
    }

    private static void AddLight(GameObject root, string name, float x, float y, float h, float range, float intensity, Color colour)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root.transform, false);
        go.transform.position = new Vector3(RouteFrame.UnityX(x), h, RouteFrame.UnityZ(y));
        var l = go.AddComponent<Light>();
        l.type = LightType.Point;
        l.color = colour;
        l.intensity = intensity;
        l.range = range;
        l.shadows = LightShadows.None;
        l.cullingMask = 1 << WingLayer;
    }

    // ---- colliders ----

    private static GameObject Col(GameObject root, string name, float x0, float x1, float y0, float y1, float h0, float h1)
    {
        var go = new GameObject("COL_" + name);
        go.transform.SetParent(root.transform, false);
        go.transform.position = new Vector3(-(x0 + x1) * 0.5f, (h0 + h1) * 0.5f, -(y0 + y1) * 0.5f);
        var box = go.AddComponent<BoxCollider>();
        box.size = new Vector3(Mathf.Abs(x1 - x0), Mathf.Abs(h1 - h0), Mathf.Abs(y1 - y0));
        return go;
    }

    private const float Slab = 0.3f, WallT = RouteGraph.WallThickness;

    private static void BuildColliders(Dictionary<string, GameObject> roots)
    {
        var corridor = RouteGraph.FindRoom("room.corridor").Interior;
        var lobby = RouteGraph.FindRoom("room.lift_lobby").Interior;
        var lift = RouteGraph.FindRoom("room.lift").Interior;
        var turbine = RouteGraph.FindRoom("room.turbine_hall").Interior;
        float top = RouteGraph.RoomCeiling;

        // Corridor: floor, north wall, south wall in two pieces round the lobby doorway. The west wall is the control room's; the east wall is
        // the turbine hall's and its doorway spans the corridor.
        var c = roots[CorridorRoot];
        Col(c, "Corridor_Floor", corridor.MinX, corridor.MaxX, corridor.MinY, corridor.MaxY, -Slab, 0f);
        Col(c, "Corridor_WallNorth", corridor.MinX, corridor.MaxX, corridor.MaxY, corridor.MaxY + WallT, 0f, top);
        var dl = RouteGraph.FindDoorway("door.corridor_lobby");
        Col(c, "Corridor_WallSouthW", corridor.MinX, dl.X - dl.Width * 0.5f, corridor.MinY - WallT, corridor.MinY, 0f, top);
        Col(c, "Corridor_WallSouthE", dl.X + dl.Width * 0.5f, corridor.MaxX, corridor.MinY - WallT, corridor.MinY, 0f, top);

        // Lift: lobby (floor, west, east, south in two pieces round the lift door) and the two cabins. The lobby's north wall is the corridor's.
        var l = roots[LiftRoot];
        var dlift = RouteGraph.FindDoorway("door.lobby_lift");
        Col(l, "Lobby_Floor", lobby.MinX, lobby.MaxX, lobby.MinY, lobby.MaxY, -Slab, 0f);
        Col(l, "Lobby_WallWest", lobby.MinX - WallT, lobby.MinX, lobby.MinY - WallT, lobby.MaxY + WallT, 0f, top);
        Col(l, "Lobby_WallEast", lobby.MaxX, lobby.MaxX + WallT, lobby.MinY - WallT, lobby.MaxY + WallT, 0f, top);
        Col(l, "Lobby_WallSouthW", lobby.MinX - WallT, dlift.X - dlift.Width * 0.5f, lobby.MinY - WallT, lobby.MinY, 0f, top);
        Col(l, "Lobby_WallSouthE", dlift.X + dlift.Width * 0.5f, lobby.MaxX + WallT, lobby.MinY - WallT, lobby.MinY, 0f, top);
        var dd = RouteGraph.FindDoorway("door.lift_deck");
        foreach (float h0 in new[] { 0f, RouteGraph.DeckFloorH })
        {
            string tag = h0 == 0f ? "CarLower" : "CarUpper";
            Col(l, tag + "_Floor", lift.MinX, lift.MaxX, lift.MinY, lift.MaxY, h0 - Slab, h0);
            Col(l, tag + "_WallSouth", lift.MinX - WallT, lift.MaxX + WallT, lift.MinY - WallT, lift.MinY, h0, h0 + top);
            Col(l, tag + "_WallEast", lift.MaxX, lift.MaxX + WallT, lift.MinY, lift.MaxY, h0, h0 + top);
            if (h0 == 0f)
                Col(l, tag + "_WallWest", lift.MinX - WallT, lift.MinX, lift.MinY, lift.MaxY, h0, h0 + top);
            else
            {
                Col(l, tag + "_WallNorth", lift.MinX - WallT, lift.MaxX + WallT, lift.MaxY, lift.MaxY + WallT, h0, h0 + top);
                Col(l, tag + "_WallWestS", lift.MinX - WallT, lift.MinX, lift.MinY, dd.Y - dd.Width * 0.5f, h0, h0 + top);
                Col(l, tag + "_WallWestN", lift.MinX - WallT, lift.MinX, dd.Y + dd.Width * 0.5f, lift.MaxY, h0, h0 + top);
            }
        }

        // Turbine hall: floor and four walls, the west one in two pieces round the entrance.
        var t = roots[TurbineRoot];
        var dt = RouteGraph.FindDoorway("door.corridor_turbine");
        Col(t, "Turbine_Floor", turbine.MinX - WallT, turbine.MaxX, turbine.MinY, turbine.MaxY, -Slab, 0f);
        Col(t, "Turbine_WallNorth", turbine.MinX - WallT, turbine.MaxX + WallT, turbine.MaxY, turbine.MaxY + WallT, 0f, turbine.MaxH);
        Col(t, "Turbine_WallSouth", turbine.MinX - WallT, turbine.MaxX + WallT, turbine.MinY - WallT, turbine.MinY, 0f, turbine.MaxH);
        Col(t, "Turbine_WallEast", turbine.MaxX, turbine.MaxX + WallT, turbine.MinY, turbine.MaxY, 0f, turbine.MaxH);
        Col(t, "Turbine_WallWestS", turbine.MinX - WallT, turbine.MinX, turbine.MinY - WallT, dt.Y - dt.Width * 0.5f, 0f, turbine.MaxH);
        Col(t, "Turbine_WallWestN", turbine.MinX - WallT, turbine.MinX, dt.Y + dt.Width * 0.5f, turbine.MaxY + WallT, 0f, turbine.MaxH);

        // Equipment: one box per footprint (RouteGraph frame, from TurbineHallModel) so the operator cannot walk through it.
        foreach (string id in TurbineHallModel.EquipmentIds)
        {
            var f = TurbineHallModel.Footprint(id);
            Col(t, "Equip_" + id.Substring(id.IndexOf('.') + 1), f.MinX, f.MaxX, f.MinY, f.MaxY, f.MinH, f.MaxH);
        }

        // The low cooling-water inlet pipe (x 37.9, radius 0.30, height 0.9) south of the condenser box; clear of the guided lane (y 0.5 to 3.5).
        Col(t, "Equip_CoolingInlet", 37.6f, 38.2f, -8.0f, -4.9f, 0.6f, 1.2f);

        BuildDeckColliders(roots[DeckRoot]);
    }

    // Deck: the tunnel's floor and walls, the Hall_Deck mesh as the walkway floor, and one barrier mesh that follows the deck's boundary
    // (pool edge, hall wall, the two ends) except across the lift opening, so the walk cannot leave the rim.
    private const float BarrierHeight = 1.4f, OpeningGapM = 1.2f;

    private static void BuildDeckColliders(GameObject deck)
    {
        var hall = HallVisibility.FindHall();
        if (hall == null) hall = GameObject.Find(HallBuilder.RootName);
        if (hall == null)
        {
            Debug.LogError("[WingBuilder] the reactor hall is not built; the deck has no colliders.");
            return;
        }
        float dh = RouteGraph.DeckFloorH, y0 = RouteGraph.FindRoom("room.reactor_deck").Interior.MinY, y1 = RouteGraph.FindRoom("room.reactor_deck").Interior.MaxY;
        // The tunnel meets the shell where it is really built (HallBuilder.RouteAxis), 3 cm inside so each wall overlaps the shell.
        float northStart = HallBuilder.WallXAtRouteY(hall.transform, y1) - 0.03f, southStart = HallBuilder.WallXAtRouteY(hall.transform, y0) - 0.03f, endX = 17.0f;
        Col(deck, "Tunnel_Floor", northStart - 0.1f, endX, y0, y1, dh - Slab, dh);
        Col(deck, "Tunnel_WallNorth", northStart, endX + WallT, y1, y1 + WallT, dh, dh + 2.2f);
        Col(deck, "Tunnel_WallSouth", southStart, endX + WallT, y0 - WallT, y0, dh, dh + 2.2f);

        var deckT = ControlRoomSceneBuilder.FindDeep(hall.transform, "Hall_Deck");
        var deckMesh = deckT != null ? deckT.GetComponent<MeshFilter>() : null;
        if (deckMesh == null || deckMesh.sharedMesh == null)
        {
            Debug.LogError("[WingBuilder] Hall_Deck not found; the deck walkway has no collider.");
            return;
        }
        var floor = new GameObject("COL_Deck_Floor");
        floor.transform.SetParent(deck.transform, false);
        floor.transform.SetPositionAndRotation(deckT.position, deckT.rotation);
        floor.AddComponent<MeshCollider>().sharedMesh = deckMesh.sharedMesh;

        var op = RouteGraph.HallLiftOpening;
        var gap = new Vector3(RouteFrame.UnityX(HallBuilder.WallXAtRouteY(hall.transform, op.Y)), 0f, RouteFrame.UnityZ(op.Y));
        var barrier = new GameObject("COL_Deck_Barrier");
        barrier.transform.SetParent(deck.transform, false);
        barrier.AddComponent<MeshCollider>().sharedMesh = BoundaryWall(deckMesh.sharedMesh, deckT, dh, BarrierHeight, gap, OpeningGapM);
    }

    // Vertical, double-sided walls over every boundary edge of the deck mesh (an edge used by one triangle), in world space; edges whose
    // middle is within gapRadius of `gap` (plan) are left open.
    private static Mesh BoundaryWall(Mesh deckMesh, Transform deckT, float deckWorldY, float height, Vector3 gap, float gapRadius)
    {
        var verts = deckMesh.vertices;
        var tris = deckMesh.triangles;
        long Key(int a, int b) { return a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a; }
        // Weld by position (the builder writes unshared vertices per face) so the band's seams are not boundaries.
        var weld = new Dictionary<Vector3Int, int>();
        var remap = new int[verts.Length];
        for (int i = 0; i < verts.Length; i++)
        {
            Vector3 w = deckT.TransformPoint(verts[i]);
            var key = new Vector3Int(Mathf.RoundToInt(w.x * 1000f), Mathf.RoundToInt(w.y * 1000f), Mathf.RoundToInt(w.z * 1000f));
            int id;
            if (!weld.TryGetValue(key, out id)) { id = weld.Count; weld[key] = id; }
            remap[i] = id;
        }
        var welded = new Dictionary<long, int>();
        var worldPos = new Dictionary<int, Vector3>();
        for (int i = 0; i < verts.Length; i++) worldPos[remap[i]] = deckT.TransformPoint(verts[i]);
        for (int i = 0; i < tris.Length; i += 3)
            for (int e = 0; e < 3; e++)
            {
                int a = remap[tris[i + e]], b = remap[tris[i + (e + 1) % 3]];
                if (a == b) continue;
                long k = Key(a, b);
                int n;
                welded.TryGetValue(k, out n);
                welded[k] = n + 1;
            }

        var outV = new List<Vector3>();
        var outT = new List<int>();
        foreach (var kv in welded)
        {
            if (kv.Value != 1) continue;
            int a = (int)(kv.Key >> 32), b = (int)(kv.Key & 0xffffffff);
            Vector3 pa = worldPos[a], pb = worldPos[b];
            Vector3 mid = (pa + pb) * 0.5f;
            mid.y = 0f;
            if (Vector3.Distance(mid, gap) < gapRadius) continue;
            int s = outV.Count;
            outV.Add(new Vector3(pa.x, deckWorldY - 0.2f, pa.z));
            outV.Add(new Vector3(pb.x, deckWorldY - 0.2f, pb.z));
            outV.Add(new Vector3(pb.x, deckWorldY + height, pb.z));
            outV.Add(new Vector3(pa.x, deckWorldY + height, pa.z));
            outT.AddRange(new[] { s, s + 1, s + 2, s, s + 2, s + 3, s, s + 2, s + 1, s, s + 3, s + 2 });
        }
        var mesh = new Mesh { name = "DeckBarrier" };
        mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(outV);
        mesh.SetTriangles(outT, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>Triangles, renderers, lights and colliders under a wing root, in RouteGraph.Caps order, for the caps check.</summary>
    public static RouteGraph.Caps Measure(GameObject root)
    {
        int tris = 0, renderers = 0;
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            var r = mf.GetComponent<Renderer>();
            if (mf.sharedMesh == null || r == null) continue;
            for (int s = 0; s < mf.sharedMesh.subMeshCount; s++) tris += (int)(mf.sharedMesh.GetIndexCount(s) / 3);
            renderers++;
        }
        int lights = root.GetComponentsInChildren<Light>(true).Length;
        int colliders = root.GetComponentsInChildren<Collider>(true).Length;
        return new RouteGraph.Caps(tris, renderers, lights, colliders);
    }
}
