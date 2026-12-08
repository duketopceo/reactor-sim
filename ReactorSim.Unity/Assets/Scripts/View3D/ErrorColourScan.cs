// Pure pixel test behind the render pink scan: the share of pixels near the pipeline's error magenta (255,0,255), meaning red
// and blue high and green low. Lit scene colours never reach that combination. Works on raw bytes so it needs no engine types.
namespace ReactorSim.Instruments
{
public static class ErrorColourScan
{
    /// <summary>True when the colour is close enough to error magenta to count as an unsupported-shader pixel.</summary>
    public static bool IsErrorMagenta(byte r, byte g, byte b)
    {
        return r >= 200 && b >= 200 && g <= 60;
    }

    /// <summary>Share of error-magenta pixels in a packed pixel buffer; stride is bytes per pixel (3 for RGB, 4 for RGBA), red first.</summary>
    public static double Fraction(byte[] rgb, int stride)
    {
        if (rgb == null || stride < 3 || rgb.Length < stride) return 0.0;
        int count = rgb.Length / stride;
        int bad = 0;
        for (int i = 0; i < count; i++)
        {
            int o = i * stride;
            if (IsErrorMagenta(rgb[o], rgb[o + 1], rgb[o + 2])) bad++;
        }
        return (double)bad / count;
    }
}
}
