using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using ReactorSim;

// Batchmode check for the east wing (World rework U5), read from the BUILT objects: one root per RouteGraph space, every wing space inside
// its four caps (triangles, renderers, lights, colliders, measured here and judged by RouteGraph.EvaluateCaps), everything on the Wing
// layer (bar the control-room doorway frame and plate, which stay on the room layer), wing lights lighting only the Wing layer and never
// casting shadows, no room or hall light reaching the wing, the hall keeping no colliders and the deck no second deck mesh, and a rebuild
// twice giving identical counts. A negative control proves an over-cap count is reported. Prints "[WingCheck] OK/FAIL ..." and exits 0/1.
//   "<Unity.exe>" -batchmode -nographics -projectPath ReactorSim.Unity -executeMethod WingCheck.Run -quit -logFile out/unity-WingCheck.log
public static class WingCheck
{
    public static void Run()
    {
        int failures = 0;
        try
        {
            ControlRoomSceneBuilder.Build(false);
            var first = Measure();
            failures += CheckCaps(first);
            failures += CheckRules();
            failures += CheckTurbineHall();
            failures += CheckNegativeControl();
            failures += CheckMovingNotStatic();
            failures += CheckOcclusionFlags();
            failures += CheckLightBudget();
            failures += CheckFillEmission();
            failures += CheckNoTransparentOccluders();
            failures += CheckSeeThroughNeverOccluder();

            ControlRoomSceneBuilder.Build(false);
            var second = Measure();
            failures += Report(RootCount() == WingBuilder.RootNames.Length, "rebuilding twice leaves one root per wing space");
            foreach (var kv in first)
                failures += Report(second.ContainsKey(kv.Key) && Same(kv.Value, second[kv.Key]),
                    $"rebuilding twice gives identical counts for {kv.Key} ({Format(kv.Value)} / {(second.ContainsKey(kv.Key) ? Format(second[kv.Key]) : "missing")})");
        }
        catch (System.Exception ex)
        {
            Debug.LogError("[WingCheck] FAIL exception: " + ex);
            failures++;
        }
        Debug.Log("[WingCheck] " + (failures == 0 ? "PASS" : "FAILED") + ", " + failures + " failures");
        if (Application.isBatchMode) EditorApplication.Exit(failures == 0 ? 0 : 1);
    }

    private static Dictionary<string, RouteGraph.Caps> Measure()
    {
        var measured = new Dictionary<string, RouteGraph.Caps>();
        foreach (var space in RouteGraph.Spaces)
        {
            if (space.Existing) continue;
            var root = GameObject.Find(space.RootName);
            if (root != null) measured[space.Id] = WingBuilder.Measure(root);
        }
        return measured;
    }

