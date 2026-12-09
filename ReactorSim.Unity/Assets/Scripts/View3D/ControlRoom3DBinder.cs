using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using TMPro;
using ReactorSim;
using ReactorSim.Controls;
using ReactorSim.Instruments;
using ReactorSim.View3D;

// Phase 2 diegetic 3D control-room binder: binds Blender pivots (BIND gauges/bars/lamps, INT controls)
// to PlantSnapshot fields and PlantIntent submissions via PlantBridge.
//  - gauges and bars glide between the last two sim snapshots using the clock's tick fraction
//  - INT_* controls are continuous drags / buttons parsed from the pivot name (PivotNameParser)
//  - hover shows the control name, its plant value and any queued (not yet applied) target
// Attach to the ControlRoom prefab instance placed in Bootstrap.unity.
public class ControlRoom3DBinder : MonoBehaviour
{
    // Kit axes in Unity. Blender's FBX export converts axes only at the room root, so every kit keeps its Blender
    // local frame (X across the face, Y out of the face toward the operator, Z up the face). In Unity that is:
    public static readonly Vector3 KitFaceNormal = Vector3.up;     // needles and knobs turn about it; buttons press along -it
    public static readonly Vector3 KitFaceUp = Vector3.forward;    // edgewise bars slide along it
    /// <summary>The face's right as the operator sees it (looking down -KitFaceNormal with KitFaceUp up): derived, not assumed.</summary>
    public static readonly Vector3 KitFaceRight = Vector3.Cross(KitFaceUp, -KitFaceNormal);
    public static readonly Vector3 KitAcross = Vector3.right;      // rod-bank levers pitch about it

    public PlantBridge bridge;

    private const string Issuer = "diegetic";
    private const float SubmitIntervalSeconds = 0.1f;
    private const float ScramCoverSeconds = 3f;

    private sealed class GaugeBinding
    {
        public Transform Pivot;
        public GaugeSource Source;
        public bool IsBar;
        public float Travel;
        public float RestAlong;   // authored rest position along KitFaceUp (mid-travel)
    }

    private sealed class CounterBinding
    {
        public Transform Pivot;
        public GaugeSource Source;
        public TextMeshPro Text;
        public string Shown = "";
        public long RawBits;       // bit pattern of the last value formatted (exact compare, NaN-safe)
        public bool HasRaw;
    }

    // One BIND_LAMP_ tile group with its lamp name resolved once at bind time.
    private sealed class LampTile
    {
        public string Key;                 // BIND_LAMP_<name>
        public string Name;                // <name>
        public bool Known;                 // LampPredicates.Has(Name)
        public bool IsMode;
        public LampStyle Style;
        public List<Renderer> Renderers;
        public int Shown;                  // last state written (0 = nothing yet), see LampCode
    }

    private sealed class ControlState
    {
        public DiegeticInteractable Interactable;
        public ControlSpec Spec;
        public Vector3 BasePos;
        public Quaternion BaseRot;
        public float ShownFrac = -1f;
        public float PressedUntil;
        // Kit auxiliary cover pivot (PART_Guard / PART_ScramCover), a sibling of the INT_ pivot; null when absent.
        public Transform AuxPivot;
        public Quaternion AuxRest;
        public float AuxFrac = -1f;
    }

    private sealed class Pending
    {
        public double Value;
        public double SimSecondsAtSubmit;
    }

