using ReactorSim.View3D;
using Xunit;

namespace ReactorSim.Core.Tests
{
    public class LedSourceTests
    {
        [Fact]
        public void NoSnapshot_EveryLinkRowIsDark_WhateverThePanelAlarmState()
        {
            foreach (bool alarm in new[] { true, false })
                foreach (bool amber in new[] { true, false })
                    Assert.False(LedSource.LinkRowLit(false, alarm, amber));
        }

        [Fact]
        public void SnapshotWithNoAlarmingLamp_GreenIsLit_AmberIsDark()
        {
            Assert.True(LedSource.LinkRowLit(true, false, false));
            Assert.False(LedSource.LinkRowLit(true, false, true));
        }

        [Fact]
        public void SnapshotWithAnAlarmingLamp_GreenIsDark_AmberIsLit()
        {
            Assert.False(LedSource.LinkRowLit(true, true, false));
            Assert.True(LedSource.LinkRowLit(true, true, true));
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
