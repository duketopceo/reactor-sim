using System;
using System.Collections.Generic;
using ReactorSim;

// Pure logic (no UnityEngine): the pose, tint, placement and camera culling of the crew model and of the local operator body
// (world rework U4, KTD7-KTD9). The model is a few rigid parts with pivots (no skeleton): body, head, two arms, two thighs and
// two shins. A seated or standing pose plus the walking speed gives the pivot heights and angles; the walk is a small bob and
// a limb swing. Named apart from CrewPose in ReactorSim.Session. Linked into ReactorSim.Core.Tests.
public static class CrewAvatarPoseModel
{
    /// <summary>Height of the body (hip) pivot above the floor when standing, metres.</summary>
    public const float StandingHipHeight = 0.92f;
    /// <summary>Eye (head) height above the hip pivot, the same for both poses: the head rides the body.</summary>
    public const float EyeAboveHip = OperatorMath.StandingEyeHeight - StandingHipHeight;
    /// <summary>Hip height when seated: the eye drops to the seated eye height (1.2 m).</summary>
    public const float SeatedHipHeight = OperatorMath.SeatedEyeHeight - EyeAboveHip;
    /// <summary>Upper arm pitch (degrees forward of hanging straight down) standing and seated; hands rest in front of the body.</summary>
    public const float StandingArmDeg = 40f;
    public const float SeatedArmDeg = 70f;
    /// <summary>Seated thigh and knee bend (degrees): thighs level, shins vertical.</summary>
    public const float SeatedThighDeg = 90f;
    public const float SeatedKneeDeg = 90f;
    /// <summary>Walking speed (m/s) at which the bob and swing are at their maximum: walk speed times the sprint multiplier.</summary>
    public static readonly float FullSpeed = OperatorMath.WalkSpeed * OperatorMath.SprintMultiplier;
    /// <summary>Largest downward bob of the body pivot (metres) and largest arm / leg swing (degrees).</summary>
    public const float MaxBob = 0.03f;
    public const float MaxSwingDeg = 28f;
    public const float MaxLegSwingDeg = 30f;
    /// <summary>Gait frequency: full cycles per second of the phase the caller accumulates (it advances at GaitRate).</summary>
    public const float GaitHz = 1.8f;

    /// <summary>Layer of the local body's head and torso: excluded from the operator camera (KTD9).</summary>
    public const int LocalBodyHiddenLayer = 8;
    /// <summary>Layer of the local body's arms and legs: the operator camera renders it, so the body shows looking down.</summary>
    public const int LocalBodyLimbsLayer = 11;

    public struct State : IEquatable<State>
    {
        public bool Seated;
        /// <summary>Hip pivot height above the floor, bob included.</summary>
        public float BodyHeight;
        /// <summary>Head (eye) height above the floor: BodyHeight + EyeAboveHip.</summary>
        public float EyeHeight;
        public float ArmRestDeg;
        public float ArmSwingDeg;
        public float ThighDeg;
        public float KneeDeg;
        public float LegSwingDeg;

        /// <summary>Upper-arm pitch forward (degrees) for a side; the two arms swing in opposition.</summary>
        public float ArmDeg(bool left) { return ArmRestDeg + (left ? ArmSwingDeg : -ArmSwingDeg); }
        /// <summary>Hip pitch forward (degrees) for a side; the legs swing against the arms.</summary>
        public float HipDeg(bool left) { return ThighDeg + (left ? -LegSwingDeg : LegSwingDeg); }

        public bool Equals(State o)
        {
            return Seated == o.Seated && BodyHeight == o.BodyHeight && EyeHeight == o.EyeHeight && ArmRestDeg == o.ArmRestDeg
                && ArmSwingDeg == o.ArmSwingDeg && ThighDeg == o.ThighDeg && KneeDeg == o.KneeDeg && LegSwingDeg == o.LegSwingDeg;
        }
        public override bool Equals(object obj) { return obj is State s && Equals(s); }
        public override int GetHashCode() { return BodyHeight.GetHashCode() ^ (ArmSwingDeg.GetHashCode() * 31) ^ (Seated ? 1 : 0); }
    }

    /// <summary>The pose at rest: no bob, no swing.</summary>
    public static State Rest(OperatorPose pose)
    {
        bool seated = pose == OperatorPose.Seated;
        float hip = seated ? SeatedHipHeight : StandingHipHeight;
        return new State
        {
            Seated = seated,
            BodyHeight = hip,
            EyeHeight = hip + EyeAboveHip,
            ArmRestDeg = seated ? SeatedArmDeg : StandingArmDeg,
            ThighDeg = seated ? SeatedThighDeg : 0f,
            KneeDeg = seated ? SeatedKneeDeg : 0f,
        };
    }