    private readonly List<GaugeBinding> gauges = new List<GaugeBinding>();
    private readonly List<CounterBinding> counters = new List<CounterBinding>();
    private readonly AlarmTracker alarms = new AlarmTracker();
    private static readonly string[] AlarmLamps = new List<string>(LampPredicates.AlarmNames).ToArray();
    private PlantSnapshot alarmSnap;
    private LampContext alarmCtx;
    private System.Func<string, bool> alarmRaised;
    private readonly Dictionary<string, int> lastDetent = new Dictionary<string, int>();
    private readonly Dictionary<string, List<Renderer>> lampTiles =
        new Dictionary<string, List<Renderer>>(System.StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> lampRowIds =
        new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, float> lampFlashUntil =
        new Dictionary<string, float>(System.StringComparer.OrdinalIgnoreCase);
    private readonly List<ControlState> controls = new List<ControlState>();
    private readonly Dictionary<string, Pending> pending = new Dictionary<string, Pending>();
    private readonly Dictionary<string, double> lastSubmitted = new Dictionary<string, double>();
    private readonly Dictionary<string, float> lastSubmitTime = new Dictionary<string, float>();
    private readonly Dictionary<string, double> dragStartFrac = new Dictionary<string, double>();
    private readonly Dictionary<string, double> dragStartValue = new Dictionary<string, double>();
    private readonly Dictionary<string, Pending> preDragPending = new Dictionary<string, Pending>();
    private DiegeticInteractable highlighted;
    private readonly List<Renderer> highlightRenderers = new List<Renderer>();
    private string readoutOverride;
    private float readoutOverrideUntil;
    private MaterialPropertyBlock mpb;
    private readonly List<LampTile> lampList = new List<LampTile>();
    private static int emissionColorId;

    private PlantSnapshot prevSnap;
    private PlantSnapshot curSnap;

    private string actionText = "";
    private float actionUntil;
    private float scramArmedUntil;
    private GameObject readoutBox, noticeBox;
    private TMPro.TMP_Text readoutLabel, noticeLabel;

    private void Awake()
    {
        mpb = new MaterialPropertyBlock();
        emissionColorId = Shader.PropertyToID("_EmissionColor");
        if (bridge == null)
            bridge = FindAnyObjectByType<PlantBridge>();
        BindStrips();
        if (bridge == null) return;

        BindGauges();
        BindLamps();
        BindLeds();
    }

    // ---- accent strips (control-room polish U2, KTD2) ------------------------------------------------------
    // The builder bakes the window and desk strip emission at gain 1.0, the no-post value. The binder keeps one runtime copy per strip material
    // (never the scene's shared asset) and rewrites its emission on a tier change: DisplayGlow's strip target with post-processing, 1.0 without.
    private sealed class StripGroup
    {
        public Material Material;
        public Color Hue;
        public GlowClass Glow;
    }

    private readonly List<StripGroup> strips = new List<StripGroup>();
    private int stripState = -1;   // 0 no post, 1 post

    private void BindStrips()
    {
        strips.Clear();
        stripState = -1;
        var bySource = new Dictionary<Material, StripGroup>();
        foreach (var r in GetComponentsInChildren<Renderer>(true))
        {
            string n = r.gameObject.name;
            bool window = n.StartsWith("Window_Strip");
            bool desk = n.StartsWith("DeskEdge_");
            if (!window && !desk) continue;
            Material src = r.sharedMaterial;
            if (src == null) continue;
            StripGroup g;
            if (!bySource.TryGetValue(src, out g))
            {
                g = new StripGroup
                {
                    Material = new Material(src) { name = src.name + "_Runtime" },
                    Hue = ThemeColors.ToColor(window ? RoomLighting.WindowStripColor : RoomLighting.DeskStripColor),
                    Glow = window ? GlowClass.WindowStrip : GlowClass.DeskStrip
                };
                bySource[src] = g;
                strips.Add(g);
            }
            r.sharedMaterial = g.Material;
        }
    }

    /// <summary>Applies the active tier's strip gain; Update calls it, and a render tool calls it after switching quality level in the same frame.</summary>
    public void RefreshStrips()
    {
        bool post = CameraSetup.SupportsPost;
        int state = post ? 1 : 0;
        if (state == stripState) return;
        stripState = state;
        for (int i = 0; i < strips.Count; i++)
            strips[i].Material.SetColor(emissionColorId, strips[i].Hue * DisplayGlow.GainF(strips[i].Glow, post));
    }

    // ---- LEDs (control-room polish U3; the honesty rule is LedSource) ----------------------------------------
    // Panel link rows (LedLink_<section>_<panel> green, LedLinkAmber_<section>_<panel> amber) are Bound to the snapshot being present and to
    // that panel's lamps (PanelLamps): green while no alarm lamp on the panel is lit, amber while one is. Monitor
    // power LEDs (<CTL>_PowerLED) are Bound to their page: lit for a live CRT_ page, dark for a standby face. Emission rides DisplayGlow's gain.
    private static readonly Color LedGreen = ThemeColors.ToColor(RoomLighting.LedGreen);
    private static readonly Color LedAmber = ThemeColors.ToColor(RoomLighting.LedAmber);

    private sealed class PowerLed
    {
        public Renderer Renderer;
        public CrtScreenRenderer Page;   // the monitor's page renderer; null when the row has none
    }

    private sealed class LinkLed
    {
        public Renderer Renderer;
        public int Panel;   // index into panelLamps; -1 for a mesh whose suffix is no layout panel (left dark)
    }

    private const string LinkGreenPrefix = "LedLink_", LinkAmberPrefix = "LedLinkAmber_";
    private readonly List<LinkLed> linkGreen = new List<LinkLed>();
    private readonly List<LinkLed> linkAmber = new List<LinkLed>();
    private PanelLamps panelLamps;
    private readonly HashSet<string> unknownPanelsLogged = new HashSet<string>();
    private readonly List<PowerLed> powerLeds = new List<PowerLed>();
    private long ledState = -1;   // bit 0 snapshot present, bit 1 post-processing tier, bits 2.. panels with an alarm lamp lit

    private void BindLeds()
    {
        linkGreen.Clear(); linkAmber.Clear(); powerLeds.Clear();
        panelLamps = PanelLamps.Build(RuntimeInventoryStore.Inventory);
        foreach (var r in GetComponentsInChildren<Renderer>(true))
        {
            string n = r.gameObject.name;
            if (n.StartsWith(LinkGreenPrefix, System.StringComparison.Ordinal)) linkGreen.Add(NewLinkLed(r, n.Substring(LinkGreenPrefix.Length)));
            else if (n.StartsWith(LinkAmberPrefix, System.StringComparison.Ordinal)) linkAmber.Add(NewLinkLed(r, n.Substring(LinkAmberPrefix.Length)));
            else if (n.EndsWith("_PowerLED"))
            {
                Transform ctl = r.transform;
                while (ctl != null && !ctl.name.StartsWith("CTL_")) ctl = ctl.parent;
                powerLeds.Add(new PowerLed { Renderer = r, Page = ctl != null ? ctl.GetComponentInChildren<CrtScreenRenderer>(true) : null });
            }
        }
    }

    private LinkLed NewLinkLed(Renderer r, string panelKey)
    {
        int panel = panelLamps.TryIndexOf(panelKey);
        if (panel < 0 && unknownPanelsLogged.Add(panelKey))
            Debug.LogWarning("[ControlRoom3DBinder] link LED '" + r.gameObject.name + "' names no layout panel ('" + panelKey + "'); it stays dark");
        return new LinkLed { Renderer = r, Panel = panel };
    }

    private static bool IsLivePage(CrtScreenRenderer page)
    {
        return page != null && !page.screenName.StartsWith("STANDBY");
    }

    /// <summary>Number of panel link LED renderers bound (green, amber) and monitor power LEDs; the checks read it.</summary>
    public int LedCount { get { return linkGreen.Count + linkAmber.Count + powerLeds.Count; } }

    // LED emission rides on shared materials, never on per-renderer property blocks: a property block takes a renderer out of the SRP batcher, and
    // forty-odd LED renderers did exactly that to the top and stand views' batch counts. Each LED class keeps one lit and one dark material; a state
    // change swaps the shared reference and, on a tier change, rewrites the lit colour at the new gain.
    private Material ledGreenLit, ledGreenDark, ledAmberLit, ledAmberDark, ledPowerLit, ledPowerDark;

    private static Material LedMaterial(Renderer src, string name)
    {
        var m = new Material(src.sharedMaterial) { name = name };
        return m;
    }

    private void BuildLedMaterials()
    {
        if (ledGreenLit == null && linkGreen.Count > 0) { ledGreenLit = LedMaterial(linkGreen[0].Renderer, "LedLinkGreen_Lit"); ledGreenDark = LedMaterial(linkGreen[0].Renderer, "LedLinkGreen_Dark"); }
        if (ledAmberLit == null && linkAmber.Count > 0) { ledAmberLit = LedMaterial(linkAmber[0].Renderer, "LedLinkAmber_Lit"); ledAmberDark = LedMaterial(linkAmber[0].Renderer, "LedLinkAmber_Dark"); }
        if (ledPowerLit == null && powerLeds.Count > 0) { ledPowerLit = LedMaterial(powerLeds[0].Renderer, "LedPower_Lit"); ledPowerDark = LedMaterial(powerLeds[0].Renderer, "LedPower_Dark"); }
    }

    private void OnDestroy()
    {
        DestroyMaterial(ref ledGreenLit); DestroyMaterial(ref ledGreenDark);
        DestroyMaterial(ref ledAmberLit); DestroyMaterial(ref ledAmberDark);
        DestroyMaterial(ref ledPowerLit); DestroyMaterial(ref ledPowerDark);
        for (int i = 0; i < strips.Count; i++) { var m = strips[i].Material; DestroyMaterial(ref m); }
        strips.Clear();
    }

    // The LED materials are per-binder runtime copies (new Material in LedMaterial), so they leak across scene loads unless destroyed with the binder.
    private static void DestroyMaterial(ref Material m)
    {
        if (m == null) return;
        if (Application.isPlaying) Destroy(m); else DestroyImmediate(m);
        m = null;
    }

    private static void ColourLed(Material lit, Material dark, Color colour, GlowClass glow, bool post)
    {
        if (lit != null) lit.SetColor(emissionColorId, colour * DisplayGlow.GainF(glow, post));
        if (dark != null) dark.SetColor(emissionColorId, Color.black);
    }

    private static void ShowLed(Renderer r, bool lit, Material litMat, Material darkMat)
    {
        if (r == null || litMat == null) return;
        r.sharedMaterial = lit ? litMat : darkMat;
    }

    private bool[] panelAlarm = new bool[0];

    /// <summary>Whether any alarm lamp on the panel (key section_panel) was lit at the last LED update.</summary>
    public bool PanelInAlarm(string panelKey)
    {
        int i = panelLamps != null ? panelLamps.TryIndexOf(panelKey) : -1;
        return i >= 0 && i < panelAlarm.Length && panelAlarm[i];
    }

    private void ShowLinkLed(LinkLed led, bool snapshotPresent, bool amberRow, Material litMat, Material darkMat)
    {
        bool alarm = led.Panel >= 0 && led.Panel < panelAlarm.Length && panelAlarm[led.Panel];
        bool lit = led.Panel >= 0 && LedSource.LinkRowLit(snapshotPresent, alarm, amberRow);   // an unknown panel stays dark
        ShowLed(led.Renderer, lit, litMat, darkMat);
    }

    private void UpdateLeds(bool snapshotPresent, PlantSnapshot snapshot)
    {
        if (panelLamps == null) return;
        bool post = CameraSetup.SupportsPost;
        if (panelAlarm.Length != panelLamps.Count) panelAlarm = new bool[panelLamps.Count];
        long mask = 0;
        if (snapshotPresent)
        {
            var ctx = CurrentLampContext();
            for (int i = 0; i < panelAlarm.Length; i++)
            {
                panelAlarm[i] = panelLamps.AnyAlarm(i, snapshot, ctx);
                if (panelAlarm[i]) mask |= 1L << (i + 2);
            }
        }
        else System.Array.Clear(panelAlarm, 0, panelAlarm.Length);
        long state = (snapshotPresent ? 1 : 0) | (post ? 2 : 0) | mask;
        if (state == ledState) return;
        ledState = state;
        BuildLedMaterials();
        ColourLed(ledGreenLit, ledGreenDark, LedGreen, GlowClass.LedRow, post);
        ColourLed(ledAmberLit, ledAmberDark, LedAmber, GlowClass.LedRow, post);
        ColourLed(ledPowerLit, ledPowerDark, LedGreen, GlowClass.MonitorPowerLed, post);
        for (int i = 0; i < linkGreen.Count; i++) ShowLinkLed(linkGreen[i], snapshotPresent, false, ledGreenLit, ledGreenDark);
        for (int i = 0; i < linkAmber.Count; i++) ShowLinkLed(linkAmber[i], snapshotPresent, true, ledAmberLit, ledAmberDark);
        for (int i = 0; i < powerLeds.Count; i++)
        {
            bool page = IsLivePage(powerLeds[i].Page);
            ShowLed(powerLeds[i].Renderer, LedSource.MonitorPowerLit(page, snapshotPresent, false, !page), ledPowerLit, ledPowerDark);
        }
    }

    // ---- binding -------------------------------------------------------------------------------------------

    private void BindGauges()
    {
        foreach (var t in GetComponentsInChildren<Transform>(true))
        {
            string n = t.name;
            bool gauge = n.StartsWith("BIND_GAUGE_");
            bool bar = n.StartsWith("BIND_BAR_");
            if (!gauge && !bar) continue;
            GaugeSource src;
            if (!GaugeSources.TryResolve(n, out src))
            {
                Debug.LogWarning("[ControlRoom3DBinder] no value source for " + n);
                continue;
            }
            if (gauge && CounterDisplay.IsCounterPivot(t))
            {
                // K04 seven-segment counter: nothing under the pivot to rotate, so the value is drawn as digits.
                counters.Add(new CounterBinding { Pivot = t, Source = src, Text = CounterDisplay.Attach(t) });
                continue;
            }
            if (gauge) GaugeNumerals.Attach(t, src);   // circular dials get min / mid / max numerals and the unit
            else GaugeNumerals.AttachBar(t, src, GaugeGeometry.TravelM(src.Name));   // bars get min / max numerals and the unit
            gauges.Add(new GaugeBinding
            {
                Pivot = t,
                Source = src,
                IsBar = bar,
                Travel = GaugeGeometry.TravelM(src.Name),
                RestAlong = Vector3.Dot(t.localPosition, KitFaceUp)
            });
        }
    }

    private void BindLamps()
    {
        foreach (var t in GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("BIND_LAMP_")) continue;
            var r = t.GetComponent<Renderer>();
            if (r == null) continue;
            List<Renderer> list;
            if (!lampTiles.TryGetValue(t.name, out list))
            {
                list = new List<Renderer>();
                lampTiles[t.name] = list;
            }
            list.Add(r);
            if (!lampRowIds.ContainsKey(t.name))
            {
                // The tile's inventory row: its CTL_<row id> ancestor.
                for (var a = t.parent; a != null; a = a.parent)
                    if (a.name.StartsWith("CTL_")) { lampRowIds[t.name] = a.name.Substring(4); break; }
            }
        }
        lampList.Clear();
        foreach (var kv in lampTiles)
        {
            string name = kv.Key.Substring("BIND_LAMP_".Length);
            bool known = LampPredicates.Has(name);
            lampList.Add(new LampTile
            {
                Key = kv.Key,
                Name = name,
                Known = known,
                IsMode = name == "MODE",
                Style = known ? LampPredicates.Style(name) : LampStyle.AmberSteady,
                Renderers = kv.Value
            });
        }
    }

