using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ReactorSim.Controls;
using ReactorSim.Instruments;
using ReactorSim.View3D;
using Xunit;

namespace ReactorSim.Core.Tests
{
    public class PanelLampsTests
    {
        private static RuntimeInventory Inventory()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "StreamingAssets", "inventory-runtime.json");
            Assert.True(File.Exists(path), "inventory-runtime.json not copied to test output");
            var opts = new JsonSerializerOptions { IncludeFields = true };
            var inv = JsonSerializer.Deserialize<RuntimeInventory>(File.ReadAllText(path), opts);
            Assert.NotNull(inv);
            return inv;
        }

        private static List<string> LayoutPanelKeys()
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(TestRepo.Find("design", "control-room", "layout.json")));
            var keys = new List<string>();
            foreach (var s in doc.RootElement.GetProperty("sections").EnumerateArray())
                foreach (var p in s.GetProperty("panels").EnumerateArray())
                    keys.Add(s.GetProperty("id").GetString() + "_" + p.GetProperty("id").GetString());
            return keys;
        }

        private static readonly LampContext Ctx = LampContext.Default;

        // A snapshot with every alarm lamp dark: heater on, everything nominal.
        private static PlantSnapshot Quiet()
        {
            return new PlantSnapshot
            {
                PrimaryPressureBar = 150, PrimarySatMarginC = 40, PrimaryFlowFrac = 1, PrimaryTempC = 300, PrimaryLevelFrac = 0.6,
                HeaterPowerFrac = 0.5, SprayFrac = 0, SecondaryPressureBar = 60, SecondaryLevelFrac = 0.5, FeedwaterFlowFrac = 1,
                CoolingWaterFrac = 1, CondenserPressureBar = 0.05, HotwellInventoryFrac = 0.7, GridFrequencyHz = ReactorSim.Physics.GridNominalFrequencyHz,
                BoronPpm = 1000, XenonPcm = 0, Ph = 7, FuelTempC = 600, BankIntegrity = new double[] { 1, 1, 1, 1 },
            };
        }

        [Fact]
        public void EveryLayoutPanel_IsAKey_AndNothingElse()
        {
            var map = PanelLamps.Build(Inventory());
            var expected = LayoutPanelKeys();
            Assert.Equal(14, expected.Count);
            foreach (string k in expected) Assert.True(map.TryIndexOf(k) >= 0, "layout panel missing from PanelLamps: " + k);
            Assert.Equal(expected.Count, map.Count);
        }

        [Fact]
        public void EveryLampName_ExistsInLampPredicates()
        {
            var map = PanelLamps.Build(Inventory());
            int lamps = 0;
            for (int i = 0; i < map.Count; i++)
                foreach (string name in map.LampsOf(i))
                {
                    lamps++;
                    Assert.True(LampPredicates.Has(name), "unknown lamp " + name + " on panel " + map.KeyOf(i));
                }
            Assert.Equal(39, lamps);   // every lamp: binding row of the inventory
        }

        [Fact]
        public void PanelIdsWithUnderscores_ResolveByExactSuffix()
        {
            var map = PanelLamps.Build(Inventory());
            int pz = map.TryIndexOf("primary_pressurizer");
            Assert.True(pz >= 0);
            Assert.Contains("HEATER_OFF", map.LampsOf(pz));
            Assert.True(map.TryIndexOf("reactor_rod_control") >= 0);
            Assert.True(map.TryIndexOf("primary_coolant_loops") >= 0);
            Assert.Equal(-1, map.TryIndexOf("primary"));
            Assert.Equal(-1, map.TryIndexOf("primary_pressurizer_x"));
            Assert.Equal(-1, map.TryIndexOf(""));
            Assert.Equal(-1, map.TryIndexOf(null));
        }

        [Fact]
        public void AE2_HeaterOffLamp_LightsOnlyThePressurizerAmber()
        {
            var map = PanelLamps.Build(Inventory());
            var snap = Quiet();
            snap.HeaterPowerFrac = 0.0;
            Assert.True(LampPredicates.Evaluate("HEATER_OFF", snap, Ctx));
            int pz = map.TryIndexOf("primary_pressurizer");
            for (int i = 0; i < map.Count; i++)
            {
                bool alarm = map.AnyAlarm(i, snap, Ctx);
                Assert.Equal(i == pz, alarm);
                Assert.Equal(i != pz, LedSource.LinkRowLit(true, alarm, false));
                Assert.Equal(i == pz, LedSource.LinkRowLit(true, alarm, true));
            }
        }

        [Fact]
        public void QuietPlant_EveryPanelIsGreenLit_AmberDark()
        {
            var map = PanelLamps.Build(Inventory());
            var snap = Quiet();
            for (int i = 0; i < map.Count; i++)
            {
                Assert.False(map.AnyAlarm(i, snap, Ctx), map.KeyOf(i));
                Assert.True(LedSource.LinkRowLit(true, map.AnyAlarm(i, snap, Ctx), false));
                Assert.False(LedSource.LinkRowLit(true, map.AnyAlarm(i, snap, Ctx), true));
            }
        }

        [Fact]
        public void AE3_NoSnapshot_EveryLinkRowIsDark()
        {
            var map = PanelLamps.Build(Inventory());
            for (int i = 0; i < map.Count; i++)
            {
                bool alarm = map.AnyAlarm(i, null, Ctx);
                Assert.False(alarm);
                Assert.False(LedSource.LinkRowLit(false, alarm, false));
                Assert.False(LedSource.LinkRowLit(false, alarm, true));
            }
        }

        [Fact]
        public void PanelWithNoLamps_IsGreenLitWithASnapshot()
        {
            var map = PanelLamps.Build(Inventory());
            int none = -1;
            for (int i = 0; i < map.Count; i++) if (!map.LampsOf(i).Any()) { none = i; break; }
            Assert.True(none >= 0, "the shipped inventory has a panel with no lamps");
            var snap = Quiet();
            snap.HeaterPowerFrac = 0.0;
            bool alarm = map.AnyAlarm(none, snap, Ctx);
            Assert.False(alarm);
            Assert.True(LedSource.LinkRowLit(true, alarm, false));
            Assert.False(LedSource.LinkRowLit(true, alarm, true));
        }

        [Fact]
        public void StatusLamps_AreNotAlarms_SoTheyNeverTurnAPanelAmber()
        {
            var map = PanelLamps.Build(Inventory());
            var snap = Quiet();
            snap.IsCritical = true;
            int boron = map.TryIndexOf("reactor_nuclear_boron");
            Assert.Contains("CRITICAL", map.LampsOf(boron));
            Assert.True(LampPredicates.Evaluate("CRITICAL", snap, Ctx));
            Assert.False(map.AnyAlarm(boron, snap, Ctx));
        }

        [Fact]
        public void UnknownRowsAndBlankPanels_AreIgnoredByBuild()
        {
            var inv = new RuntimeInventory
            {
                rows = new[]
                {
                    new RuntimeRow { id = "a", section = "s", panel = "p_x", binding = "lamp:HEATER_OFF" },
                    new RuntimeRow { id = "b", section = "", panel = "", binding = "lamp:SCRAM" },
                    new RuntimeRow { id = "c", section = "s", panel = "q", binding = "gauge:Power" },
                },
            };
            var map = PanelLamps.Build(inv);
            Assert.Equal(2, map.Count);
            Assert.Contains("HEATER_OFF", map.LampsOf(map.TryIndexOf("s_p_x")));
            Assert.Empty(map.LampsOf(map.TryIndexOf("s_q")));
        }
    }
}
