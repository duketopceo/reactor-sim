using System;
using System.Collections.Generic;
using ReactorSim.Controls;
using ReactorSim.Instruments;

// Pure (no UnityEngine): which lamps belong to which control-room panel, built from the runtime inventory (the rollup of
// design/control-room/inventory.csv). A panel is keyed "<section>_<panel id>", the suffix of the Blender LED mesh names
// LedLink_<key> and LedLinkAmber_<key>. Panel ids contain underscores, so a key is only ever matched whole, never split.
namespace ReactorSim.View3D
{
    public sealed class PanelLamps
    {
        private const string LampPrefix = "lamp:";

        private readonly List<string> keys = new List<string>();
        private readonly List<List<string>> lamps = new List<List<string>>();
        private readonly List<List<string>> alarmLamps = new List<List<string>>();
        private readonly Dictionary<string, int> index = new Dictionary<string, int>(StringComparer.Ordinal);

        public int Count { get { return keys.Count; } }

        public string KeyOf(int i) { return keys[i]; }

        public IEnumerable<string> LampsOf(int i) { return lamps[i]; }

        /// <summary>The panel index for an exact key, or -1 when the key is not a panel (null and empty included).</summary>
        public int TryIndexOf(string key)
        {
            int i;
            return key != null && index.TryGetValue(key, out i) ? i : -1;
        }

        public static PanelLamps Build(RuntimeInventory inventory)
        {
            var map = new PanelLamps();
            if (inventory == null || inventory.rows == null) return map;
            for (int r = 0; r < inventory.rows.Length; r++)
            {
                var row = inventory.rows[r];
                if (row == null || string.IsNullOrEmpty(row.section) || string.IsNullOrEmpty(row.panel)) continue;
                string key = row.section + "_" + row.panel;
                int i;
                if (!map.index.TryGetValue(key, out i))
                {
                    i = map.keys.Count;
                    map.index[key] = i;
                    map.keys.Add(key);
                    map.lamps.Add(new List<string>());
                    map.alarmLamps.Add(new List<string>());
                }
                string binding = row.binding ?? "";
                if (binding.StartsWith(LampPrefix, StringComparison.Ordinal))
                {
                    string name = binding.Substring(LampPrefix.Length);
                    if (name.Length > 0 && !map.lamps[i].Contains(name))
                    {
                        map.lamps[i].Add(name);
                        if (LampPredicates.IsAlarm(name)) map.alarmLamps[i].Add(name);
                    }
                }
            }
            return map;
        }

        /// <summary>True when any alarm lamp on the panel is lit for the snapshot. A null snapshot, an unknown index or a panel with no lamps is false.</summary>
        public bool AnyAlarm(int panel, PlantSnapshot snapshot, LampContext context)
        {
            if (snapshot == null || panel < 0 || panel >= lamps.Count) return false;
            var names = alarmLamps[panel];
            for (int i = 0; i < names.Count; i++)
                if (LampPredicates.Evaluate(names[i], snapshot, context)) return true;
            return false;
        }
    }
}
