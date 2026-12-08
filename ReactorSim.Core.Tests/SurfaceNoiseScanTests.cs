using System;
using ReactorSim.Instruments;
using Xunit;

namespace ReactorSim.Core.Tests
{
    public class SurfaceNoiseScanTests
    {
        private const int W = 256, H = 128;

        private static byte[] Image(Func<int, int, double> luma)
        {
            var px = new byte[W * H * 3];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    double v = Math.Min(1.0, Math.Max(0.0, luma(x, y)));
                    byte b = (byte)Math.Round(v * 255.0);
                    int o = (y * W + x) * 3;
                    px[o] = px[o + 1] = px[o + 2] = b;
                }
            return px;
        }

        private static double Scan(byte[] px) { return SurfaceNoiseScan.Score(px, 3, W, H, 0, 0, W, H); }

        [Fact]
        public void IsMeasurable_RejectsRegionsUnderThreeBlocks()
        {
            Assert.True(SurfaceNoiseScan.IsMeasurable(W, H, 0, 0, 48, 48));
            Assert.False(SurfaceNoiseScan.IsMeasurable(W, H, 0, 0, 48, 43));
            Assert.False(SurfaceNoiseScan.IsMeasurable(W, H, 0, 0, 47, 48));
            Assert.False(SurfaceNoiseScan.IsMeasurable(W, H, W - 16, 0, 48, 48));
            Assert.False(SurfaceNoiseScan.IsMeasurable(0, H, 0, 0, 48, 48));
        }

        [Fact]
        public void SmearedFixture_ExceedsTheLimit()
        {
            // cloud-like blotches: low-frequency luminance swings of a few blocks
            var px = Image((x, y) => 0.55 + 0.18 * Math.Sin(x / 11.0) * Math.Cos(y / 9.0));
            Assert.True(Scan(px) > SurfaceNoiseScan.SmearLimit, "smear score " + Scan(px));
        }

        [Fact]
        public void FineGrainFixture_StaysUnderTheLimit()
        {
            var rng = new Random(7);
            var px = Image((x, y) => 0.55 + (rng.NextDouble() - 0.5) * 0.12);
            Assert.True(Scan(px) < SurfaceNoiseScan.SmearLimit, "grain score " + Scan(px));
        }

        [Fact]
        public void SmoothLightingGradient_IsNotASmear()
        {
            var px = Image((x, y) => 0.3 + 0.4 * x / W + 0.1 * y / H);
            Assert.True(Scan(px) < SurfaceNoiseScan.SmearLimit);
        }

        [Fact]
        public void FlatImage_ScoresZero()
        {
            Assert.Equal(0.0, Scan(Image((x, y) => 0.5)), 9);
        }

        [Fact]
        public void EmptyOrTinyRegion_DoesNotThrowAndScoresZero()
        {
            var px = Image((x, y) => x % 2 == 0 ? 0.0 : 1.0);
            Assert.Equal(0.0, SurfaceNoiseScan.Score(px, 3, W, H, 10, 10, 0, 0));
            Assert.Equal(0.0, SurfaceNoiseScan.Score(px, 3, W, H, 10, 10, 20, 20));
            Assert.Equal(0.0, SurfaceNoiseScan.Score(px, 3, W, H, 1000, 1000, 50, 50));
            Assert.Equal(0.0, SurfaceNoiseScan.Score(null, 3, W, H, 0, 0, W, H));
            Assert.Equal(0.0, SurfaceNoiseScan.Score(new byte[10], 3, W, H, 0, 0, W, H));
            Assert.Equal(0.0, SurfaceNoiseScan.Score(px, 2, W, H, 0, 0, W, H));
        }

        [Fact]
        public void RegionIsClampedToTheImage()
        {
            var px = Image((x, y) => 0.55 + 0.18 * Math.Sin(x / 11.0) * Math.Cos(y / 9.0));
            double inside = SurfaceNoiseScan.Score(px, 3, W, H, 0, 0, W, H);
            double over = SurfaceNoiseScan.Score(px, 3, W, H, -50, -50, W + 100, H + 100);
            Assert.Equal(inside, over, 9);
        }
    }
}
