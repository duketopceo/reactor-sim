using UnityEngine;
using ReactorSim;

// Pump fault repair loop U5 (KTD5, KTD8, KTD12): the pump A station as an E-key proximity prompt, like LiftInteraction. All rules live in the
// pure PumpStationModel; this component reads the latest snapshot and the operator position, draws the prompt in the bottom hint style and
// submits Player intents through PlantBridge (which routes a co-op partner's intents to the host). E presses inspect, lock out, test and
// remove the lockout; holding E sends a repair-progress heartbeat at 4 Hz. Wing colliders are Ignore Raycast, so range is by plan distance.
// Sits on the Wing_TurbineHall root (WingBuilder).
public class PumpStationInteraction : MonoBehaviour
{
    public PlantBridge bridge;

    /// <summary>Issuer a standalone or host operator's field intents carry; the shown holder name.</summary>
    public const string HostOperatorName = "operator";
    /// <summary>The name the host stamps on every intent that arrives from a co-op partner (CoopSessionManager.SendIntentToHost).</summary>
    public const string PartnerOperatorName = "partner";

    private OperatorController op;
    private GameObject promptBox;
    private TMPro.TMP_Text promptLabel;
    private float lastRepairSubmit = float.NegativeInfinity;
    private PumpStationView current;
    private int submitted;

    /// <summary>When true Update still refreshes the view and prompt but reads no keys; the play-mode check drives ProcessInput instead.</summary>
    public bool ScriptedInput { get; set; }

    /// <summary>The view computed this frame (for the play-mode check).</summary>
    public PumpStationView Current { get { return current; } }
    /// <summary>Field intents submitted since the scene started.</summary>
    public int Submitted { get { return submitted; } }

    /// <summary>The name this operator's field actions carry: the partner name when joined as a co-op client, else the host operator name.</summary>
    public string LocalOperatorName()
    {
        bool client = bridge != null && bridge.Coop != null && bridge.Coop.Role == CoopSessionManager.SessionRole.Client;
        return client ? PartnerOperatorName : HostOperatorName;
    }

    private void Awake()
    {
        if (bridge == null) bridge = FindAnyObjectByType<PlantBridge>();
    }

    private void OnDisable()
    {
        SetPrompt(null);
    }

    private void Update()
    {
        current = new PumpStationView();
        if (bridge == null) bridge = FindAnyObjectByType<PlantBridge>();
        if (op == null)
        {
            var cam = Camera.main;
            if (cam != null) op = cam.GetComponent<OperatorController>();
        }
        if (op == null || bridge == null || bridge.Sim == null) { SetPrompt(null); return; }

        bool available = !op.Seated && LiftCallModel.Available(op.enabled, PauseMenu.IsOpen);
        Vector3 feet = op.FeetPosition;
        string me = LocalOperatorName();
        current = PumpStationModel.Evaluate(bridge.GetSnapshot(), RouteFrame.UnityX(feet.x), RouteFrame.UnityZ(feet.z), available, me);

        string text = current.Prompt;
        if (text != null && current.Action == PumpAction.Repair && bridge.Paused) text += " (sim paused)";
        SetPrompt(text);

        if (ScriptedInput) return;
        ProcessInput(Input.GetKeyDown(KeyCode.E), Input.GetKey(KeyCode.E), Time.unscaledTime);
    }

    /// <summary>
    /// Turns this frame's E key state into field intents against the view Update last computed: a press runs the offered action, a held
    /// key during repair sends a progress heartbeat at most every PumpStationModel.RepairHeartbeatSeconds of real (unscaled) time.
    /// Update calls this with the real keyboard; the play-mode check calls it with scripted input (ScriptedInput = true).
    /// </summary>
    public void ProcessInput(bool pressed, bool held, float realTime)
    {
        if (bridge == null) return;
        string me = LocalOperatorName();
        if (current.Action == PumpAction.Repair)
        {
            // No heartbeat while the sim clock is paused: it would queue and apply a quantum on the first tick after resume.
            // The timer is left alone, so resuming with E still held sends the next heartbeat at once.
            if (held)
            {
                if (PumpStationModel.ShouldSubmitRepair(realTime - lastRepairSubmit, bridge.Paused))
                {
                    lastRepairSubmit = realTime;
                    Submit(PlantIntent.RepairPump(PumpStationLayout.EquipmentId, me));
                }
            }
            else lastRepairSubmit = float.NegativeInfinity;
            return;
        }
        lastRepairSubmit = float.NegativeInfinity;
        if (current.Action == PumpAction.None || !pressed) return;
        switch (current.Action)
        {
            case PumpAction.Inspect: Submit(PlantIntent.InspectPump(PumpStationLayout.EquipmentId, me)); break;
            case PumpAction.Lockout: Submit(PlantIntent.LockoutPump(PumpStationLayout.EquipmentId, me)); break;
            case PumpAction.Test: Submit(PlantIntent.TestPump(PumpStationLayout.EquipmentId, me)); break;
            case PumpAction.RemoveLockout: Submit(PlantIntent.RemovePumpLockout(PumpStationLayout.EquipmentId, me)); break;
        }
    }

    private void Submit(PlantIntent intent)
    {
        bridge.SubmitIntent(intent);
        submitted++;
    }

    private void SetPrompt(string text)
    {
        if (promptBox == null)
        {
            if (text == null) return;
            var canvas = RuntimeUi.CreateCanvas("PumpPromptCanvas", 15, transform);
            canvas.GetComponent<UnityEngine.UI.GraphicRaycaster>().enabled = false;
            promptBox = RuntimeUi.MakeToast(canvas.transform, "PumpPrompt", new Vector2(0.5f, 0f), new Vector2(0f, 110f), 0f,
                ReactorSim.Ui.TextRole.Caption, TextAnchor.MiddleCenter, ThemeColors.TextBody, out promptLabel).gameObject;
        }
        if (promptBox.activeSelf != (text != null)) promptBox.SetActive(text != null);
        if (text != null && promptLabel.text != text) promptLabel.text = text;
    }
}
