using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;

// Phase 2 import pipeline for Blender FBX: BTD2 axis -Z/Y up, 1BU=1m, materials
// auto-named M_* map by name. Baked trim sheets (Blender/scripts/bake_trim_sheets.py,
// synced to Assets/Blender/Textures/) are bound onto the matching imported materials:
//   T_<mat>_BaseColor -> _BaseMap (and _MainTex when present), T_<mat>_MetallicSmoothness -> _MetallicGlossMap (smoothness in its alpha),
//   T_<mat>_Emission -> _EmissionMap, T_<mat>_Normal -> _BumpMap (+ _NORMALMAP), T_<mat>_Occlusion -> _OcclusionMap (+ _OCCLUSIONMAP).
// Missing textures leave the FBX constants in place. BindDetailMaps is shared with the builders that bind the floor and concrete sets.
public class BlenderAssetPostprocessor : AssetPostprocessor
{
    const string ModelDir = "Assets/Blender/";
    const string TextureDir = "Assets/Blender/Textures/";

    static readonly string[] MasterMaterials =
    {
        "M_PanelSlate", "M_ConsoleBeige", "M_BrushedSteel", "M_DarkRubber",
        "M_CrtScreen", "M_GaugeFace", "M_AnnunciatorEmissive", "M_ContainmentGlass",
    };

    static readonly string[] MapSuffixes = { "_BaseColor", "_MetallicSmoothness", "_Emission", "_Normal", "_Occlusion" };

    static string TexPath(string material, string suffix) => TextureDir + "T_" + material + suffix + ".png";

