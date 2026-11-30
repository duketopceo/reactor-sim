using System;
using System.Globalization;
using System.Text;
using Xunit;

namespace ReactorSim.Tests
{
    // Proves the feed capacity ceiling is neutral with no pump fault (plan R-neutral, KTD1) by comparing runs in one
    // process with and without the ceiling. No pinned hashes: Math results differ in the last bits across platforms.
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

        private static Simulation Uncapped(Simulation sim)
        {
            sim.Plant.DisableFeedCeilingForTests = true;
            sim.Plant.SyncFeedCeiling();
            return sim;
        }

        private static void AssertCeilingNeutral(Func<Simulation> make, double minPeak = 0.0)
        {
            string capped = Fingerprint(make(), Ticks30Min, out double cappedMax);
            string free = Fingerprint(Uncapped(make()), Ticks30Min, out double freeMax);
            Assert.Equal(free, capped);
            Assert.Equal(freeMax, cappedMax);
            Assert.True(cappedMax >= minPeak, "peak feed " + cappedMax + " below " + minPeak);
        }

        [Theory]
        [InlineData("cold-shutdown")]
        [InlineData("hot-standby")]
        [InlineData("full-power")]
        [InlineData("xenon-pit")]
        public void NoFaultPreset_IsUnchangedOver30Minutes(string preset)
        {
            AssertCeilingNeutral(() => Preset(preset));
        }

        [Fact]
        public void NoFaultStartup_IsUnchangedOver30Minutes()
        {
            AssertCeilingNeutral(Startup);
        }

        // Feeds above full-power demand (peak ~1.05 sampled), so it proves the pumps carry headroom over a 1.0x ceiling.
        [Fact]
        public void NoFaultHighDemand_IsUnchangedOver30Minutes()
        {
            AssertCeilingNeutral(HighDemand, 1.02);
        }

        // Guards the comparison itself: with a severe pump fault the ceiling must change the run.
        [Fact]
        public void FaultedHighDemand_DiffersWhenCeilingIsApplied()
        {
            Func<Simulation> make = () =>
            {
                var sim = HighDemand();
                sim.EnqueueIntent(PlantIntent.InjectPumpFault("equip.feed_pump_a", 1.0));
                return sim;
            };
            string capped = Fingerprint(make(), Ticks30Min, out _);
            string free = Fingerprint(Uncapped(make()), Ticks30Min, out _);
            Assert.NotEqual(free, capped);
        }
    }
}
