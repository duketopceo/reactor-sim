using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using ReactorSim;

// Builds the reactor hall behind the control-room window (U6): a circular hall with a deep pool, the integral SMR module (see
// SmrModuleMesh) standing in it, tinted water as stacked translucent layers, a polar crane, cable trays and hall lights.
// Everything is collider-free original geometry on HallLayer under one "ReactorHall" root, plus a separate frustum gate object
// (HallVisibility) that switches the root off when the window is out of view. The room floor sits below the water surface (see
// HallDimensions.GalleryEyeAboveWater, negative since the aquarium rework), so the window is a pane in the water at eye level.
//
// Local hall space: origin on the pool axis at the pool floor, y up, the control-room window towards -z. The root is placed and
// turned so that local -z points at the room. All numbers come from HallDimensions.
public static class HallBuilder
{
    public const string RootName = "ReactorHall";
    public const string GateName = "HallVisibilityGate";

    /// <summary>Builds the hall. cx and zOuter are the window-wall position; dir is +1 when the hall lies at larger z than the wall.</summary>
    public static GameObject Build(float cx, float roomFloorY, float zOuter, float dir, Bounds windowBounds, System.Func<string, Color, bool, bool, Material> makeMaterial)
    {
        var bad = HallDimensions.Validate();
        if (bad.Count > 0) Debug.LogError("[HallBuilder] FAIL hall dimensions invalid: " + string.Join("; ", bad));

        float D = HallDimensions.PoolAxisFromWall, Rh = HallDimensions.HallRadius, Rp = HallDimensions.PoolRadius;
        float water = HallDimensions.WaterDepth, deckY = water + HallDimensions.DeckAboveWater;
        float roomFloorLocal = HallDimensions.RoomFloorAbovePoolFloor, ceilY = deckY + HallDimensions.HallCeilingAboveDeck;

        var root = new GameObject(RootName);
        root.transform.position = new Vector3(cx, roomFloorY - roomFloorLocal, zOuter + dir * D);
        root.transform.rotation = dir > 0f ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f);
        Transform T = root.transform;

