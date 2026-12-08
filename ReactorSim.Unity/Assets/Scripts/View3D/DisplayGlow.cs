using System;

// Pure (no UnityEngine): HDR gains for self-lit displays and the tier rule (control-room polish KTD4, KTD5). A display element glows by
// carrying emission above 1, which only blooms on tiers that run post-processing; on the other tiers the gain is exactly 1 so colours stay
// themselves (an HDR value on a low-dynamic-range target clips toward white and shifts hue). CameraSetup.SupportsPost is the tier signal.
namespace ReactorSim.View3D
{
    public enum GlowClass { CrtText, CrtFace, LedRow, AnnunciatorTile, MonitorPowerLed, WindowStrip, DeskStrip }

    public static class DisplayGlow
    {
        /// <summary>HDR peak per class with post-processing on (bloom threshold is 1.0): CRT text 2.4, tiles 2.2, LED rows 2.6, power LED 1.5, window strip 1.5, desk strip 1.5.</summary>
        public static double Target(GlowClass c)
        {
            switch (c)
            {
                case GlowClass.CrtText: return 2.4;
                case GlowClass.CrtFace: return 1.0;
                case GlowClass.LedRow: return 2.6;
                case GlowClass.AnnunciatorTile: return 2.2;
                case GlowClass.MonitorPowerLed: return 1.5;
                case GlowClass.WindowStrip: return 1.5;
                case GlowClass.DeskStrip: return 1.5;
                default: throw new ArgumentOutOfRangeException("c");
            }
        }

        /// <summary>Multiplier on a display's base colour: the HDR target on a post tier, exactly 1 otherwise. Always finite and positive.</summary>
        public static double Gain(GlowClass c, bool postProcessing)
        {
            return postProcessing ? Target(c) : 1.0;
        }

        /// <summary>Float form for material colours.</summary>
        public static float GainF(GlowClass c, bool postProcessing)
        {
            return (float)Gain(c, postProcessing);
        }
    }
}