    /// <summary>Called by each DiegeticInteractable once its pivot name parsed as a control.</summary>
    public void Register(DiegeticInteractable inter)
    {
        if (inter == null || inter.Spec == null) return;
        var state = new ControlState
        {
            Interactable = inter,
            Spec = inter.Spec,
            BasePos = inter.transform.localPosition,
            BaseRot = inter.transform.localRotation
        };
        state.AuxPivot = FindAuxPivot(inter.transform);
        if (state.AuxPivot != null) state.AuxRest = state.AuxPivot.localRotation;
        controls.Add(state);
    }

    // The kit's auxiliary cover pivot (PART_Guard on guarded buttons, PART_ScramCover on the SCRAM button),
    // authored as a sibling of the INT_ pivot under the CTL_ root so it never inherits press motion.
    private static Transform FindAuxPivot(Transform pivot)
    {
        Transform root = pivot;
        while (root != null && !root.name.StartsWith("CTL_")) root = root.parent;
        if (root == null) root = pivot.parent;
        if (root == null) return null;
        foreach (Transform c in root.GetComponentsInChildren<Transform>(true))
        {
            if (c == pivot || c.IsChildOf(pivot)) continue;
            string n = c.name;
            if (n.EndsWith("_PART_Guard", System.StringComparison.OrdinalIgnoreCase)
                || n.EndsWith("_PART_ScramCover", System.StringComparison.OrdinalIgnoreCase))
                return c;
        }
        return null;
    }

