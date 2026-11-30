using System;
using System.Globalization;
using System.Text;
using Xunit;

namespace ReactorSim.Tests
{
    // Pins the plant results with no pump fault so the feed capacity ceiling stays neutral (plan R-neutral, KTD1).
    // The expected values were recorded from the code before the feed pump model existed.
    public class FeedPumpDeterminismTests
    {
        private const int Ticks30Min = 360; // 5 s ticks

        private static string Fingerprint(Simulation sim, int ticks, out double maxDelivered)
        {
            ulong h = 14695981039346656037UL;
            maxDelivered = 0.0;
            for (int i = 0; i < ticks; i++)
            {
                sim.Tick();
                if (i % 12 != 11) continue;
                var t = sim.Plant.Thermal;
                maxDelivered = Math.Max(maxDelivered, t.FeedwaterDeliveredFrac);
                var sb = new StringBuilder();
                var ic = CultureInfo.InvariantCulture;
                sb.Append(t.SecondaryLevelFrac.ToString("G17", ic)).Append('|')
                  .Append(t.FeedwaterDeliveredFrac.ToString("G17", ic)).Append('|')
                  .Append(t.SecondaryPressureBar.ToString("G17", ic)).Append('|')
                  .Append(sim.Plant.Core.Power.ToString("G17", ic)).Append('|')
                  .Append(t.PrimaryTempC.ToString("G17", ic)).Append('|')
                  .Append(sim.Plant.Bop.Turbine.Rpm.ToString("G17", ic)).Append('|')
                  .Append(sim.Plant.Bop.TripMask.ToString(ic));
                foreach (char c in sb.ToString())
                {
                    h ^= c;
                    h *= 1099511628211UL;
                }
            }
            return h.ToString("X16", CultureInfo.InvariantCulture);
        }

        private static Simulation Preset(string name)
        {
            var sim = new Simulation();
            sim.LoadScenarioPreset(name);
            return sim;
        }

        private static Simulation Startup()
        {
            var sim = new Simulation();
            sim.EnqueueIntent(PlantIntent.SetDilute(2.5));
            sim.EnqueueIntent(PlantIntent.SetPrimaryFlow(1.0));
            sim.EnqueueIntent(PlantIntent.SetRodBank("D", 0.0));
            sim.EnqueueIntent(PlantIntent.SetRodBank("C", 0.0));
            sim.EnqueueIntent(PlantIntent.SetRodBank("B", 0.0));
            sim.EnqueueIntent(PlantIntent.SetRodBank("A", 0.4));
            sim.EnqueueIntent(PlantIntent.SetSteamDemand(0.2));
            return sim;
        }

        private static Simulation HighDemand()
        {
            var sim = Preset("full-power");
            sim.EnqueueIntent(PlantIntent.SetSteamDemand(1.2));
            return sim;
        }

        [Theory]
        [InlineData("cold-shutdown", "cold-shutdown=AA008CB02A11BB84")]
        [InlineData("hot-standby", "hot-standby=6A63AFF963063857")]
        [InlineData("full-power", "full-power=6B7168AF340A58BE")]
        [InlineData("xenon-pit", "xenon-pit=A68F2AF07EDE9C5C")]
        public void NoFaultPreset_IsUnchangedOver30Minutes(string preset, string expected)
        {
            string fp = Fingerprint(Preset(preset), Ticks30Min, out _);
            Assert.Equal(expected, preset + "=" + fp);
        }

        [Fact]
        public void NoFaultStartup_IsUnchangedOver30Minutes()
        {
            Assert.Equal("61BD3AAA25C6B15B", Fingerprint(Startup(), Ticks30Min, out _));
        }

        // Feeds above full-power demand (peak 1.05 sampled), so it proves the pumps carry headroom over a 1.0x ceiling.
        [Fact]
        public void NoFaultHighDemand_IsUnchangedOver30Minutes()
        {
            double max;
            string fp = Fingerprint(HighDemand(), Ticks30Min, out max);
            Assert.Equal("D58902E67AF6450E|max=1.0491397258130712", fp + "|max=" + max.ToString("G17", CultureInfo.InvariantCulture));
        }
    }
}
