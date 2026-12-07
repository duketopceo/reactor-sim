#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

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

    private struct Tier
    {
        public string Name;
        public int AdditionalLights;
        public bool Post;
        public Tier(string name, int lights, bool post) { Name = name; AdditionalLights = lights; Post = post; }
    }

    private static readonly Tier[] Tiers =
    {
        new Tier("VeryLow", 0, false),
        new Tier("Low", 0, false),
        new Tier("Medium", 1, true),
        new Tier("High", 2, true),
        new Tier("VeryHigh", 3, true),
        new Tier("Ultra", 3, true),
    };

    public static int TierCount => Tiers.Length;
    public static string TierName(int tier) => Tiers[tier].Name;
    // The additional-lights-per-object budget WingCheck asserts against each quality tier's URP asset (0,0,1,2,3,3).
    public static int ExpectedAdditionalLights(int tier) => Tiers[tier].AdditionalLights;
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

        AssetDatabase.SaveAssets();

        GraphicsSettings.defaultRenderPipeline = assets[assets.Length - 1];
        AssignQualityLevels(assets);
        EnsureRenderingLayers(RenderingLayerNames);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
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
        so.FindProperty("m_AdditionalLightsRenderingMode").intValue =
            tier.AdditionalLights > 0 ? (int)LightRenderingMode.PerPixel : (int)LightRenderingMode.Disabled;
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