        // ---- materials ----
        // Warm greys for the building, brushed stainless for the vessel (metallic but not a mirror: nothing in the hall for it to
        // reflect), cream paint on the containment, safety yellow on the crane; the water is the only strongly blue thing. The
        // colours and the light levels live in HallPalette, where HallExposureTests checks they neither blow out nor go black.
        // Concrete and deck carry the baked poured-concrete map (formwork seams, tie holes) tinted to the palette; it needs UVs, which the
        // shell meshes below write (MeshBuilder.UvTile). Without the map (a bare checkout) the materials fall back to the flat palette colour.
        var concreteMap = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Blender/Textures/T_HallConcrete_BaseColor.png");
        if (concreteMap == null) Debug.LogWarning("[HallBuilder] T_HallConcrete_BaseColor.png missing; hall concrete stays a flat colour.");
        Material concrete = makeMaterial("M_HallConcrete", ConcreteTint(HallPalette.Concrete, concreteMap != null), false, false);
        concrete.EnableKeyword("_EMISSION");
        concrete.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        float ce = HallPalette.ConcreteEmission;
        if (concrete.HasProperty("_EmissionColor")) concrete.SetColor("_EmissionColor", new Color(ce, ce, ce * 1.1f));
        // The submerged wall and the pool basin are what the window sees past the module. They are a dim, textured pool wall (the
        // concrete map, tinted dark teal, with a low emissive floor), not a flat glowing slab: the water layers carry the blue, the wall
        // only has to read as a surface far behind them.
        Material DimTextured(string name, float[] albedo, float glowShare)
        {
            Material m = makeMaterial(name, ConcreteTint(albedo, concreteMap != null), false, false);
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", Glow(glowShare));
            if (concreteMap != null) { m.mainTexture = concreteMap; BlenderAssetPostprocessor.RequireDetailMaps(m, "HallConcrete", "HallBuilder"); }
            ControlRoomSceneBuilder.SetNoReflections(m); ControlRoomSceneBuilder.SetMetalGloss(m, 0f, 0f);   // a dim pool wall must not mirror the room: in Linear the grazing sheen washed the teal water to grey
            return m;
        }
        Material underwaterWall = DimTextured("M_HallUnderwater", new[] { 0.025f, 0.075f, 0.095f }, 0.06f);
        Material basin = DimTextured("M_PoolBasin", new[] { 0.035f, 0.085f, 0.105f }, 0.05f);
        Material deck = makeMaterial("M_HallDeck", ConcreteTint(HallPalette.Deck, concreteMap != null), false, false);
        if (concreteMap != null)
        {
            concrete.mainTexture = concreteMap; deck.mainTexture = concreteMap;
            BlenderAssetPostprocessor.RequireDetailMaps(concrete, "HallConcrete", "HallBuilder"); BlenderAssetPostprocessor.RequireDetailMaps(deck, "HallConcrete", "HallBuilder");
        }
        Tune(deck, 0f, 0.12f);
        // The rack ledge face is the tallest flat wall the window sees, so it takes the same dim textured treatment as the basin, a shade
        // lighter so the racks standing on it keep their contrast.
        Material ledgeTile = DimTextured("M_PoolLedge", new[] { HallPalette.PoolTile[0] * 0.5f, HallPalette.PoolTile[1] * 0.5f, HallPalette.PoolTile[2] * 0.5f }, 0.08f);
        Material steel = makeMaterial("M_HallSteel", Rgb(HallPalette.Stainless), false, false);
        Material dark = makeMaterial("M_HallSteelDark", Rgb(HallPalette.DarkSteel), false, false);
        Material paint = makeMaterial("M_ContainmentPaint", Rgb(HallPalette.ContainmentPaint), false, false);
        Material cranePaint = makeMaterial("M_CranePaint", Rgb(HallPalette.CranePaint), false, false);
        Material skin = makeMaterial("M_ContainmentSkin", new Color(0.62f, 0.78f, 0.88f, 0.07f), true, false);
        Tune(steel, 0.55f, 0.65f);
        Tune(dark, 0.45f, 0.45f);
        Tune(paint, 0.0f, 0.2f);
        Tune(cranePaint, 0.1f, 0.4f);
        // Water: the surface carries an emissive baseline so the pool reads blue at zero power and under any lighting; the
        // volume is two tints (teal near the surface, deep blue below) so depth shows as a colour change, not only as darkness.
        // The glow is emission (HallPalette.PoolGlow), never a lamp: the hall's four realtime lights are all spoken for.
        Material waterVolumeShallow = makeMaterial("M_PoolVolumeShallow", Rgb(HallPalette.ShallowWater, 0.05f), true, false);
        Material waterVolumeDeep = makeMaterial("M_PoolVolumeDeep", Rgb(HallPalette.DeepWater, 0.09f), true, false);
        Material waterSurface = makeMaterial("M_PoolSurface", new Color(0.08f, 0.50f, 0.58f, 0.12f), true, false);
        foreach (var wm in new[] { waterVolumeShallow, waterVolumeDeep, waterSurface })
        {
            wm.EnableKeyword("_EMISSION");
            wm.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }
        if (waterVolumeShallow.HasProperty("_EmissionColor")) waterVolumeShallow.SetColor("_EmissionColor", Glow(0.4f));
        if (waterVolumeDeep.HasProperty("_EmissionColor")) waterVolumeDeep.SetColor("_EmissionColor", Glow(0.25f));
        if (waterSurface.HasProperty("_EmissionColor")) waterSurface.SetColor("_EmissionColor", Glow(0.3f));

        // ---- shell: hall wall, deck, ceiling, floor, pool wall ----
        // The lift opening (RouteGraph.HallLiftOpening, a non-window wall): the wall strips between its two edges stop at the deck,
        // keep the sill below, and resume as a lintel above the opening. The edges are real sample angles, so the cut is exact.
        float openA, openB;
        OpeningAngles(T, out openA, out openB);
        var ang = Angles(D, Rh, openA, openB);
        var hallEdge = new List<Vector2>();
        var poolEdge = new List<Vector2>();
        foreach (float a in ang)
        {
            float r = ClipRadius(a, D, Rh);
            hallEdge.Add(new Vector2(Mathf.Cos(a) * r, Mathf.Sin(a) * r));
            poolEdge.Add(new Vector2(Mathf.Cos(a) * Rp, Mathf.Sin(a) * Rp));
        }
        // wall: curved part full height; the straight stretch on the control-room wall plane only up to the room floor (above
        // it the room's own wall is there)
        float tileM = concreteMap != null ? HallConcreteTileM : 0f;
        var arcWall = new MeshBuilder { UvTile = tileM, PolarUv = true };
        var chordWall = new MeshBuilder { UvTile = tileM };
        var submergedWall = new MeshBuilder { UvTile = tileM, PolarUv = true };
        for (int i = 0; i + 1 < hallEdge.Count; i++)
        {
            float midAngle = 0.5f * (ang[i] + ang[i + 1]);
            bool chord = ClipRadius(midAngle, D, Rh) < Rh - 0.001f;
            var seg = new List<Vector2> { hallEdge[i], hallEdge[i + 1] };
            if (chord) chordWall.AddWallStrip(seg, 0f, roomFloorLocal, true);
            else
            {
                submergedWall.AddWallStrip(seg, 0f, water, true);
                if (midAngle > Mathf.Min(openA, openB) && midAngle < Mathf.Max(openA, openB))
                {
                    arcWall.AddWallStrip(seg, water, deckY, true);
                    arcWall.AddWallStrip(seg, deckY + RouteGraph.HallLiftOpening.Height, ceilY, true);
                }
                else arcWall.AddWallStrip(seg, water, ceilY, true);
            }
        }
        arcWall.Attach(T, "Hall_Wall", concrete);
        submergedWall.Attach(T, "Hall_SubmergedWall", underwaterWall);
        chordWall.Attach(T, "Hall_NearWall", concrete);

