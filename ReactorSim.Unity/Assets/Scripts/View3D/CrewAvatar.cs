using UnityEngine;

// One crew model instance (world rework U4, KTD7-KTD9): finds the rigid parts of the Blender crew model by name, applies a
// CrewAvatarPoseModel.State to their pivots, and colours the coverall renderers with a MaterialPropertyBlock (one shared
// material; skin and boots get fixed colours). Used for remote crew and for the local operator body.
public class CrewAvatar : MonoBehaviour
{
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly Color Skin = new Color(0.80f, 0.62f, 0.50f, 1f);
    private static readonly Color Boot = new Color(0.12f, 0.12f, 0.13f, 1f);

    private sealed class Pivot
    {
        public Transform T;
        public Quaternion RestLocal;
        public Quaternion ParentRest;   // rest rotation of the parent relative to this avatar
        public Quaternion ParentRestInverse;
        public Vector3 RestPositionInAvatar;
    }

    private Pivot body, armL, armR, legL, legR, kneeL, kneeR;
    private readonly System.Collections.Generic.List<Renderer> tinted = new System.Collections.Generic.List<Renderer>();
    private readonly System.Collections.Generic.List<Renderer> skin = new System.Collections.Generic.List<Renderer>();
    private readonly System.Collections.Generic.List<Renderer> boots = new System.Collections.Generic.List<Renderer>();
    private readonly System.Collections.Generic.List<Renderer> hidden = new System.Collections.Generic.List<Renderer>();
    private readonly System.Collections.Generic.List<Renderer> limbs = new System.Collections.Generic.List<Renderer>();
    private MaterialPropertyBlock block;   // created lazily: Unity forbids it in a field initializer
    private float gaitPhase;
    private Vector3 lastPosition;
    private bool hasLast;
    private float smoothSpeed;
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
        foreach (var r in GetComponentsInChildren<Renderer>(true))
        {
            string n = r.name;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            if (n.StartsWith("RS_CRW_Head")) { skin.Add(r); hidden.Add(r); }
            else if (n.StartsWith("RS_CRW_Hand")) { skin.Add(r); limbs.Add(r); }
            else if (n.StartsWith("RS_CRW_Boot")) { boots.Add(r); limbs.Add(r); }
            else
            {
                tinted.Add(r);
                if (n.StartsWith("RS_CRW_Torso") || n.StartsWith("RS_CRW_HardHat")) hidden.Add(r); else limbs.Add(r);
            }
        }
        Paint(skin, Skin);
        Paint(boots, Boot);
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

    private void Paint(System.Collections.Generic.List<Renderer> list, Color c)
    {
        if (block == null) block = new MaterialPropertyBlock();
        block.Clear();
        block.SetColor(ColorId, c);
        foreach (var r in list) r.SetPropertyBlock(block);
    }

    /// <summary>Colours the coverall and hard hat renderers with a crew tint.</summary>
    public void SetTint(CrewAvatarPoseModel.Tint tint)
    {
        Paint(tinted, new Color(tint.R, tint.G, tint.B, 1f));
    }

    /// <summary>Colours the coverall for a crew slot, skipping the repaint when that slot is already applied.</summary>
    public void SetTintSlot(int slot)
    {
        if (slot == tintSlot) return;
        SetTint(CrewAvatarPoseModel.TintFor(slot));
        tintSlot = slot;
    }

    /// <summary>The local body: head, hat and torso on the hidden layer (not drawn by the operator camera), arms and legs on the limbs layer.</summary>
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
        Swing(armR, s.ArmDeg(false));
        Swing(legL, s.HipDeg(true));
        Swing(legR, s.HipDeg(false));
        Swing(kneeL, -s.KneeDeg);
        Swing(kneeR, -s.KneeDeg);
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
