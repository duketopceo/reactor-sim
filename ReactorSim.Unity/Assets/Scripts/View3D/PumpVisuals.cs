using UnityEngine;
using ReactorSim;

// Pump fault repair loop U5 (R9): what the player sees at pump A, driven from the snapshot through PumpStationModel. The pump pivot shakes
// with vibration (small deterministic offset on real time, rest pose restored when it stops), the beacon lens flashes amber from the fault
// until the repair, and the lockout tag hangs while the pump is tagged out. Visual only; nothing here feeds the sim.
// Sits on the Wing_TurbineHall root next to TurbineHallBinder (WingBuilder).
public class PumpVisuals : MonoBehaviour
{
    public PlantBridge bridge;
    public TurbineHallBinder hall;

    private Transform pump;
    private Vector3 restLocal;
    private bool shaking;

    private void Awake()
    {
        if (bridge == null) bridge = FindAnyObjectByType<PlantBridge>();
        if (hall == null) hall = GetComponent<TurbineHallBinder>();
    }

    private void OnDisable()
    {
        Restore();
    }

    private void Restore()
    {
        if (shaking && pump != null) pump.localPosition = restLocal;
        shaking = false;
    }

    private void Update()
    {
        if (hall == null || hall.PumpA == null || bridge == null || bridge.Sim == null) return;
        Apply(bridge.GetSnapshot(), Time.unscaledTime);
    }

    /// <summary>Applies one snapshot (null clears everything) at a real time in seconds.</summary>
    public void Apply(PlantSnapshot s, float time)
    {
        if (hall == null || hall.PumpA == null) return;
        if (pump != hall.PumpA)
        {
            Restore();
            pump = hall.PumpA;
            restLocal = pump.localPosition;
        }

        float amp = PumpStationModel.ShakeAmplitudeM(s);
        if (amp > 0f)
        {
            float dx, dy, dz;
            PumpStationModel.ShakeOffset(time, amp, out dx, out dy, out dz);
            pump.localPosition = restLocal + new Vector3(dx, dy, dz);
            shaking = true;
        }
        else Restore();

        SetActive(hall.PumpBeacon, PumpStationModel.BeaconOn(s) && PumpStationModel.BeaconFlashOn(time));
        SetActive(hall.PumpTag, PumpStationModel.TagVisible(s));
    }

    private static void SetActive(Transform t, bool on)
    {
        if (t != null && t.gameObject.activeSelf != on) t.gameObject.SetActive(on);
    }
}
