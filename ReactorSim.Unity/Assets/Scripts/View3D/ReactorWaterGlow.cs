using System;
using System.Collections.Generic;
using ReactorSim;
using ReactorSim.Instruments;
using UnityEngine;

// Water glow writer (view-legibility plan KTD3): owns only the hall's water materials and writes _EmissionColor as the build-time
// emission times ReactorViewModel.WaterGlowMultiplier(power) plus the SCRAM flash. The materials are built into the scene at runtime
// (no material assets), so the shared-material writes never reach an asset; the base emission is captured once, so a re-activated hall
// carries no stale state. Emission only: the hall's four realtime lights are all spoken for.
public sealed class ReactorWaterGlow
{
    private static readonly string[] WaterMaterials =
        { "M_PoolVolumeShallow", "M_PoolVolumeDeep", "M_PoolSurface", "M_PoolVeil", "M_HallUnderwater" };

    private readonly List<Material> materials = new List<Material>();
    private readonly List<Color> baseEmission = new List<Color>();
    private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
    private bool bound;
    private float lastScale = float.NaN;

    /// <summary>Number of water materials found under the hall (0 until the first Apply).</summary>
    public int Count { get { return materials.Count; } }

    public void Bind(GameObject hall)
    {
        materials.Clear();
        baseEmission.Clear();
        bound = true;
        lastScale = float.NaN;
        if (hall == null) return;
        var seen = new HashSet<Material>();
        foreach (var r in hall.GetComponentsInChildren<Renderer>(true))
        {
            foreach (var m in r.sharedMaterials)
            {
                if (m == null || Array.IndexOf(WaterMaterials, m.name) < 0 || !m.HasProperty("_EmissionColor") || !seen.Add(m)) continue;
                materials.Add(m);
                baseEmission.Add(m.GetColor("_EmissionColor"));
            }
        }
    }

    /// <summary>Same power and GlowOff rules as the rack glow; flash is the SCRAM pulse intensity (0..1).</summary>
    public void Apply(GameObject hall, double power, bool glowOff, float flash)
    {
        if (!bound) Bind(hall);
        float pulse = (float)ReactorViewModel.SanitizeFlash(flash);
        float scale = glowOff ? 0f : (float)(ReactorViewModel.WaterGlowMultiplier(power) + ReactorViewModel.WaterFlashGain * pulse);
        if (scale == lastScale) return;
        lastScale = scale;
        for (int i = 0; i < materials.Count; i++)
        {
            if (materials[i] == null) continue;
            materials[i].SetColor(EmissionColorId, baseEmission[i] * scale);
        }
    }
}
