#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using ReactorSim.Ui;
using ReactorSim.View3D;

// Spike probes for the URP migration (U1). Editor-only, run in batchmode WITH graphics, without -quit:
//   Unity -batchmode -projectPath ReactorSim.Unity -executeMethod UrpProbe.RunAll -logFile out/unity-UrpProbe.log
// Writes PNGs to out/probe/ and "[UrpProbe]" log lines. Each probe is synchronous and exits the editor itself.
public static class UrpProbe
{
    private const int LayerHall = 30, LayerRoom = 31;
    private static readonly string OutDir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../out/probe"));

    public static void RunAll()
    {
        int code = 0;
        try
        {
            Directory.CreateDirectory(OutDir);
            Log("active pipeline = " + (GraphicsSettings.currentRenderPipeline != null ? GraphicsSettings.currentRenderPipeline.name : "NONE")
                + " colorSpace=" + PlayerSettings.colorSpace + " quality=" + QualitySettings.GetQualityLevel());
            FbxShaders();
            SceneCensus();
            LightIsolation();
            PostProcessing();
            ShaderCompat();
        }
        catch (Exception e) { Debug.LogError("[UrpProbe] FAIL " + e); code = 1; }
        EditorApplication.Exit(code);
    }

    public static void RunQ2()
    {
        int code = 0;
        try { Directory.CreateDirectory(OutDir); LightIsolation(); }
        catch (Exception e) { Debug.LogError("[UrpProbe] FAIL " + e); code = 1; }
        EditorApplication.Exit(code);
    }

    private static void Log(string s) => Debug.Log("[UrpProbe] " + s);

