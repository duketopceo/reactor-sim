using UnityEngine;

// One crew model instance (world rework U4, KTD7-KTD9): finds the rigid parts of the Blender crew model by name, applies a
// CrewAvatarPoseModel.State to their pivots, and paints the parts by class with a MaterialPropertyBlock (CrewAvatarPoseModel.ClassifyPart):
// coverall and hard hat take the role tint, seams the tint at 0.7 lightness, skin, gloves, boots and soles fixed colours, and the reflective
// strips are left alone. Used for remote crew and for the local operator body.
public class CrewAvatar : MonoBehaviour
{
    private static readonly Color Skin = new Color(0.80f, 0.62f, 0.50f, 1f);
    private static readonly Color Boot = new Color(0.12f, 0.12f, 0.13f, 1f);
    private static readonly Color Glove = new Color(0.14f, 0.12f, 0.10f, 1f);
    private static readonly Color Sole = new Color(0.05f, 0.05f, 0.055f, 1f);

    private sealed class Pivot
    {
        public Transform T;
        public Quaternion RestLocal;
        public Quaternion ParentRest;   // rest rotation of the parent relative to this avatar
        public Quaternion ParentRestInverse;
        public Vector3 RestPositionInAvatar;
    }

    private Pivot body, armL, armR, legL, legR, kneeL, kneeR;
    private Pivot elbowL, elbowR;   // optional: templates built before the elbow pivots still work
    private readonly System.Collections.Generic.List<Renderer> tinted = new System.Collections.Generic.List<Renderer>();
    private readonly System.Collections.Generic.List<Renderer> seams = new System.Collections.Generic.List<Renderer>();
    private readonly System.Collections.Generic.List<Renderer> gloves = new System.Collections.Generic.List<Renderer>();
    private readonly System.Collections.Generic.List<Renderer> soles = new System.Collections.Generic.List<Renderer>();
    private readonly System.Collections.Generic.List<Renderer> skin = new System.Collections.Generic.List<Renderer>();
    private readonly System.Collections.Generic.List<Renderer> boots = new System.Collections.Generic.List<Renderer>();
    private readonly System.Collections.Generic.List<Renderer> hidden = new System.Collections.Generic.List<Renderer>();
    private readonly System.Collections.Generic.List<Renderer> limbs = new System.Collections.Generic.List<Renderer>();
    private MaterialPropertyBlock block;   // created lazily: Unity forbids it in a field initializer
    private float gaitPhase;
    private Vector3 lastPosition;
    private bool hasLast;
    private float smoothSpeed;
    private float reachBlend;             // local operator only: how far the right arm reaches toward the hovered control (0 at rest)
    private float reachYawDeg;
    private int tintSlot = int.MinValue;   // the slot last applied through SetTintSlot; int.MinValue = none yet

    public bool Ready { get; private set; }

    /// <summary>
    /// Instantiates the crew template under a parent and returns its avatar, or null (with a warning) when the template lacks a part.
    /// The template is the crew FBX instance the scene builder keeps inactive; the copy is activated.
    /// </summary>
    public static CrewAvatar Create(GameObject template, string name, Transform parent)
    {
        if (template == null) return null;
        // The avatar root faces Unity +Z. The FBX import turns the Blender model half a turn about the vertical axis (the same turn as the
        // built room frame, see RenderViewCatalog), so the model hangs on a child turned back.
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var model = Object.Instantiate(template, go.transform, false);
        model.name = "Model";
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        model.SetActive(true);
        var avatar = go.AddComponent<CrewAvatar>();
        if (!avatar.Setup())
        {
            Debug.LogWarning("[CrewAvatar] the crew template is missing a part; no avatar for " + name);
            Object.Destroy(go);
            return null;
        }
        return avatar;
    }

    private Pivot Bind(string partName)
    {
        Transform t = FindDeep(transform, partName);
        if (t == null || t.parent == null) return null;
        Quaternion parentRest = Quaternion.Inverse(transform.rotation) * t.parent.rotation;
        return new Pivot
        {
            T = t,
            RestLocal = t.localRotation,
            ParentRest = parentRest,
            ParentRestInverse = Quaternion.Inverse(parentRest),
            RestPositionInAvatar = transform.InverseTransformPoint(t.position),
        };
    }