    // ---- per frame -----------------------------------------------------------------------------------------

    private void Update()
    {
        RefreshStrips();
        if (bridge == null || bridge.Sim == null) { UpdateLeds(false, null); return; }
        var s = bridge.GetSnapshot();
        UpdateLeds(s != null, s);
        if (s == null) return;
        if (curSnap == null) { curSnap = s; prevSnap = s; }
        else if (s.SimSeconds != curSnap.SimSeconds) { prevSnap = curSnap; curSnap = s; }

        ExpirePending(s);
        UpdateHud();
        UpdateHoverHighlight();
        UpdateGauges();
        UpdateCounters();
        UpdateLamps(s);
        UpdateControlVisuals(s);
    }

    private void UpdateGauges()
    {
        double f = bridge.TickFraction;
        for (int i = 0; i < gauges.Count; i++)
        {
            var g = gauges[i];
            if (g.Pivot == null) continue;
            double v = NeedleMath.Interpolate(g.Source.Select(prevSnap), g.Source.Select(curSnap), f);
            float frac = (float)NeedleMath.Fraction(v, g.Source.Min, g.Source.Max);
            if (g.IsBar) SlidePivot(g, frac);
            // Clockwise as seen from the operator (looking down -KitFaceNormal): frac 0 lower-left, 1 lower-right.
            else g.Pivot.localRotation = Quaternion.AngleAxis(GaugeGeometry.NeedleDeg(frac), KitFaceNormal);
        }
    }

    private void UpdateCounters()
    {
        for (int i = 0; i < counters.Count; i++)
        {
            var c = counters[i];
            if (c.Text == null) continue;
            double raw = c.Source.Select(curSnap);
            long bits = System.BitConverter.DoubleToInt64Bits(raw);
            if (c.HasRaw && bits == c.RawBits) continue;   // same value as last formatted: same digits
            c.RawBits = bits;
            c.HasRaw = true;
            string text = CounterText.Format(raw);
            if (text == c.Shown) continue;
            c.Shown = text;
            c.Text.text = text;
        }
    }

    /// <summary>The digits a counter pivot currently shows (round-trip and layout checks), or null when it is not a counter.</summary>
    public string CounterTextOf(Transform pivot)
    {
        for (int i = 0; i < counters.Count; i++)
            if (counters[i].Pivot == pivot) return counters[i].Shown;
        return null;
    }

    private static void SlidePivot(GaugeBinding g, float frac)
    {
        // Per-row travel (GaugeGeometry.TravelM), centred on the pivot's authored rest position.
        var p = g.Pivot.localPosition;
        float along = GaugeGeometry.BarY(g.RestAlong, g.Travel, frac);
        g.Pivot.localPosition = p + KitFaceUp * (along - Vector3.Dot(p, KitFaceUp));
    }

    // MODE lights for a few seconds after the operating mode changes (a single sim tick is too short to see).
    private const float ModeLampSeconds = 6f;
    private float modeLitUntil;

    private bool lampPost;
    private bool lampPostSeen;

    private void UpdateLamps(PlantSnapshot s)
    {
        bool post = CameraSetup.SupportsPost;
        if (!lampPostSeen || post != lampPost)
        {
            lampPostSeen = true;
            lampPost = post;
            for (int i = 0; i < lampList.Count; i++) lampList[i].Shown = 0;   // rewrite every tile at the new tier's gain
        }
        var ctx = CurrentLampContext();
        if (LampPredicates.Evaluate("MODE", s, ctx)) modeLitUntil = Time.time + ModeLampSeconds;
        // Annunciator acknowledge (U17): raised alarms flash until AcknowledgeAlarms, hold steady after, clear with the condition.
        alarmSnap = s;
        alarmCtx = ctx;
        if (alarmRaised == null) alarmRaised = n => LampPredicates.Evaluate(n, alarmSnap, alarmCtx);
        alarms.Update(AlarmLamps, alarmRaised, s.AlarmAckSeq);
        bool anyFlash = lampFlashUntil.Count > 0;
        for (int i = 0; i < lampList.Count; i++)
        {
            var tile = lampList[i];
            // U14 "find it": a located tile overrides its normal state for a few seconds.
            float until;
            if (anyFlash && lampFlashUntil.TryGetValue(tile.Key, out until) && Time.time < until)
            {
                bool hi = Mathf.Repeat(Time.time, 0.5f) < 0.25f;
                var fc = hi ? new Color(0.6f, 0.95f, 1f, 1f) : LampOff;
                SetLampRaw(tile, hi ? CodeFindHigh : CodeFindLow, fc, hi ? fc * 3f : Color.black);
                continue;
            }
            if (!tile.Known) continue;
            bool on = tile.IsMode ? Time.time < modeLitUntil : LampPredicates.Evaluate(tile.Name, s, ctx);
            SetLamp(tile, on, on && alarms.StateOf(tile.Name) == AlarmState.Unacked);
        }
    }

