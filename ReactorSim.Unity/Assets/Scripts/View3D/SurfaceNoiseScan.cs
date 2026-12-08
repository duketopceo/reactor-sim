// Pure pixel test behind the render smear scan (control-room polish U1): how blotchy a region of a frame is. Blotches (the relief maps
// stretched over a big surface) are luminance changes at a scale of a few blocks; fine grain averages out inside a block, and a smooth
// lighting gradient has no curvature. So the score is the mean absolute discrete Laplacian of the block-mean luminance (0..1 luma):
// 0 for a flat or linearly graded region, small for fine grain, large for cloud-like smears. Works on raw bytes, no engine types.
namespace ReactorSim.Instruments
{
public static class SurfaceNoiseScan
{
    public const int DefaultBlock = 16;

    /// <summary>Smear limit on the block-Laplacian score (0..1 luma) for the upper back wall. Set from the measured before/after renders (U1): the smeared wall scored about twice this, the fixed one about half.</summary>
    public const double SmearLimit = 0.010;

    /// <summary>Tighter limit for clear ceiling regions, which carry no legitimate detail: the smeared ceiling scored above it, the fixed one well below.</summary>
    public const double CeilingSmearLimit = 0.004;

    /// <summary>True when the region, clamped to the image, holds at least 3 by 3 blocks, so Score measures something instead of returning 0 by default.</summary>
    public static bool IsMeasurable(int width, int height, int x0, int y0, int w, int h, int block = DefaultBlock)
    {
        if (width <= 0 || height <= 0 || block < 1) return false;
        int xa = x0 < 0 ? 0 : x0, ya = y0 < 0 ? 0 : y0;
        int xb = x0 + w > width ? width : x0 + w, yb = y0 + h > height ? height : y0 + h;
        return (xb - xa) / block >= 3 && (yb - ya) / block >= 3;
    }

    /// <summary>
    /// Smear score of a pixel region. rgb is packed pixels, red first, stride bytes per pixel (3 or 4), row 0 first. The region is clamped to the
    /// image; a region with fewer than 3 by 3 blocks, a null buffer or a bad stride scores 0 (never throws).
    /// </summary>
    public static double Score(byte[] rgb, int stride, int width, int height, int x0, int y0, int w, int h, int block = DefaultBlock)
    {
        if (rgb == null || stride < 3 || width <= 0 || height <= 0 || block < 1) return 0.0;
        if (rgb.Length < (long)width * height * stride) return 0.0;
        int xa = x0 < 0 ? 0 : x0, ya = y0 < 0 ? 0 : y0;
        int xb = x0 + w > width ? width : x0 + w, yb = y0 + h > height ? height : y0 + h;
        int bw = (xb - xa) / block, bh = (yb - ya) / block;
        if (bw < 3 || bh < 3) return 0.0;

        var mean = new double[bw * bh];
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                double sum = 0;
                for (int y = 0; y < block; y++)
                {
                    int row = ((ya + by * block + y) * width + xa + bx * block) * stride;
                    for (int x = 0; x < block; x++)
                    {
                        int o = row + x * stride;
                        sum += (0.2126 * rgb[o] + 0.7152 * rgb[o + 1] + 0.0722 * rgb[o + 2]) / 255.0;
                    }
                }
                mean[by * bw + bx] = sum / (block * block);
            }

        double total = 0;
        int n = 0;
        for (int by = 1; by < bh - 1; by++)
            for (int bx = 1; bx < bw - 1; bx++)
            {
                double c = mean[by * bw + bx];
                double lap = mean[by * bw + bx - 1] + mean[by * bw + bx + 1] + mean[(by - 1) * bw + bx] + mean[(by + 1) * bw + bx] - 4.0 * c;
                total += lap < 0 ? -lap : lap;
                n++;
            }
        return n > 0 ? total / n : 0.0;
    }
}
}