    private bool Setup()
    {
        body = Bind("RS_CRW_Body_PIV");
        armL = Bind("RS_CRW_ArmL_PIV");
        armR = Bind("RS_CRW_ArmR_PIV");
        legL = Bind("RS_CRW_LegL_PIV");
        legR = Bind("RS_CRW_LegR_PIV");
        kneeL = Bind("RS_CRW_KneeL_PIV");
        kneeR = Bind("RS_CRW_KneeR_PIV");
        if (body == null || armL == null || armR == null || legL == null || legR == null || kneeL == null || kneeR == null) return false;
        elbowL = Bind("RS_CRW_ElbowL_PIV");
        elbowR = Bind("RS_CRW_ElbowR_PIV");
        foreach (var r in GetComponentsInChildren<Renderer>(true))
        {
            string n = r.name;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            switch (CrewAvatarPoseModel.ClassifyPart(n))
            {
                case CrewAvatarPoseModel.PartClass.Skin: skin.Add(r); break;
                case CrewAvatarPoseModel.PartClass.Boot: boots.Add(r); break;
                case CrewAvatarPoseModel.PartClass.Glove: gloves.Add(r); break;
                case CrewAvatarPoseModel.PartClass.Sole: soles.Add(r); break;
                case CrewAvatarPoseModel.PartClass.Seam: seams.Add(r); break;
                case CrewAvatarPoseModel.PartClass.Strip: break;   // reflective silver: no property block, so it also stays SRP-batchable
                default: tinted.Add(r); break;
            }
            if (CrewAvatarPoseModel.HiddenInLocalBody(n)) hidden.Add(r); else limbs.Add(r);
        }
        PaintFixed(skin, Skin);
        PaintFixed(boots, Boot);
        PaintFixed(gloves, Glove);
        PaintFixed(soles, Sole);
        ApplyState(CrewAvatarPoseModel.Rest(OperatorPose.Standing));
        Ready = true;
        return true;
    }