    /// <summary>Lamp inputs as UpdateLamps builds them (the tablet's alarm page evaluates the same predicates).</summary>
    public LampContext CurrentLampContext()
    {
        return new LampContext
        {
            ShortPeriodSeconds = bridge != null && bridge.Clock != null ? bridge.Clock.Tuning.AutoSlowPeriodSeconds : 60.0,
            ClockPausedOrFrozen = bridge != null && bridge.Clock != null && (bridge.Clock.Paused || bridge.Clock.Frozen),
            Previous = prevSnap
        };
    }

    /// <summary>Lamp names (without BIND_LAMP_) that have a tile in the room.</summary>
    public IEnumerable<string> LampTileNames()
    {
        foreach (var k in lampTiles.Keys) yield return k.Substring("BIND_LAMP_".Length);
    }

    /// <summary>Inventory row id of a lamp's tile (its CTL_ parent), or empty.</summary>
    public string LampRowId(string lampName)
    {
        string id;
        return lampRowIds.TryGetValue("BIND_LAMP_" + lampName, out id) ? id : "";
    }

    /// <summary>World centre of a lamp's tile; false when the room has no tile for it.</summary>
    public bool TryGetLampPoint(string lampName, out Vector3 point)
    {
        point = Vector3.zero;
        List<Renderer> list;
        if (!lampTiles.TryGetValue("BIND_LAMP_" + lampName, out list) || list.Count == 0 || list[0] == null) return false;
        point = list[0].bounds.center;
        return true;
    }

    /// <summary>Makes a lamp's tile blink cyan for a few seconds regardless of its state (U14 find-it).</summary>
    public void FlashLamp(string lampName, float seconds)
    {
        lampFlashUntil["BIND_LAMP_" + lampName] = Time.time + seconds;
    }

    private static readonly Color LampOff = new Color(0.12f, 0.08f, 0.05f, 1f);
    private static readonly Color LampAmber = ThemeColors.ToColor(RoomLighting.LampAmber);
    private static readonly Color LampRed = ThemeColors.ToColor(RoomLighting.LampRed);
    private static readonly Color LampGreen = ThemeColors.ToColor(RoomLighting.LampGreen);

    /// <summary>Acknowledge state of an alarm lamp (name without BIND_LAMP_): Clear, Unacked (flashing) or Acked (steady).</summary>
    public AlarmState AlarmStateOf(string lampName)
    {
        return alarms.StateOf(lampName);
    }

    /// <summary>True while any alarm is raised and unacknowledged.</summary>
    public bool AnyAlarmUnacked { get { return alarms.AnyUnacked; } }

    /// <summary>Running count of annunciator alarms that became new and unacknowledged (the chime watches it).</summary>
    public int AlarmRaiseCount { get { return alarms.RaisedCount; } }

    /// <summary>True once the annunciator has run its first update (alarms already showing then are not new).</summary>
    public bool AlarmsSeeded { get { return alarms.Seeded; } }

    // flash: the tile pulses (every colour, so a flashing amber tile is not just a lit one); otherwise it holds steady.
    // The colours are a pure function of (tile style, state code), so a tile whose code did not change since the
    // last write keeps its property block untouched. Codes: off, on steady, on at the low flash phase, find-it phases.
    private const int CodeOff = 1, CodeOn = 2, CodeOnDim = 3, CodeFindHigh = 4, CodeFindLow = 5;

    private void SetLamp(LampTile tile, bool on, bool flash)
    {
        var style = tile.Style;
        Color baseColor = style == LampStyle.GreenSteady ? LampGreen
            : (style == LampStyle.RedFlash || style == LampStyle.RedSteady) ? LampRed : LampAmber;
        float pulse = 1f;
        if (flash) pulse = Mathf.Repeat(Time.time, 0.5f) < 0.25f ? 1f : 0.2f;
        int code = !on ? CodeOff : (pulse < 1f ? CodeOnDim : CodeOn);
        if (tile.Shown == code) return;
        Color c = on ? baseColor * pulse : LampOff;
        c.a = 1f;
        // Tile emission is DisplayGlow's annunciator gain: 2.2 on post tiers (the lit tile blooms), exactly 1 below, so hue holds on every tier.
        Color emission = on ? baseColor * (DisplayGlow.GainF(GlowClass.AnnunciatorTile, lampPost) * pulse) : Color.black;
        SetLampRaw(tile, code, c, emission);
    }

    private void SetLampRaw(LampTile tile, int code, Color c, Color emission)
    {
        if (tile.Shown == code) return;
        tile.Shown = code;
        var list = tile.Renderers;
        c.a = 1f;
        for (int i = 0; i < list.Count; i++)
        {
            var r = list[i];
            if (r == null) continue;
            r.GetPropertyBlock(mpb);
            MaterialTint.Set(mpb, c);
            mpb.SetColor(emissionColorId, emission);
            r.SetPropertyBlock(mpb);
        }
    }

