#if UNITY_EDITOR
using System;
using UnityEngine;
using ReactorSim;

// Plant-state support for the render and perf tools (view-legibility plan KTD9). A state view loads the plant to a fixed state through
// the simulation API with the clock paused, takes a fresh snapshot straight from the simulation (PlantBridge.GetSnapshot caches per
// frame and every view renders in one frame), activates the hall root and drives the visuals explicitly through ApplyState.
// ApplyState is the single extension point: it drives motion, water glow, halo, flow streams and status plates from one snapshot,
// so RoomRender and RenderPerf pick them up without further wiring.
internal static class ReactorViewRender
{
    /// <summary>Fixed delta time (seconds) for the one explicit motion step of a render.</summary>
    internal const float FixedDeltaTime = 0.05f;
    /// <summary>Whole sim ticks run after a preset load, so the state is settled and identical on every run (interactive tick, 1 s each).</summary>
    internal const int SettleTicks = 3;
    /// <summary>Seconds the flow-stream particles are fast-forwarded (from a fixed seed) before a state still, a little over one particle lifetime.</summary>
    internal const float FlowPreWarmSeconds = 3.0f;

    private sealed class Held
    {
        public bool pausedBefore, hallWasActive;
        public GameObject hall;
    }

    /// <summary>Seconds after the trip at which scram views hold the flash (a visible, still-bright phase of the pulse).</summary>
    internal const double ScramFlashPhase = 0.3;
    // Set for the duration of a state view, so the per-frame hold re-applies the same frozen flash phase (null = not rendering a state).
    private static string activeState;
    private const string ColdShutdownPreset = "cold-shutdown";
    // Resolved once in Enter and reused by every ApplyState of the view; cleared in Exit.
    private static PlantBridge activeBridge;
    private static ReactorAssetMotion activeMotion;
    private static PlantEquipmentBinder activeBinder;
    private static ReactorStatusPlates activePlates;

    /// <summary>Prepare and cleanup actions plus the per-frame hold for a plant-state view (RenderViewCatalog.State).</summary>
    internal static void Attach(ref RoomRender.NamedView nv, string state)
    {
        var held = new Held();
        nv.prepare = () => { activeState = state; Enter(held, state); };
        nv.hold = () => ApplyState(FreshSnapshot(), 0f);
        nv.cleanup = () => Exit(held);
    }

    private static PlantBridge Bridge()
    {
        var bridge = UnityEngine.Object.FindAnyObjectByType<PlantBridge>();
        if (bridge == null || bridge.Sim == null) throw new InvalidOperationException("no PlantBridge simulation (state views need play mode)");
        return bridge;
    }

    // A snapshot taken now, under the sim lock, never the per-frame cached one.
    internal static PlantSnapshot FreshSnapshot()
    {
        var bridge = activeBridge != null ? activeBridge : Bridge();
        lock (bridge.SimLock) { return bridge.Sim.CaptureSnapshot(); }
    }

    private static void Enter(Held held, string state)
    {
        var bridge = Bridge();
        activeBridge = bridge;
        PlantEquipmentBinder.RenderHold = true;
        var sim = bridge.Sim;
        lock (bridge.SimLock)
        {
            held.pausedBefore = sim.Clock.Paused;
            // The pause intent is applied by the first tick below, so the live loop runs no ticks of its own afterwards.
            sim.EnqueueIntent(PlantIntent.PauseClock("render"));
            switch (state)
            {
                case RenderViewCatalog.StateShutdown:
                    sim.LoadScenarioPreset(ColdShutdownPreset);
                    break;
                case RenderViewCatalog.StateHalfPower:
                    sim.LoadScenarioPreset("half-power");
                    break;
                case RenderViewCatalog.StateScram:
                    sim.LoadScenarioPreset("full-power");
                    sim.Plant.Scram();
                    break;
                default:
                    throw new ArgumentException("unknown plant state " + state, "state");
            }
            for (int i = 0; i < SettleTicks; i++) sim.Tick();
        }
        held.hall = HallVisibility.FindHall();
        if (held.hall != null)
        {
            held.hallWasActive = held.hall.activeSelf;
            held.hall.SetActive(true);
        }
        ResolveTargets();
        ApplyState(FreshSnapshot(), FixedDeltaTime);
    }

    private static void ResolveTargets()
    {
        activeMotion = UnityEngine.Object.FindAnyObjectByType<ReactorAssetMotion>(FindObjectsInactive.Include);
        activeBinder = UnityEngine.Object.FindAnyObjectByType<PlantEquipmentBinder>(FindObjectsInactive.Include);
        activePlates = UnityEngine.Object.FindAnyObjectByType<ReactorStatusPlates>(FindObjectsInactive.Include);
    }

    private static void Exit(Held held)
    {
        activeState = null;
        PlantEquipmentBinder.RenderHold = false;
        if (activeMotion == null && activeBinder == null && activePlates == null) ResolveTargets();
        var bridge = UnityEngine.Object.FindAnyObjectByType<PlantBridge>();
        if (bridge != null && bridge.Sim != null)
        {
            lock (bridge.SimLock)
            {
                bridge.Sim.LoadScenarioPreset(ColdShutdownPreset);
                if (!held.pausedBefore)
                {
                    bridge.Sim.EnqueueIntent(PlantIntent.ResumeClock("render"));
                    bridge.Sim.Advance(0.0);   // applies the queued clock intent now, so the next state view records the true pre-render clock
                }
            }
            ApplyState(FreshSnapshot(), 0f);
        }
        if (activeBinder != null) { activeBinder.ClearFlashPhase(); activeBinder.ReleaseFlowStreams(); }
        if (held.hall != null) held.hall.SetActive(held.hallWasActive);
        activeBridge = null;
        activeMotion = null;
        activeBinder = null;
        activePlates = null;
    }

    /// <summary>
    /// Drives every plant-driven visual of the hall from one snapshot: motion, water glow, halo, flow streams and status plates, with the
    /// power PlantEquipmentBinder.Update uses (PowerOverride when set, else the snapshot power) and its GlowOff. The hall root must be active.
    /// </summary>
    internal static void ApplyState(PlantSnapshot snapshot, float deltaTime)
    {
        if (snapshot == null) return;
        var motion = activeMotion;
        double power = PlantEquipmentBinder.PowerOverride.HasValue ? PlantEquipmentBinder.PowerOverride.Value : snapshot.Power;
        var binder = activeBinder;
        // Shutdown and half power show no flash; a scram view holds the flash at a fixed phase; frozen for the whole render and perf hold.
        double flashAge = activeState == RenderViewCatalog.StateScram ? ScramFlashPhase : -1.0;
        if (binder != null) binder.ApplyWaterGlow(power, PlantEquipmentBinder.GlowOff, flashAge);
        // Flow streams: set rate and speed from the snapshot, then fast-forward from the fixed seed; the same call re-runs on every held frame.
        if (binder != null && activeState != null)
        {
            binder.ApplyFlowStreams(snapshot, deltaTime);
            binder.PreWarmFlowStreams(FlowPreWarmSeconds);
        }
        float flash = binder != null ? binder.FlashIntensity : 0f;
        if (motion != null) motion.Apply(snapshot, power, PlantEquipmentBinder.GlowOff, deltaTime, flash);
        if (activePlates != null) activePlates.Apply(snapshot);
    }
}
#endif