    private static Transform FindDeep(Transform root, string name)
    {
        if (root.name == name) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            var t = FindDeep(root.GetChild(i), name);
            if (t != null) return t;
        }
        return null;
    }

    // Fixed colours (skin, gloves, boots, soles) never change, so they take one shared material copy per source material and colour. Renderers
    // with a property block leave the SRP Batcher path and each cost a SetPass call; shared materials batch, which keeps the local body's limbs
    // inside the perf budget. Only the role tint (a per-slot, per-avatar value) uses a property block.
    private static readonly System.Collections.Generic.Dictionary<(Material, Color), Material> FixedMaterials = new System.Collections.Generic.Dictionary<(Material, Color), Material>();

    private static void PaintFixed(System.Collections.Generic.List<Renderer> list, Color c)
    {
        foreach (var r in list)
        {
            Material src = r.sharedMaterial;
            if (src == null) continue;
            var key = (src, c);
            Material copy;
            if (!FixedMaterials.TryGetValue(key, out copy) || copy == null)
            {
                copy = new Material(src) { name = src.name + "_" + ColorUtility.ToHtmlStringRGBA(c) };
                MaterialTint.Set(copy, c);
                FixedMaterials[key] = copy;
            }
            r.sharedMaterial = copy;
        }
    }

    private void Paint(System.Collections.Generic.List<Renderer> list, Color c)
    {
        if (block == null) block = new MaterialPropertyBlock();
        block.Clear();
        MaterialTint.Set(block, c);
        foreach (var r in list) r.SetPropertyBlock(block);
    }

    /// <summary>Colours the coverall and hard hat renderers with a crew tint and the seams with the same hue at 0.7 lightness.</summary>
    public void SetTint(CrewAvatarPoseModel.Tint tint)
    {
        Paint(tinted, new Color(tint.R, tint.G, tint.B, 1f));
        CrewAvatarPoseModel.Tint seam = CrewAvatarPoseModel.SeamTint(tint);
        Paint(seams, new Color(seam.R, seam.G, seam.B, 1f));
    }

    /// <summary>Colours the coverall for a crew slot, skipping the repaint when that slot is already applied.</summary>
    public void SetTintSlot(int slot)
    {
        if (slot == tintSlot) return;
        SetTint(CrewAvatarPoseModel.TintFor(slot));
        tintSlot = slot;
    }

    /// <summary>The local body: head, hat and torso on the hidden layer (not drawn by the operator camera), everything else on the limbs layer.</summary>
    public void AssignLocalBodyLayers()
    {
        foreach (var r in hidden) r.gameObject.layer = CrewAvatarPoseModel.LocalBodyHiddenLayer;
        foreach (var r in limbs) r.gameObject.layer = CrewAvatarPoseModel.LocalBodyLimbsLayer;
    }

    /// <summary>Applies a pose to the pivots. Angles are rotations about this avatar's lateral axis; forward swing lifts the limb forward.</summary>
    public void ApplyState(CrewAvatarPoseModel.State s)
    {
        if (body == null) return;
        body.T.position = transform.TransformPoint(body.RestPositionInAvatar + Vector3.up * (s.BodyHeight - CrewAvatarPoseModel.StandingHipHeight));
        Swing(armL, s.ArmDeg(true));
        SwingArm(armR, reachBlend > 0f ? CrewAvatarPoseModel.ReachArmDeg(s.ArmDeg(false), reachBlend) : s.ArmDeg(false), CrewAvatarPoseModel.ReachYawDeg(reachYawDeg, reachBlend));
        if (elbowL != null) Swing(elbowL, CrewAvatarPoseModel.ElbowDeg(s.Seated, 0f));
        if (elbowR != null) Swing(elbowR, CrewAvatarPoseModel.ElbowDeg(s.Seated, reachBlend));
        Swing(legL, s.HipDeg(true));
        Swing(legR, s.HipDeg(false));
        Swing(kneeL, -s.KneeDeg);
        Swing(kneeR, -s.KneeDeg);
    }

    /// <summary>
    /// Local operator only: raises the right arm toward the hovered control. blend 0 is the relaxed rest; azimuth is the target's bearing to the
    /// right of the body's forward, in degrees. Never sent to peers: remote avatars never call it, and the snapshot carries no such field.
    /// </summary>
    public void SetReach(float blend, float azimuthDeg)
    {
        reachBlend = float.IsNaN(blend) || float.IsInfinity(blend) ? 0f : Mathf.Clamp01(blend);
        reachYawDeg = float.IsNaN(azimuthDeg) || float.IsInfinity(azimuthDeg) ? 0f : azimuthDeg;
    }

    // An arm swing with a sideways turn: the pitch first, then the yaw about the avatar's vertical axis, so the raised arm sweeps toward the target.
    private void SwingArm(Pivot p, float forwardDeg, float yawDeg)
    {
        Quaternion d = Quaternion.AngleAxis(yawDeg, Vector3.up) * Quaternion.AngleAxis(-forwardDeg, Vector3.right);
        p.T.localRotation = p.ParentRestInverse * d * p.ParentRest * p.RestLocal;
    }

    // Forward angle in degrees about the avatar's lateral axis: Unity's positive X rotation tips forward to down, so forward is negative.
    private void Swing(Pivot p, float forwardDeg)
    {
        Quaternion d = Quaternion.AngleAxis(-forwardDeg, Vector3.right);
        p.T.localRotation = p.ParentRestInverse * d * p.ParentRest * p.RestLocal;
    }

    /// <summary>Moves a remote avatar to a snapshot pose (position, yaw, seated) and animates the walk from its own movement.</summary>
    public void Drive(Vector3 position, float yawDeg, bool seated, float dt)
    {
        float speed = 0f;
        if (hasLast && dt > 1e-4f)
        {
            Vector3 d = position - lastPosition;
            d.y = 0f;
            speed = d.magnitude / dt;
        }
        smoothSpeed = Mathf.Lerp(smoothSpeed, speed, 1f - Mathf.Exp(-8f * Mathf.Max(0f, dt)));
        lastPosition = position;
        hasLast = true;
        transform.position = position;
        transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
        Show(seated ? OperatorPose.Seated : OperatorPose.Standing, smoothSpeed, dt);
    }

    /// <summary>Shows a pose at a walking speed (m/s), advancing the gait phase while moving.</summary>
    public void Show(OperatorPose pose, float speed, float dt)
    {
        gaitPhase += Mathf.Max(0f, dt) * CrewAvatarPoseModel.GaitRate(speed);
        if (gaitPhase > 1000f) gaitPhase = 0f;
        ApplyState(CrewAvatarPoseModel.Compute(pose, speed, gaitPhase));
    }
}
