using System;
using System.Collections.Generic;

// Pure lighting maths (no UnityEngine) for the reactor hall, so "no blown highlights, no black walls, surfaces tell apart" is a
// number checked on any box. It estimates the display value (0..1, before tone mapping) of a diffuse surface lit by one point light
// the way Unity's built-in forward renderer does to first order: albedo (linear) x light intensity x distance falloff, plus emission.
// It is an estimate for choosing colours and intensities; the render is the final judge.
namespace ReactorSim
{
    public static class HallExposure
    {
        /// <summary>Highest estimated display value allowed for a lit surface (above this it reads as a blown highlight).</summary>
        public const double BlownCeiling = 0.92;
        /// <summary>Lowest estimated display value allowed for a hall surface that should still read (above a black wall).</summary>
        public const double BlackFloor = 0.05;
        /// <summary>Smallest ratio between the display values of two surfaces that must tell apart (for example water against steel).</summary>
        public const double MinContrast = 1.5;

        /// <summary>sRGB channel (0..1) to linear.</summary>
        public static double ToLinear(double c)
        {
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        /// <summary>Linear 0..1 to sRGB.</summary>
        public static double ToSrgb(double c)
        {
            c = Math.Max(0.0, c);
            return c <= 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1.0 / 2.4) - 0.055;
        }

        /// <summary>Relative luminance (Rec. 709 weights) of an sRGB colour, linear 0..1.</summary>
        public static double Luminance(double r, double g, double b)
        {
            return 0.2126 * ToLinear(r) + 0.7152 * ToLinear(g) + 0.0722 * ToLinear(b);
        }

        /// <summary>Point-light falloff: close to 1/(1+25x^2) for x = distance / range, faded to zero at the range.</summary>
        public static double PointFalloff(double distance, double range)
        {
            if (range <= 0.0) return 0.0;
            double x = distance / range;
            if (x >= 1.0) return 0.0;
            return (1.0 / (1.0 + 25.0 * x * x)) * (1.0 - x * x);
        }

        /// <summary>Display value (sRGB, 0..1) of a linear total, clamped the way an 8-bit target without tone mapping clamps it.</summary>
        public static double Display(double linearTotal)
        {
            return Math.Min(1.0, ToSrgb(Math.Min(1.0, linearTotal)));
        }

        /// <summary>Ratio of the lighter to the darker of two display values (at least 1).</summary>
        public static double Contrast(double a, double b)
        {
            double hi = Math.Max(a, b), lo = Math.Max(1e-4, Math.Min(a, b));
            return hi / lo;
        }
    }

    /// <summary>
    /// The hall's colours and light settings (sRGB 0..1 triples, metres), shared by HallBuilder and the tests. Dim, cool blue-teal high-bay lamps over
    /// cool water and rack glow; concrete and deck in cool blue-greys (the lit control room is the warm space), stainless and painted steel separated in value and hue.
    /// </summary>
    public static class HallPalette
    {
        public static readonly float[] Concrete = { 0.40f, 0.43f, 0.47f };
        public static readonly float[] Deck = { 0.27f, 0.29f, 0.32f };
        public static readonly float[] PoolTile = { 0.16f, 0.36f, 0.42f };
        public static readonly float[] Stainless = { 0.80f, 0.82f, 0.84f };
        public static readonly float[] ContainmentPaint = { 0.66f, 0.64f, 0.58f };
        public static readonly float[] CranePaint = { 0.86f, 0.62f, 0.10f };
        public static readonly float[] DarkSteel = { 0.26f, 0.28f, 0.31f };
        public static readonly float[] HighBayColour = { 0.62f, 0.80f, 1.00f };
        public const float HighBayIntensity = 0.8f;
        public const float HighBayRange = 34f;
        public const float HighBayHeightAboveDeck = 6.0f;
        /// <summary>Linear emission added to concrete so a far wall never goes black under a falling-off light.</summary>
        public const float ConcreteEmission = 0.025f;
        public const float HighBayLampX = 4.5f;               // the two lamps sit at +-this x, in hall space (pool axis at the origin)
        public const float HighBayLampZ = 2.0f;
        /// <summary>Hall-space {x, y, z} of both high-bay lamps; HallBuilder places the real lights here and the exposure tests measure from here.</summary>
        public static double[][] HighBayPositions()
        {
            double y = HallDimensions.WaterDepth + HallDimensions.DeckAboveWater + HighBayHeightAboveDeck;
            return new[] { new[] { (double)-HighBayLampX, y, HighBayLampZ }, new[] { (double)HighBayLampX, y, HighBayLampZ } };
        }
        /// <summary>Distance from a hall-space point to a lamp.</summary>
        public static double DistanceToLamp(int lamp, double x, double y, double z)
        {
            double[] l = HighBayPositions()[lamp];
            return Math.Sqrt((l[0] - x) * (l[0] - x) + (l[1] - y) * (l[1] - y) + (l[2] - z) * (l[2] - z));
        }
        public const int HighBayCount = 2;                    // the two lamps above
        public const int CoreLights = 1;                      // the cool light over the reactor core (HallAssetPlacer); the rack light is HallDimensions.RackLights
        /// <summary>Largest allowed ratio of the hall's mean surface brightness to the lit control room's wall brightness (ambient included): the window must read as a darker space.</summary>
        public const double MaxHallToRoomBrightness = 0.45;
        /// <summary>Mean albedo of the baked hall concrete map (T_HallConcrete_BaseColor); the material tint is the palette colour divided by this.</summary>
        public const float ConcreteTextureMean = 0.80f;
        /// <summary>Material tint (per channel) that puts a palette albedo on the concrete map.</summary>
        public static float TextureTint(float albedoChannel) { return albedoChannel / ConcreteTextureMean; }
        /// <summary>Teal emission the water layers, pool tile and surface share: the pool's own glow, so no extra lamp is needed.</summary>
        public static readonly float[] PoolGlow = { 0.02f, 0.18f, 0.17f };
        public static readonly float[] ShallowWater = { 0.03f, 0.46f, 0.50f };
        public static readonly float[] DeepWater = { 0.00f, 0.20f, 0.32f };