    private void UpdateControlVisuals(PlantSnapshot s)
    {
        float dt = Time.deltaTime;
        for (int i = 0; i < controls.Count; i++)
        {
            var c = controls[i];
            if (c.Interactable == null) continue;
            var t = c.Interactable.transform;
            if (c.Spec.Style == ControlStyle.Dial)
            {
                double v = ShownValue(c.Spec, s);
                float target = (float)DragMapper.FractionFromValue(c.Spec, v);
                c.ShownFrac = c.ShownFrac < 0f ? target : Mathf.Lerp(c.ShownFrac, target, 1f - Mathf.Exp(-14f * dt));
                // ANIM table (Blender lib_common): knob sweep +-150 deg about the face normal (clockwise to raise),
                // rod-bank lever sweep +-40 deg about the across-the-face axis.
                if (c.Spec.IsRodBank)
                    t.localRotation = c.BaseRot * Quaternion.AngleAxis(Mathf.Lerp(-40f, 40f, c.ShownFrac), KitAcross);
                else
                    t.localRotation = c.BaseRot * Quaternion.AngleAxis(-Mathf.Lerp(-150f, 150f, c.ShownFrac), KitFaceNormal);
            }
            else
            {
                bool down = Time.time < c.PressedUntil || ButtonOn(c.Spec, s);
                float target = down ? 1f : 0f;
                c.ShownFrac = c.ShownFrac < 0f ? target : Mathf.Lerp(c.ShownFrac, target, 1f - Mathf.Exp(-20f * dt));
                // Plunger: 0 .. 0.025 m into the face.
                t.localPosition = c.BasePos - KitFaceNormal * (0.025f * c.ShownFrac);
            }
            if (c.AuxPivot != null)
            {
                // Blender pose_aux_deg -100 about the across-face axis swings the cover toward the operator
                // (verified against the imported FBX: AngleAxis(-100, local X) moves the cover's free edge +face-normal).
                bool scramCover = c.AuxPivot.name.EndsWith("_PART_ScramCover", System.StringComparison.OrdinalIgnoreCase);
                bool open = scramCover
                    ? c.Spec.Kind == IntentKind.Scram && Time.time < scramArmedUntil
                    : c.Interactable != null && c.Interactable.GuardOpen;
                float at = open ? 1f : 0f;
                c.AuxFrac = c.AuxFrac < 0f ? at : Mathf.Lerp(c.AuxFrac, at, 1f - Mathf.Exp(-10f * dt));
                c.AuxPivot.localRotation = c.AuxRest * Quaternion.AngleAxis(-100f * c.AuxFrac, KitAcross);
            }
        }
    }

    // ---- control state -------------------------------------------------------------------------------------

    /// <summary>Transient plunger travel for a rejected press: the control dips and returns, nothing is submitted.</summary>
    public void RejectPress(DiegeticInteractable inter)
    {
        for (int i = 0; i < controls.Count; i++)
            if (controls[i].Interactable == inter)
            {
                controls[i].PressedUntil = Time.time + 0.12f;
                return;
            }
    }

    private bool ButtonOn(ControlSpec spec, PlantSnapshot s)
    {
        if (spec.Kind == IntentKind.PauseClock || spec.Kind == IntentKind.ResumeClock)
            return bridge.Clock != null && bridge.Clock.Paused;
        return ControlValues.ButtonOn(spec, s);
    }

    private static string Key(ControlSpec spec) { return spec.BaseName; }

    private double ShownValue(ControlSpec spec, PlantSnapshot s)
    {
        Pending p;
        if (pending.TryGetValue(Key(spec), out p)) return p.Value;
        return ControlValues.Commanded(spec, s);
    }

    private bool IsQueued(ControlSpec spec, PlantSnapshot s)
    {
        Pending p;
        if (!pending.TryGetValue(Key(spec), out p)) return false;
        return bridge.Clock == null || bridge.Clock.Halted || s.SimSeconds <= p.SimSecondsAtSubmit;
    }

    private void ExpirePending(PlantSnapshot s)
    {
        if (pending.Count == 0) return;
        if (bridge.Clock != null && bridge.Clock.Halted) return;
        List<string> done = null;
        foreach (var kv in pending)
        {
            if (s.SimSeconds > kv.Value.SimSecondsAtSubmit)
            {
                if (done == null) done = new List<string>();
                done.Add(kv.Key);
            }
        }
        if (done != null)
            for (int i = 0; i < done.Count; i++) pending.Remove(done[i]);
    }

    // ---- interaction (called by DiegeticInteractable) ------------------------------------------------------

    public double StartFraction(DiegeticInteractable inter)
    {
        var spec = inter.Spec;
        var s = bridge != null ? bridge.GetSnapshot() : null;
        string key = Key(spec);
        lastSubmitted.Remove(key);
        double shown = ShownValue(spec, s);
        double frac = DragMapper.FractionFromValue(spec, shown);
        dragStartFrac[key] = frac;
        dragStartValue[key] = shown;
        Pending prior;
        if (pending.TryGetValue(key, out prior)) preDragPending[key] = new Pending { Value = prior.Value, SimSecondsAtSubmit = prior.SimSecondsAtSubmit };
        else preDragPending.Remove(key);
        lastDetent[Key(spec)] = ControlSounds.DetentIndex(spec, DragMapper.ValueFromFraction(spec, frac));
        return frac;
    }

    public void DragTo(DiegeticInteractable inter, double frac, bool release)
    {
        if (bridge == null || bridge.Sim == null) return;
        var spec = inter.Spec;
        string key = Key(spec);
        double value = DragMapper.ValueFromFraction(spec, frac);
        var s = bridge.GetSnapshot();
        double simNow = s != null ? s.SimSeconds : 0.0;

        // The control shows where the player put it straight away, even before the plant applies it.
        Pending p;
        if (!pending.TryGetValue(key, out p)) { p = new Pending(); pending[key] = p; }
        p.Value = value;
        bool moved = true;
        double start;
        if (dragStartFrac.TryGetValue(key, out start) && System.Math.Abs(start - frac) < 1e-9 && !lastSubmitted.ContainsKey(key))
            moved = false;
        if (!moved)
        {
            if (release) pending.Remove(key);
            return;
        }

        double last;
        bool hasLast = lastSubmitted.TryGetValue(key, out last);
        bool changed = !hasLast || System.Math.Abs(last - value) > 1e-9;
        float lastT;
        bool due = !lastSubmitTime.TryGetValue(key, out lastT) || Time.unscaledTime - lastT >= SubmitIntervalSeconds;
        bool send = changed && (release || (!spec.Discrete && due));
        if (!send) return;

        var intent = ControlIntentFactory.BuildDial(spec, value, Issuer);
        if (intent == null) return;
        PlayDetent(spec, key, value);
        p.SimSecondsAtSubmit = simNow;
        lastSubmitted[key] = value;
        lastSubmitTime[key] = Time.unscaledTime;
        bridge.SubmitIntent(intent);
        Flash(Label(spec) + " -> " + FormatValue(spec, value) + (IsQueued(spec, s) ? " (queued)" : ""));
    }

