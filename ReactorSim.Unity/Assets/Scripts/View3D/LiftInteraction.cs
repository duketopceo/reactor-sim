using UnityEngine;
using ReactorSim;

// The lift as a prompted interaction with a locked fade (Phase 2 KTD7). Standing on a landing of the car shows a prompt in the bottom
// hint style; the activation key (E) starts a transfer to the other landing. All sequencing lives in the pure LiftTransitionModel
// (fade out, move, fade in; input locked throughout; activation ignored while it runs); this component only drives it, fades the
// screen, places the operator on the arrival landing facing out of the car and carries the car's light with them.
// Sits on the Wing_Lift root (WingBuilder).
public class LiftInteraction : MonoBehaviour
{
    public Light carLight;
    public float fadeOutSeconds = LiftTransitionModel.DefaultFadeOutSeconds;
    public float fadeInSeconds = LiftTransitionModel.DefaultFadeInSeconds;

    private const float CarLightHeight = 2.8f;
    private LiftTransitionModel model;
    private OperatorController op;
    private GameObject promptBox;
    private TMPro.TMP_Text promptLabel;
    private UnityEngine.UI.Image fade;
    private int arrivals;

    /// <summary>Completed transfers since the scene started (for the walk check).</summary>
    public int Arrivals { get { return arrivals; } }
    public bool Busy { get { return model != null && model.Phase != LiftPhase.Idle; } }

    private void Awake()
    {
        model = new LiftTransitionModel(fadeOutSeconds, fadeInSeconds);
    }

    private void OnDisable()
    {
        if (op != null) op.InputLocked = false;
    }

    /// <summary>The landing the operator could ride from right now, or null (not standing on a landing).</summary>
    public RouteGraph.LiftLanding LandingInReach()
    {
        if (op == null || op.Seated) return null;
        Vector3 feet = op.FeetPosition;
        return LiftCallModel.Nearest(RouteFrame.UnityX(feet.x), RouteFrame.UnityZ(feet.z), op.FloorY);
    }

    /// <summary>Starts a transfer from the landing in reach. False (and nothing changes) when none is in reach or a transfer is running.</summary>
    public bool TryRide()
    {
        var landing = LandingInReach();
        return landing != null && Begin(landing.Id);
    }

    // The lock starts with the activation, not a frame later: movement and look are locked from the start of the fade out.
    private bool Begin(string landingId)
    {
        if (!model.TryStart(landingId)) return false;
        if (op != null) op.InputLocked = true;
        return true;
    }

    private void Update()
    {
        if (op == null)
        {
            var cam = Camera.main;
            if (cam != null) op = cam.GetComponent<OperatorController>();
            if (op == null) return;
        }
        if (model.Phase != LiftPhase.Idle)
        {
            op.InputLocked = true;
            model.Step(Time.unscaledDeltaTime);
            if (model.MovedThisStep) Arrive();
            SetFade(model.FadeAlpha);
            if (model.Phase == LiftPhase.Idle) { op.InputLocked = false; SetFade(0f); }
            SetPrompt(null);
            return;
        }
        if (!LiftCallModel.Available(op.enabled, PauseMenu.IsOpen)) { SetPrompt(null); return; }
        var landing = LandingInReach();
        SetPrompt(landing != null ? LiftCallModel.Prompt(landing.Id) : null);
        if (landing != null && Input.GetKeyDown(KeyCode.E)) Begin(landing.Id);
    }

    private void Arrive()
    {
        var to = model.Target;
        if (to == null) return;
        var floor = new Vector3(RouteFrame.UnityX(to.X), to.FloorH, RouteFrame.UnityZ(to.Y));
        op.PlaceAt(floor, to.ExitHeadingDeg);
        if (carLight != null) carLight.transform.position = new Vector3(floor.x, to.FloorH + CarLightHeight, floor.z);
        arrivals++;
    }

    private void SetPrompt(string text)
    {
        if (promptBox == null)
        {
            if (text == null) return;
            var canvas = RuntimeUi.CreateCanvas("LiftPromptCanvas", 15, transform);
            canvas.GetComponent<UnityEngine.UI.GraphicRaycaster>().enabled = false;
            promptBox = RuntimeUi.MakeToast(canvas.transform, "LiftPrompt", new Vector2(0.5f, 0f), new Vector2(0f, 110f), 0f,
                ReactorSim.Ui.TextRole.Caption, TextAnchor.MiddleCenter, ThemeColors.TextBody, out promptLabel).gameObject;
        }
        if (promptBox.activeSelf != (text != null)) promptBox.SetActive(text != null);
        if (text != null && promptLabel.text != text) promptLabel.text = text;
    }

    private void SetFade(float alpha)
    {
        if (fade == null)
        {
            if (alpha <= 0f) return;
            var canvas = RuntimeUi.CreateCanvas("LiftFadeCanvas", 90, transform);
            canvas.GetComponent<UnityEngine.UI.GraphicRaycaster>().enabled = false;
            var go = new GameObject("LiftFade", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            go.transform.SetParent(canvas.transform, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            fade = go.GetComponent<UnityEngine.UI.Image>();
            fade.raycastTarget = false;
        }
        Color black = ThemeColors.ToColor(ReactorSim.Ui.Theme.ScrimDim);   // black; only the alpha is the fade
        black.a = Mathf.Clamp01(alpha);
        fade.color = black;
        fade.enabled = alpha > 0f;
    }
}