        public static double AlbedoLuminance(float[] c) { return HallExposure.Luminance(c[0], c[1], c[2]); }
        public static double HighBayLuminance() { return HallExposure.Luminance(HighBayColour[0], HighBayColour[1], HighBayColour[2]); }
    }
}

namespace ReactorSim
{
    /// <summary>
    /// Pure plan for the hall's set dressing (deck-edge railing, hazard stripe, wall signs), shared by HallBuilder and the tests. Hall space:
    /// pool axis at the origin, +z away from the control-room window. Nothing is placed on the window side, where the deck ends at the wall plane.
    /// </summary>
    public static class HallDressing
    {
        public const float RailOffset = 0.80f;                // rail line radius beyond the pool edge
        public const float RailNominalLength = 2.2f;          // one RailSegment prop, along the tangent
        public const float RailHeightAboveDeck = 0.0f;        // props stand on the deck
        public const float StripeInnerOffset = 0.15f;         // hazard stripe starts this far beyond the pool edge ...
        public const float StripeOuterOffset = 0.60f;         // ... and ends here
        public const float WindowSideMargin = 1.0f;           // dressing keeps this far inside the control-room wall plane
        public const float SignScale = 3.0f;                  // wall signs are the control-room plates scaled up to read across the hall
        public const int RailPropTriangles = 120;             // measured from RS_DRS_RailSegment_* (Blender manifest); the hall check re-measures the built hall
        public const int SignPropTriangles = 160;             // upper bound over the hall sign plates (text included; the largest is 148)
        public const int StripeCells = 96;
        public const int MaxTriangles = 8000;

        public struct Rail { public double X, Z, YawDeg, Length; }
        public struct Sign { public string Prop; public double Angle, Height; }

        /// <summary>Angular span (radians, x = r cos a, z = r sin a) of the circle of radius r that stays on the deck side of the window wall.</summary>
        public static void EdgeSpan(double radius, out double a0, out double a1)
        {
            double k = Math.Asin(Math.Min(1.0, (HallDimensions.PoolAxisFromWall - WindowSideMargin) / radius));
            a0 = -k;
            a1 = Math.PI + k;
        }

        /// <summary>Rail segment centres and headings round the pool edge (yaw faces the pool axis, Unity degrees about y).</summary>
        public static List<Rail> RailSegments()
        {
            double r = HallDimensions.PoolRadius + RailOffset, a0, a1;
            EdgeSpan(r, out a0, out a1);
            int n = (int)Math.Max(1, Math.Round((a1 - a0) * r / RailNominalLength));
            double step = (a1 - a0) / n;
            var list = new List<Rail>();
            for (int i = 0; i < n; i++)
            {
                double a = a0 + (i + 0.5) * step;
                list.Add(new Rail { X = Math.Cos(a) * r, Z = Math.Sin(a) * r, YawDeg = Math.Atan2(-Math.Cos(a), -Math.Sin(a)) * 180.0 / Math.PI, Length = 2.0 * r * Math.Sin(step * 0.5) });
            }
            return list;
        }

        /// <summary>Wall signs: prop id (SetDressing), angle round the hall wall, height above the deck. All on the far wall, under the cable tray.</summary>
        public static List<Sign> WallSigns()
        {
            double d = Math.PI / 180.0;
            return new List<Sign>
            {
                new Sign { Prop = "HallSignReactor", Angle = 90 * d, Height = 2.6 },
                new Sign { Prop = "HallSignHardHat", Angle = 52 * d, Height = 2.4 },
                new Sign { Prop = "HallSignCrane", Angle = 128 * d, Height = 2.4 },
                new Sign { Prop = "HallSignPool", Angle = 15 * d, Height = 2.4 },
                new Sign { Prop = "HallSignCaution", Angle = 165 * d, Height = 2.4 },
            };
        }

        public static int EstimatedTriangles()
        {
            return RailSegments().Count * RailPropTriangles + WallSigns().Count * SignPropTriangles + StripeCells * 2 * 2;
        }
    }
}