    // R1: the wing wall and ceiling fill must really emit (keyword on, RealtimeEmissive), not be silently switched off by a GI flag of None.
    private static int CheckFillEmission()
    {
        int failures = 0, found = 0;
        foreach (string rootName in WingBuilder.RootNames)
        {
            var root = GameObject.Find(rootName);
            if (root == null) continue;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null || (m.name != "M_WingWall" && m.name != "M_WingCeiling")) continue;
                    found++;
                    bool ok = m.IsKeywordEnabled("_EMISSION") && m.globalIlluminationFlags == MaterialGlobalIlluminationFlags.RealtimeEmissive
                              && m.GetColor("_EmissionColor").maxColorComponent > 0f;
                    if (!ok) { failures++; Debug.LogError("[WingCheck] FAIL fill " + rootName + "/" + r.name + " " + m.name + ": _EMISSION " + m.IsKeywordEnabled("_EMISSION") + ", flags " + m.globalIlluminationFlags); }
                }
        }
        return failures + Report(found > 0 && failures == 0, $"wing wall and ceiling fill emits ({found} material uses, {failures} failing)");
    }

    private static string Format(RouteGraph.Caps c) { return $"tris {c.Triangles}, renderers {c.Renderers}, lights {c.Lights}, colliders {c.Colliders}"; }

    private static bool Same(RouteGraph.Caps a, RouteGraph.Caps b)
    {
        return a.Triangles == b.Triangles && a.Renderers == b.Renderers && a.Lights == b.Lights && a.Colliders == b.Colliders;
    }

    private static int CheckCaps(Dictionary<string, RouteGraph.Caps> measured)
    {
        foreach (var space in RouteGraph.Spaces)
        {
            if (space.Existing) continue;
            RouteGraph.Caps m;
            if (!measured.TryGetValue(space.Id, out m)) continue;
            Debug.Log($"[WingCheck] usage {space.Id}: tris {m.Triangles}/{space.Caps.Triangles}, renderers {m.Renderers}/{space.Caps.Renderers}, "
                      + $"colliders {m.Colliders}/{space.Caps.Colliders}, lights {m.Lights}/{space.Caps.Lights}");
        }
        var bad = RouteGraph.EvaluateCaps(measured);
        foreach (var line in bad) Debug.LogError("[WingCheck] FAIL " + line);
        return Report(bad.Count == 0, $"every wing space is within its caps ({bad.Count} breaches)") ;
    }

    // Deliberately low caps: the evaluator must name the space and the metric (and an unmeasured space must fail, not pass silently).
    private static int CheckNegativeControl()
    {
        var space = RouteGraph.Spaces[2];
        var over = RouteGraph.OverCap(new RouteGraph.Caps(1, 1, 0, 0), 2, 2, 1, 1);
        int f = Report(over.Count == 4, $"negative control: a deliberately low cap reports all four metrics ({string.Join(",", over.ToArray())})");
        var none = RouteGraph.EvaluateCaps(new Dictionary<string, RouteGraph.Caps>());
        f += Report(none.Count >= 4 && none.Exists(s => s.Contains(space.Id)), "negative control: unmeasured spaces fail, naming the space");
        return f;
    }

    private static int RootCount()
    {
        int n = 0;
        foreach (var go in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
            if (System.Array.IndexOf(WingBuilder.RootNames, go.name) >= 0) n++;
        return n;
    }

    private static int CheckRules()
    {
        int f = Report(RootCount() == WingBuilder.RootNames.Length, "one root per wing space: " + string.Join(", ", WingBuilder.RootNames));
        int offLayer = 0, badLight = 0, shadowLight = 0, badCollider = 0, shadowRenderers = 0, unbatched = 0, rotorStatic = 0;
        foreach (string name in WingBuilder.RootNames)
        {
            var root = GameObject.Find(name);
            if (root == null) { f += Report(false, name + " exists"); continue; }
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                bool roomSide = IsRoomSide(t, root.transform);
                bool isCollider = t.GetComponent<Collider>() != null;
                if (isCollider) { if (t.gameObject.layer != 2) badCollider++; }
                else if (t != root.transform && t.gameObject.layer != (roomSide ? 0 : WingBuilder.WingLayer)) offLayer++;
            }
            foreach (var l in root.GetComponentsInChildren<Light>(true))
            {
                if (l.cullingMask != 1 << WingBuilder.WingLayer) badLight++;
                if (l.shadows != LightShadows.None) shadowLight++;
            }
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off || r.receiveShadows) shadowRenderers++;
                // The turbine rotor is the one moving part: it must stay non-static, and nothing else may.
                bool underRotor = IsUnderRotor(r.transform) || IsUnderPumpStationMover(r.transform);
                if (r is MeshRenderer && r.enabled && !underRotor && !GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.BatchingStatic)) unbatched++;
                if (underRotor && GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.BatchingStatic)) rotorStatic++;
            }
        }
        f += Report(offLayer == 0, $"every wing object is on the Wing layer, bar the doorway frame and plate (off-layer: {offLayer})");
        f += Report(badCollider == 0, $"every wing collider is on Ignore Raycast (others: {badCollider})");
        f += Report(badLight == 0 && shadowLight == 0, $"wing lights light only the Wing layer and cast no shadows (bad mask {badLight}, shadows {shadowLight})");
        f += Report(shadowRenderers == 0, $"no wing renderer casts or receives shadows ({shadowRenderers})");
        f += Report(rotorStatic == 0, $"the turbine rotor and pump station moving meshes are not static ({rotorStatic} static)");
        f += Report(unbatched == 0, $"every wing renderer is flagged for static batching ({unbatched} not)");

        int roomLightsOnWing = 0, hallLightsOnWing = 0, sceneLights = 0;
        foreach (var l in Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (IsUnderAnyWing(l.transform)) continue;
            sceneLights++;
            if ((l.cullingMask & (1 << WingBuilder.WingLayer)) != 0)
            {
                if (l.cullingMask == 1 << ControlRoomSceneBuilder.HallLayer) hallLightsOnWing++; else roomLightsOnWing++;
            }
        }
        f += Report(roomLightsOnWing == 0 && hallLightsOnWing == 0, $"no room or hall light reaches the Wing layer (room {roomLightsOnWing}, hall {hallLightsOnWing} of {sceneLights})");

        var hall = GameObject.Find(HallBuilder.RootName);
        int hallColliders = hall != null ? hall.GetComponentsInChildren<Collider>(true).Length : -1;
        f += Report(hallColliders == 0, $"the hall keeps no colliders (found {hallColliders})");
        var deck = GameObject.Find(WingBuilder.DeckRoot);
        int deckMeshes = 0;
        if (deck != null)
            foreach (var mf in deck.GetComponentsInChildren<MeshFilter>(true))
                if (mf.sharedMesh != null && hall != null && mf.sharedMesh == hall.transform.Find("Hall_Deck").GetComponent<MeshFilter>().sharedMesh) deckMeshes++;
        f += Report(deckMeshes == 0, $"the deck has no duplicate Hall_Deck mesh renderer ({deckMeshes}); its walkway collider uses the Hall_Deck mesh");
        var deckCollider = deck != null ? ControlRoomSceneBuilder.FindDeep(deck.transform, "COL_Deck_Floor") : null;
        var mc = deckCollider != null ? deckCollider.GetComponent<MeshCollider>() : null;
        f += Report(mc != null && hall != null && mc.sharedMesh == hall.transform.Find("Hall_Deck").GetComponent<MeshFilter>().sharedMesh, "the deck walkway collider is the Hall_Deck mesh");
        var lift = GameObject.Find(WingBuilder.LiftRoot);
        f += Report(lift != null && lift.GetComponent<LiftInteraction>() != null && lift.GetComponent<LiftInteraction>().carLight != null, "Wing_Lift carries a LiftInteraction with the car light");
        return f;
    }

    // World rework U9: nothing that moves may carry any static flag (batching, occluder or occludee): a static flag would freeze it into a
    // batch or let a baked occlusion volume hide it. Moving: the turbine rotor, the hall's rod banks, primary-flow flywheels and rotor
    // (HallAssetPlacer.IsMoving) and the crew template under the avatar spawner (the lift car light is a Light and the operator body is
    // spawned at runtime; the lift cabins themselves do not move, the operator is carried between them).
    private static int CheckMovingNotStatic()
    {
        int moving = 0, flagged = 0;
        foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            bool isMoving = IsUnderRotor(t) || IsUnderPumpStationMover(t) || HallAssetPlacer.IsMoving(t) || IsUnderCrew(t);
            if (!isMoving || t.GetComponent<Renderer>() == null) continue;
            moving++;
            if (GameObjectUtility.GetStaticEditorFlags(t.gameObject) != 0)
            {
                flagged++;
                Debug.LogError("[WingCheck] moving renderer carries a static flag: " + t.name);
            }
        }
        return Report(moving > 0 && flagged == 0, $"every moving renderer (rotor, rod banks, flywheels, crew) has no static flag ({moving} checked, {flagged} flagged)");
    }

    private static bool IsUnderCrew(Transform t)
    {
        for (; t != null; t = t.parent) if (t.name == ControlRoomSceneBuilder.CrewRootName) return true;
        return false;
    }

    // World rework U9 (KTD11): the baked occlusion needs the shell flagged as occluder and occludee, so the lift and corridor views do not
    // draw the control room and hall through the walls. The control-room shell and every wing root carry at least one occluder.
    private static int CheckOcclusionFlags()
    {
        int f = 0;
        var room = ControlRoomSceneBuilder.FindRoot();
        int roomOccluders = CountOccluders(room != null ? room.transform : null);
        f += Report(roomOccluders >= 5, $"the control-room shell has occluder-static meshes ({roomOccluders})");
        foreach (string name in WingBuilder.RootNames)
        {
            var root = GameObject.Find(name);
            int n = CountOccluders(root != null ? root.transform : null);
            f += Report(n >= 1, $"{name} has occluder-static meshes ({n})");
        }
        return f;
    }

    // Light budget under URP (U4): every extra realtime light on an object costs a lit pass, so each quality tier's URP asset caps the
    // additional lights per object at the plan's budget (UrpSetup: 4,4,1,2,3,3), and the hall layer carries at most MaxRealtimeLights
    // lights in total. URP ignores Light.renderMode (ForceVertex), so the old pixel/vertex split is no longer asserted.
    public const int MaxAdditionalLightsPerObject = 3;         // per-pixel tiers
    public const int MaxVertexLightsPerObject = 4;             // per-vertex tiers: no extra pixel work, so a higher cap
    private static int CheckLightBudget()
    {
        int f = 0;
        int tiers = QualitySettings.names.Length;
        f += Report(tiers == UrpSetup.TierCount, $"one quality level per URP tier ({tiers} levels, {UrpSetup.TierCount} tiers)");
        for (int i = 0; i < tiers && i < UrpSetup.TierCount; i++)
        {
            var asset = QualitySettings.GetRenderPipelineAssetAt(i) as UniversalRenderPipelineAsset;
            if (asset == null) { f += Report(false, $"quality level {i} ({QualitySettings.names[i]}) has a URP pipeline asset"); continue; }
            int expected = UrpSetup.ExpectedAdditionalLights(i);
            // The mode is asserted against fixed policy, not the table that wrote the asset: low tiers per vertex, the rest per pixel, never Disabled.
            LightRenderingMode want = i <= 1 ? LightRenderingMode.PerVertex : LightRenderingMode.PerPixel;
            int ceiling = want == LightRenderingMode.PerVertex ? MaxVertexLightsPerObject : MaxAdditionalLightsPerObject;
            f += Report(asset.maxAdditionalLightsCount == expected && expected <= ceiling,
                $"{QualitySettings.names[i]} allows {expected} additional lights per object (asset {asset.maxAdditionalLightsCount}, ceiling {ceiling})");
            f += Report(asset.additionalLightsRenderingMode == want && asset.additionalLightsRenderingMode != LightRenderingMode.Disabled,
                $"{QualitySettings.names[i]} lights additional lights {want} (asset {asset.additionalLightsRenderingMode})");
        }
        var hall = GameObject.Find(HallBuilder.RootName);
        int total = hall != null ? hall.GetComponentsInChildren<Light>(true).Length : -1;
        f += Report(hall != null && total <= HallDimensions.MaxRealtimeLights, $"the hall keeps at most {HallDimensions.MaxRealtimeLights} realtime lights in total ({total})");
        return f;
    }

    // World rework U9: a see-through surface (render queue 2450 or more, or a material whose URP surface type or Standard rendering mode is not opaque) must never occlude: water, glass,
    // glow cones and haze would hide the racks, crane and vessel behind them. The reactor hall carries no occluders at all. A negative control
    // proves a transparent occluder is counted.
    private static int CheckNoTransparentOccluders()
    {
        int bad = 0, hallOccluders = 0;
        foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.OccluderStatic)) continue;
            if (!ControlRoomSceneBuilder.IsOpaque(r)) { bad++; Debug.LogError("[WingCheck] transparent occluder: " + r.name); }
            if (r.gameObject.layer == ControlRoomSceneBuilder.HallLayer) hallOccluders++;
        }
        int f = Report(bad == 0, $"no transparent or see-through renderer is an occluder ({bad} found)");
        f += Report(hallOccluders == 0, $"the reactor hall carries no occluder-static renderer ({hallOccluders} found)");

        var probe = GameObject.CreatePrimitive(PrimitiveType.Cube);
        try
        {
            var fade = ControlRoomSceneBuilder.MakeMaterial("TMP_FadeProbe", Color.white, true, false);
            probe.GetComponent<MeshRenderer>().sharedMaterial = fade;
            f += Report(ControlRoomSceneBuilder.IsUrpLit(fade), "negative control: the fade probe is a URP Lit material");
            f += Report(!ControlRoomSceneBuilder.IsOpaque(probe.GetComponent<MeshRenderer>()), "negative control: a fade material is not opaque");
            var solid = ControlRoomSceneBuilder.MakeMaterial("TMP_SolidProbe", Color.white, false, false);
            probe.GetComponent<MeshRenderer>().sharedMaterial = solid;
            f += Report(ControlRoomSceneBuilder.IsOpaque(probe.GetComponent<MeshRenderer>()), "negative control: an opaque URP Lit material is opaque");
        }
        finally { Object.DestroyImmediate(probe); }
        return f;
    }

    // Independent guard: judged from names and raw material state only, never via ControlRoomSceneBuilder.IsOpaque, so a regression in that
    // predicate cannot hide a see-through occluder. Every named category must be found at least once, so a rename cannot make this vacuous.
    private static readonly string[] SeeThroughNamePrefixes =
    {
        "Window_Glass", "Pool_Surface", "Pool_VolumeShallow", "Pool_VolumeDeep", "Pool_DepthVeils", "RackGlow_Haze_", "Smr_Skin",
    };

    private static int CheckSeeThroughNeverOccluder()
    {
        var foundByPrefix = new int[SeeThroughNamePrefixes.Length];
        int inspected = 0, bad = 0;
        foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            bool named = false;
            for (int i = 0; i < SeeThroughNamePrefixes.Length; i++)
                if (r.name.StartsWith(SeeThroughNamePrefixes[i])) { foundByPrefix[i]++; named = true; }
            bool seeThrough = named;
            foreach (var m in r.sharedMaterials)
            {
                if (m == null) continue;
                if (m.renderQueue >= 2450
                    || (m.HasProperty("_Surface") && m.GetFloat("_Surface") != 0f)
                    || (m.HasProperty("_Mode") && m.GetFloat("_Mode") != 0f)) seeThrough = true;
            }
            if (!seeThrough) continue;
            inspected++;
            if (GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.OccluderStatic))
            {
                bad++;
                Debug.LogError("[WingCheck] see-through surface is occluder-static: " + r.name);
            }
        }
        int f = 0;
        for (int i = 0; i < SeeThroughNamePrefixes.Length; i++)
            f += Report(foundByPrefix[i] > 0, $"see-through surface '{SeeThroughNamePrefixes[i]}*' exists in the scene ({foundByPrefix[i]} found)");
        f += Report(inspected > 0, $"see-through guard inspected {inspected} surfaces");
        f += Report(bad == 0, $"no see-through surface is occluder-static, by name and raw material state ({bad} of {inspected} found)");
        return f;
    }

    private static int CountOccluders(Transform root)
    {
        if (root == null) return 0;
        int n = 0;
        foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
            if ((GameObjectUtility.GetStaticEditorFlags(r.gameObject) & (StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic))
                == (StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic)) n++;
        return n;
    }

    private static bool IsUnderRotor(Transform t)
    {
        for (; t != null; t = t.parent) if (t.name == TurbineHallModel.RotorPivot) return true;
        return false;
    }

    // Pump A (it shakes) and the beacon and lockout tag on its panel (they switch on and off) are moving too.
    private static bool IsUnderPumpStationMover(Transform t)
    {
        for (; t != null; t = t.parent)
            if (System.Array.IndexOf(PumpStationLayout.MovingPivots, t.name) >= 0) return true;
        return false;
    }

    private static int CheckTurbineHall()
    {
        var root = GameObject.Find(WingBuilder.TurbineRoot);
        if (root == null) return Report(false, WingBuilder.TurbineRoot + " exists for the equipment check");
        int f = Report(root.GetComponent<TurbineHallBinder>() != null, "Wing_TurbineHall carries the TurbineHallBinder");
        var all = new System.Collections.Generic.HashSet<string>();
        foreach (var t in root.GetComponentsInChildren<Transform>(true)) all.Add(t.name);
        int missing = 0;
        var names = new System.Collections.Generic.List<string> { TurbineHallModel.RotorPivot, TurbineHallModel.RotorAxisMarker };
        names.AddRange(PumpStationLayout.AllPivots);
        foreach (string id in TurbineHallModel.EquipmentIds)
        {
            names.Add(TurbineHallModel.EquipmentPivot(id));
            names.Add(TurbineHallModel.PlatePivot(id));
            names.Add(TurbineHallModel.PlateTextMarker(id));
            if (GameObject.Find("COL_Equip_" + id.Substring(id.IndexOf('.') + 1)) == null) { missing++; Debug.LogError("[WingCheck] no collider for " + id); }
        }
        foreach (string n in names) if (!all.Contains(n)) { missing++; Debug.LogError("[WingCheck] missing " + n); }
        f += Report(missing == 0, $"every turbine-hall pivot, plate, marker and equipment collider exists ({missing} missing)");
        return f + CheckBinder(root);
    }

    // Runs the binder against copies of the built root: it turns the rotor by the snapshot only, shows N/M for an unavailable
    // snapshot, orients each plate's text toward the viewer, and fails loudly when a rotor, axis marker, plate or marker is missing.
    private static int CheckBinder(GameObject built)
    {
        int f = 0;
        var copy = Object.Instantiate(built);
        copy.name = "TurbineHallBinderProbe";
        try
        {
            var binder = copy.GetComponent<TurbineHallBinder>();
            binder.Bind();
            f += Report(binder.PlateCount == TurbineHallModel.EquipmentIds.Length, "the binder makes one live plate per equipment ID (" + binder.PlateCount + ")");
            // The cap gate must count what the binder adds at runtime: its live TextMeshPro plates are renderers of the live hall.
            RouteGraph.Space turbineSpace = null;
            foreach (var sp in RouteGraph.Spaces) if (sp.RootName == WingBuilder.TurbineRoot) turbineSpace = sp;
            int liveRenderers = copy.GetComponentsInChildren<Renderer>(true).Length;
            f += Report(turbineSpace != null && liveRenderers <= turbineSpace.Caps.Renderers,
                "the turbine hall stays within its renderer cap with the binder's live plates (" + liveRenderers + "/" + (turbineSpace != null ? turbineSpace.Caps.Renderers : -1) + ")");
            var rotor = binder.Rotor;
            var snap = new PlantSnapshot { TurbineRpm = ReactorSim.Physics.TurbineRatedRpm };
            Quaternion rest = rotor.localRotation;
            binder.Apply(snap, 0.1f);
            f += Report(binder.PumpA != null && binder.PumpPanel != null && binder.PumpBeacon != null && binder.PumpTag != null, "the binder finds pump A, its panel, beacon and lockout tag");
            f += Report(!binder.PumpBeacon.gameObject.activeSelf && !binder.PumpTag.gameObject.activeSelf, "the pump beacon starts off and the lockout tag starts hidden");
            f += Report(Quaternion.Angle(rest, rotor.localRotation) > 5f, "rated speed turns the rotor");
            Quaternion turned = rotor.localRotation;
            snap.TurbineRpm = 0;
            binder.Apply(snap, 0.1f);
            f += Report(Quaternion.Angle(turned, rotor.localRotation) < 0.01f, "zero speed stops the rotor");
            snap.TurbineRpm = double.NaN;
            binder.Apply(snap, 0.1f);
            f += Report(Quaternion.Angle(turned, rotor.localRotation) < 0.01f, "a non-finite speed stops the rotor");
            binder.Apply(null, 0.1f);
            f += Report(binder.PlateText(TurbineHallModel.Turbine) == "N/M", "a missing snapshot shows N/M on a plate");
            binder.Apply(new PlantSnapshot { TurbineRpm = 1500 }, 0.1f);
            f += Report(binder.PlateText(TurbineHallModel.Turbine) == TurbineHallModel.Plate(TurbineHallModel.Turbine, new PlantSnapshot { TurbineRpm = 1500 }),
                "the turbine plate shows the model text");

            int facing = 0;
            foreach (string id in TurbineHallModel.EquipmentIds)
            {
                var plate = ControlRoomSceneBuilder.FindDeep(copy.transform, TurbineHallModel.PlatePivot(id));
                var face = ControlRoomSceneBuilder.FindDeep(copy.transform, TurbineHallModel.PlateTextMarker(id));
                var text = plate != null ? ControlRoomSceneBuilder.FindDeep(plate, "LiveReadout_" + id) : null;
                if (text == null) continue;
                Vector3 normal = (face.position - plate.position).normalized;
                // Readable from the side the normal points to: the text's forward (away from the reader) is against the normal, and stays upright.
                if (Vector3.Dot(text.forward, normal) < -0.99f && Vector3.Dot(text.up, Vector3.up) > 0.99f) facing++;
            }
            f += Report(facing == TurbineHallModel.EquipmentIds.Length, $"every plate text faces its plate's front and stands upright ({facing}/{TurbineHallModel.EquipmentIds.Length})");
        }
        catch (System.Exception ex)
        {
            Debug.LogError("[WingCheck] binder probe exception: " + ex);
            f += Report(false, "the binder binds the built turbine hall");
        }
        finally { Object.DestroyImmediate(copy); }

        var missingNames = new System.Collections.Generic.List<string> { TurbineHallModel.RotorPivot, TurbineHallModel.RotorAxisMarker };
        string first = TurbineHallModel.EquipmentIds[0], last = TurbineHallModel.EquipmentIds[TurbineHallModel.EquipmentIds.Length - 1];
        missingNames.Add(TurbineHallModel.PlatePivot(first));
        missingNames.Add(TurbineHallModel.PlateTextMarker(last));
        missingNames.Add(TurbineHallModel.EquipmentPivot(last));
        missingNames.Add(PumpStationLayout.PumpPivot);
        missingNames.Add(PumpStationLayout.TagPivot);
        foreach (string name in missingNames)
        {
            var probe = Object.Instantiate(built);
            probe.name = "TurbineHallBinderProbe";
            bool threw = false;
            try
            {
                var gone = ControlRoomSceneBuilder.FindDeep(probe.transform, name);
                if (gone != null) Object.DestroyImmediate(gone.gameObject);
                probe.GetComponent<TurbineHallBinder>().Bind();
            }
            catch (System.InvalidOperationException ex) { threw = ex.Message.Contains(name); }
            finally { Object.DestroyImmediate(probe); }
            f += Report(threw, "the binder fails loudly, naming it, when " + name + " is missing");
        }
        return f;
    }

    private static bool IsUnderAnyWing(Transform t)
    {
        for (; t != null; t = t.parent) if (System.Array.IndexOf(WingBuilder.RootNames, t.name) >= 0) return true;
        return false;
    }

    // The doorway frame and the control-door plate stand in the control room's east wall and keep the room layer (lit by the room lights).
    private static bool IsRoomSide(Transform t, Transform stop)
    {
        for (; t != null && t != stop; t = t.parent)
            if (t.name == "RS_WNG_ControlDoorFrame_PIV" || t.name == "plate.control_door") return true;
        return false;
    }

    private static int Report(bool ok, string what)
    {
        Debug.Log("[WingCheck] " + (ok ? "OK   " : "FAIL") + " " + what);
        return ok ? 0 : 1;
    }
}
