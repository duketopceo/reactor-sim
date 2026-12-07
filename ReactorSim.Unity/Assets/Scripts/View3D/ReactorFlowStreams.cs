using ReactorSim;
using ReactorSim.Instruments;
using UnityEngine;

// Coolant flow cue (view-legibility plan U5, KTD6): cool white-blue streaks rise through the core and fall in the downcomer, the
// annulus between the core barrel and the vessel wall, on the side facing the window. Emission rate and speed follow PrimaryFlowFrac
// through ReactorViewModel and are zero when flow is zero. A visual cue, not a hydraulics model; nothing feeds back into the sim.
// Built at runtime by ReactorWaterAtmosphere (no scene change); one shared additive material for both streams.
public sealed class ReactorFlowStreams
{
    private const float Lifetime = 2.4f;
    private const float RiseStartY = 4.3f;       // above the vessel base: the bottom of the fuel band
    private const float FallStartY = 9.0f;       // above the vessel base: the top of the fuel band
    private const float RiserRadius = 0.42f;
    private const float DowncomerRadius = 1.0f;
    private static readonly Color StreakColour = ThemeColors.WithAlpha(Color.Lerp(ThemeColors.TextBody, ThemeColors.StatusNormal, 0.3f), 0.9f);

    private ParticleSystem riser;
    private ParticleSystem downcomer;
    private Material material;
    private Texture2D texture;
    private bool frozen;
    private double lastFlow = double.NaN;
    private float lastSpeed;
    private ParticleSystem.Particle[] scratch = new ParticleSystem.Particle[120];
    private readonly ParticleSystem[] systems;

    public ReactorFlowStreams(Transform parent, int layer)
    {
        texture = ReliefParticles.MakeSoftTexture("CoolantFlowTexture");
        material = ReliefParticles.MakeMaterial("M_CoolantFlow", texture);
        float z = HallDimensions.ModuleZ;
        // Cone shapes emit along local +z: pitch the host up for the riser and down for the downcomer.
        riser = Build(parent, layer, "Pool_FlowRiser", new Vector3(0f, HallDimensions.VesselBase + RiseStartY, z - 0.6f), -90f, RiserRadius, 1.0f, 360f, 4417);
        downcomer = Build(parent, layer, "Pool_FlowDowncomer", new Vector3(0f, HallDimensions.VesselBase + FallStartY, z), 90f, DowncomerRadius, 0.12f, 180f, 4423);
        systems = new[] { riser, downcomer };
        Apply(null, 0f);
        riser.Play();
        downcomer.Play();
    }

    private ParticleSystem Build(Transform parent, int layer, string name, Vector3 localPosition, float pitch, float radius, float thickness, float arc, int seed)
    {
        var go = new GameObject(name);
        go.layer = layer;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        go.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = true;
        main.duration = 5f;
        main.prewarm = false;
        main.startLifetime = Lifetime;
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.09f);
        main.startColor = StreakColour;
        main.maxParticles = 120;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        ps.useAutoRandomSeed = false;
        ps.randomSeed = (uint)seed;
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 0f;
        shape.radius = radius;
        shape.radiusThickness = thickness;
        shape.arc = arc;
        // A half arc faces the window: the downcomer's near side only, since the far side is hidden behind the barrel anyway.
        shape.rotation = new Vector3(0f, 0f, arc < 360f ? 180f : 0f);
        var colour = ps.colorOverLifetime;
        colour.enabled = true;
        colour.color = ReliefParticles.Fade(ThemeColors.TextBody);
        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.lengthScale = 5f;
        renderer.velocityScale = 0.08f;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        var emission = ps.emission;
        emission.rateOverTime = 0f;
        return ps;
    }

    /// <summary>Sets emission rate and start speed for the snapshot's primary flow; a null snapshot or non-finite flow stops the streams.</summary>
    public void Apply(PlantSnapshot snapshot, float deltaTime)
    {
        double flow = snapshot == null ? 0.0 : snapshot.PrimaryFlowFrac;
        bool changed = flow != lastFlow;
        lastFlow = flow;
        float rate = (float)ReactorViewModel.FlowRate(flow);
        float speed = (float)ReactorViewModel.FlowSpeed(flow);
        float velocityScale = changed ? (float)ReactorViewModel.FlowVelocityScale(lastSpeed, speed) : 1f;
        SetStream(riser, rate, speed, 1f, changed, velocityScale);
        SetStream(downcomer, rate, speed, 0.8f, changed, velocityScale);
        if (changed) lastSpeed = speed;
    }

    // Live particles keep the velocity they were born with, so a flow change also rescales them (zero flow clears them: no streaks).
    private void SetStream(ParticleSystem ps, float rate, float speed, float scale, bool write, float velocityScale)
    {
        if (ps == null) return;
        if (write)
        {
            var emission = ps.emission;
            emission.rateOverTime = rate * scale;
            var main = ps.main;
            main.startSpeed = speed;
            if (velocityScale == 0f) ps.Clear(true);
            else if (velocityScale != 1f) RescaleLive(ps, velocityScale);
        }
        if (!frozen && !ps.isPlaying) ps.Play();
    }

    private void RescaleLive(ParticleSystem ps, float velocityScale)
    {
        int cap = ps.main.maxParticles;
        if (scratch.Length < cap) scratch = new ParticleSystem.Particle[cap];
        int count = ps.GetParticles(scratch);
        if (count == 0) return;
        for (int i = 0; i < count; i++) scratch[i].velocity *= velocityScale;
        ps.SetParticles(scratch, count);
    }

    /// <summary>
    /// Render hook: clears the streams and fast-forwards them from their fixed random seed (Simulate restarts the seed), leaving them
    /// paused, so a still and every held frame show the same streaks. Call after Apply; repeat calls give an identical result.
    /// </summary>
    public void PreWarm(float seconds)
    {
        frozen = true;
        lastFlow = double.NaN;
        lastSpeed = 0f;
        foreach (var ps in systems)
        {
            if (ps == null) continue;
            ps.Clear(true);
            ps.Simulate(seconds, true, true);
        }
    }

    /// <summary>Ends a render hold: clears the streams and lets them run live again.</summary>
    public void Release()
    {
        frozen = false;
        lastFlow = double.NaN;
        lastSpeed = 0f;
        foreach (var ps in systems)
        {
            if (ps == null) continue;
            ps.Clear(true);
            if (!ps.isPlaying) ps.Play();
        }
    }

    public void Destroy()
    {
        if (material != null) Object.Destroy(material);
        if (texture != null) Object.Destroy(texture);
    }
}
