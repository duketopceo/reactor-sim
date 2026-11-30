using System;
using System.Collections.Generic;
using ReactorSim;
using TMPro;
using UnityEngine;

// World rework U6: binds the turbine-hall equipment (Blender/scripts/make_turbine_hall.py, placed by WingBuilder under Wing_TurbineHall)
// to the live plant. The rotor pivot turns by TurbineHallModel.RotorStepDeg (snapshot speed only, no lag added here, so a trip coasts
// down as the simulation does); each of the four plates shows TurbineHallModel.Plate text, tinted by the wall's own component status.
// Pump fault repair loop U4 also binds pump A's own pivot and its panel, beacon and lockout tag (PumpStationLayout); the beacon starts off and the tag hidden.
// The feed pumps share one group plate because the plant model has only aggregate feed readings. Bind throws InvalidOperationException
// naming the first missing pivot, plate or marker, so a broken asset fails at scene start and never leaves a dead plate.
public sealed class TurbineHallBinder : MonoBehaviour
{
    public PlantBridge bridge;

    /// <summary>How far below the plate's centre the live text is centred, in metres (the static title sits above it).</summary>
    public const float PlateTextDropM = 0.12f;
    private const float PlateTextWidthM = 1.8f, PlateTextHeightM = 0.5f, PlateTextLiftM = 0.004f;

    private Transform rotor;
    private Vector3 rotorAxis;
    private readonly Dictionary<string, TextMeshPro> texts = new Dictionary<string, TextMeshPro>();
    private readonly Dictionary<string, string> shown = new Dictionary<string, string>();
    private readonly Dictionary<string, PlantWallMapModel.Status> shownStatus = new Dictionary<string, PlantWallMapModel.Status>();

    private Transform pumpA, pumpPanel, pumpBeacon, pumpTag;

    public Transform Rotor { get { return rotor; } }
    /// <summary>Pump fault repair loop U4: pump A's motor and casing, split from the feed group so U5 can shake them.</summary>
    public Transform PumpA { get { return pumpA; } }
    public Transform PumpPanel { get { return pumpPanel; } }
    /// <summary>Amber beacon lens pivot; the binder leaves it inactive (off) until the pump station lights it.</summary>
    public Transform PumpBeacon { get { return pumpBeacon; } }
    /// <summary>Lockout tag pivot; the binder leaves it inactive (hidden) until the pump is locked out.</summary>
    public Transform PumpTag { get { return pumpTag; } }
    public int PlateCount { get { return texts.Count; } }
    public string PlateText(string equipmentId)
    {
        TextMeshPro t;
        return equipmentId != null && texts.TryGetValue(equipmentId, out t) ? t.text : null;
    }

    private void Awake()
    {
        if (bridge == null) bridge = FindAnyObjectByType<PlantBridge>();
        Bind();
    }

    /// <summary>Finds the rotor, its axis marker and every plate under this root; creates the live text on each plate. Throws when anything is missing.</summary>
    public void Bind()
    {
        foreach (var t in texts.Values) if (t != null) Destroy(t.gameObject);
        texts.Clear();
        shown.Clear();
        shownStatus.Clear();
        var byName = new Dictionary<string, Transform>();
        foreach (Transform t in GetComponentsInChildren<Transform>(true)) if (!byName.ContainsKey(t.name)) byName[t.name] = t;

        rotor = Need(byName, TurbineHallModel.RotorPivot);
        Transform marker = Need(byName, TurbineHallModel.RotorAxisMarker);
        // The marker's offset from the pivot survives the FBX coordinate-system conversion (the other rotors use the same rule).
        Vector3 axis = marker.localPosition;
        if (!(axis.sqrMagnitude > 1e-8f) || float.IsNaN(axis.x + axis.y + axis.z) || float.IsInfinity(axis.x + axis.y + axis.z))
            throw new InvalidOperationException("Rotor axis marker " + marker.name + " has no usable offset from " + rotor.name);
        rotorAxis = axis.normalized;

        foreach (string id in TurbineHallModel.EquipmentIds)
        {
            Need(byName, TurbineHallModel.EquipmentPivot(id));
            Transform plate = Need(byName, TurbineHallModel.PlatePivot(id));
            Transform face = Need(byName, TurbineHallModel.PlateTextMarker(id));
            texts[id] = MakeText(id, plate, face);
        }

        pumpA = Need(byName, PumpStationLayout.PumpPivot);
        pumpPanel = Need(byName, PumpStationLayout.PanelPivot);
        pumpBeacon = Need(byName, PumpStationLayout.BeaconPivot);
        pumpTag = Need(byName, PumpStationLayout.TagPivot);
        pumpBeacon.gameObject.SetActive(false);
        pumpTag.gameObject.SetActive(false);
    }

