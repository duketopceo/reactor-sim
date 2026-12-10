using ReactorSim.Ui;

// Pure (no UnityEngine): the control-room lighting plan. Mood: a lit, working industrial room (KTD4). Warm light-grey walls and an
// off-white ceiling separate from the slate and beige panel faces; a dark speckled vinyl floor; emissive ceiling panels are the
// main fill, with a warm neutral key and ambient fill under them; pale task pools over each console bench keep the instruments
// readable; CRTs and lamps are self-lit. No realtime shadows and no extra lights (KTD5): depth comes from value contrast.
// ControlRoomSceneBuilder applies these numbers; RoomLightingTests holds the relationships. The reactor hall has its own
// lighting (hall layer).
namespace ReactorSim.View3D
{
    public static class RoomLighting
    {
        // Ceiling fixtures (key): warm neutral white. Intensity is a unitless built-in-pipeline value, not Blender watts.
        public static readonly Rgba KeyColor = new Rgba(1.00, 0.96, 0.88);
        public const float KeyIntensity = 1.00f;
        public const float KeyRange = 7f;

        // The six key lights are downward spots (control-room polish U2): each makes a pool under its fixture and the edges of the room fall off.
        // Same light count as before, so every per-tier additional-light cap is untouched.
        public const float KeySpotOuterDeg = 100f;
        public const float KeySpotInnerDeg = 55f;

        // Ambient (fill): sky brighter than equator brighter than ground. The fill is what lifts the light walls and ceiling.
        public static readonly Rgba AmbientSky = new Rgba(0.60, 0.60, 0.62);
        public static readonly Rgba AmbientEquator = new Rgba(0.46, 0.46, 0.46);
        public static readonly Rgba AmbientGround = new Rgba(0.22, 0.21, 0.20);
        public const float AmbientIntensity = 1.0f;

        // Task lights over each console bench: pale, slightly warmer pools; small range so only nearby surfaces take them
        // (pixel-light budget).
        public static readonly Rgba TaskColor = new Rgba(1.00, 0.90, 0.74);
        public const float TaskIntensity = 0.80f;
        public const float TaskRange = 2.6f;
        public const float TaskHeightM = 0.5f;      // above the console's top edge
        public const float TaskTowardRoomM = 0.8f;  // pulled toward the room centre, over the bench

        // Ceiling fixture panels (self-lit): the exported warm white at full strength, so the panels read as the room's light source.
        public static readonly Rgba FixtureEmissionTint = new Rgba(1.00, 0.98, 0.94);
        public const float FixtureEmissionScale = 1.0f;

        // Control-room fixtures glow above the bloom threshold (1.0) so they bloom on post tiers. The wing builder keeps reading FixtureEmissionScale.
        // The exported M_LightPanel emission is 4.0 (Blender strength, make_control_room.py), so the scale that lands the HDR peak on ControlRoomFixturePeak (2.1) is 2.1 / 4.0.
        public const float ExportedFixtureEmission = 4.0f;
        public const float ControlRoomFixturePeak = 2.1f;
        public const float ControlRoomFixtureEmissionScale = ControlRoomFixturePeak / ExportedFixtureEmission;

        // Accent strips (emissive geometry, no lights; the HDR gain is DisplayGlow's WindowStrip and DeskStrip, 1.0 without post-processing): a cool strip around the reactor window frame and a warm strip along each desk edge.
        public const string WindowStripPrefix = "Window_Strip";
        public const string DeskStripPrefix = "DeskEdge_";
        public static readonly Rgba WindowStripColor = new Rgba(0.05, 0.35, 1.00);
        public static readonly Rgba DeskStripColor = new Rgba(1.00, 0.68, 0.30);

        // The CRT glass emission (share of the phosphor colour): a faint tint so a live screen reads lit at stand distance.
        public const float CrtFaceGlow = 0.03f;

        // LED hues (the M_GreenGlow / M_AmberGlow emission colours in Blender/scripts/lib_materials.py): panel link rows and monitor power lights.
        public static readonly Rgba LedGreen = new Rgba(0.16, 0.78, 0.42);
        public static readonly Rgba LedAmber = new Rgba(0.95, 0.68, 0.12);

        // Annunciator lamp tile hues (docs/design/plant-and-assets.md): red alarm, amber caution, green normal. The binder drives them.
        public static readonly Rgba LampAmber = new Rgba(1.0, 0.62, 0.1);
        public static readonly Rgba LampRed = new Rgba(1.0, 0.12, 0.08);
        public static readonly Rgba LampGreen = new Rgba(0.15, 1.0, 0.3);

        // Post-only vignette strength (the no-post tiers have no volume): the falloff toward the frame edges.
        public const float VignetteIntensity = 0.38f;
        public const float VignetteSmoothness = 0.4f;

        // Albedo of the exported master materials the room surfaces start from (Blender/scripts/lib_materials.py).
        public static readonly Rgba PanelFaceAlbedo = new Rgba(0.62, 0.60, 0.54);   // M_ConsoleBeige: the panel faces and benches
        public static readonly Rgba WallBaseAlbedo = new Rgba(0.85, 0.86, 0.82);    // M_GaugeFace: walls and ceiling
        public static readonly Rgba FloorBaseAlbedo = new Rgba(0.21, 0.21, 0.22);   // mean of the baked T_FloorSpeckle texture

        // Surface tints (albedo multipliers applied by the builder): warm light-grey walls, an off-white ceiling, a dark floor.
        public static readonly Rgba WallTint = new Rgba(1.00, 0.97, 0.90);
        public static readonly Rgba CeilingTint = new Rgba(1.00, 1.00, 1.00);
        public static readonly Rgba FloorTint = new Rgba(0.85, 0.85, 0.85);

        // Self-lit share of the wall and ceiling albedo: the emissive ceiling panels light the shell, and per-vertex lights alone leave
        // big flat walls dim. Applied as emission, so no light is added (KTD5).
        public const float WallFill = 0.12f;
        public const float CeilingFill = 0.12f;

        /// <summary>Wall and ceiling albedo luma must be at least this multiple of the panel-face luma, so the panels separate from the room.</summary>
        public const double MinSurfaceContrast = 1.30;

        // Floor finish: one speckle tile covers this many metres on each side.
        public const float FloorTileM = 1.5f;

        public static Rgba WallAlbedo { get { return Mul(WallBaseAlbedo, WallTint); } }
        public static Rgba CeilingAlbedo { get { return Mul(WallBaseAlbedo, CeilingTint); } }
        public static Rgba FloorAlbedo { get { return Mul(FloorBaseAlbedo, FloorTint); } }

        private static Rgba Mul(Rgba a, Rgba b)
        {
            return new Rgba(a.R * b.R, a.G * b.G, a.B * b.B);
        }

        // Emission ladder for self-lit surfaces: panel surfaces take no emission, screens carry a dark glow, lamps a bright one.
        public const double ScreenEmission = 1.0;
        public const double LampEmission = 2.5;

        /// <summary>Rec. 709 luma of an sRGB colour (good enough to order lights).</summary>
        public static double Luma(Rgba c)
        {
            return 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;
        }
    }
}
