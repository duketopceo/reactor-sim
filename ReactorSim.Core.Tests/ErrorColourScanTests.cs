using ReactorSim.Instruments;
using Xunit;

namespace ReactorSim.Core.Tests
{
    public class ErrorColourScanTests
    {
        private const double Limit = 0.001;

        [Fact]
        public void MagentaFrame_ExceedsTheLimit()
        {
            var px = new byte[64 * 64 * 3];
            for (int i = 0; i < px.Length; i += 3) { px[i] = 255; px[i + 1] = 0; px[i + 2] = 255; }
            Assert.True(ErrorColourScan.Fraction(px, 3) > Limit);
            Assert.Equal(1.0, ErrorColourScan.Fraction(px, 3));
        }

        [Fact]
        public void NormalFrame_StaysUnderTheLimit()
        {
            var px = new byte[64 * 64 * 4];
            for (int i = 0; i < px.Length; i += 4) { px[i] = 200; px[i + 1] = 120; px[i + 2] = 60; px[i + 3] = 255; }
            Assert.True(ErrorColourScan.Fraction(px, 4) <= Limit);
        }

        [Fact]
        public void BrightWhiteAndBlue_AreNotError()
        {
            Assert.False(ErrorColourScan.IsErrorMagenta(255, 255, 255));
            Assert.False(ErrorColourScan.IsErrorMagenta(0, 0, 255));
            Assert.True(ErrorColourScan.IsErrorMagenta(255, 0, 255));
        }

        [Fact]
        public void FractionCountsOnlyTheMagentaShare()
        {
            var px = new byte[10 * 3];
            px[0] = 255; px[2] = 255;
            Assert.Equal(0.1, ErrorColourScan.Fraction(px, 3), 6);
        }

        [Fact]
        public void EmptyOrBadInput_IsZero()
        {
            Assert.Equal(0.0, ErrorColourScan.Fraction(null, 3));
            Assert.Equal(0.0, ErrorColourScan.Fraction(new byte[0], 3));
            Assert.Equal(0.0, ErrorColourScan.Fraction(new byte[9], 2));
        }
    }
}
