using System;
using Xunit;
using ReactorSim.Instruments;

namespace ReactorSim.Core.Tests
{
    // Pure plant-state glow model for the reactor view (view-legibility plan U3, KTD3 and KTD4).
    public class ReactorViewModelTests
    {
        [Fact]
        public void WaterGlowIsTheFloorAtZeroPower()
        {
            Assert.Equal(ReactorViewModel.WaterGlowFloor, ReactorViewModel.WaterGlowMultiplier(0.0), 12);
            Assert.Equal(ReactorViewModel.WaterGlowFloor, ReactorViewModel.WaterGlowMultiplier(-0.5), 12);
        }

        [Fact]
        public void WaterGlowRisesMonotonicallyAndCapsAtFullPower()
        {
            double previous = ReactorViewModel.WaterGlowMultiplier(0.0);
            for (int i = 1; i <= 100; i++)
            {
                double now = ReactorViewModel.WaterGlowMultiplier(i / 100.0);
                Assert.True(now >= previous, "glow must not fall as power rises");
                previous = now;
            }
            Assert.Equal(ReactorViewModel.WaterGlowMax, ReactorViewModel.WaterGlowMultiplier(1.0), 12);
            Assert.Equal(ReactorViewModel.WaterGlowMax, ReactorViewModel.WaterGlowMultiplier(5.0), 12);
            Assert.True(ReactorViewModel.WaterGlowMultiplier(0.5) > ReactorViewModel.WaterGlowFloor + 0.5, "half power reads clearly brighter");
            Assert.True(ReactorViewModel.WaterGlowMultiplier(0.5) < ReactorViewModel.WaterGlowMax);
        }

        [Fact]
        public void NonFinitePowerGivesTheFloor()
        {
            Assert.Equal(ReactorViewModel.WaterGlowFloor, ReactorViewModel.WaterGlowMultiplier(double.NaN), 12);
            Assert.Equal(ReactorViewModel.WaterGlowFloor, ReactorViewModel.WaterGlowMultiplier(double.PositiveInfinity), 12);
            Assert.Equal(ReactorViewModel.WaterGlowFloor, ReactorViewModel.WaterGlowMultiplier(double.NegativeInfinity), 12);
        }

        [Fact]
        public void HaloRisesWithPowerAndFlashAndIsTheFloorWhenInvalid()
        {
            Assert.Equal(ReactorViewModel.HaloFloor, ReactorViewModel.HaloIntensity(0.0, 0.0), 12);
            Assert.Equal(ReactorViewModel.HaloFloor, ReactorViewModel.HaloIntensity(double.NaN, double.NaN), 12);
            Assert.Equal(ReactorViewModel.HaloFloor, ReactorViewModel.HaloIntensity(double.PositiveInfinity, -3.0), 12);
            double previous = ReactorViewModel.HaloIntensity(0.0, 0.0);
            for (int i = 1; i <= 100; i++)
            {
                double now = ReactorViewModel.HaloIntensity(i / 100.0, 0.0);
                Assert.True(now >= previous);
                previous = now;
            }
            Assert.Equal(ReactorViewModel.HaloFloor + ReactorViewModel.HaloSpan, ReactorViewModel.HaloIntensity(9.0, 0.0), 12);
            Assert.True(ReactorViewModel.HaloIntensity(0.5, 0.0) > 3.0 * ReactorViewModel.HaloFloor, "half power reads clearly lit");
            Assert.True(ReactorViewModel.HaloIntensity(0.05, 0.77) > ReactorViewModel.HaloIntensity(0.5, 0.0), "the SCRAM flash outshines half power");
            Assert.Equal(ReactorViewModel.HaloIntensity(0.3, 1.0), ReactorViewModel.HaloIntensity(0.3, 7.0), 12);
        }

        [Fact]
        public void ShadeIsDarkAtShutdownAndClearsWithPowerAndFlash()
        {
            Assert.Equal(ReactorViewModel.ShadeMax, ReactorViewModel.ShadeAlpha(0.0, 0.0), 12);
            Assert.Equal(ReactorViewModel.ShadeMax, ReactorViewModel.ShadeAlpha(double.NaN, 0.0), 12);
            Assert.Equal(0.0, ReactorViewModel.ShadeAlpha(1.0, 0.0), 12);
            Assert.Equal(0.0, ReactorViewModel.ShadeAlpha(0.0, 1.0), 12);
            Assert.True(ReactorViewModel.ShadeAlpha(0.5, 0.0) < 0.5 * ReactorViewModel.ShadeMax, "half power is mostly clear");
            Assert.True(ReactorViewModel.ShadeAlpha(0.0, 0.77) < 0.25 * ReactorViewModel.ShadeMax, "the flash lifts the shade");
        }

        [Fact]
        public void FlashIsZeroUntilAScram()
        {
            var flash = new ScramFlash();
            flash.Update(false, 10.0);
            Assert.Equal(0.0, flash.Intensity(10.0), 12);
        }

        [Fact]
        public void FlashPeaksAtOnceOnTheRisingEdgeAndDecaysToZero()
        {
            var flash = new ScramFlash();
            flash.Update(false, 10.0);
            flash.Update(true, 11.0);
            Assert.Equal(ScramFlash.Peak, flash.Intensity(11.0), 12);
            double previous = flash.Intensity(11.0);
            for (double t = 11.1; t < 11.0 + ScramFlash.DurationSeconds; t += 0.1)
            {
                double now = flash.Intensity(t);
                Assert.True(now <= previous && now >= 0.0);
                previous = now;
            }
            Assert.Equal(0.0, flash.Intensity(11.0 + ScramFlash.DurationSeconds), 12);
            Assert.Equal(0.0, flash.Intensity(60.0), 12);
            Assert.True(ScramFlash.DurationSeconds <= 3.0 && ScramFlash.DurationSeconds >= 1.0);
        }

