using UnityEngine;

// One place that tints a surface under either shader family (KTD5): URP Lit reads _BaseColor, the legacy Standard and particle
// shaders read _Color. Writers set both names so a recolour lands whichever shader a material ends up with; readers take
// whichever name exists.
public static class MaterialTint
{
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    /// <summary>Writes the tint under both colour names into a property block.</summary>
    public static void Set(MaterialPropertyBlock block, Color c)
    {
        if (block == null) return;
        block.SetColor(BaseColorId, c);
        block.SetColor(ColorId, c);
    }

    /// <summary>Writes the tint under each colour name the material has. Returns false when it has neither.</summary>
    public static bool Set(Material m, Color c)
    {
        if (m == null) return false;
        bool any = false;
        if (m.HasProperty(BaseColorId)) { m.SetColor(BaseColorId, c); any = true; }
        if (m.HasProperty(ColorId)) { m.SetColor(ColorId, c); any = true; }
        return any;
    }

    /// <summary>Reads the tint a property block holds, or the fallback when it holds neither name.</summary>
    public static Color Get(MaterialPropertyBlock block, Color fallback)
    {
        if (block == null || block.isEmpty) return fallback;
        if (block.HasColor(BaseColorId)) return block.GetColor(BaseColorId);
        if (block.HasColor(ColorId)) return block.GetColor(ColorId);
        return fallback;
    }

    /// <summary>Reads the tint a material carries, or the fallback when it has neither name.</summary>
    public static Color Get(Material m, Color fallback)
    {
        if (m == null) return fallback;
        if (m.HasProperty(BaseColorId)) return m.GetColor(BaseColorId);
        if (m.HasProperty(ColorId)) return m.GetColor(ColorId);
        return fallback;
    }

    /// <summary>True when the material has a tint property under either name.</summary>
    public static bool Has(Material m)
    {
        return m != null && (m.HasProperty(BaseColorId) || m.HasProperty(ColorId));
    }
}
