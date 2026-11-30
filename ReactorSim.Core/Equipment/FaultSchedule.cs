// ReactorSim.Core - seeded free-play fault schedule (KTD14).
// The next fault time comes from an integer hash of a seed and the repair count, never from Random. Time counts
// only while the schedule is enabled, pump A is healthy and running, and delivered feed is above the arming
// threshold, so a cold-shutdown sandbox never faults and the minimum healthy interval holds after every repair.

using System;

namespace ReactorSim
{
    public sealed class FaultSchedule
    {
        // Delivered feed (fraction of rated boil-off) needed to arm. Hot standby feeds well below this.
        public const double ArmingDeliveredFeedFrac = 0.30;
        // Armed seconds that must pass after plant start or a repair before a fault can fire.
        public const double MinHealthyIntervalSeconds = 1800.0;
        // The seeded part: the due time is the minimum interval plus a hash-derived share of this window.
        public const double WindowSeconds = 3600.0;
        public const double FaultSeverity = 1.0;

        public bool Enabled { get; set; }
        public int Seed { get; set; } = 1;
        public double ArmedSeconds { get; internal set; }

        // Pure: the same seed and repair count always give the same armed time.
        public static double DueSeconds(int seed, int repairCount)
        {
            uint h = Hash(seed, repairCount);
            return MinHealthyIntervalSeconds + (h % (uint)WindowSeconds);
        }

        // Integer mix (murmur3 finalizer) over the seed and repair count.
        internal static uint Hash(int seed, int repairCount)
        {
            unchecked
            {
                uint h = (uint)seed * 0x9E3779B1u ^ ((uint)repairCount + 0x7F4A7C15u) * 0x85EBCA6Bu;
                h ^= h >> 16;
                h *= 0x85EBCA6Bu;
                h ^= h >> 13;
                h *= 0xC2B2AE35u;
                h ^= h >> 16;
                return h;
            }
        }

        // Advances the armed time; returns true while a fault is due. A caller that cannot inject leaves the schedule
        // as it is (the armed time stays at the due time and the next call reports due again); NoteInjected rearms it.
        public bool Advance(double dt, bool pumpAHealthyAndRunning, double deliveredFeedFrac, int repairCount)
        {
            if (!Enabled || !pumpAHealthyAndRunning) return false;
            if (!(deliveredFeedFrac > ArmingDeliveredFeedFrac)) return false;
            if (!(dt > 0.0)) return false;
            double due = DueSeconds(Seed, repairCount);
            ArmedSeconds = Math.Min(due, ArmedSeconds + dt);
            return ArmedSeconds >= due;
        }

        public void NoteInjected()
        {
            ArmedSeconds = 0.0;
        }

        // Scenario preset load and repair restart the healthy interval; Enabled and Seed are host settings and stay.
        public void ResetProgress()
        {
            ArmedSeconds = 0.0;
        }
    }
}
