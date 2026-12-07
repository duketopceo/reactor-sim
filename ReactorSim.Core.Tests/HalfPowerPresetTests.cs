using System;
using System.Linq;
using Xunit;

namespace ReactorSim.Tests
{
    // The half-power preset starts near 50% power and holds there (reactivity balanced like full-power). Band assertions only.
    public class HalfPowerPresetTests
    {
        private const int Ticks = 360; // 30 game minutes at the default 5 s tick

        private static Simulation Loaded(string name)
        {
            var sim = new Simulation();
            sim.LoadScenarioPreset(name);
            return sim;
        }

        [Theory]
        [InlineData("half-power")]
        [InlineData("half")]
        public void HoldsAboutHalfPowerWithRodsPartlyWithdrawn(string name)
        {
            var sim = Loaded(name);
            Assert.InRange(sim.Plant.Core.Power, 0.49, 0.51);
            for (int i = 0; i < Ticks; i++)
            {
                sim.Tick();
                Assert.InRange(sim.Plant.Core.Power, 0.45, 0.55);
            }
            var plant = sim.Plant;
            Assert.False(plant.Scrammed);
            double mean = plant.Banks.Average(b => b.Insertion);
            Assert.True(mean > 0.0 && mean < 1.0, "mean bank insertion " + mean);
            Assert.Contains(plant.Banks, b => b.Insertion < 1.0);
            Assert.Equal(OperatingMode.Nominal, plant.Mode);
        }

        [Fact]
        public void SnapshotAfterLoadReportsHalfPower()
        {
            var sim = Loaded("half-power");
            var snap = sim.CaptureSnapshot();
            Assert.InRange(snap.Power, 0.45, 0.55);
            Assert.False(snap.Scrammed);
        }

        [Fact]
        public void ScramFromHalfPowerInsertsRods()
        {
            var sim = Loaded("half-power");
            sim.Plant.Scram();
            for (int i = 0; i < 24; i++) sim.Tick();
            Assert.True(sim.Plant.Scrammed);
            Assert.True(sim.Plant.Banks.All(b => b.Insertion > 0.9));
            Assert.True(sim.Plant.Core.Power < 0.1);
        }

        [Theory]
        [InlineData("full-power")]
        [InlineData("hot-standby")]
        [InlineData("cold-shutdown")]
        [InlineData("xenon-pit")]
        public void ExistingPresetsAreUnchangedByTheNewPreset(string name)
        {
            // Loading half-power in the same process must not leak state into a later preset load.
            var a = Loaded(name);
            var b = new Simulation();
            b.LoadScenarioPreset("half-power");
            b.LoadScenarioPreset(name);
            for (int i = 0; i < 60; i++) { a.Tick(); b.Tick(); }
            Assert.Equal(a.Plant.CaptureState(a.SimSeconds).ToJson(), b.Plant.CaptureState(b.SimSeconds).ToJson());
        }
    }
}