    private static Transform Need(Dictionary<string, Transform> byName, string name)
    {
        Transform t;
        if (!byName.TryGetValue(name, out t))
            throw new InvalidOperationException("Turbine hall: " + name + " is missing from Wing_TurbineHall (rebuild the wing; check TurbineHall.fbx is synced)");
        return t;
    }

    private static TextMeshPro MakeText(string id, Transform plate, Transform face)
    {
        Vector3 normal = face.position - plate.position;
        if (normal.sqrMagnitude < 1e-8f)
            throw new InvalidOperationException("Turbine hall: plate " + plate.name + " has no front-face offset, so its text cannot be oriented");
        normal.Normalize();
        var go = new GameObject("LiveReadout_" + id);
        go.layer = plate.gameObject.layer;
        go.transform.SetParent(plate, false);
        go.transform.position = face.position - Vector3.up * PlateTextDropM + normal * PlateTextLiftM;
        // TextMeshPro text reads from its -Z side, so it looks away from the viewer along +Z.
        go.transform.rotation = Quaternion.LookRotation(-normal, Vector3.up);
        var text = go.AddComponent<TextMeshPro>();
        text.enableAutoSizing = true;
        text.fontSizeMin = 0.05f;
        text.fontSizeMax = 1.0f;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.NoWrap;   // each readout line is explicit; auto-size fits the longest to the plate
        text.lineSpacing = -10f;
        text.color = ThemeColors.TextBody;
        text.rectTransform.sizeDelta = new Vector2(PlateTextWidthM, PlateTextHeightM);
        text.text = "N/M";
        return text;
    }

    private void Update()
    {
        if (bridge == null || bridge.Sim == null) return;
        Apply(bridge.GetSnapshot(), Time.deltaTime);
    }

    /// <summary>Turns the rotor and refreshes every plate from one snapshot (null shows N/M everywhere and stops the rotor).</summary>
    public void Apply(PlantSnapshot s, float deltaTime)
    {
        if (rotor == null) throw new InvalidOperationException("TurbineHallBinder.Apply before Bind");
        float step = TurbineHallModel.RotorStepDeg(s, deltaTime);
        if (step != 0f) rotor.Rotate(rotorAxis, step, Space.Self);
        foreach (var kv in texts)
        {
            string line = TurbineHallModel.Plate(kv.Key, s);
            string previous;
            if (!shown.TryGetValue(kv.Key, out previous) || previous != line)
            {
                kv.Value.text = line;
                shown[kv.Key] = line;
            }
            PlantWallMapModel.Status status = TurbineHallModel.PlateStatus(kv.Key, s);
            PlantWallMapModel.Status previousStatus;
            if (!shownStatus.TryGetValue(kv.Key, out previousStatus) || previousStatus != status)
            {
                kv.Value.color = StatusColour(status);
                shownStatus[kv.Key] = status;
            }
        }
    }

    private static Color StatusColour(PlantWallMapModel.Status status)
    {
        switch (status)
        {
            case PlantWallMapModel.Status.Normal: return ThemeColors.StatusOk;
            case PlantWallMapModel.Status.Warning: return ThemeColors.StatusCaution;
            case PlantWallMapModel.Status.Alarm: return ThemeColors.StatusCritical;
            case PlantWallMapModel.Status.Offline: return ThemeColors.StatusNormal;
            default: return ThemeColors.TextDim;
        }
    }
}