    /// <summary>Largest downward bob (metres) at a walking speed: zero at rest, MaxBob at FullSpeed and above. Non-finite speed is rest.</summary>
    public static float WalkBob(float speed)
    {
        return MaxBob * SpeedFraction(speed);
    }

    /// <summary>
    /// The pose for a walking speed (m/s, horizontal) and a gait phase (seconds the caller accumulates while moving). A seated body
    /// never walks. A non-finite or negative speed, or a non-finite phase, is the rest pose.
    /// </summary>
    public static State Compute(OperatorPose pose, float speed, float phaseSeconds)
    {
        State s = Rest(pose);
        if (s.Seated) return s;
        if (!IsFinite(speed) || speed < 0f || !IsFinite(phaseSeconds)) return s;
        float f = SpeedFraction(speed);
        if (f <= 0f) return s;
        double cycle = 2.0 * Math.PI * GaitHz * phaseSeconds;
        float swing = (float)Math.Sin(cycle);
        float step = 0.5f * (1f - (float)Math.Cos(2.0 * cycle));
        s.BodyHeight -= MaxBob * f * step;
        s.EyeHeight = s.BodyHeight + EyeAboveHip;
        s.ArmSwingDeg = MaxSwingDeg * f * swing;
        s.LegSwingDeg = MaxLegSwingDeg * f * swing;
        return s;
    }

    /// <summary>How fast the gait phase advances per second for a walking speed (0 at rest, 1 at FullSpeed); callers add dt times this to the phase.</summary>
    public static float GaitRate(float speed)
    {
        return SpeedFraction(speed);
    }

    private static float SpeedFraction(float speed)
    {
        if (!IsFinite(speed) || speed <= 0f) return 0f;
        return Math.Min(speed / FullSpeed, 1f);
    }

    private static bool IsFinite(float v) { return !float.IsNaN(v) && !float.IsInfinity(v); }

    // ---- local reach pose (control-room polish U7, KTD10) ----
    // The local operator's gloved hands rest relaxed with a slight elbow bend, and the right arm reaches toward the hovered control. This is
    // a view-only blend computed from the interaction state; it is never part of State, CrewRow or the snapshot, so co-op sync is untouched.

    /// <summary>Elbow bend (degrees of forearm lift forward) at rest: a relaxed hang standing, a resting forearm seated.</summary>
    public const float RelaxedElbowStandingDeg = 14f;
    public const float RelaxedElbowSeatedDeg = 32f;
    /// <summary>Elbow bend at full reach: the forearm is nearly straight.</summary>
    public const float ReachElbowDeg = 4f;
    /// <summary>Extra upper-arm pitch at full reach, on top of the rest pitch.</summary>
    public const float ReachArmExtraDeg = 12f;
    /// <summary>Smallest blend while any control is hovered: the hand always lifts a little toward what the cursor is on.</summary>
    public const float ReachMinBlend = 0.3f;
    /// <summary>Joint limits: upper-arm pitch, elbow bend, and the sideways swing of the reaching arm (degrees).</summary>
    public const float MaxArmDeg = 120f;
    /// <summary>Highest upper-arm pitch the reach lifts to: the forearm just above level, so the hand stays in the lower part of the view and never covers the gauges above the desk.</summary>
    public const float MaxReachPitchDeg = 84f;
    public const float MaxElbowDeg = 140f;
    public const float MaxReachYawDeg = 40f;
    /// <summary>Rate (per second) at which the blend follows its target.</summary>
    public const float ReachResponse = 12f;

    /// <summary>
    /// The reach blend (0 to 1) for a hovered control at a distance from the eye. NaN, infinite or negative distance, or a non-positive
    /// range, means no hovered control: zero. Otherwise it rises from ReachMinBlend at the eye to 1 at the interaction range, smoothly.
    /// </summary>
    public static float ReachBlend(float distance, float range)
    {
        if (!IsFinite(distance) || !IsFinite(range) || distance < 0f || range <= 0f) return 0f;
        float t = Math.Min(distance / range, 1f);
        float smooth = t * t * (3f - 2f * t);
        return ReachMinBlend + (1f - ReachMinBlend) * smooth;
    }

    /// <summary>One smoothing step of the blend toward a target over dt seconds. A non-finite input leaves the current value (clamped to 0..1).</summary>
    public static float ReachApproach(float current, float target, float dt)
    {
        float c = IsFinite(current) ? Math.Max(0f, Math.Min(1f, current)) : 0f;
        if (!IsFinite(target) || !IsFinite(dt) || dt <= 0f) return c;
        float t = Math.Max(0f, Math.Min(1f, target));
        float k = 1f - (float)Math.Exp(-ReachResponse * dt);
        return c + (t - c) * k;
    }