        var deckMesh = new MeshBuilder { UvTile = tileM };
        deckMesh.AddBand(poolEdge, hallEdge, deckY, true);
        deckMesh.Attach(T, "Hall_Deck", deck);
        var ceiling = new MeshBuilder { UvTile = tileM };
        ceiling.AddFan(Vector2.zero, hallEdge, ceilY, false);
        ceiling.Attach(T, "Hall_Ceiling", concrete);

        var poolMesh = new MeshBuilder { UvTile = tileM };
        poolMesh.AddArcShell(Rp, 0f, deckY, 0f, 2f * Mathf.PI, 72, true);
        var poolCircle = new List<Vector2>();
        for (int i = 0; i <= 48; i++) { float a = 2f * Mathf.PI * i / 48; poolCircle.Add(new Vector2(Mathf.Cos(a) * Rp, Mathf.Sin(a) * Rp)); }
        poolMesh.AddFan(Vector2.zero, poolCircle, 0f, true);
        poolMesh.Attach(T, "Pool_Basin", basin);

        // ---- water: surface plus stacked tint layers (one mesh, one draw) ----
        var wSurface = new MeshBuilder();
        wSurface.AddFan(Vector2.zero, poolCircle, water, true);
        wSurface.Attach(T, "Pool_Surface", waterSurface);
        var wShallow = new MeshBuilder();
        var wDeep = new MeshBuilder();
        // Every other layer of the original 10 (same spacing, so no layer lands just above the control-room floor where the disc would
        // poke into the room): 2 shallow + 3 deep instead of 4 + 6.
        const int layers = 10, shallowLayers = 4;
        for (int k = 1; k <= layers; k += 2)
            (k <= shallowLayers ? wShallow : wDeep).AddFan(Vector2.zero, ScaleAll(poolCircle, 0.995f), water - k * (water / (layers + 1f)), true);
        wShallow.Attach(T, "Pool_VolumeShallow", waterVolumeShallow);
        wDeep.Attach(T, "Pool_VolumeDeep", waterVolumeDeep);

        // Depth veils: thin vertical tinted sheets across the pool, all BEHIND the module. Each one adds a little water colour to
        // whatever lies behind it, so the far wall fades into the water while the module in front stays crisp and solid: a distance
        // gradient from the window with no fog setting, no real-time light and 4 x 12 triangles. None cuts through the module.
        Material waterVeil = makeMaterial("M_PoolVeil", new Color(0.05f, 0.30f, 0.48f, 0.09f), true, false);
        waterVeil.EnableKeyword("_EMISSION");
        waterVeil.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        if (waterVeil.HasProperty("_EmissionColor")) waterVeil.SetColor("_EmissionColor", new Color(0.004f, 0.030f, 0.050f));
        var veils = new MeshBuilder();
        float moduleBack = HallDimensions.ModuleZ + HallDimensions.ContainmentDiameter * 0.5f + 0.1f;
        foreach (float vz in new[] { moduleBack + 0.2f, 1f, 5f, 9f })
        {
            float half = Mathf.Sqrt(Mathf.Max(0.01f, Rp * Rp - vz * vz)) * 0.99f;
            veils.AddBox(new Vector3(-half, 0.3f, vz - 0.01f), new Vector3(half, water - 0.05f, vz + 0.01f));
        }
        veils.Attach(T, "Pool_DepthVeils", waterVeil);

        // ---- the module, crane, trays ----
        SmrModuleMesh.Build(T, new SmrModuleMesh.Materials { vessel = steel, dark = dark, containment = paint, skin = skin });
        BuildReliefAnchors(T, steel, dark);
        PolarCrane.Build(T, cranePaint, dark, deckY + HallDimensions.CraneRailAboveDeck, Rh, D);
        CableTray.Build(T, dark, Rh - 0.45f, deckY + 3.6f, 0.15f * Mathf.PI, 0.85f * Mathf.PI);

        BuildDressing(T, deckY, cranePaint, dark);

