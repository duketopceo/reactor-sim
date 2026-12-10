// Pure (no UnityEngine): the LED honesty rule (control-room polish KTD4, KTD6). Every glowing indicator is driven by an existing state source:
//   panel link rows   the plant snapshot being present and whether any alarm lamp on that panel is lit (PanelLamps);
//   monitor power LED its CRT page being live.
// There is no flicker or random class by construction: an LED is steadily on or steadily off for a given input.
namespace ReactorSim.View3D
{
    public static class LedSource
    {
        /// <summary>
        /// A panel link LED row. No snapshot: dark. Snapshot with no alarm lamp lit on the panel: green lit, amber dark. Any alarm lamp lit:
        /// green dark, amber lit. A panel with no lamps never alarms, so it reads green with a snapshot.
        /// </summary>
        public static bool LinkRowLit(bool snapshotPresent, bool panelInAlarm, bool amberRow)
        {
            if (!snapshotPresent) return false;
            return amberRow ? panelInAlarm : !panelInAlarm;
        }

        /// <summary>A monitor power LED is lit while a live CRT page shows with a snapshot, dark for a standby face or out-of-service tag.</summary>
        public static bool MonitorPowerLit(bool livePage, bool snapshotPresent, bool outOfService, bool standbyFace)
        {
            if (outOfService || standbyFace) return false;
            return livePage && snapshotPresent;
        }
    }
}
