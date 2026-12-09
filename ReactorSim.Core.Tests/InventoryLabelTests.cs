using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Xunit;

namespace ReactorSim.Core.Tests
{
    // Naming rules for the engraved plates and tooltips: design/control-room/inventory.csv is the one source of labels.
    public class InventoryLabelTests
    {
        public const int MaxShortLabel = 16;
        public const int MaxLabel = 40;

        private sealed class Entry
        {
            public string Id, Label, ShortLabel, Panel, Role;
            public override string ToString() { return Id + " (" + Label + ")"; }
        }

        private static List<Entry> Load()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "design", "control-room", "inventory.csv");
            Assert.True(File.Exists(path), "inventory.csv not copied to test output: " + path);
            var records = ReactorSim.Csv.CsvReader.Parse(File.ReadAllText(path, Encoding.UTF8));
            var header = records[0];
            int Col(string n) { int i = header.IndexOf(n); Assert.True(i >= 0, "missing column " + n); return i; }
            int id = Col("id"), label = Col("label"), shortLabel = Col("short_label"), panel = Col("panel"), role = Col("role");
            var list = new List<Entry>();
            for (int i = 1; i < records.Count; i++)
            {
                var r = records[i];
                list.Add(new Entry { Id = r[id], Label = r[label], ShortLabel = r[shortLabel], Panel = r[panel], Role = r[role] });
            }
            return list;
        }

        [Fact]
        public void Labels_AreUniqueAcrossTheInventory()
        {
            var dupes = Load().GroupBy(e => e.Label.Trim().ToLowerInvariant()).Where(g => g.Count() > 1)
                .Select(g => g.Key + " <- " + string.Join(", ", g.Select(e => e.Id))).ToList();
            Assert.True(dupes.Count == 0, "duplicate labels: " + string.Join("; ", dupes));
        }

        [Fact]
        public void ShortLabels_AreUniqueWithinAPanel()
        {
            var dupes = Load().GroupBy(e => e.Panel + "|" + e.ShortLabel.Trim().ToUpperInvariant()).Where(g => g.Count() > 1)
                .Select(g => g.Key + " <- " + string.Join(", ", g.Select(e => e.Id))).ToList();
            Assert.True(dupes.Count == 0, "duplicate short labels in a panel: " + string.Join("; ", dupes));
        }

        [Fact]
        public void ShortLabels_AreUppercase_AndFitThePlate()
        {
            foreach (var e in Load())
            {
                string s = e.ShortLabel;
                Assert.True(s.Length > 0 && s.Length <= MaxShortLabel, e + ": short label '" + s + "' is " + s.Length + " characters, budget " + MaxShortLabel);
                Assert.True(s == s.ToUpperInvariant(), e + ": short label '" + s + "' is not uppercase");
                Assert.True(s == s.Trim() && !s.Contains("  "), e + ": short label has stray spaces");
            }
        }

        // Glyph advance in font-size units for the generator's font (Blender's default, kerning nil), the same table as
        // Blender/scripts/room_layout.py GLYPH_ADV, and the cap height of that font as a fraction of the size.
        private static readonly Dictionary<char, double> Advance = new Dictionary<char, double>
        {
            {'A', 0.667}, {'B', 0.563}, {'C', 0.708}, {'D', 0.75}, {'E', 0.5}, {'F', 0.469}, {'G', 0.74}, {'H', 0.729}, {'I', 0.25},
            {'J', 0.25}, {'K', 0.656}, {'L', 0.49}, {'M', 0.781}, {'N', 0.781}, {'O', 0.823}, {'P', 0.51}, {'Q', 0.823}, {'R', 0.604},
            {'S', 0.458}, {'T', 0.604}, {'U', 0.708}, {'V', 0.604}, {'W', 1.042}, {'X', 0.708}, {'Y', 0.604}, {'Z', 0.646},
            {'0', 0.5}, {'1', 0.5}, {'2', 0.5}, {'3', 0.5}, {'4', 0.5}, {'5', 0.5}, {'6', 0.5}, {'7', 0.5}, {'8', 0.5}, {'9', 0.5},
            {'+', 0.584}, {'-', 0.323}, {'.', 0.219}, {'/', 0.281}, {'%', 0.68}, {'&', 0.625}, {'\'', 0.188}, {' ', 0.278},
        };
        private const double CapPerSize = 0.682;
        private const double PlateTextPad = 0.008;

        private static JsonElement LoadLayout()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "design", "control-room", "layout.json");
            Assert.True(File.Exists(path), "layout.json not copied to test output: " + path);
            return JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8)).RootElement;
        }

        // Control-room polish U4: every plate label fits its plate at the engraved cap-height floor, so make_text never shrinks it
        // below the floor (the failing rows on master were PZR LVL DMD and PZR HTR DMD, 125 mm of text on a 92 mm plate).
        [Fact]
        public void PlateLabels_FitTheirPlateAtTheEngravedCapHeightFloor()
        {
            var layout = LoadLayout();
            double floorM = layout.GetProperty("label_plate").GetProperty("min_cap_mm").GetDouble() / 1000.0;
            Assert.True(floorM >= 0.012 - 1e-9, "the engraved cap-height floor may be raised, never lowered below 12 mm");
            double minPlate = layout.GetProperty("grid").GetProperty("min_plate_width").GetDouble();
            double benchPlate = layout.GetProperty("grid").GetProperty("bench_min_plate_width").GetDouble();
            var benchByPanel = new Dictionary<string, double>();
            foreach (var sec in layout.GetProperty("sections").EnumerateArray())
                foreach (var p in sec.GetProperty("panels").EnumerateArray())
                    benchByPanel[sec.GetProperty("id").GetString() + "/" + p.GetProperty("id").GetString()] =
                        p.TryGetProperty("bench_min_plate_width", out var v) ? v.GetDouble() : benchPlate;
            var kitW = new Dictionary<string, double>();
            string kitsPath = Path.Combine(AppContext.BaseDirectory, "design", "control-room", "kits.json");
            foreach (var k in JsonDocument.Parse(File.ReadAllText(kitsPath, Encoding.UTF8)).RootElement.GetProperty("kits").EnumerateObject())
                kitW[k.Name] = k.Value.GetProperty("face_w").GetDouble();

            string invPath = Path.Combine(AppContext.BaseDirectory, "design", "control-room", "inventory.csv");
            var records = ReactorSim.Csv.CsvReader.Parse(File.ReadAllText(invPath, Encoding.UTF8));
            var header = records[0];
            int Col(string n) { int i = header.IndexOf(n); Assert.True(i >= 0, "missing column " + n); return i; }
            int id = Col("id"), kit = Col("kit"), shortLabel = Col("short_label"), section = Col("section"), panel = Col("panel"), slot = Col("slot");
            var failures = new List<string>();
            for (int i = 1; i < records.Count; i++)
            {
                var r = records[i];
                if (r[kit] == "K05") continue;   // annunciator tiles carry their text on the lens, wrapped at a space
                bool bench = r[slot].StartsWith("bench", StringComparison.Ordinal);
                double plateW = Math.Max(kitW[r[kit]], bench ? benchByPanel[r[section] + "/" + r[panel]] : minPlate);
                double avail = plateW - PlateTextPad;
                double advance = r[shortLabel].Trim().Sum(c => Advance.ContainsKey(c) ? Advance[c] : 0.9);
                double widthAtFloor = advance * floorM / CapPerSize;
                if (widthAtFloor > avail + 1e-9)
                    failures.Add(r[id] + " '" + r[shortLabel] + "' needs " + (widthAtFloor * 1000).ToString("F0") + " mm at " + (floorM * 1000).ToString("F0") + " mm cap height, plate has " + (avail * 1000).ToString("F0") + " mm");
            }
            Assert.True(failures.Count == 0, string.Join("; ", failures));
        }

        [Fact]
        public void Labels_AreTidySentenceCase()
        {
            foreach (var e in Load())
            {
                string l = e.Label;
                Assert.True(l.Length > 0 && l.Length <= MaxLabel, e + ": label length " + l.Length);
                Assert.True(l == l.Trim() && !l.Contains("  "), e + ": stray spaces in label");
                Assert.False(l.EndsWith(".") || l.EndsWith(":"), e + ": label ends in punctuation");
                Assert.True(char.IsUpper(l[0]) || char.IsDigit(l[0]) || l.StartsWith("pH "), e + ": label should start with a capital");
                Assert.DoesNotContain("TODO", l, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("tbd", l, StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}