        // ---- spent-fuel racks on a ledge on the far wall; their glow follows plant power (U7) ----
        Material rackCells = makeMaterial("M_RackCells", new Color(0.05f, 0.10f, 0.18f), false, true);
        rackCells.enableInstancing = true;
        Shader additive = Shader.Find("Legacy Shaders/Particles/Additive");
        if (additive == null) additive = Shader.Find("Sprites/Default");
        var rackHaze = new Material(additive) { name = "M_RackHaze" };
        if (rackHaze.HasProperty("_TintColor")) rackHaze.SetColor("_TintColor", new Color(0.30f, 0.60f, 1f, (float)ReactorSim.Instruments.GlowMapping.HazeFloor));
        float ledge = HallDimensions.RackLedgeHeight;
        FuelRackMesh.BuildLedge(T, ledgeTile, Rp, ledge, 0.5f * Mathf.PI - 1.25f, 0.5f * Mathf.PI + 1.25f, 3.4f, tileM);
        var rackMats = new FuelRackMesh.Materials { cells = rackCells, frame = dark, haze = rackHaze };
        for (int i = 0; i < HallDimensions.RackArrays; i++)
        {
            float phi = 0.5f * Mathf.PI + (i - 0.5f * (HallDimensions.RackArrays - 1)) * 0.70f;
            float rr = Rp - 1.8f;
            FuelRackMesh.Build(T, i, new Vector3(Mathf.Cos(phi) * rr, ledge, Mathf.Sin(phi) * rr),
                               Mathf.Atan2(-Mathf.Cos(phi), -Mathf.Sin(phi)) * Mathf.Rad2Deg, rackMats);
        }
        var rackFocus = new GameObject("RackFocus");
        rackFocus.transform.SetParent(T, false);
        rackFocus.transform.localPosition = new Vector3(0f, ledge + 2.2f, Rp - 1.8f);

        // gallery focus: where the capture poses look (mid-depth of the visible water, over the module)
        var focus = new GameObject("GalleryFocus");
        focus.transform.SetParent(T, false);
        focus.transform.localPosition = new Vector3(0f, water - 3f, 0f);

        // ---- lights, hall layer only. Two warm high-bay lamps over the deck and ONE cool rack light (below): three real lights,
        // under the default pixel-light count of 4, so no object is lit by a sorted-out subset. The racks' glow cue is carried by
        // emission and haze, which need no light at all.
        double[][] lamps = HallPalette.HighBayPositions();
        Vector3[] lightAt = { new Vector3((float)lamps[0][0], (float)lamps[0][1], (float)lamps[0][2]), new Vector3((float)lamps[1][0], (float)lamps[1][1], (float)lamps[1][2]) };
        for (int i = 0; i < lightAt.Length; i++)
        {
            var lg = new GameObject("HallLight_" + i);
            lg.transform.SetParent(T, false);
            lg.transform.localPosition = lightAt[i];
            var l = lg.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = Rgb(HallPalette.HighBayColour);
            l.range = HallPalette.HighBayRange;
            l.intensity = HallPalette.HighBayIntensity;
            l.shadows = LightShadows.None;
        }
        FuelRackMesh.BuildSharedLight(T, new Vector3(0f, ledge + HallDimensions.RackCellHeight + 1.6f, Rp - 2.3f));