    /// <summary>
    /// A drag was cancelled (Escape, right click, focus lost): the dial goes back to its pre-drag state. Nothing is submitted
    /// unless the drag had already sent a value mid-drag, in which case the original value is sent once to put the plant back.
    /// </summary>
    public void CancelDrag(DiegeticInteractable inter)
    {
        if (bridge == null || bridge.Sim == null || inter == null || inter.Spec == null) return;
        var spec = inter.Spec;
        string key = Key(spec);
        double original;
        bool sent = lastSubmitted.ContainsKey(key);
        lastSubmitted.Remove(key);
        Pending prior;
        if (sent && dragStartValue.TryGetValue(key, out original) && !double.IsNaN(original))
        {
            var intent = ControlIntentFactory.BuildDial(spec, original, Issuer);
            if (intent != null)
            {
                var s = bridge.GetSnapshot();
                pending[key] = new Pending { Value = original, SimSecondsAtSubmit = s != null ? s.SimSeconds : 0.0 };
                lastSubmitTime[key] = Time.unscaledTime;
                bridge.SubmitIntent(intent);
                Flash(Label(spec) + " restored to " + FormatValue(spec, original));
                return;
            }
        }
        if (preDragPending.TryGetValue(key, out prior)) pending[key] = prior;
        else pending.Remove(key);
        Flash(Label(spec) + " unchanged");
    }

    /// <summary>One-line on-screen note (a click that did nothing says why).</summary>
    public void Notice(string text)
    {
        if (!string.IsNullOrEmpty(text)) Flash(text);
    }

    /// <summary>The on-screen note currently shown (an action result or a rejected press's reason), or null when none is.</summary>
    public string ActiveNotice { get { return Time.unscaledTime < actionUntil ? actionText : null; } }

    /// <summary>The drag readout currently shown by a capture override, or null.</summary>
    public string ActiveReadout { get { return Time.unscaledTime < readoutOverrideUntil ? readoutOverride : null; } }

    /// <summary>True while a rejected press's plunger dip is still travelling on this control (transient, nothing submitted).</summary>
    public bool RejectDipActive(DiegeticInteractable inter)
    {
        for (int i = 0; i < controls.Count; i++)
            if (controls[i].Interactable == inter) return Time.time < controls[i].PressedUntil;
        return false;
    }

    /// <summary>Capture runs only: shows a drag readout without a real drag.</summary>
    public void ShowReadout(string text, float seconds)
    {
        readoutOverride = text;
        readoutOverrideUntil = Time.unscaledTime + seconds;
    }

    // Operable controls light up under the cursor; indicators and out-of-service rows never do.
    private void UpdateHoverHighlight()
    {
        var h = DiegeticInteractable.Hovered;
        if (h != null && !h.Operable) h = null;
        if (h == highlighted) return;
        for (int i = 0; i < highlightRenderers.Count; i++)
            if (highlightRenderers[i] != null) highlightRenderers[i].SetPropertyBlock(null);
        highlightRenderers.Clear();
        highlighted = h;
        if (h == null) return;
        h.GetComponentsInChildren(highlightRenderers);
        for (int i = 0; i < highlightRenderers.Count; i++)
        {
            var r = highlightRenderers[i];
            var m = r.sharedMaterial;
            if (!MaterialTint.Has(m)) continue;
            r.GetPropertyBlock(mpb);
            MaterialTint.Set(mpb, Color.Lerp(MaterialTint.Get(m, ThemeColors.TextBody), ThemeColors.HighlightPulse, 0.45f));
            r.SetPropertyBlock(mpb);
        }
    }

    public void PressButton(DiegeticInteractable inter)
    {
        if (bridge == null || bridge.Sim == null) return;
        var spec = inter.Spec;
        var s = bridge.GetSnapshot();

        // SCRAM cover: the first press lifts it, a second press within a few seconds trips the reactor.
        if (spec.Kind == IntentKind.Scram && Time.time > scramArmedUntil)
        {
            scramArmedUntil = Time.time + ScramCoverSeconds;
            Flash("SCRAM cover lifted - press again to trip");
            return;
        }

        double scale = bridge.Clock != null ? bridge.Clock.Scale : 1.0;
        var intent = ControlIntentFactory.BuildButton(spec, ButtonOn(spec, s), scale, Issuer);
        if (intent == null) return;
        if (spec.Kind == IntentKind.Scram) scramArmedUntil = 0f;

        foreach (var c in controls)
            if (c.Interactable == inter) c.PressedUntil = Time.time + 0.25f;
        var audio = ProceduralPlantAudio.Instance;
        if (audio != null) audio.PlayControl(ControlSounds.For(spec));

        bridge.SubmitIntent(intent);
        bool halted = bridge.Clock != null && bridge.Clock.Halted;
        bool appliesWhileHalted = Simulation.AppliesWhileHalted(intent.Kind, intent.Class);
        Flash(Label(spec) + (halted && !appliesWhileHalted ? " (queued)" : " sent"));
    }

    // A detent tick whenever a dial passes into a new detent (continuous dials: every 5 percent; stepped knobs: each step).
    private void PlayDetent(ControlSpec spec, string key, double value)
    {
        int idx = ControlSounds.DetentIndex(spec, value);
        int last;
        if (lastDetent.TryGetValue(key, out last) && last == idx) return;
        lastDetent[key] = idx;
        var audio = ProceduralPlantAudio.Instance;
        if (audio != null) audio.PlayControl(ControlSounds.For(spec));
    }

    private void Flash(string text)
    {
        actionText = text;
        actionUntil = Time.unscaledTime + 1.6f;
    }

    // ---- hover HUD -----------------------------------------------------------------------------------------