    // Normal and occlusion maps of a set (T_<set>_Normal / T_<set>_Occlusion) onto a URP Lit material, with the keywords the shader
    // needs. URP Lit transforms every map with _BaseMap_ST, so a tiling set through mainTextureScale applies to these too. Returns true
    // when both maps were found and bound; a material that is not URP Lit, or a missing map, is left alone.
    internal static bool BindDetailMaps(Material material, string set)
    {
        if (material == null || !ControlRoomSceneBuilder.IsUrpLit(material)) return false;
        var normal = AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath(set, "_Normal"));
        var occlusion = AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath(set, "_Occlusion"));
        if (normal != null)
        {
            material.SetTexture("_BumpMap", normal);
            material.SetFloat("_BumpScale", 1f);
            material.EnableKeyword("_NORMALMAP");
        }
        if (occlusion != null)
        {
            material.SetTexture("_OcclusionMap", occlusion);
            material.SetFloat("_OcclusionStrength", 1f);
            material.EnableKeyword("_OCCLUSIONMAP");
        }
        return normal != null && occlusion != null;
    }

    // The builders must not leave a surface without its maps: a false from BindDetailMaps (a material that is not URP Lit, or a missing map)
    // fails the scene build, so a skipped bind cannot leave CI green.
    internal static void RequireDetailMaps(Material material, string set, string caller)
    {
        if (!BindDetailMaps(material, set))
            throw new System.InvalidOperationException("[" + caller + "] detail maps (" + set + ") not bound on " + (material != null ? material.name : "null")
                + ": the material is not URP Lit or T_" + set + "_Normal / T_" + set + "_Occlusion is missing");
    }

    // Bump when the import output changes without the FBX changing (here: the CeilingPart marker), so cached imports are redone.
    public override uint GetVersion() { return 2; }

    // Blender custom property "ceiling" (exported with use_custom_props) becomes the CeilingPart marker on the imported object.
    public void OnPostprocessGameObjectWithUserProperties(GameObject go, string[] propNames, object[] values)
    {
        if (!assetPath.StartsWith(ModelDir) || assetPath.StartsWith(TextureDir)) return;
        if (System.Array.IndexOf(propNames, "ceiling") < 0) return;
        if (go.GetComponent<CeilingPart>() == null) go.AddComponent<CeilingPart>();
        Debug.Log($"[BlenderAssetPostprocessor] ceiling tag received on {go.name} ({assetPath})");
    }

    public void OnPreprocessModel()
    {
        // 1 Blender unit = 1 meter; FBX already authored so scale factor stays 1.
        // COL_* proxy meshes are swapped to colliders on prefab build (ControlRoomSceneBuilder
        // adds DiegeticInteractable + BoxCollider to INT_*); here we only enforce import flags.
        ModelImporter importer = assetImporter as ModelImporter;
        if (importer == null) return;
        importer.globalScale = 1.0f;
        importer.useFileScale = false;
        // colliders added selectively by ControlRoomSceneBuilder on INT_* (no ModelImporter flag here)
        importer.importAnimation = false;
        importer.importBlendShapes = false;

        if (!assetPath.StartsWith(ModelDir) || assetPath.StartsWith(TextureDir)) return;
        Debug.Log($"[BlenderAssetPostprocessor] preprocess model {assetPath}");
        // Re-import the FBX when a baked map changes, and make sure maps exist first.
        foreach (var mat in MasterMaterials)
            foreach (var suffix in MapSuffixes)
                context.DependsOnArtifact(TexPath(mat, suffix));
    }

    public void OnPreprocessTexture()
    {
        if (!assetPath.StartsWith(TextureDir)) return;
        var importer = (TextureImporter)assetImporter;
        bool normal = assetPath.EndsWith("_Normal.png");
        bool occlusion = assetPath.EndsWith("_Occlusion.png");
        importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        importer.mipmapEnabled = true;
        importer.maxTextureSize = 1024;   // KTD8: 1024 for surface sets; small props are authored at 512
        importer.textureCompression = TextureImporterCompression.Compressed;   // standard compression
        // Metallic/smoothness, normal and occlusion are data, not colour; the atlas, albedo and emission are sRGB.
        importer.sRGBTexture = !(normal || occlusion || assetPath.EndsWith("_MetallicSmoothness.png"));
        // Occlusion carries no alpha: opaque input compresses to the half-size format.
        importer.alphaSource = occlusion || normal ? TextureImporterAlphaSource.None : TextureImporterAlphaSource.FromInput;
    }

    // ImportViaMaterialDescription (this project's FBX mode) builds materials here.
    public void OnPreprocessMaterialDescription(MaterialDescription description, Material material, AnimationClip[] clips)
    {
        BindTrimSheet(material, description.materialName);
    }

    public void OnPostprocessMaterial(Material material)
    {
        BindTrimSheet(material, material.name);
    }

    void BindTrimSheet(Material material, string name)
    {
        if (!assetPath.StartsWith(ModelDir) || assetPath.StartsWith(TextureDir)) return;
        if (System.Array.IndexOf(MasterMaterials, name) < 0) return;

        var baseColor = AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath(name, "_BaseColor"));
        if (baseColor != null)
        {
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", baseColor);
            if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", baseColor);
            // The map carries the albedo; keep the tint neutral but preserve alpha (glass).
            var neutral = new Color(1f, 1f, 1f, material.HasProperty("_BaseColor") ? material.GetColor("_BaseColor").a : material.color.a);
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", neutral);
            if (material.HasProperty("_Color")) material.SetColor("_Color", neutral);
        }

        var metalSmooth = AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath(name, "_MetallicSmoothness"));
        if (metalSmooth != null && material.HasProperty("_MetallicGlossMap"))
        {
            material.SetTexture("_MetallicGlossMap", metalSmooth);
            if (material.HasProperty("_GlossMapScale")) material.SetFloat("_GlossMapScale", 1f);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 1f);   // URP scales the map's smoothness by this
            material.SetFloat("_SmoothnessTextureChannel", 0f); // metallic map alpha
            material.EnableKeyword("_METALLICSPECGLOSSMAP");   // URP Lit
            material.EnableKeyword("_METALLICGLOSSMAP");       // Standard
        }

        bool detail = BindDetailMaps(material, name);

        var emission = AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath(name, "_Emission"));
        if (emission != null && material.HasProperty("_EmissionMap"))
        {
            // The map carries the hue (LDR); keep the imported HDR intensity on _EmissionColor.
            float intensity = Mathf.Max(1f, material.GetColor("_EmissionColor").maxColorComponent);
            material.SetTexture("_EmissionMap", emission);
            material.SetColor("_EmissionColor", Color.white * intensity);
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }

        if (baseColor != null || metalSmooth != null || emission != null || detail)
            Debug.Log($"[BlenderAssetPostprocessor] trim sheet bound: {name} ({assetPath})");
        else
            Debug.Log($"[BlenderAssetPostprocessor] no trim sheet yet for {name} ({assetPath})");
    }

    // Batchmode check: -executeMethod BlenderAssetPostprocessor.VerifyTrimSheets
    // Re-imports the Blender FBXes (textures first), then fails if any master
    // material present in them has no baked albedo, metallic, normal or occlusion map bound (with its keyword on), then checks the
    // texture memory against the KTD8 budget.
    public static void VerifyTrimSheets()
    {
        AssetDatabase.ImportAsset(TextureDir.TrimEnd('/'), ImportAssetOptions.ImportRecursive | ImportAssetOptions.ForceSynchronousImport);
        int failures = 0, checkedCount = 0;
        foreach (var guid in AssetDatabase.FindAssets("t:Model", new[] { ModelDir.TrimEnd('/') }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            foreach (var obj in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (!(obj is Material m) || System.Array.IndexOf(MasterMaterials, m.name) < 0) continue;
                checkedCount++;
                var main = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : m.GetTexture("_MainTex");
                var ms = m.HasProperty("_MetallicGlossMap") ? m.GetTexture("_MetallicGlossMap") : null;
                var bump = m.HasProperty("_BumpMap") ? m.GetTexture("_BumpMap") : null;
                var occ = m.HasProperty("_OcclusionMap") ? m.GetTexture("_OcclusionMap") : null;
                bool bumpOn = bump != null && m.IsKeywordEnabled("_NORMALMAP");
                bool occOn = occ != null && m.IsKeywordEnabled("_OCCLUSIONMAP");
                bool ok = main != null && ms != null && bumpOn && occOn
                    && bump.name == "T_" + m.name + "_Normal" && occ.name == "T_" + m.name + "_Occlusion";
                if (!ok) failures++;
                Debug.Log($"[VerifyTrimSheets] {(ok ? "OK  " : "FAIL")} {path} :: {m.name} albedo={(main ? main.name : "-")} metal={(ms ? ms.name : "-")} normal={(bump ? bump.name : "-")}{(bumpOn ? "" : "(keyword off)")} occlusion={(occ ? occ.name : "-")}{(occOn ? "" : "(keyword off)")}");
            }
        }
        Debug.Log($"[VerifyTrimSheets] {checkedCount} master materials checked, {failures} failures");
        failures += VerifyDetailImports();
        failures += VerifyTextureBudget();
        if (Application.isBatchMode) EditorApplication.Exit(failures == 0 && checkedCount > 0 ? 0 : 1);
    }

    // Every surface set the builders bind (the masters plus the floor and hall concrete) has both maps, imported as data
    // (normal map type for normals, sRGB off for occlusion), mipmapped and within the size cap.
    static string[] DetailSets()
    {
        var sets = new System.Collections.Generic.List<string>(MasterMaterials) { "FloorSpeckle", "HallConcrete" };
        return sets.ToArray();
    }

    // Bake table (Blender/scripts/bake_trim_sheets.py): the four surface masters are 1024 px, every other set is 512 px.
    static int ExpectedSourceSize(string set)
    {
        return set == "M_PanelSlate" || set == "M_ConsoleBeige" || set == "M_BrushedSteel" || set == "M_DarkRubber" ? 1024 : 512;
    }

    // Width of the PNG on disk (IHDR bytes 16..19, big endian), or -1 when the file is missing or not a PNG.
    static int SourceWidth(string assetPath)
    {
        string full = System.IO.Path.GetFullPath(assetPath);
        if (!System.IO.File.Exists(full)) return -1;
        byte[] head = new byte[24];
        using (var fs = System.IO.File.OpenRead(full))
            if (fs.Read(head, 0, 24) < 24 || head[1] != (byte)'P' || head[2] != (byte)'N' || head[3] != (byte)'G') return -1;
        return (head[16] << 24) | (head[17] << 16) | (head[18] << 8) | head[19];
    }

    static int VerifyDetailImports()
    {
        int bad = 0;
        foreach (var set in DetailSets())
        {
            var n = AssetImporter.GetAtPath(TexPath(set, "_Normal")) as TextureImporter;
            var o = AssetImporter.GetAtPath(TexPath(set, "_Occlusion")) as TextureImporter;
            int want = ExpectedSourceSize(set);
            int nw = SourceWidth(TexPath(set, "_Normal")), ow = SourceWidth(TexPath(set, "_Occlusion"));
            bool ok = n != null && o != null
                && n.textureType == TextureImporterType.NormalMap && n.mipmapEnabled && n.maxTextureSize <= 1024
                && o.textureType == TextureImporterType.Default && !o.sRGBTexture && o.mipmapEnabled && o.maxTextureSize <= 1024
                && n.textureCompression == TextureImporterCompression.Compressed && o.textureCompression == TextureImporterCompression.Compressed
                && nw == want && ow == want;
            if (!ok) bad++;
            Debug.Log($"[VerifyTrimSheets] {(ok ? "OK  " : "FAIL")} import {set} normal={(n != null ? n.textureType + "/" + n.textureCompression : "missing")} occlusion={(o != null ? (o.sRGBTexture ? "sRGB" : "linear") + "/" + o.textureCompression : "missing")} source={nw}/{ow} expected={want}");
        }
        return bad;
    }

    // KTD8: total new texture memory (the normal and occlusion maps, at the size the importer produced) stays under 64 MB. The plan ceiling is
    // 64 MB; the gate holds the measured 11.02 MB plus margin, so a regression to uncompressed or oversized maps fails it.
    const long PlanCeilingBytes = 64L * 1024 * 1024;
    const long DetailBudgetBytes = 16L * 1024 * 1024;

    static int VerifyTextureBudget()
    {
        long total = 0;
        foreach (var set in DetailSets())
            foreach (var suffix in new[] { "_Normal", "_Occlusion" })
            {
                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath(set, suffix));
                if (tex == null) continue;
                long bytes = UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(tex);
                total += bytes;
                Debug.Log($"[VerifyTrimSheets] texture {tex.name} {tex.width}x{tex.height} {tex.format} {bytes / 1024.0:F0} KB");
            }
        bool ok = total > 0 && total < DetailBudgetBytes;
        Debug.Log($"[VerifyTrimSheets] {(ok ? "OK  " : "FAIL")} new texture memory {total / 1048576.0:F2} MB of {DetailBudgetBytes / 1048576} MB budget (plan ceiling {PlanCeilingBytes / 1048576} MB)");
        return ok ? 0 : 1;
    }
}
