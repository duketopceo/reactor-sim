using System;

// Pure (no UnityEngine): how much surface detail each control-room material set carries and at what real-world scale. The detail maps
// (Blender/scripts/bake_trim_sheets.py) are authored for metric tiling; the generator gives every control-room box one UV unit per
// metre (lib_common.add_box metric_uv), so a tile of N metres is a material tiling of 1/N. Three classes (KTD2): Relief keeps the full
// maps (steel, rubber, slate housings, console shells), Soft takes the same maps at reduced strength (walls, ceiling, doors), Flat carries
// no normal or occlusion map (signs, label plates, gauge faces, lettering carriers, crew cloth).
// ControlRoomSceneBuilder applies this table to per-renderer material copies; SurfaceDetailPolicyTests holds the contract.
namespace ReactorSim.View3D
{
    public enum DetailClass { Relief, Soft, Flat }

    public readonly struct SurfaceDetail
    {
        public readonly float TileMetres;
        public readonly DetailClass Class;
        public readonly float BumpScale;
        public readonly float OcclusionStrength;

        public SurfaceDetail(float tileMetres, DetailClass cls, float bumpScale, float occlusionStrength)
        {
            TileMetres = tileMetres;
            Class = cls;
            BumpScale = bumpScale;
            OcclusionStrength = occlusionStrength;
        }

        /// <summary>URP _BaseMap tiling (all maps of a URP Lit material share it): maps per tile metre.</summary>
        public float Tiling { get { return 1f / TileMetres; } }
    }

    public static class SurfaceDetailPolicy
    {
        public const float WallCeilingTileM = 1.0f;
        public const float SurfaceMasterTileM = 0.5f;
        public const float SmallPropTileM = 0.25f;
        public const float SoftBumpScale = 0.35f;
        public const float SoftOcclusionStrength = 0.5f;

        private static readonly string[] SurfaceMasters = { "M_PanelSlate", "M_ConsoleBeige", "M_BrushedSteel", "M_DarkRubber" };
        private static readonly string[] SmallPropMasters = { "M_CrtScreen", "M_GaugeFace", "M_AnnunciatorEmissive", "M_ContainmentGlass" };
        private static readonly string[] FlatMaterials = { "M_SignPanel", "M_GaugeFaceFlat", "M_CrewCloth", "M_CrewReflective", "M_CapElectrical", "M_CapAuxiliary" };

        /// <summary>Detail of a room shell surface by object name: Wall_*, Ceiling, Door_Leaf. Soft class at the wall tile.</summary>
        public static SurfaceDetail ForShell(string objectName)
        {
            if (objectName != null && (objectName == "Ceiling" || objectName.StartsWith("Wall_", StringComparison.Ordinal) || objectName == "Door_Leaf"))
                return new SurfaceDetail(WallCeilingTileM, DetailClass.Soft, SoftBumpScale, SoftOcclusionStrength);
            throw new ArgumentException("Not a room shell surface: '" + objectName + "'", "objectName");
        }

        /// <summary>Detail of a material set by material name (a master or a flat non-master). Throws on an unknown set: no silent default.</summary>
        public static SurfaceDetail ForMaterial(string materialName)
        {
            if (Array.IndexOf(SurfaceMasters, materialName) >= 0)
                return new SurfaceDetail(SurfaceMasterTileM, DetailClass.Relief, 1f, 1f);
            if (Array.IndexOf(SmallPropMasters, materialName) >= 0)
                return new SurfaceDetail(SmallPropTileM, DetailClass.Relief, 1f, 1f);
            if (Array.IndexOf(FlatMaterials, materialName) >= 0)
                return new SurfaceDetail(SurfaceMasterTileM, DetailClass.Flat, 0f, 0f);
            throw new ArgumentException("Unknown material set: '" + materialName + "'", "materialName");
        }

        /// <summary>True when the name is a master material the policy tiles (relief class), as opposed to a flat or foreign material.</summary>
        public static bool IsTiledMaster(string materialName)
        {
            return Array.IndexOf(SurfaceMasters, materialName) >= 0 || Array.IndexOf(SmallPropMasters, materialName) >= 0;
        }

        public static bool IsFlat(string materialName)
        {
            return Array.IndexOf(FlatMaterials, materialName) >= 0;
        }
    }
}
