using UnityEngine;

// Shared by LayoutCheck and WingCheck: the wall and ceiling fill only reaches the screen when _EMISSION stays enabled, the material is
// RealtimeEmissive and the emission colour is non-zero; a GI flag of None switches the keyword back off.
internal static class FillEmission
{
    internal static bool Emits(Material m)
    {
        return m.IsKeywordEnabled("_EMISSION") && m.globalIlluminationFlags == MaterialGlobalIlluminationFlags.RealtimeEmissive
               && m.GetColor("_EmissionColor").maxColorComponent > 0f;
    }

    internal static string State(Material m)
    {
        return "_EMISSION " + m.IsKeywordEnabled("_EMISSION") + ", flags " + m.globalIlluminationFlags;
    }
}