    public static string Label(ControlSpec spec)
    {
        switch (spec.Kind)
        {
            case IntentKind.RodBankTarget:
                return "Rod Bank " + (spec.RodBank >= 0 && spec.RodBank < 26 ? ((char)('A' + spec.RodBank)).ToString() : spec.Target);
            case IntentKind.PauseClock:
            case IntentKind.ResumeClock: return "Pause / Resume";
            case IntentKind.SetTimeScale: return spec.ButtonValue >= 1.0 ? "Pace Up" : "Pace Down";
            case IntentKind.SkipAhead: return "Skip Ahead " + (spec.ButtonValue / 60.0).ToString("0.#", CultureInfo.InvariantCulture) + " min";
            case IntentKind.ReliefValve: return "Relief Valve (PORV)";
            case IntentKind.Scram: return "SCRAM";
            case IntentKind.ResetScram: return "Reset SCRAM";
            default: return SplitCamel(spec.Kind.ToString());
        }
    }

    private static string SplitCamel(string s)
    {
        var sb = new System.Text.StringBuilder(s.Length + 4);
        for (int i = 0; i < s.Length; i++)
        {
            if (i > 0 && char.IsUpper(s[i]) && !char.IsUpper(s[i - 1])) sb.Append(' ');
            sb.Append(s[i]);
        }
        return sb.ToString();
    }

    private static string FormatValue(ControlSpec spec, double v)
    {
        if (double.IsNaN(v)) return "--";
        return spec.Discrete ? ((int)System.Math.Round(v)).ToString(CultureInfo.InvariantCulture)
            : v.ToString("0.00", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Hover tooltip for the control or indicator under the cursor (ControlTooltip draws it): label, live value, setpoint,
    /// limits and description. Null when there is nothing to say.
    /// </summary>
    public TooltipText BuildTooltip(DiegeticInteractable h, PlantSnapshot s, RuntimeInventory inv)
    {
        if (h == null || s == null) return null;
        RuntimeRow row = inv != null ? inv.Find(h.rowId) : null;
        if (h.OutOfService) return ControlTooltipModel.ForOutOfService(row, h.rowLabel, h.outOfServiceReason);
        if (h.pinnable) return ControlTooltipModel.ForIndicator(row, h.pinSelector, h.pinIndex, s, h.rowLabel, h.HoverNote);
        var spec = h.Spec;
        if (spec == null) return null;
        string title = string.IsNullOrEmpty(h.rowLabel) ? Label(spec) : h.rowLabel;
        string state = "";
        if (spec.Style == ControlStyle.Button)
        {
            if (spec.Kind == IntentKind.PauseClock || spec.Kind == IntentKind.ResumeClock)
                state = ClockReadout.Format(ClockReadout.FromClock(bridge.Clock));
            else if (spec.Kind == IntentKind.SetTimeScale || spec.Kind == IntentKind.SkipAhead)
                state = "clock " + ClockReadout.Format(ClockReadout.FromClock(bridge.Clock));
            else if (spec.Kind == IntentKind.ReliefValve)
                state = s.ReliefOpen ? "OPEN" : "closed";
            else if (spec.Kind == IntentKind.TurbineAutoLoad)
                state = s.BopAutoLoad ? "AUTO" : "MANUAL";
            else if (spec.Kind == IntentKind.GeneratorBreaker)
                state = s.GeneratorSynced ? "CLOSED (on grid)" : "OPEN";
            else if (spec.Kind == IntentKind.Scram)
                state = s.Scrammed ? "TRIPPED" : (Time.time <= scramArmedUntil ? "cover lifted - press to trip" : "cover closed");
            else if (spec.Kind == IntentKind.AcknowledgeAlarms)
                state = alarms.AnyUnacked ? "alarms flashing - press to acknowledge" : "no unacknowledged alarms";
        }
        double pendingValue = double.NaN;
        bool queued = false;
        Pending p;
        if (pending.TryGetValue(Key(spec), out p))
        {
            pendingValue = p.Value;
            queued = IsQueued(spec, s);
        }
        return ControlTooltipModel.ForControl(row, spec, s, title, pendingValue, queued, state, h.HoverNote);
    }

    // Drag readout (top centre) and the one-line action / rejected-press notice (bottom centre), as uGUI + TextMeshPro.
    private void EnsureHud()
    {
        if (readoutBox != null) return;
        var canvas = RuntimeUi.CreateCanvas("ControlHudCanvas", 18, transform);
        canvas.GetComponent<UnityEngine.UI.GraphicRaycaster>().enabled = false;
        readoutBox = RuntimeUi.MakeToast(canvas.transform, "DragReadout", new Vector2(0.5f, 1f), new Vector2(0f, -170f), 0f,
            ReactorSim.Ui.TextRole.Body, TextAnchor.MiddleCenter, ThemeColors.TextBody, out readoutLabel).gameObject;
        noticeBox = RuntimeUi.MakeToast(canvas.transform, "ActionNotice", new Vector2(0.5f, 0f), new Vector2(0f, 24f), 0f,
            ReactorSim.Ui.TextRole.Caption, TextAnchor.MiddleCenter, ThemeColors.TextBody, out noticeLabel).gameObject;
        readoutBox.SetActive(false);
        noticeBox.SetActive(false);
    }

    private void UpdateHud()
    {
        EnsureHud();
        string readout = null;
        var d = DiegeticInteractable.Dragging;
        if (d != null && d.Drag != null && d.Drag.Started && d.Spec != null)
        {
            var row = RuntimeInventoryStore.Inventory.Find(d.rowId);
            double value = DragMapper.ValueFromFraction(d.Spec, d.Drag.Fraction);
            readout = ControlTooltipModel.DragReadout(string.IsNullOrEmpty(d.rowLabel) ? Label(d.Spec) : d.rowLabel, value,
                d.DragStartValue, row != null ? row.units : "", d.Spec.Discrete);
        }
        else if (readoutOverride != null && Time.unscaledTime < readoutOverrideUntil) readout = readoutOverride;
        SetBox(readoutBox, readoutLabel, readout);
        SetBox(noticeBox, noticeLabel, Time.unscaledTime < actionUntil ? actionText : null);
    }

    private static void SetBox(GameObject box, TMPro.TMP_Text label, string text)
    {
        if (box.activeSelf != (text != null)) box.SetActive(text != null);
        if (text != null && label.text != text) label.text = text;
    }
}
