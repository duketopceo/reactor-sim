using System;

// Pure logic (no UnityEngine): plant-state glow for the reactor view (view-legibility plan U3, KTD3 and KTD4).
// The water glow multiplier scales the hall's build-time water emission with power; the SCRAM flash is a short real-time pulse.
// Both exaggerate the plant state so an observer can follow it (dramatize for legibility), kept readable rather than garish.
namespace ReactorSim.Instruments
{
    public static class ReactorViewModel
    {
        /// <summary>Water emission multiplier at zero or invalid power: the static build-time look, unchanged.</summary>
        public const double WaterGlowFloor = 1.0;
        /// <summary>Water emission multiplier at rated power and above. High because the water layers are alpha 0.05-0.12 fades, which scale their emission by alpha.</summary>
        public const double WaterGlowMax = 10.0;
        /// <summary>Extra water emission multiplier at full flash intensity.</summary>
        public const double WaterFlashGain = 6.0;
        /// <summary>Extra core emission (added to GlowMapping.RackEmission) at full flash intensity.</summary>
        public const double CoreFlashGain = 3.0;
        /// <summary>Extra core light scale (added to GlowMapping.LightScale) at full flash intensity.</summary>
        public const double CoreLightFlashGain = 2.5;

        /// <summary>
        /// Power is normalised (1.0 = rated). WaterGlowFloor at zero, negative or non-finite power, rising with GlowMapping.Level
        /// (the same square-root curve as the core glow) to WaterGlowMax at rated power; never above WaterGlowMax.
        /// </summary>
        public static double WaterGlowMultiplier(double power)
        {
            if (double.IsNaN(power) || double.IsInfinity(power) || power <= 0.0) return WaterGlowFloor;
            return WaterGlowFloor + (WaterGlowMax - WaterGlowFloor) * GlowMapping.Level(power);
        }
    }

    /// <summary>
    /// One pulse per SCRAM: starts on the rising edge of the scrammed flag, peaks at once and decays to zero over DurationSeconds of
    /// real (unscaled) time, so it plays the same at any clock speed. Does not retrigger while scrammed; rearms when the scram clears.
    /// SetPhase freezes the pulse at a fixed age for renders (negative age = no flash) until ClearPhase.
    /// </summary>
    public sealed class ScramFlash
    {
        /// <summary>Intensity at the instant of the trip.</summary>
        public const double Peak = 1.0;
        /// <summary>Real seconds from the trip until the flash is gone.</summary>
        public const double DurationSeconds = 2.5;

        private bool wasScrammed;
        private double start = double.NaN;
        private double frozenAge = double.NaN;
        private bool frozen;

        public void Update(bool scrammed, double realTimeSeconds)
        {
            if (scrammed && !wasScrammed && !double.IsNaN(realTimeSeconds) && !double.IsInfinity(realTimeSeconds)) start = realTimeSeconds;
            if (!scrammed) start = double.NaN;
            wasScrammed = scrammed;
        }

        public double Intensity(double realTimeSeconds)
        {
            if (frozen) return AtAge(frozenAge);
            if (double.IsNaN(start) || double.IsNaN(realTimeSeconds) || double.IsInfinity(realTimeSeconds)) return 0.0;
            return AtAge(Math.Max(0.0, realTimeSeconds - start));
        }

        /// <summary>Holds the pulse at this age in seconds after the trip (negative or non-finite = none) whatever the clock does.</summary>
        public void SetPhase(double ageSeconds)
        {
            frozen = true;
            frozenAge = ageSeconds;
        }

        public void ClearPhase()
        {
            frozen = false;
            frozenAge = double.NaN;
        }

        private static double AtAge(double age)
        {
            if (double.IsNaN(age) || double.IsInfinity(age) || age < 0.0 || age >= DurationSeconds) return 0.0;
            double remaining = 1.0 - age / DurationSeconds;
            return Peak * remaining * remaining;
        }
    }
}
