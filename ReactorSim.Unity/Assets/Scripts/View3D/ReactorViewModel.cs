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

        /// <summary>Core halo brightness (additive colour scale) at zero power: a faint cold trace.</summary>
        public const double HaloFloor = 0.05;
        /// <summary>Extra core halo brightness from zero to rated power.</summary>
        public const double HaloSpan = 0.60;
        /// <summary>Extra core halo brightness at full flash intensity.</summary>
        public const double HaloFlashGain = 0.80;
        /// <summary>Opacity of the dark cold-shutdown shade in front of the core at zero power; it lifts as the core lights up.</summary>
        public const double ShadeMax = 0.50;

        /// <summary>Additive core halo scale: HaloFloor at zero, negative or non-finite power, rising with GlowMapping.Level, plus the flash (clamped to 0..1).</summary>
        public static double HaloIntensity(double power, double flash)
        {
            double level = SafeLevel(power);
            return HaloFloor + HaloSpan * level + HaloFlashGain * Clamp01(flash);
        }

        /// <summary>Alpha of the shutdown shade: ShadeMax at zero or non-finite power, falling to 0 at rated power, and cleared by the flash.</summary>
        public static double ShadeAlpha(double power, double flash)
        {
            double level = SafeLevel(power);
            return ShadeMax * (1.0 - level) * (1.0 - Clamp01(flash));
        }

        /// <summary>Coolant flow streams: particles per second, per stream, at full primary flow.</summary>
        public const double FlowMaxRate = 14.0;
        /// <summary>Coolant flow streams: particle speed (metres per second) at full primary flow.</summary>
        public const double FlowMaxSpeed = 1.5;

        /// <summary>Flow stream emission rate for a primary flow fraction (1 = full): 0 at zero, negative or non-finite flow, linear, capped at full flow.</summary>
        public static double FlowRate(double flowFrac) { return FlowMaxRate * FlowFraction(flowFrac); }

        /// <summary>Flow stream particle speed for a primary flow fraction (1 = full): 0 at zero, negative or non-finite flow, linear, capped at full flow.</summary>
        public static double FlowSpeed(double flowFrac) { return FlowMaxSpeed * FlowFraction(flowFrac); }

        /// <summary>
        /// Factor applied to the velocity of particles already in flight when stream speed changes: 0 means clear them (new speed is zero,
        /// negative or non-finite), 1 means leave them (no flow before, or no change), otherwise newSpeed / oldSpeed.
        /// </summary>
        public static double FlowVelocityScale(double oldSpeed, double newSpeed)
        {
            if (double.IsNaN(newSpeed) || double.IsInfinity(newSpeed) || newSpeed <= 0.0) return 0.0;
            if (double.IsNaN(oldSpeed) || double.IsInfinity(oldSpeed) || oldSpeed <= 0.0) return 1.0;
            return newSpeed / oldSpeed;
        }

        private static double FlowFraction(double v)
        {
            return double.IsNaN(v) || double.IsInfinity(v) ? 0.0 : Clamp01(v);
        }

        /// <summary>Flash intensity clamped to 0..1; NaN and either infinity read as no flash (0).</summary>
        public static double SanitizeFlash(double flash)
        {
            return double.IsNaN(flash) || double.IsInfinity(flash) ? 0.0 : Clamp01(flash);
        }

        /// <summary>GlowMapping.Level of the power; 0 for non-finite power.</summary>
        public static double SafeLevel(double power)
        {
            return double.IsNaN(power) || double.IsInfinity(power) ? 0.0 : GlowMapping.Level(power);
        }

        private static double Clamp01(double v)
        {
            if (double.IsNaN(v) || v <= 0.0) return 0.0;
            return v >= 1.0 ? 1.0 : v;
        }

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

        /// <summary>Sets the remembered scram state without starting a pulse, so an already-scrammed state seen for the first time does not flash.</summary>
        public void Prime(bool scrammed)
        {
            wasScrammed = scrammed;
            start = double.NaN;
        }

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
