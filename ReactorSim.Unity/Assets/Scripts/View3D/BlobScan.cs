// Pure pixel test behind the fixture-separation gate (control-room polish): how many distinct bright blobs a region holds. A blob is a 4-connected
// group of pixels whose luminance is at least a threshold; groups under a minimum area are ignored as speckle. Fixtures read as separate bright
// panels when each is its own blob with darker ceiling between them; a merged glow collapses them into one. Raw bytes, no engine types.
namespace ReactorSim.Instruments
{
public static class BlobScan
{
    /// <summary>Number of bright blobs of at least minArea pixels in the region. rgb is packed pixels, red first, stride 3 or 4, row 0 first. Bad input scores 0.</summary>
    public static int Count(byte[] rgb, int stride, int width, int height, int x0, int y0, int w, int h, double lumaThreshold, int minArea)
    {
        return Scan(rgb, stride, width, height, x0, y0, w, h, lumaThreshold, minArea, null, false);
    }

    /// <summary>Like Count, but a blob counts only when the centre of its bounding box lies inside one of the rectangles (x, y, w, h in the same pixel rows as the region). No rectangles counts zero.</summary>
    public static int CountInRects(byte[] rgb, int stride, int width, int height, int x0, int y0, int w, int h, double lumaThreshold, int minArea, int[][] rects)
    {
        if (rects == null || rects.Length == 0) return 0;
        return Scan(rgb, stride, width, height, x0, y0, w, h, lumaThreshold, minArea, rects, true);
    }

    private static int Scan(byte[] rgb, int stride, int width, int height, int x0, int y0, int w, int h, double lumaThreshold, int minArea, int[][] rects, bool filter)
    {
        if (rgb == null || stride < 3 || width <= 0 || height <= 0 || rgb.Length < (long)width * height * stride) return 0;
        int xa = x0 < 0 ? 0 : x0, ya = y0 < 0 ? 0 : y0, xb = x0 + w > width ? width : x0 + w, yb = y0 + h > height ? height : y0 + h;
        int rw = xb - xa, rh = yb - ya;
        if (rw <= 0 || rh <= 0) return 0;
        var bright = new bool[rw * rh];
        for (int y = 0; y < rh; y++)
            for (int x = 0; x < rw; x++)
            {
                int o = ((ya + y) * width + xa + x) * stride;
                bright[y * rw + x] = (0.2126 * rgb[o] + 0.7152 * rgb[o + 1] + 0.0722 * rgb[o + 2]) / 255.0 >= lumaThreshold;
            }
        var stack = new int[rw * rh];
        int blobs = 0;
        for (int start = 0; start < bright.Length; start++)
        {
            if (!bright[start]) continue;
            int sp = 0, area = 0;
            int minX = int.MaxValue, maxX = int.MinValue, minY = int.MaxValue, maxY = int.MinValue;
            stack[sp++] = start;
            bright[start] = false;
            while (sp > 0)
            {
                int p = stack[--sp];
                area++;
                int px = p % rw, py = p / rw;
                if (px < minX) minX = px;
                if (px > maxX) maxX = px;
                if (py < minY) minY = py;
                if (py > maxY) maxY = py;
                if (px > 0 && bright[p - 1]) { bright[p - 1] = false; stack[sp++] = p - 1; }
                if (px < rw - 1 && bright[p + 1]) { bright[p + 1] = false; stack[sp++] = p + 1; }
                if (py > 0 && bright[p - rw]) { bright[p - rw] = false; stack[sp++] = p - rw; }
                if (py < rh - 1 && bright[p + rw]) { bright[p + rw] = false; stack[sp++] = p + rw; }
            }
            if (area < minArea) continue;
            if (filter)
            {
                double cx = xa + (minX + maxX) / 2.0 + 0.5, cy = ya + (minY + maxY) / 2.0 + 0.5;
                if (!InAnyRect(rects, cx, cy)) continue;
            }
            blobs++;
        }
        return blobs;
    }

    private static bool InAnyRect(int[][] rects, double cx, double cy)
    {
        foreach (var r in rects)
            if (r != null && r.Length >= 4 && cx >= r[0] && cx < r[0] + r[2] && cy >= r[1] && cy < r[1] + r[3]) return true;
        return false;
    }

    /// <summary>Share of pixels in the region whose three channels are all at least channelMin; 0 for bad input.</summary>
    public static double NearWhiteShare(byte[] rgb, int stride, int width, int height, int x0, int y0, int w, int h, byte channelMin)
    {
        if (rgb == null || stride < 3 || width <= 0 || height <= 0 || rgb.Length < (long)width * height * stride) return 0.0;
        int xa = x0 < 0 ? 0 : x0, ya = y0 < 0 ? 0 : y0, xb = x0 + w > width ? width : x0 + w, yb = y0 + h > height ? height : y0 + h;
        if (xb <= xa || yb <= ya) return 0.0;
        int white = 0;
        for (int y = ya; y < yb; y++)
            for (int x = xa; x < xb; x++)
            {
                int o = (y * width + x) * stride;
                if (rgb[o] >= channelMin && rgb[o + 1] >= channelMin && rgb[o + 2] >= channelMin) white++;
            }
        return (double)white / ((xb - xa) * (yb - ya));
    }
}
}