    /// <summary>Elbow bend for a pose and a reach blend: the relaxed bend at 0, ReachElbowDeg at 1, clamped to the joint range.</summary>
    public static float ElbowDeg(bool seated, float reachBlend)
    {
        float b = IsFinite(reachBlend) ? Math.Max(0f, Math.Min(1f, reachBlend)) : 0f;
        float relaxed = seated ? RelaxedElbowSeatedDeg : RelaxedElbowStandingDeg;
        return Math.Max(0f, Math.Min(MaxElbowDeg, relaxed + (ReachElbowDeg - relaxed) * b));
    }

    /// <summary>Upper-arm pitch of the reaching arm: the rest pitch plus the reach lift, clamped to the joint range.</summary>
    public static float ReachArmDeg(float restArmDeg, float reachBlend)
    {
        float b = IsFinite(reachBlend) ? Math.Max(0f, Math.Min(1f, reachBlend)) : 0f;
        float rest = IsFinite(restArmDeg) ? restArmDeg : 0f;
        float lifted = Math.Min(rest + ReachArmExtraDeg * b, Math.Max(MaxReachPitchDeg, rest));
        return Math.Max(-MaxArmDeg, Math.Min(MaxArmDeg, lifted));
    }

    /// <summary>Sideways swing of the reaching arm toward a target at an azimuth (degrees, positive to the right of the body's forward), scaled by the blend and clamped.</summary>
    public static float ReachYawDeg(float azimuthDeg, float reachBlend)
    {
        if (!IsFinite(azimuthDeg)) return 0f;
        float b = IsFinite(reachBlend) ? Math.Max(0f, Math.Min(1f, reachBlend)) : 0f;
        return Math.Max(-MaxReachYawDeg, Math.Min(MaxReachYawDeg, azimuthDeg * b));
    }

    // ---- tint ----

    public struct Tint : IEquatable<Tint>
    {
        public float R, G, B;
        public Tint(float r, float g, float b) { R = r; G = g; B = b; }
        public float DistanceTo(Tint o)
        {
            float dr = R - o.R, dg = G - o.G, db = B - o.B;
            return (float)Math.Sqrt(dr * dr + dg * dg + db * db);
        }
        public bool Equals(Tint o) { return R == o.R && G == o.G && B == o.B; }
        public override bool Equals(object obj) { return obj is Tint t && Equals(t); }
        public override int GetHashCode() { return R.GetHashCode() ^ (G.GetHashCode() * 31) ^ (B.GetHashCode() * 17); }
    }

    // Coverall colours: saturated and well apart, readable against the grey room. Original palette, no real-world uniform.
    private static readonly Tint[] Palette =
    {
        new Tint(0.90f, 0.45f, 0.10f),
        new Tint(0.15f, 0.55f, 0.85f),
        new Tint(0.85f, 0.80f, 0.15f),
        new Tint(0.30f, 0.70f, 0.30f),
        new Tint(0.75f, 0.20f, 0.30f),
        new Tint(0.55f, 0.35f, 0.75f),
        new Tint(0.15f, 0.70f, 0.70f),
        new Tint(0.90f, 0.90f, 0.88f),
    };

    public static int TintCount { get { return Palette.Length; } }

    /// <summary>Coverall tint for a crew slot; slots wrap around the palette, negative slots included.</summary>
    public static Tint TintFor(int slot)
    {
        int n = Palette.Length;
        return Palette[((slot % n) + n) % n];
    }

    // ---- part classes (control-room polish U6, KTD10) ----

    /// <summary>How a crew model part is painted: role tint, role tint at SeamLightness, never (reflective strip), or a fixed colour.</summary>
    public enum PartClass { Tinted, Seam, Strip, Skin, Glove, Boot, Sole }

    /// <summary>Seams take the role tint at this lightness (value) so they read as stitched panels in the same colour.</summary>
    public const float SeamLightness = 0.7f;

    /// <summary>
    /// The paint class of a part by its name in the Blender crew model (RS_CRW_*). Strips and gloves are excluded from the role tint:
    /// strips stay reflective silver and gloves stay dark. Anything unrecognised is a coverall part and takes the role tint, so an older
    /// template without the new parts still paints.
    /// </summary>
    public static PartClass ClassifyPart(string name)
    {
        if (string.IsNullOrEmpty(name)) return PartClass.Tinted;
        if (name.StartsWith("RS_CRW_Strip", StringComparison.Ordinal)) return PartClass.Strip;
        if (name.StartsWith("RS_CRW_Seam", StringComparison.Ordinal)) return PartClass.Seam;
        if (name.StartsWith("RS_CRW_Glove", StringComparison.Ordinal)) return PartClass.Glove;
        if (name.StartsWith("RS_CRW_Sole", StringComparison.Ordinal)) return PartClass.Sole;
        if (name.StartsWith("RS_CRW_Boot", StringComparison.Ordinal)) return PartClass.Boot;
        if (name.StartsWith("RS_CRW_Head", StringComparison.Ordinal) || name.StartsWith("RS_CRW_Hand", StringComparison.Ordinal)) return PartClass.Skin;
        return PartClass.Tinted;
    }

