using ReactorSim.Instruments;
using Xunit;

namespace ReactorSim.Core.Tests
{
    public class BlobScanTests
    {
        private const int W = 200, H = 100;

        private static byte[] Frame(int[][] rects, byte bg = 40, byte fg = 230)
        {
            var px = new byte[W * H * 3];
            for (int i = 0; i < px.Length; i++) px[i] = bg;
            foreach (var r in rects)
                for (int y = r[1]; y < r[1] + r[3]; y++)
                    for (int x = r[0]; x < r[0] + r[2]; x++)
                    { int o = (y * W + x) * 3; px[o] = px[o + 1] = px[o + 2] = fg; }
            return px;
        }

        [Fact]
        public void TwoSeparatedPanels_AreTwoBlobs()
        {
            var px = Frame(new[] { new[] { 20, 10, 40, 15 }, new[] { 120, 12, 40, 15 } });
            Assert.Equal(2, BlobScan.Count(px, 3, W, H, 0, 0, W, 50, 0.6, 100));
        }

        [Fact]
        public void MergedGlow_IsOneBlob()
        {
            var px = Frame(new[] { new[] { 20, 10, 140, 15 } });
            Assert.Equal(1, BlobScan.Count(px, 3, W, H, 0, 0, W, 50, 0.6, 100));
        }

        [Fact]
        public void SpeckleUnderMinArea_IsIgnored_AndBadInputIsZero()
        {
            var px = Frame(new[] { new[] { 10, 10, 3, 3 } });
            Assert.Equal(0, BlobScan.Count(px, 3, W, H, 0, 0, W, H, 0.6, 100));
            Assert.Equal(0, BlobScan.Count(null, 3, W, H, 0, 0, W, H, 0.6, 1));
            Assert.Equal(0, BlobScan.Count(px, 3, W, H, 500, 500, 10, 10, 0.6, 1));
            Assert.Equal(0, BlobScan.Count(px, 2, W, H, 0, 0, W, H, 0.6, 1));
        }

        [Fact]
        public void NearWhiteShare_CountsOnlyAllChannelsHigh()
        {
            var px = Frame(new[] { new[] { 0, 0, 100, 50 } });
            Assert.Equal(0.25, BlobScan.NearWhiteShare(px, 3, W, H, 0, 0, W, H, 220), 6);
            Assert.Equal(1.0, BlobScan.NearWhiteShare(px, 3, W, H, 0, 0, 100, 50, 220), 6);
            Assert.Equal(0.0, BlobScan.NearWhiteShare(null, 3, W, H, 0, 0, W, H, 220));
        }
    }
}
