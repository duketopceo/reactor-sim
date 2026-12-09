#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using ReactorSim.View3D;

// Creates the URP pipeline assets (one per quality tier) and the two renderer data assets, then assigns them to
// GraphicsSettings and every QualitySettings level. Idempotent: existing assets are updated in place, so a rerun
// changes nothing. Batchmode:
//   Unity -batchmode -nographics -projectPath ReactorSim.Unity -executeMethod UrpSetup.Run -quit -logFile out/unity-UrpSetup.log
// Tier table mirrors QualitySettings pixelLightCount (0,0,1,2,3,3). Very Low and Low use the renderer without
// post-processing; Medium and up use the renderer with post-processing and HDR. Shadows are off everywhere
// (every builder light has shadows off). Rendering layers are on so lights can be isolated per room (KTD3).
public static class UrpSetup
{
    public const string Folder = "Assets/Settings";
    public const string RendererNoPost = Folder + "/URP_Renderer_NoPost.asset";
    public const string RendererPost = Folder + "/URP_Renderer_Post.asset";
    public const string GlobalProfilePath = Folder + "/URP_GlobalVolume.asset";
    public const string GlobalVolumeName = "PostProcessVolume";

    // Post-processing look (KTD6). Bloom threshold sits above 1 so only HDR emission blooms (lit surfaces top out near 1); the
    // tonemapper is Neutral because ACES darkened a lit mid-grey by about 10 percent and desaturated plates and CRT text.
    public const float BloomThreshold = 1.0f;
    public const float BloomIntensity = 0.9f;
    public const float BloomScatter = 0.55f;
    public const float BloomClamp = 20f;

    private struct Tier
    {
        public string Name;
        public int AdditionalLights;
        public bool Post;
        public LightRenderingMode LightMode;
        public Tier(string name, int lights, bool post, LightRenderingMode mode) { Name = name; AdditionalLights = lights; Post = post; LightMode = mode; }
    }

    private static readonly Tier[] Tiers =
    {
        new Tier("VeryLow", 4, false, LightRenderingMode.PerVertex),
        new Tier("Low", 4, false, LightRenderingMode.PerVertex),
        new Tier("Medium", 1, true, LightRenderingMode.PerPixel),
        new Tier("High", 2, true, LightRenderingMode.PerPixel),
        new Tier("VeryHigh", 3, true, LightRenderingMode.PerPixel),
        new Tier("Ultra", 3, true, LightRenderingMode.PerPixel),
    };

    public static int TierCount => Tiers.Length;
    public static string TierName(int tier) => Tiers[tier].Name;
    // The additional-lights-per-object budget WingCheck asserts against each quality tier's URP asset (4,4,1,2,3,3). The two low tiers light per
    // vertex (cheap, and every scene light is a Point light, so Disabled would leave them ambient-only); the others light per pixel.
    public static int ExpectedAdditionalLights(int tier) => Tiers[tier].AdditionalLights;
    public static LightRenderingMode ExpectedLightMode(int tier) => Tiers[tier].LightMode;
    public static string AssetPath(int tier) => Folder + "/URP_" + Tiers[tier].Name + ".asset";

    public static void Run()
    {
        try
        {
            Apply();
            Debug.Log("[UrpSetup] OK");
        }
        catch (Exception e)
        {
            Debug.LogError("[UrpSetup] FAIL " + e);
            if (Application.isBatchMode) EditorApplication.Exit(1);
        }
    }

    private static void Apply()
    {
        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets", "Settings");

        UniversalRendererData noPost = LoadOrCreateRenderer(RendererNoPost, false);
        UniversalRendererData post = LoadOrCreateRenderer(RendererPost, true);

        var assets = new UniversalRenderPipelineAsset[Tiers.Length];
        for (int i = 0; i < Tiers.Length; i++)
            assets[i] = LoadOrCreatePipeline(AssetPath(i), Tiers[i], Tiers[i].Post ? post : noPost);

        EnsureGlobalProfile();
        AssetDatabase.SaveAssets();

        GraphicsSettings.defaultRenderPipeline = assets[assets.Length - 1];
        AssignQualityLevels(assets);
        EnsureRenderingLayers(RenderingLayerNames);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }

    /// <summary>Loads or creates the global post-processing profile and writes the bloom, tonemapping and colour settings into it. Idempotent.</summary>
    public static VolumeProfile EnsureGlobalProfile()
    {
        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets", "Settings");
        var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(GlobalProfilePath);
        if (profile == null)
        {
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, GlobalProfilePath);
        }
        profile.components.RemoveAll(c => c == null);
        if (!profile.TryGet(out Bloom bloom)) bloom = profile.Add<Bloom>(true);
        bloom.active = true;
        bloom.threshold.Override(BloomThreshold);
        bloom.intensity.Override(BloomIntensity);
        bloom.scatter.Override(BloomScatter);
        bloom.clamp.Override(BloomClamp);
        bloom.highQualityFiltering.Override(false);
        profile.components.RemoveAll(c => c is Vignette);
        foreach (UnityEngine.Object sub in AssetDatabase.LoadAllAssetsAtPath(GlobalProfilePath))   // also sweeps a Vignette orphaned by an earlier RemoveAll
        {
            if (!(sub is Vignette)) continue;
            AssetDatabase.RemoveObjectFromAsset(sub);
            UnityEngine.Object.DestroyImmediate(sub, true);
        }
        // the vignette is control-room only (EnsureRoomProfile); hall and wing keep their own look
        if (!profile.TryGet(out Tonemapping tonemapping)) tonemapping = profile.Add<Tonemapping>(true);
        tonemapping.active = true;
        tonemapping.mode.Override(TonemappingMode.Neutral);
        foreach (VolumeComponent component in profile.components)
        {
            if (AssetDatabase.Contains(component)) { EditorUtility.SetDirty(component); continue; }
            component.name = component.GetType().Name;
            AssetDatabase.AddObjectToAsset(component, profile);
        }
        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssets();
        return profile;
    }

    public const string RoomProfilePath = Folder + "/URP_RoomVolume.asset";

    /// <summary>The control-room-only profile: the vignette that makes the room edges fall off. Idempotent.</summary>
    public static VolumeProfile EnsureRoomProfile()
    {
        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets", "Settings");
        var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(RoomProfilePath);
        if (profile == null)
        {
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, RoomProfilePath);
        }
        profile.components.RemoveAll(c => c == null);
        if (!profile.TryGet(out Vignette vignette)) vignette = profile.Add<Vignette>(true);
        vignette.active = true;
        vignette.intensity.Override(RoomLighting.VignetteIntensity);
        vignette.smoothness.Override(RoomLighting.VignetteSmoothness);
        vignette.rounded.Override(false);
        foreach (VolumeComponent component in profile.components)
        {
            if (AssetDatabase.Contains(component)) { EditorUtility.SetDirty(component); continue; }
            component.name = component.GetType().Name;
            AssetDatabase.AddObjectToAsset(component, profile);
        }
        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssets();
        return profile;
    }

    /// <summary>Adds a local Volume over the given world bounds carrying the room profile (vignette only), with a soft blend at the walls.</summary>
    public static Volume AddRoomVolume(Transform parent, Bounds bounds)
    {
        VolumeProfile profile = EnsureRoomProfile();
        var go = new GameObject("ControlRoomVolume");
        go.layer = 2;   // Ignore Raycast: the trigger box must not swallow click rays; Volume lookup still sees it (CameraSetup volumeLayerMask = ~0)
        go.transform.SetParent(parent, true);
        go.transform.position = bounds.center;
        var box = go.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = bounds.size;
        var volume = go.AddComponent<Volume>();
        volume.isGlobal = false;
        volume.priority = 1f;
        volume.blendDistance = 0.4f;
        volume.weight = 1f;
        volume.sharedProfile = profile;
        return volume;
    }

    /// <summary>Adds the one global Volume that carries the profile to the open scene and returns it. Replaces an earlier one of the same name.</summary>
    public static Volume AddGlobalVolume()
    {
        VolumeProfile profile = EnsureGlobalProfile();
        var old = GameObject.Find(GlobalVolumeName);
        if (old != null) UnityEngine.Object.DestroyImmediate(old);
        var go = new GameObject(GlobalVolumeName);
        var volume = go.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 0f;
        volume.weight = 1f;
        volume.sharedProfile = profile;
        return volume;
    }

    private static UniversalRendererData LoadOrCreateRenderer(string path, bool postProcessing)
    {
        var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
        if (data == null)
        {
            data = ScriptableObject.CreateInstance<UniversalRendererData>();
            AssetDatabase.CreateAsset(data, path);
            ResourceReloader.ReloadAllNullIn(data, UniversalRenderPipelineAsset.packagePath);
        }
        data.renderingMode = RenderingMode.Forward;
        data.postProcessData = postProcessing ? AssetDatabase.LoadAssetAtPath<PostProcessData>(UniversalRenderPipelineAsset.packagePath + "/Runtime/Data/PostProcessData.asset") : null;
        EditorUtility.SetDirty(data);
        return data;
    }

    private static UniversalRenderPipelineAsset LoadOrCreatePipeline(string path, Tier tier, UniversalRendererData renderer)
    {
        var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
        if (asset == null)
        {
            asset = UniversalRenderPipelineAsset.Create(renderer);
            AssetDatabase.CreateAsset(asset, path);
        }

        var so = new SerializedObject(asset);
        var list = so.FindProperty("m_RendererDataList");
        list.arraySize = 1;
        list.GetArrayElementAtIndex(0).objectReferenceValue = renderer;
        so.FindProperty("m_DefaultRendererIndex").intValue = 0;
        so.FindProperty("m_SupportsHDR").boolValue = tier.Post;
        so.FindProperty("m_SupportsLightLayers").boolValue = true;
        so.FindProperty("m_MainLightShadowsSupported").boolValue = false;
        so.FindProperty("m_AdditionalLightShadowsSupported").boolValue = false;
        so.FindProperty("m_SoftShadowsSupported").boolValue = false;
        so.FindProperty("m_MainLightRenderingMode").intValue = (int)LightRenderingMode.PerPixel;
        so.FindProperty("m_AdditionalLightsRenderingMode").intValue = (int)tier.LightMode;
        so.FindProperty("m_AdditionalLightsPerObjectLimit").intValue = tier.AdditionalLights;
        so.FindProperty("m_ColorGradingMode").intValue = (int)(tier.Post ? ColorGradingMode.HighDynamicRange : ColorGradingMode.LowDynamicRange);
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(asset);
        return asset;
    }

    // Rendering layer bits are only honoured by URP once they are defined in TagManager (bit 0 is Default). Room, hall and wing
    // lights and renderers use bits 1..3 (KTD3). Order is the bit index; appended, never reordered, so a rerun is a no-op.
    public static readonly string[] RenderingLayerNames = { "Default", "Room", "Hall", "Wing" };

    private static void EnsureRenderingLayers(string[] names)
    {
        UnityEngine.Object[] all = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset");
        if (all == null || all.Length == 0) throw new InvalidOperationException("TagManager.asset not loadable");
        var so = new SerializedObject(all[0]);
        SerializedProperty layers = so.FindProperty("m_RenderingLayers");
        if (layers == null) throw new InvalidOperationException("TagManager has no m_RenderingLayers");
        for (int i = 0; i < names.Length; i++)
        {
            if (layers.arraySize <= i) layers.arraySize = i + 1;
            layers.GetArrayElementAtIndex(i).stringValue = names[i];
        }
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void AssignQualityLevels(UniversalRenderPipelineAsset[] assets)
    {
        UnityEngine.Object[] all = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset");
        if (all == null || all.Length == 0) throw new InvalidOperationException("QualitySettings.asset not loadable");
        var so = new SerializedObject(all[0]);
        SerializedProperty levels = so.FindProperty("m_QualitySettings");
        if (levels == null || levels.arraySize != assets.Length)
            throw new InvalidOperationException("Expected " + assets.Length + " quality levels, found " + (levels == null ? -1 : levels.arraySize));
        for (int i = 0; i < levels.arraySize; i++)
            levels.GetArrayElementAtIndex(i).FindPropertyRelative("customRenderPipeline").objectReferenceValue = assets[i];
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    [MenuItem("Tools/ReactorSim/Apply URP setup")]
    private static void MenuRun() => Run();
}
#endif
