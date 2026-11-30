using ReactorSim;

/// <summary>
/// U11 start state for both Sandbox and Missions: cold shutdown, primary pumps OFF, assistant hints on
/// (Advisory tier), mission M1 selected with step 1 ("establish primary circulation") live.
/// UnityEngine-free so ReactorSim.Core.Tests can run it. Uses only the Player-safe setup surface (the
/// preset load is the host's, not an intent); no DevMode flip.
/// </summary>
public static class SandboxStart
{
    public static void Apply(Simulation sim)
    {
        sim.LoadScenarioPreset("cold-shutdown");
        // The preset carries primary flow 1.0 and its load latched mission step 1 as done: zero the flow and
        // re-select M1 so "start the pumps" is the live first step and first hint.
        sim.Plant.Thermal.PrimaryFlowFrac = 0.0;
        sim.Plant.Assistant.Tier = AssistTier.Advisory;
        sim.Plant.Assistant.SelectMission(0, sim.Plant);
        sim.Plant.Assistant.Evaluate(sim.Plant, 0.0);
    }

    /// <summary>Fixed seed of the free-play feed pump fault schedule (KTD14); the same seed gives the same fault times.</summary>
    public const int FaultScheduleSeed = 20260601;

    /// <summary>Sandbox start: the cold-shutdown start plus the seeded free-play pump fault schedule. The schedule arms
    /// only while feed is flowing, so the cold plant never faults. Missions and presets leave it off.</summary>
    public static void ApplySandbox(Simulation sim)
    {
        Apply(sim);
        sim.Plant.FaultSchedule.Seed = FaultScheduleSeed;
        sim.Plant.FaultSchedule.Enabled = true;
    }

    /// <summary>Guided field mission start (KTD16): the full-power lineup, hints on, the feed pump repair mission selected
    /// as the player and its mild fault injected once. Player-safe: the preset load is the host's, not a Dev intent, and the
    /// free-play schedule stays off so the mission owns the only fault.</summary>
    public static void ApplyPumpMission(Simulation sim)
    {
        sim.LoadScenarioPreset("full-power");
        sim.Plant.FaultSchedule.Enabled = false;
        sim.Plant.Assistant.Tier = AssistTier.Advisory;
        sim.Plant.StartPumpMission();
        sim.Plant.Assistant.Evaluate(sim.Plant, 0.0);
    }
}