    // Q1 -----------------------------------------------------------------------------------------------------------
    public static void FbxShaders()
    {
        foreach (string fbx in new[] { "Assets/Blender/ControlRoom.fbx", "Assets/Blender/PlantEquipment.fbx" })
        {
            AssetDatabase.ImportAsset(fbx, ImportAssetOptions.ForceUpdate);
            var counts = new SortedDictionary<string, int>();
            var samples = new List<string>();
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(fbx))
            {
                var m = o as Material;
                if (m == null) continue;
                string sn = m.shader != null ? m.shader.name : "null";
                counts[sn] = counts.TryGetValue(sn, out int c) ? c + 1 : 1;
                if (samples.Count < 4) samples.Add(m.name + "=>" + sn + " mainTexProp:" + (m.HasProperty("_BaseMap") ? "_BaseMap" : m.HasProperty("_MainTex") ? "_MainTex" : "none")
                    + " colorProp:" + (m.HasProperty("_BaseColor") ? "_BaseColor" : m.HasProperty("_Color") ? "_Color" : "none"));
            }
            var sb = new StringBuilder();
            foreach (var kv in counts) sb.Append(kv.Key).Append("=").Append(kv.Value).Append("; ");
            Log("Q1 " + fbx + " material shaders: " + sb + "samples: " + string.Join(" | ", samples));
        }
    }

    // Shader census of the built Bootstrap scene (which surfaces would be pink right now).
    public static void SceneCensus()
    {
        Scene sc = EditorSceneManager.OpenScene("Assets/Scenes/Bootstrap.unity", OpenSceneMode.Single);
        var counts = new SortedDictionary<string, int>();
        var unsupported = new SortedDictionary<string, int>();
        int lights = 0;
        foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include))
        {
            foreach (var m in r.sharedMaterials)
            {
                if (m == null) { Bump(counts, "<null material>"); continue; }
                string sn = m.shader != null ? m.shader.name : "null";
                Bump(counts, sn);
                if (m.shader == null || !m.shader.isSupported || sn == "Standard" || sn == "Hidden/InternalErrorShader") Bump(unsupported, sn + " (" + (m.shader != null && m.shader.isSupported) + ")");
            }
        }
        foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Include)) lights++;
        Log("scene renderer-material shaders: " + Join(counts));
        Log("scene materials that cannot draw under URP: " + Join(unsupported) + " lights=" + lights);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
    }

    // CI gate: the built Bootstrap scene has no renderer material on Standard, a null shader or the error shader.
    // -executeMethod UrpProbe.CheckNoStandard (no graphics needed). Exit 0 / 1.
    public static void CheckNoStandard()
    {
        int bad = 0, renderers = 0;
        try
        {
            EditorSceneManager.OpenScene("Assets/Scenes/Bootstrap.unity", OpenSceneMode.Single);
            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include))
            {
                renderers++;
                foreach (var m in r.sharedMaterials)
                {
                    string sn = m != null && m.shader != null ? m.shader.name : "<none>";
                    if (m == null || sn == "Standard" || sn == "Hidden/InternalErrorShader" || sn == "<none>")
                    {
                        bad++;
                        Debug.LogError("[UrpProbe] FAIL renderer " + r.name + " uses " + sn);
                    }
                }
            }
            Log("census: " + renderers + " renderers, " + bad + " on Standard, error or missing shaders");
        }
        catch (Exception e) { Debug.LogError("[UrpProbe] FAIL " + e); bad++; }
        EditorApplication.Exit(bad == 0 ? 0 : 1);
    }

    // CI gate (control-room polish U5, R7): facts about the built assets and scene that RoomLightingTests used to read as source text.
    // The post-processing profile (bloom threshold, vignette on the room volume only, on layer 2, not global), the renderer data (post data
    // only on the post renderer), the six key lights (spot, cone, level, no shadows) and the HDR fixture emission, all read off the real
    // assets and the built Bootstrap scene. -executeMethod UrpProbe.CheckLooks (no graphics needed). Exit 0 / 1.
    public static void CheckLooks()
    {
        int bad = 0;
        Action<bool, string> expect = (ok, what) => { if (!ok) { bad++; Debug.LogError("[UrpProbe] FAIL " + what); } };
        try
        {
            var global = AssetDatabase.LoadAssetAtPath<VolumeProfile>(UrpSetup.GlobalProfilePath);
            expect(global != null, "global volume profile missing at " + UrpSetup.GlobalProfilePath);
            if (global != null)
            {
                Bloom bloom;
                expect(global.TryGet(out bloom), "global profile has no Bloom");
                if (global.TryGet(out bloom))
                {
                    expect(Mathf.Approximately(bloom.threshold.value, 1.0f), "bloom threshold " + bloom.threshold.value + " != 1.0 (only HDR emission may bloom)");
                    expect(bloom.intensity.value >= 0.6f && bloom.intensity.value <= 1.1f, "bloom intensity " + bloom.intensity.value + " outside 0.6 to 1.1");
                }
                Vignette stray;
                expect(!global.TryGet(out stray), "global profile carries a Vignette (it belongs on the room volume only)");
                foreach (UnityEngine.Object sub in AssetDatabase.LoadAllAssetsAtPath(UrpSetup.GlobalProfilePath))
                    expect(!(sub is Vignette), "an orphan Vignette sub-asset sits in " + UrpSetup.GlobalProfilePath);
            }
            var room = AssetDatabase.LoadAssetAtPath<VolumeProfile>(UrpSetup.RoomProfilePath);
            expect(room != null, "room volume profile missing at " + UrpSetup.RoomProfilePath);
            if (room != null)
            {
                Vignette vig;
                expect(room.TryGet(out vig), "room profile has no Vignette");
                if (room.TryGet(out vig))
                {
                    expect(Mathf.Approximately(vig.intensity.value, RoomLighting.VignetteIntensity), "room vignette intensity " + vig.intensity.value + " != RoomLighting.VignetteIntensity");
                    expect(Mathf.Approximately(vig.smoothness.value, RoomLighting.VignetteSmoothness), "room vignette smoothness " + vig.smoothness.value);
                }
                Bloom roomBloom;
                expect(!room.TryGet(out roomBloom), "room profile carries Bloom (the global profile owns it)");
            }

            var noPost = AssetDatabase.LoadAssetAtPath<UniversalRendererData>("Assets/Settings/URP_Renderer_NoPost.asset");
            var post = AssetDatabase.LoadAssetAtPath<UniversalRendererData>("Assets/Settings/URP_Renderer_Post.asset");
            expect(noPost != null && post != null, "URP renderer data assets missing");
            if (noPost != null) expect(noPost.postProcessData == null, "the no-post renderer has post-process data, so the volume would apply on the low tiers");
            if (post != null) expect(post.postProcessData != null, "the post renderer has no post-process data");

            EditorSceneManager.OpenScene("Assets/Scenes/Bootstrap.unity", OpenSceneMode.Single);
            int roomVolumes = 0;
            foreach (var v in UnityEngine.Object.FindObjectsByType<Volume>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                Vignette vg;
                bool hasVignette = v.sharedProfile != null && v.sharedProfile.TryGet(out vg);
                if (v.isGlobal) expect(!hasVignette, "global volume '" + v.name + "' carries a Vignette");
                if (hasVignette)
                {
                    roomVolumes++;
                    expect(v.name == "ControlRoomVolume", "volume '" + v.name + "' carries the vignette but is not the room volume");
                    expect(!v.isGlobal, "the room volume is global");
                    expect(v.gameObject.layer == 2, "the room volume is on layer " + v.gameObject.layer + ", not 2 (Ignore Raycast)");
                }
            }
            expect(roomVolumes == 1, roomVolumes + " volumes carry a vignette, expected exactly the room volume");

            int spots = 0;
            foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!l.name.StartsWith("RoomLight_", StringComparison.Ordinal)) continue;
                spots++;
                expect(l.type == LightType.Spot, l.name + " is " + l.type + ", not a spot light");
                expect(Mathf.Approximately(l.spotAngle, RoomLighting.KeySpotOuterDeg), l.name + " outer cone " + l.spotAngle);
                expect(Mathf.Approximately(l.innerSpotAngle, RoomLighting.KeySpotInnerDeg), l.name + " inner cone " + l.innerSpotAngle);
                expect(Mathf.Approximately(l.intensity, RoomLighting.KeyIntensity), l.name + " intensity " + l.intensity);
                expect(Mathf.Approximately(l.range, RoomLighting.KeyRange), l.name + " range " + l.range);
                expect(l.shadows == LightShadows.None, l.name + " casts shadows");
            }
            expect(spots == ControlRoomSceneBuilder.KeyLightCount, spots + " RoomLight_* key lights in the scene, expected " + ControlRoomSceneBuilder.KeyLightCount);

            int fixtures = 0;
            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!r.name.StartsWith("Fixture_", StringComparison.Ordinal)) continue;
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null || !m.HasProperty("_EmissionColor")) continue;
                    fixtures++;
                    Color e = m.GetColor("_EmissionColor");
                    float peak = Mathf.Max(e.r, Mathf.Max(e.g, e.b));
                    Log("fixture " + r.name + " material " + m.name + " emission " + F(e) + " peak " + peak.ToString("F3"));
                    double tint = Math.Max(RoomLighting.FixtureEmissionTint.R, Math.Max(RoomLighting.FixtureEmissionTint.G, RoomLighting.FixtureEmissionTint.B));
                    float want = (float)(RoomLighting.ExportedFixtureEmission * RoomLighting.ControlRoomFixtureEmissionScale * tint);
                    expect(peak > UrpSetup.BloomThreshold, r.name + " emission peak " + peak + " does not exceed the bloom threshold");
                    expect(Mathf.Abs(peak - want) < 0.25f, r.name + " emission peak " + peak + " is not the exported level " + RoomLighting.ExportedFixtureEmission + " times the room scale (expected about " + want + ")");
                }
            }
            expect(fixtures > 0, "no Fixture_* emissive material found");

            // The LED hues Blender exports (M_GreenGlow, M_AmberGlow) are the RoomLighting.LedGreen / LedAmber the binder tints with.
            var ledHue = new Dictionary<string, Color>();
            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                string key = r.name.StartsWith("LedLinkAmber_", StringComparison.Ordinal) ? "amber" : r.name.StartsWith("LedLink_", StringComparison.Ordinal) ? "green" : null;
                if (key == null || r.sharedMaterial == null || !r.sharedMaterial.HasProperty("_EmissionColor")) continue;
                ledHue[key] = r.sharedMaterial.GetColor("_EmissionColor");
            }
            expect(ledHue.ContainsKey("green") && ledHue.ContainsKey("amber"), "no link LED emissive materials found");
            Func<Color, Rgba, bool> same = (c, w) =>
            {
                Color wc = ThemeColors.ToColor(w);
                return Mathf.Abs(c.r - wc.r) < 0.02f && Mathf.Abs(c.g - wc.g) < 0.02f && Mathf.Abs(c.b - wc.b) < 0.02f;
            };
            Color g0, a0;
            if (ledHue.TryGetValue("green", out g0)) expect(same(g0, RoomLighting.LedGreen), "link LED green emission " + F(g0) + " is not RoomLighting.LedGreen");
            if (ledHue.TryGetValue("amber", out a0)) expect(same(a0, RoomLighting.LedAmber), "link LED amber emission " + F(a0) + " is not RoomLighting.LedAmber");
            Log("looks: " + spots + " key lights, " + roomVolumes + " room volume, " + fixtures + " fixture materials, " + bad + " failures");
        }
        catch (Exception e) { Debug.LogError("[UrpProbe] FAIL " + e); bad++; }
        EditorApplication.Exit(bad == 0 ? 0 : 1);
    }

    private static void Bump(SortedDictionary<string, int> d, string k) => d[k] = d.TryGetValue(k, out int c) ? c + 1 : 1;
    private static string Join(SortedDictionary<string, int> d) { var sb = new StringBuilder(); foreach (var kv in d) sb.Append(kv.Key).Append("=").Append(kv.Value).Append("; "); return sb.ToString(); }

    // Rig -----------------------------------------------------------------------------------------------------------
    private class Rig
    {
        public Camera Cam; public RenderTexture Rt; public List<GameObject> Objs = new List<GameObject>();
    }

    private static Rig NewRig(bool hdr)
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = Color.black;
        RenderSettings.skybox = null;
        RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
        RenderSettings.reflectionIntensity = 0f;
        var go = new GameObject("ProbeCam");
        var cam = go.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black;
        cam.transform.position = new Vector3(0, 0, -8);
        cam.transform.rotation = Quaternion.identity;
        cam.fieldOfView = 40;
        cam.allowHDR = hdr;
        cam.nearClipPlane = 0.1f; cam.farClipPlane = 50f;
        var rt = new RenderTexture(800, 400, 24, hdr ? RenderTextureFormat.DefaultHDR : RenderTextureFormat.ARGB32);
        cam.targetTexture = rt;
        cam.enabled = false;
        return new Rig { Cam = cam, Rt = rt };
    }

    private static Texture2D Grab(Rig rig, string pngName)
    {
        rig.Cam.Render();
        var prev = RenderTexture.active;
        RenderTexture.active = rig.Rt;
        var tex = new Texture2D(rig.Rt.width, rig.Rt.height, TextureFormat.RGBA32, false);
        tex.ReadPixels(new Rect(0, 0, rig.Rt.width, rig.Rt.height), 0, 0);
        tex.Apply();
        RenderTexture.active = prev;
        if (pngName != null) File.WriteAllBytes(Path.Combine(OutDir, pngName + ".png"), tex.EncodeToPNG());
        return tex;
    }

    private static Color At(Rig rig, Texture2D tex, Vector3 world, int dx = 0, int dy = 0)
    {
        Vector3 s = rig.Cam.WorldToScreenPoint(world);
        return tex.GetPixel(Mathf.Clamp((int)s.x + dx, 0, tex.width - 1), Mathf.Clamp((int)s.y + dy, 0, tex.height - 1));
    }

    private static GameObject Cube(Rig rig, string name, Vector3 pos, int layer, Material mat, float size = 1.5f)
    {
        var c = GameObject.CreatePrimitive(PrimitiveType.Cube);
        c.name = name; c.transform.position = pos; c.transform.localScale = Vector3.one * size; c.layer = layer;
        UnityEngine.Object.DestroyImmediate(c.GetComponent<Collider>());
        c.GetComponent<Renderer>().sharedMaterial = mat;
        rig.Objs.Add(c);
        return c;
    }

    private static Material Lit(Color c)
    {
        var m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        m.SetColor("_BaseColor", c); m.SetFloat("_Smoothness", 0f); m.SetFloat("_Metallic", 0f);
        return m;
    }

    private static string F(Color c) => "(" + c.r.ToString("F2") + "," + c.g.ToString("F2") + "," + c.b.ToString("F2") + ")";

    // Q2 -----------------------------------------------------------------------------------------------------------
    public static void LightIsolation()
    {
        foreach (bool point in new[] { false, true })
        foreach (string mode in new[] { "cullingMask", "renderingLayerMask", "Light.renderingLayerMask-direct-no-URP-data" })
        {
            var rig = NewRig(false);
            var matHall = Lit(Color.white); var matRoom = Lit(Color.white);
            var hall = Cube(rig, "hall", new Vector3(-1.5f, 0, 0), LayerHall, matHall);
            var room = Cube(rig, "room", new Vector3(1.5f, 0, 0), LayerRoom, matRoom);
            var lgo = new GameObject("L");
            var light = lgo.AddComponent<Light>();
            light.shadows = LightShadows.None;
            if (point)
            {
                light.type = LightType.Point; light.range = 30f; light.intensity = 6f;
                lgo.transform.position = new Vector3(0, 0, -4f);
            }
            else
            {
                light.type = LightType.Directional; light.intensity = 1.2f;
                lgo.transform.rotation = Quaternion.Euler(0, 0, 0);
            }
            if (mode == "cullingMask") light.cullingMask = 1 << LayerRoom;
            else if (mode.StartsWith("Light."))
            {
                light.cullingMask = ~0;
                light.renderingLayerMask = 1 << 1;
                hall.GetComponent<Renderer>().renderingLayerMask = 1u << 2;
                room.GetComponent<Renderer>().renderingLayerMask = 1u << 1;
            }
            else
            {
                light.cullingMask = ~0;
                var ald = lgo.GetComponent<UniversalAdditionalLightData>();
                if (ald == null) ald = lgo.AddComponent<UniversalAdditionalLightData>();
                ald.renderingLayers = (RenderingLayerMask)(1u << 1);
                Log("light.renderingLayerMask after URP data = " + light.renderingLayerMask);
                hall.GetComponent<Renderer>().renderingLayerMask = 1u << 2;
                room.GetComponent<Renderer>().renderingLayerMask = 1u << 1;
            }
            var tex = Grab(rig, "q2-" + (point ? "point" : "dir") + "-" + mode);
            Color h = At(rig, tex, hall.transform.position), r = At(rig, tex, room.transform.position);
            string verdict = (r.grayscale > 0.1f && h.grayscale < 0.02f) ? "ISOLATED" : (h.grayscale > 0.1f ? "BLEEDS" : "UNCLEAR");
            Log("Q2 " + (point ? "additional(point)" : "main(directional)") + " via " + mode + ": hall cube=" + F(h) + " room cube=" + F(r) + " => " + verdict);
            Cleanup(rig);
        }
    }

    private static void Cleanup(Rig rig)
    {
        rig.Cam.targetTexture = null;
        rig.Rt.Release();
        UnityEngine.Object.DestroyImmediate(rig.Rt);
    }

    // Q3 + Q4 ------------------------------------------------------------------------------------------------------
    public static void PostProcessing()
    {
        var results = new Dictionary<string, Color[]>();
        foreach (bool pp in new[] { false, true })
        {
            var rig = NewRig(true);
            var dl = new GameObject("Sun").AddComponent<Light>();
            dl.type = LightType.Directional; dl.intensity = 1f; dl.shadows = LightShadows.None;
            dl.transform.rotation = Quaternion.Euler(20, 0, 0);

            var emissive = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            emissive.SetColor("_BaseColor", Color.black);
            emissive.EnableKeyword("_EMISSION");
            emissive.SetColor("_EmissionColor", new Color(1f, 0.4f, 0.1f) * 6f);
            var e = Cube(rig, "emissive", new Vector3(-1.5f, 0, 0), 0, emissive, 1.0f);
            var grey = Cube(rig, "grey", new Vector3(1.5f, 0, 0), 0, Lit(new Color(0.8f, 0.8f, 0.8f)), 1.0f);

            if (pp)
            {
                var vgo = new GameObject("Vol");
                var vol = vgo.AddComponent<Volume>();
                vol.isGlobal = true; vol.priority = 10;
                var prof = ScriptableObject.CreateInstance<VolumeProfile>();
                var bloom = prof.Add<UnityEngine.Rendering.Universal.Bloom>(true);
                bloom.threshold.Override(1.0f); bloom.intensity.Override(1.2f); bloom.scatter.Override(0.7f);
                var tm = prof.Add<UnityEngine.Rendering.Universal.Tonemapping>(true);
                tm.mode.Override(TonemappingMode.ACES);
                vol.sharedProfile = prof;
            }
            var data = rig.Cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = pp;
            data.volumeLayerMask = ~0;
            var tex = Grab(rig, "q34-pp-" + (pp ? "on" : "off"));
            // halo sample: 70 px right of emissive cube edge region towards the gap, inside black background
            var samples = new[]
            {
                At(rig, tex, e.transform.position), At(rig, tex, e.transform.position, 95, 0), At(rig, tex, e.transform.position, 0, 95),
                At(rig, tex, grey.transform.position),
            };
            results[pp ? "on" : "off"] = samples;
            Log("Q3/Q4 postProcessing=" + pp + " camHDR=" + rig.Cam.allowHDR + " emissive-center=" + F(samples[0]) + " halo-right95px=" + F(samples[1]) + " halo-up95px=" + F(samples[2]) + " grey-lit=" + F(samples[3]));
            Cleanup(rig);
        }
        float haloOff = results["off"][1].grayscale + results["off"][2].grayscale, haloOn = results["on"][1].grayscale + results["on"][2].grayscale;
        Log("Q3 bloom halo off=" + haloOff.ToString("F3") + " on=" + haloOn.ToString("F3") + " => " + (haloOn > haloOff + 0.02f ? "POST-PROCESSING ACTIVE" : "NO EFFECT"));
        Log("Q4 colorSpace=" + PlayerSettings.colorSpace + " grey-lit off=" + F(results["off"][3]) + " on(ACES)=" + F(results["on"][3]) + " emissive-center off=" + F(results["off"][0]) + " on=" + F(results["on"][0]));
    }

    // Shader compatibility ------------------------------------------------------------------------------------------
    public static void ShaderCompat()
    {
        var rig = NewRig(false);
        var dl = new GameObject("Sun").AddComponent<Light>();
        dl.type = LightType.Directional; dl.intensity = 1f; dl.shadows = LightShadows.None;
        string[] names = { "Legacy Shaders/Particles/Additive", "Unlit/Color", "Sprites/Default", "Standard", "Universal Render Pipeline/Lit", "Universal Render Pipeline/Unlit", "Universal Render Pipeline/Particles/Unlit" };
        var objs = new List<GameObject>();
        for (int i = 0; i < names.Length; i++)
        {
            var sh = Shader.Find(names[i]);
            if (sh == null) { Log("compat " + names[i] + ": Shader.Find returned null"); objs.Add(null); continue; }
            var m = new Material(sh);
            if (m.HasProperty("_Color")) m.SetColor("_Color", new Color(0.2f, 0.9f, 0.3f, 1f));
            if (m.HasProperty("_TintColor")) m.SetColor("_TintColor", new Color(0.2f, 0.9f, 0.3f, 1f));
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", new Color(0.2f, 0.9f, 0.3f, 1f));
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            UnityEngine.Object.DestroyImmediate(q.GetComponent<Collider>());
            q.transform.position = new Vector3(-6.0f + i * 2.0f, 2f, 0f); q.transform.localScale = Vector3.one * 1.6f;
            q.GetComponent<Renderer>().sharedMaterial = m;
            rig.Objs.Add(q); objs.Add(q);
        }
        // TMP distance field text
        var tgo = new GameObject("TMP"); tgo.transform.position = new Vector3(0f, -2f, 0f);
        var tmp = tgo.AddComponent<TextMeshPro>();
        tmp.text = "READ"; tmp.fontSize = 12; tmp.color = new Color(0.2f, 0.9f, 0.3f); tmp.alignment = TextAlignmentOptions.Center;
        tmp.ForceMeshUpdate();
        rig.Cam.fieldOfView = 55;
        var tex = Grab(rig, "compat");
        for (int i = 0; i < names.Length; i++)
        {
            if (objs[i] == null) continue;
            Color c = At(rig, tex, objs[i].transform.position);
            Log("compat " + names[i] + ": center=" + F(c) + " isSupported=" + objs[i].GetComponent<Renderer>().sharedMaterial.shader.isSupported + " => " + Classify(c));
        }
        // TMP: scan the text bounds for non-background pixels and pink
        Bounds b = tgo.GetComponent<Renderer>().bounds;
        Vector3 smin = rig.Cam.WorldToScreenPoint(b.min), smax = rig.Cam.WorldToScreenPoint(b.max);
        int lit = 0, pink = 0, total = 0;
        for (int y = (int)Mathf.Min(smin.y, smax.y); y <= (int)Mathf.Max(smin.y, smax.y); y++)
            for (int x = (int)Mathf.Min(smin.x, smax.x); x <= (int)Mathf.Max(smin.x, smax.x); x++)
            {
                if (x < 0 || y < 0 || x >= tex.width || y >= tex.height) continue;
                Color c = tex.GetPixel(x, y); total++;
                if (c.g > 0.3f && c.r < 0.5f) lit++;
                if (c.r > 0.8f && c.b > 0.8f && c.g < 0.2f) pink++;
            }
        Log("compat TMP/Distance Field (material " + tmp.fontSharedMaterial.shader.name + ", supported " + tmp.fontSharedMaterial.shader.isSupported + "): textpx=" + lit + " pinkpx=" + pink + " of " + total + " => " + (lit > 40 && pink == 0 ? "DRAWS" : "BROKEN"));
        Cleanup(rig);
    }

    private static string Classify(Color c)
    {
        if (c.r > 0.8f && c.b > 0.8f && c.g < 0.2f) return "PINK (error shader)";
        if (c.grayscale < 0.02f) return "INVISIBLE/black";
        return "DRAWS";
    }
}
#endif
