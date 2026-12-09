using ReactorSim.View3D;
using Xunit;

namespace ReactorSim.Core.Tests
{
    public class LedSourceTests
    {
        [Fact]
        public void OutOfService_AndStandby_AreUnavailable_WhateverElse()
        {
            foreach (bool src in new[] { true, false })
                foreach (bool power in new[] { true, false })
                {
                    Assert.Equal(LedKind.Unavailable, LedSource.Classify(true, false, src, power));
                    Assert.Equal(LedKind.Unavailable, LedSource.Classify(false, true, src, power));
                    Assert.Equal(LedKind.Unavailable, LedSource.Classify(true, true, src, power));
                }
        }

        [Fact]
        public void PredicateRows_AreBound_PowerClassIsConstant_NoSourceIsUnavailable()
        {
            Assert.Equal(LedKind.Bound, LedSource.Classify(false, false, true, false));
            Assert.Equal(LedKind.Bound, LedSource.Classify(false, false, true, true));
            Assert.Equal(LedKind.Constant, LedSource.Classify(false, false, false, true));
            Assert.Equal(LedKind.Unavailable, LedSource.Classify(false, false, false, false));
        }

        [Fact]
        public void Lit_IsADeterministicFunctionOfItsInputs_NoFlickerClass()
        {
            Assert.True(LedSource.Lit(LedKind.Bound, true));
            Assert.False(LedSource.Lit(LedKind.Bound, false));
            Assert.True(LedSource.Lit(LedKind.Constant, false));
            Assert.True(LedSource.Lit(LedKind.Constant, true));
            Assert.False(LedSource.Lit(LedKind.Unavailable, true));
            Assert.Equal(3, System.Enum.GetValues(typeof(LedKind)).Length);   // bound, constant, unavailable: nothing else exists
        }

        [Fact]
        public void PanelLinkRows_FollowSnapshotPresenceOnly()
        {
            Assert.True(LedSource.LinkRowLit(true, false));
            Assert.False(LedSource.LinkRowLit(false, false));
            Assert.False(LedSource.LinkRowLit(true, true));
            Assert.True(LedSource.LinkRowLit(false, true));
        }

        [Fact]
        public void MonitorPowerLed_IsLitOnlyForALivePage()
        {
            Assert.True(LedSource.MonitorPowerLit(true, true, false, false));
            Assert.False(LedSource.MonitorPowerLit(true, false, false, false));   // bridge snapshot absent
            Assert.False(LedSource.MonitorPowerLit(false, true, false, false));   // page not live
            Assert.False(LedSource.MonitorPowerLit(true, true, false, true));     // standby face
            Assert.False(LedSource.MonitorPowerLit(true, true, true, false));     // out-of-service tag
        }
    }
}
