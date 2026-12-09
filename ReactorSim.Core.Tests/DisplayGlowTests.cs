using System;
using ReactorSim.View3D;
using Xunit;

namespace ReactorSim.Core.Tests
{
    public class DisplayGlowTests
    {
        private static readonly GlowClass[] All = (GlowClass[])Enum.GetValues(typeof(GlowClass));

        [Fact]
        public void PostTier_GainIsTheHdrTarget_AndLowTierIsExactlyOne()
        {
            foreach (var c in All)
            {
                Assert.Equal(DisplayGlow.Target(c), DisplayGlow.Gain(c, true));
                Assert.Equal(1.0, DisplayGlow.Gain(c, false));
            }
        }

        [Fact]
        public void Gains_AreFinitePositive_AndGlowingClassesBloomOnPostTiers()
        {
            foreach (var c in All)
            {
                foreach (bool post in new[] { true, false })
                {
                    double g = DisplayGlow.Gain(c, post);
                    Assert.False(double.IsNaN(g) || double.IsInfinity(g));
                    Assert.True(g > 0.0);
                }
            }
            foreach (var c in new[] { GlowClass.CrtText, GlowClass.LedRow, GlowClass.AnnunciatorTile, GlowClass.MonitorPowerLed, GlowClass.WindowStrip, GlowClass.DeskStrip })
                Assert.True(DisplayGlow.Gain(c, true) > 1.0, c + " must exceed the bloom threshold");
        }

        [Fact]
        public void KtdTargets_AreRecorded()
        {
            Assert.Equal(2.4, DisplayGlow.Target(GlowClass.CrtText));
            Assert.Equal(2.6, DisplayGlow.Target(GlowClass.LedRow));
            Assert.Equal(2.2, DisplayGlow.Target(GlowClass.AnnunciatorTile));
            Assert.Equal(1.5, DisplayGlow.Target(GlowClass.MonitorPowerLed));
            Assert.Equal(1.5, DisplayGlow.Target(GlowClass.WindowStrip));
            Assert.Equal(1.5, DisplayGlow.Target(GlowClass.DeskStrip));
        }

        [Fact]
        public void Strips_AreExactlyOneWithoutPost_AndBloomWithPost()
        {
            foreach (var c in new[] { GlowClass.WindowStrip, GlowClass.DeskStrip })
            {
                Assert.Equal(1.0, DisplayGlow.Gain(c, false));
                Assert.Equal(1.5, DisplayGlow.Gain(c, true));
            }
        }

        [Fact]
        public void NoPostStripColour_KeepsEveryLinearChannelAtMostOne()
        {
            var hues = new[] { RoomLighting.WindowStripColor, RoomLighting.DeskStripColor };
            var classes = new[] { GlowClass.WindowStrip, GlowClass.DeskStrip };
            for (int i = 0; i < hues.Length; i++)
            {
                double g = DisplayGlow.Gain(classes[i], false);
                Assert.True(hues[i].R * g <= 1.0 && hues[i].G * g <= 1.0 && hues[i].B * g <= 1.0, classes[i] + " clips without post");
            }
            Assert.True(RoomLighting.WindowStripColor.B > RoomLighting.WindowStripColor.R);
            Assert.True(RoomLighting.DeskStripColor.R > RoomLighting.DeskStripColor.B);
        }

        [Fact]
        public void UnknownClass_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => DisplayGlow.Target((GlowClass)99));
        }
    }
}