        [Fact]
        public void FlashDoesNotRetriggerWhileScrammedAndRearmsWhenCleared()
        {
            var flash = new ScramFlash();
            flash.Update(true, 5.0);
            flash.Update(true, 20.0);
            Assert.Equal(0.0, flash.Intensity(20.0), 12);
            flash.Update(false, 21.0);
            flash.Update(true, 30.0);
            Assert.Equal(ScramFlash.Peak, flash.Intensity(30.0), 12);
        }

        [Fact]
        public void FlashFollowsRealTimeNotTheNumberOfUpdates()
        {
            var a = new ScramFlash();
            var b = new ScramFlash();
            a.Update(true, 0.0);
            b.Update(true, 0.0);
            for (int i = 1; i <= 20; i++) a.Update(true, i * 0.05);
            Assert.Equal(b.Intensity(1.0), a.Intensity(1.0), 12);
        }

        [Fact]
        public void FlashIgnoresNonFiniteTime()
        {
            var flash = new ScramFlash();
            flash.Update(true, 1.0);
            Assert.Equal(0.0, flash.Intensity(double.NaN), 12);
            Assert.Equal(0.0, flash.Intensity(double.PositiveInfinity), 12);
        }

        [Fact]
        public void PrimedScrammedStateDoesNotPulse()
        {
            var flash = new ScramFlash();
            flash.Prime(true);
            flash.Update(true, 10.0);
            Assert.Equal(0.0, flash.Intensity(10.0), 12);
            flash.Update(false, 11.0);
            flash.Update(true, 12.0);
            Assert.Equal(ScramFlash.Peak, flash.Intensity(12.0), 12);
        }

        [Fact]
        public void PrimedRunningStatePulsesOnTheNextScram()
        {
            var flash = new ScramFlash();
            flash.Prime(false);
            flash.Update(true, 10.0);
            Assert.Equal(ScramFlash.Peak, flash.Intensity(10.0), 12);
        }

        [Fact]
        public void PrimeDoesNotClearAFrozenPhase()
        {
            var flash = new ScramFlash();
            flash.SetPhase(0.3);
            double held = flash.Intensity(0.0);
            flash.Prime(true);
            Assert.Equal(held, flash.Intensity(50.0), 12);
        }

        [Fact]
        public void FrozenPhaseHoldsTheFlashForRenders()
        {
            var flash = new ScramFlash();
            flash.SetPhase(0.3);
            double held = flash.Intensity(0.0);
            Assert.True(held > 0.5 && held < ScramFlash.Peak);
            Assert.Equal(held, flash.Intensity(999.0), 12);
            flash.Update(false, 5.0);
            Assert.Equal(held, flash.Intensity(6.0), 12);
            flash.SetPhase(-1.0);
            Assert.Equal(0.0, flash.Intensity(0.0), 12);
            flash.ClearPhase();
            flash.Update(true, 7.0);
            Assert.Equal(ScramFlash.Peak, flash.Intensity(7.0), 12);
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(-0.5)]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity)]
        public void FlowIsZeroForNoNegativeOrNonFiniteFlow(double flow)
        {
            Assert.Equal(0.0, ReactorViewModel.FlowRate(flow), 12);
            Assert.Equal(0.0, ReactorViewModel.FlowSpeed(flow), 12);
        }

        [Fact]
        public void FlowRisesWithFlowAndCapsAtFullFlow()
        {
            Assert.True(ReactorViewModel.FlowRate(0.25) > 0.0);
            Assert.True(ReactorViewModel.FlowRate(0.5) > ReactorViewModel.FlowRate(0.25));
            Assert.True(ReactorViewModel.FlowSpeed(0.5) > ReactorViewModel.FlowSpeed(0.25));
            Assert.Equal(ReactorViewModel.FlowMaxRate, ReactorViewModel.FlowRate(1.0), 12);
            Assert.Equal(ReactorViewModel.FlowMaxSpeed, ReactorViewModel.FlowSpeed(1.0), 12);
            Assert.Equal(ReactorViewModel.FlowMaxRate, ReactorViewModel.FlowRate(3.0), 12);
            Assert.Equal(ReactorViewModel.FlowMaxSpeed, ReactorViewModel.FlowSpeed(3.0), 12);
        }

        [Theory]
        [InlineData(1.5, 0.0)]
        [InlineData(0.3, -1.0)]
        [InlineData(1.5, double.NaN)]
        public void FlowVelocityScaleClearsWhenNewSpeedIsNotPositive(double oldSpeed, double newSpeed)
        {
            Assert.Equal(0.0, ReactorViewModel.FlowVelocityScale(oldSpeed, newSpeed), 12);
        }

        [Fact]
        public void FlowVelocityScaleIsTheSpeedRatioForLiveParticles()
        {
            Assert.Equal(0.5, ReactorViewModel.FlowVelocityScale(1.5, 0.75), 12);
            Assert.Equal(2.0, ReactorViewModel.FlowVelocityScale(0.75, 1.5), 12);
            Assert.Equal(1.0, ReactorViewModel.FlowVelocityScale(1.5, 1.5), 12);
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(-1.0)]
        [InlineData(double.NaN)]
        public void FlowVelocityScaleLeavesParticlesAloneWhenThereWasNoFlowBefore(double oldSpeed)
        {
            Assert.Equal(1.0, ReactorViewModel.FlowVelocityScale(oldSpeed, 1.5), 12);
        }
    }
}