    /// <summary>True for the parts the local operator camera never draws: head, hard hat and everything on the torso (cloth, seams, strips).</summary>
    public static bool HiddenInLocalBody(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        return name.StartsWith("RS_CRW_Head", StringComparison.Ordinal) || name.StartsWith("RS_CRW_HardHat", StringComparison.Ordinal)
            || name.IndexOf("Torso", StringComparison.Ordinal) >= 0;
    }

    /// <summary>The seam colour for a coverall tint: the same hue at SeamLightness.</summary>
    public static Tint SeamTint(Tint tint)
    {
        return new Tint(tint.R * SeamLightness, tint.G * SeamLightness, tint.B * SeamLightness);
    }

    // ---- placement of remote crew ----

    /// <summary>One crew row as the world snapshot carries it, plain data so this logic stays pure. Position is in the route frame.</summary>
    public struct CrewRow
    {
        public string PeerId;
        public string LocationId;
        public float X, Y, Z, YawDeg;
        public bool Seated;
    }

    public struct Placement
    {
        public string PeerId;
        public int Slot;
        public float UnityX, UnityY, UnityZ, UnityYawDeg;
        public bool Seated;
    }

    /// <summary>The host's location ID for a crew member who has not been placed yet (SessionHost.InitialLocationId).</summary>
    public const string UnplacedLocationId = "unplaced";

    /// <summary>True when a location ID names a place of the route contract (a space, room, doorway, landing, plate or route point).</summary>
    public static bool IsKnownLocation(string locationId)
    {
        if (string.IsNullOrEmpty(locationId) || locationId == UnplacedLocationId) return false;
        foreach (string id in RouteGraph.AllIds()) if (id == locationId) return true;
        return false;
    }

    /// <summary>
    /// The avatars to show: one per crew row that is not the local peer, has a known location and finite numbers. The route frame
    /// (x, y, height) maps to the built scene as Unity (-x, height, -y) and yaw + 180. Slots rank all peer IDs in ordinal order, so
    /// every client gives a peer the same tint.
    /// </summary>
    public static List<Placement> Plan(IList<CrewRow> rows, string localPeerId)
    {
        var result = new List<Placement>();
        if (rows == null) return result;
        var ids = new List<string>();
        foreach (CrewRow r in rows) if (r.PeerId != null) ids.Add(r.PeerId);
        ids.Sort(StringComparer.Ordinal);
        foreach (CrewRow r in rows)
        {
            if (r.PeerId == null || r.PeerId == localPeerId || !IsKnownLocation(r.LocationId)) continue;
            if (!IsFinite(r.X) || !IsFinite(r.Y) || !IsFinite(r.Z) || !IsFinite(r.YawDeg)) continue;
            float yaw = (r.YawDeg + 180f) % 360f;
            if (yaw < 0f) yaw += 360f;
            result.Add(new Placement
            {
                PeerId = r.PeerId,
                Slot = ids.IndexOf(r.PeerId),
                UnityX = -r.X,
                UnityY = r.Z,
                UnityZ = -r.Y,
                UnityYawDeg = yaw,
                Seated = r.Seated,
            });
        }
        return result;
    }

    /// <summary>Seconds between two applied snapshots (the dt a remote avatar's movement is measured over). Zero for the first snapshot, a backwards clock or non-finite time.</summary>
    public static float SnapshotInterval(bool hasPrevious, float previousTime, float now)
    {
        if (!hasPrevious || float.IsNaN(now) || float.IsInfinity(now) || float.IsNaN(previousTime)) return 0f;
        return Math.Max(0f, now - previousTime);
    }

    // ---- local body camera culling ----

    /// <summary>LayoutCheck occlusion rays ignore the hidden-layer body: it is never seen from the operator's eye, so it cannot block a view.</summary>
    public static bool OcclusionIgnores(int layer)
    {
        return layer == LocalBodyHiddenLayer;
    }

    /// <summary>
    /// The operator camera's culling mask: the given mask without the head-and-torso layer and with the arm-and-leg layer, so the
    /// body shows looking down but never blocks the view.
    /// </summary>
    public static int OperatorCullingMask(int mask)
    {
        return (mask & ~(1 << LocalBodyHiddenLayer)) | (1 << LocalBodyLimbsLayer);
    }
}