        HallAssetPlacer.Build(root);
        FinishHall(root, windowBounds);
        root.AddComponent<ReactorWaterAtmosphere>();
        return root;
    }

    /// <summary>Metres per tile of the concrete map on the hall shell: one formwork panel.</summary>
    public const float HallConcreteTileM = 3f;
    private const string DressingFbx = "Assets/Blender/SetDressing.fbx";

    /// <summary>
    /// Deck-edge railing, hazard stripe and wall signs (U3). The plan is HallDressing; the railing and plates are the control room's
    /// SetDressing props (make_set_dressing.py), instanced without colliders and repainted onto hall materials so they batch with the
    /// crane and tray. The stripe is two small procedural meshes. No lights, no shadows.
    /// </summary>
    private static void BuildDressing(Transform hall, float deckY, Material yellow, Material dark)
    {
        var group = new GameObject("HallDressing");
        group.transform.SetParent(hall, false);

        // hazard stripe on the deck, just outside the pool edge: alternating yellow and dark cells round the deck side (baked with the railing below)
        double a0, a1;
        float rIn = HallDimensions.PoolRadius + HallDressing.StripeInnerOffset, rOut = HallDimensions.PoolRadius + HallDressing.StripeOuterOffset;
        HallDressing.EdgeSpan(rOut, out a0, out a1);
        var yellowCells = new MeshBuilder();
        var darkCells = new MeshBuilder();
        float y = deckY + 0.02f;
        for (int i = 0; i < HallDressing.StripeCells; i++)
        {
            float u0 = (float)(a0 + (a1 - a0) * i / HallDressing.StripeCells), u1 = (float)(a0 + (a1 - a0) * (i + 1) / HallDressing.StripeCells);
            var inner = new List<Vector2> { new Vector2(Mathf.Cos(u0) * rIn, Mathf.Sin(u0) * rIn), new Vector2(Mathf.Cos(u1) * rIn, Mathf.Sin(u1) * rIn) };
            var outer = new List<Vector2> { new Vector2(Mathf.Cos(u0) * rOut, Mathf.Sin(u0) * rOut), new Vector2(Mathf.Cos(u1) * rOut, Mathf.Sin(u1) * rOut) };
            ((i & 1) == 0 ? yellowCells : darkCells).AddBand(inner, outer, y, true);
        }
        var bins = new Dictionary<Material, List<CombineInstance>>();
        bins[yellow] = new List<CombineInstance> { new CombineInstance { mesh = yellowCells.ToMesh("HazardStripeYellow"), transform = Matrix4x4.identity } };
        bins[dark] = new List<CombineInstance> { new CombineInstance { mesh = darkCells.ToMesh("HazardStripeDark"), transform = Matrix4x4.identity } };

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(DressingFbx);
        if (prefab == null) { Debug.LogError("[HallBuilder] " + DressingFbx + " not found; no railing or signs placed."); return; }
        // The hall is not statically batched in play (it is switched on and off by HallVisibility), so every renderer would be a draw
        // call, times the pixel lights on it. The stripe, railing and plates are therefore baked into one mesh per material here.
        Transform rail = ControlRoomSceneBuilder.FindDeep(prefab.transform, "RS_DRS_RailSegment_PIV");
        if (rail == null) Debug.LogError("[HallBuilder] RailSegment missing from " + DressingFbx);
        else
            foreach (HallDressing.Rail r in HallDressing.RailSegments())
                AddProp(bins, rail, new Vector3((float)r.X, deckY, (float)r.Z), (float)r.YawDeg, 1f, yellow, dark);

        float wallR = HallDimensions.HallRadius - 0.06f;
        foreach (HallDressing.Sign sg in HallDressing.WallSigns())
        {
            Transform src = ControlRoomSceneBuilder.FindDeep(prefab.transform, "RS_DRS_" + sg.Prop + "_PIV");
            if (src == null) { Debug.LogError("[HallBuilder] sign " + sg.Prop + " missing from " + DressingFbx); continue; }
            float a = (float)sg.Angle;
            AddProp(bins, src, new Vector3(Mathf.Cos(a) * wallR, deckY + (float)sg.Height, Mathf.Sin(a) * wallR),
                    Mathf.Atan2(-Mathf.Cos(a), -Mathf.Sin(a)) * Mathf.Rad2Deg, HallDressing.SignScale, null, dark);
        }
        BuildDeckStatusPlate(group.transform, deckY, wallR, bins, dark);
        foreach (var kv in bins)
        {
            var mesh = new Mesh { name = "HallDressing_" + kv.Key.name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.CombineMeshes(kv.Value.ToArray(), true, true);
            var go = new GameObject("HallDressing_" + kv.Key.name);
            go.transform.SetParent(group.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = kv.Key;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }
    }

    /// <summary>Name of the empty the deck status plate's text hangs on; ReactorStatusPlates is wired to it by the control-room builder.</summary>
    public const string DeckPlateAnchorName = "StatusPlate_DeckAnchor";
    private const float DeckPlateBackingPad = 0.2f, DeckPlateBackingHeight = 1.16f, DeckPlateBackingDepth = 0.08f, DeckPlateCentreAboveDeck = 1.70f;
    private const float DeckPlateAngleDeg = 90f, DeckPlateTextLift = 0.004f;

    // The deck status plate: a dark backing baked into the hall's dark dressing mesh (no extra draw call) and an anchor for the live text.
    // It hangs on the far wall under REACTOR HALL, above the deck rail line, centred on the axis opposite the window, facing the pool axis.
    // The wall is round and the backing flat, so the backing stands off at the chord (its ends touch the wall) and its middle floats a little.
    private static void BuildDeckStatusPlate(Transform group, float deckY, float wallR, Dictionary<Material, List<CombineInstance>> bins, Material dark)
    {
        float backingWidth = ReactorStatusPlates.DeckTextWidthM + DeckPlateBackingPad;
        float half = backingWidth * 0.5f;
        float sag = wallR - Mathf.Sqrt(wallR * wallR - half * half);
        float radius = wallR - sag - 0.02f - DeckPlateBackingDepth * 0.5f;      // backing centre; its back face sits on the chord
        float a = DeckPlateAngleDeg * Mathf.Deg2Rad;
        Vector3 outward = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
        Quaternion rot = Quaternion.LookRotation(outward, Vector3.up);
        Vector3 centre = new Vector3(outward.x * radius, deckY + DeckPlateCentreAboveDeck, outward.z * radius);

        var box = new MeshBuilder();
        box.AddBox(new Vector3(-half, -DeckPlateBackingHeight * 0.5f, -DeckPlateBackingDepth * 0.5f),
                   new Vector3(half, DeckPlateBackingHeight * 0.5f, DeckPlateBackingDepth * 0.5f));
        List<CombineInstance> list;
        if (!bins.TryGetValue(dark, out list)) bins[dark] = list = new List<CombineInstance>();
        list.Add(new CombineInstance { mesh = box.ToMesh("DeckStatusPlateBacking"), transform = Matrix4x4.TRS(centre, rot, Vector3.one) });

        var anchor = new GameObject(DeckPlateAnchorName);
        anchor.transform.SetParent(group, false);
        anchor.transform.localPosition = centre - outward * (DeckPlateBackingDepth * 0.5f + DeckPlateTextLift);
        anchor.transform.localRotation = rot;     // +Z points into the wall, so the text reads from the pool side
    }

    // One prop instance, as geometry only: front toward the yaw, hall-group space; steel and paint go onto hall materials (beige -> hazard yellow).
    private static void AddProp(Dictionary<Material, List<CombineInstance>> bins, Transform src, Vector3 at, float yawDeg, float scale, Material beigeTo, Material steelTo)
    {
        Matrix4x4 root = Matrix4x4.TRS(at, Quaternion.Euler(0f, yawDeg, 0f) * src.localRotation, src.localScale * scale);
        foreach (var mr in src.GetComponentsInChildren<MeshRenderer>(true))
        {
            var mf = mr.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;
            Matrix4x4 rel = src.worldToLocalMatrix * mr.transform.localToWorldMatrix;
            var mats = mr.sharedMaterials;
            for (int k = 0; k < mats.Length && k < mf.sharedMesh.subMeshCount; k++)
            {
                Material m = mats[k];
                if (m == null) continue;
                if (beigeTo != null && m.name == "M_ConsoleBeige") m = beigeTo;
                else if (steelTo != null && m.name == "M_BrushedSteel") m = steelTo;
                if (!bins.TryGetValue(m, out var list)) bins[m] = list = new List<CombineInstance>();
                list.Add(new CombineInstance { mesh = mf.sharedMesh, subMeshIndex = k, transform = root * rel });
            }
        }
    }

    /// <summary>
    /// The relief and bypass steam anchors (Phase 1 U3, KTD5): empties on the module's own relief lines, authored here rather than
    /// imported from the legacy PlantEquipment asset, which is never placed in the hall. PlantEquipmentBinder finds them by name prefix
    /// and gives each a steam jet. Each line also runs down from its anchor to a sparger (a short perforated pipe end, in view of the
    /// observation window at the fuel-display depth) with its own sparger anchor, where the binder puts a rising bubble plume and
    /// ReactorSoundscape puts the matching sound. +Z of each anchor points up, which is the direction the jet's cone and the plume emit.
    /// </summary>
    public static void BuildReliefAnchors(Transform hall, Material steel, Material dark)
    {
        var group = new GameObject("ReliefAnchors");
        group.transform.SetParent(hall, false);
        MakeAnchor(group.transform, ReliefAnchors.PrimaryName, ReliefAnchors.Primary());
        for (int i = 0; i < ReliefAnchors.SecondaryCount; i++)
            MakeAnchor(group.transform, ReliefAnchors.SecondaryName(i), ReliefAnchors.Secondary(i));
        MakeAnchor(group.transform, ReliefAnchors.BypassName, ReliefAnchors.Bypass());

        MakeAnchor(group.transform, ReliefAnchors.SpargerPrimaryName, ReliefAnchors.SpargerPrimary());
        MakeAnchor(group.transform, ReliefAnchors.SpargerSecondaryName, ReliefAnchors.SpargerSecondary());
        MakeAnchor(group.transform, ReliefAnchors.SpargerBypassName, ReliefAnchors.SpargerBypass());

        // The relief lines: PORV, the SG relief header (one tube joining the two valves, then the line down), the bypass tee.
        var pipe = new MeshBuilder();
        BuildDowncomer(pipe, ReliefAnchors.PrimaryDowncomer(), 0.05f);
        BuildDowncomer(pipe, ReliefAnchors.SecondaryDowncomer(), 0.05f);
        BuildDowncomer(pipe, ReliefAnchors.BypassDowncomer(), 0.05f);
        pipe.AddTube(HallVec(ReliefAnchors.Secondary(0)), HallVec(ReliefAnchors.SecondaryHeader()), 0.07f, 10, true);
        pipe.AddTube(HallVec(ReliefAnchors.Secondary(1)), HallVec(ReliefAnchors.SecondaryHeader()), 0.07f, 10, true);
        pipe.Attach(group.transform, "ReliefLines", steel);

        // The spargers: a short horizontal pipe along z (end-on to the window, so it stays narrow on the glass and off the fuel array behind it),
        // with end caps, three band rings, and a row of dark perforations on top.
        var body = new MeshBuilder();
        var holes = new MeshBuilder();
        foreach (double[] sp in new[] { ReliefAnchors.SpargerPrimary(), ReliefAnchors.SpargerSecondary(), ReliefAnchors.SpargerBypass() })
        {
            Vector3 c = HallVec(sp);
            float half = ReliefAnchors.SpargerHalfLength; const float r = 0.07f;
            body.AddTube(c + Vector3.back * half, c + Vector3.forward * half, r, 12, true);
            for (int k = -1; k <= 1; k++) PipeSweep.Flange(body, c + Vector3.forward * (k * 0.09f), Vector3.forward, r, 12);
            for (int k = -1; k <= 1; k++)
            {
                Vector3 h = c + new Vector3(0f, r, k * 0.07f);
                holes.AddBox(h - new Vector3(0.025f, 0.012f, 0.025f), h + new Vector3(0.025f, 0.02f, 0.025f));
            }
        }
        body.Attach(group.transform, "Spargers", steel);
        holes.Attach(group.transform, "SpargerPerforations", dark);
    }

    private static Vector3 HallVec(double[] p) { return new Vector3((float)p[0], (float)p[1], (float)p[2]); }

    private static void BuildDowncomer(MeshBuilder b, double[][] corners, float radius)
    {
        var pts = new List<Vector3>();
        foreach (double[] c in corners) pts.Add(HallVec(c));
        PipeSweep.Sweep(b, pts, radius, 0.3f, 10);
    }

    private static void MakeAnchor(Transform parent, string name, double[] hallPosition)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = new Vector3((float)hallPosition[0], (float)hallPosition[1], (float)hallPosition[2]);
        go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
    }

    /// <summary>Layer, static flags, culling masks, binder and the frustum gate. Run after every piece is parented under the root.</summary>
    public static void FinishHall(GameObject root, Bounds windowBounds)
    {
        foreach (var tr in root.GetComponentsInChildren<Transform>(true))
        {
            tr.gameObject.layer = ControlRoomSceneBuilder.HallLayer;
            if (tr.GetComponent<MeshRenderer>() != null && !HallAssetPlacer.IsMoving(tr))
                GameObjectUtility.SetStaticEditorFlags(tr.gameObject, StaticEditorFlags.BatchingStatic);
        }
        foreach (var l in root.GetComponentsInChildren<Light>(true))
        {
            l.cullingMask = 1 << ControlRoomSceneBuilder.HallLayer;
            // Built-in-pipeline render budget (world rework U9): ForceVertex kept the second high-bay lamp and the core light off the pixel passes.
            // URP ignores Light.renderMode; the per-object additional-light limit of each tier's pipeline asset bounds the passes now, and
            // WingCheck pins that limit and the hall's four-light total. The setting is harmless, so it stays and the scene does not churn.
            if (l.name == "HallLight_1" || l.name.Contains("CoreLight")) l.renderMode = LightRenderMode.ForceVertex;
        }

        var binder = root.AddComponent<PlantEquipmentBinder>();
        var bridgeGo = GameObject.Find("PlantSim");
        if (bridgeGo != null) binder.bridge = bridgeGo.GetComponent<PlantBridge>();

        var gate = new GameObject(GateName);
        var vis = gate.AddComponent<HallVisibility>();
        vis.hallRoot = root;
        vis.windowBounds = windowBounds;
    }

    // ---- colour helpers ----

    private static Color Rgb(float[] c, float alpha = 1f) { return new Color(c[0], c[1], c[2], alpha); }

    // The palette colour, divided by the concrete map's mean when the map is on (so the lit result matches the palette the tests pin).
    internal static Color ConcreteTint(float[] albedo, bool mapped)
    {
        if (!mapped) return Rgb(albedo);
        return new Color(HallPalette.TextureTint(albedo[0]), HallPalette.TextureTint(albedo[1]), HallPalette.TextureTint(albedo[2]), 1f);
    }

    // The pool's teal emission (HallPalette.PoolGlow) at a share of full strength.
    private static Color Glow(float share) { return new Color(HallPalette.PoolGlow[0] * share, HallPalette.PoolGlow[1] * share, HallPalette.PoolGlow[2] * share); }

    // URP Lit metal and smoothness (Standard property names on a fallback) for a hall surface (guarded: other shaders may lack the properties).
    private static void Tune(Material m, float metallic, float smoothness)
    {
        ControlRoomSceneBuilder.SetMetalGloss(m, metallic, smoothness);
    }

    // ---- boundary helpers ----

    // Radius of the hall edge in direction a: the hall circle, cut by the control-room wall plane at z = -D.
    private static float ClipRadius(float a, float D, float Rh)
    {
        float s = Mathf.Sin(a);
        if (s >= 0f) return Rh;
        return Mathf.Min(Rh, D / -s);
    }

    // Sample angles for one closed sweep from the first point where the hall circle leaves the control-room wall plane, round
    // the circle, to the same point again. The second kink (where the circle meets the plane again) is always a sample.
    private static List<float> Angles(float D, float Rh, float openA, float openB)
    {
        float k = Mathf.Asin(Mathf.Clamp01(D / Rh));
        var list = new List<float>();
        const int n = 120;
        for (int i = 0; i <= n; i++) list.Add(-k + 2f * Mathf.PI * i / n);
        list.Add(Mathf.PI + k);
        list.Add(openA);
        list.Add(openB);
        list.Sort();
        return list;
    }

    /// <summary>
    /// The hall axis in the room frame, read from where the hall is really built: a route-frame point (x, y) is Unity (-x, -y), so the
    /// hall root at Unity (cx, cz) has its axis at route (-cx, -cz). The built axis is x 2.0 (the window centre 3.0 less the vessel shift:
    /// HallBuilder.Build adds the shift in the mirrored Unity x), not RouteGraph.HallCentreX; WingBuilder and the opening cut use this.
    /// </summary>
    public static void RouteAxis(Transform hall, out float x, out float y)
    {
        x = -hall.position.x;
        y = -hall.position.z;
    }

    /// <summary>Route-frame x where the hall wall circle crosses the line y (the east side, the +x half of the circle).</summary>
    public static float WallXAtRouteY(Transform hall, float y)
    {
        float cx, cy;
        RouteAxis(hall, out cx, out cy);
        float dy = y - cy;
        return cx + Mathf.Sqrt(Mathf.Max(0f, HallDimensions.HallRadius * HallDimensions.HallRadius - dy * dy));
    }

    /// <summary>True when the route-frame point is on the deck walkway as built: between the pool edge and the hall wall, a body width from each, and clear of the control-room wall plane.</summary>
    public static bool OnDeckFootprint(Transform hall, float x, float y)
    {
        Vector3 local = hall.InverseTransformPoint(new Vector3(-x, 0f, -y));
        float r = Mathf.Sqrt(local.x * local.x + local.z * local.z);
        return r >= HallDimensions.PoolRadius + 0.4f && r <= HallDimensions.HallRadius - 0.4f && local.z >= -HallDimensions.PoolAxisFromWall + 0.5f;
    }

    // Hall-space angles (x = r cos a, z = r sin a, in the sweep from -k) of the two edges of the lift opening: the points where the
    // hall circle crosses the room-frame lines y = opening.Y -+ Width / 2. A route-frame point (x, y) is Unity (-x, -y).
    private static void OpeningAngles(Transform hall, out float a, out float b)
    {
        var op = RouteGraph.HallLiftOpening;
        float k = Mathf.Asin(Mathf.Clamp01(HallDimensions.PoolAxisFromWall / HallDimensions.HallRadius));
        float[] edges = new float[2];
        for (int i = 0; i < 2; i++)
        {
            float y = op.Y + (i == 0 ? -0.5f : 0.5f) * op.Width;
            float x = WallXAtRouteY(hall, y);
            Vector3 local = hall.InverseTransformPoint(new Vector3(-x, 0f, -y));
            float ang = Mathf.Atan2(local.z, local.x);
            while (ang < -k) ang += 2f * Mathf.PI;
            while (ang > 2f * Mathf.PI - k) ang -= 2f * Mathf.PI;
            edges[i] = ang;
        }
        a = edges[0];
        b = edges[1];
    }

    private static List<Vector2> ScaleAll(List<Vector2> pts, float s)
    {
        var r = new List<Vector2>(pts.Count);
        foreach (var p in pts) r.Add(p * s);
        return r;
    }

    /// <summary>Triangles, mesh renderers and real-time lights under a hall root (for the checks).</summary>
    public static void Stats(GameObject root, out int triangles, out int renderers, out int lights)
    {
        triangles = 0; renderers = 0; lights = 0;
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            if (mf.sharedMesh != null) { triangles += (int)(mf.sharedMesh.GetIndexCount(0) / 3); renderers++; }
        lights = root.GetComponentsInChildren<Light>(true).Length;
    }
}
