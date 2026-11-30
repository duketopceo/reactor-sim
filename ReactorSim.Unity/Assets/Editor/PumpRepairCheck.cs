#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using ReactorSim;
using ReactorSim.Controls;
using ReactorSim.Instruments;

// Pump fault repair loop U7: drives the whole feed pump A repair loop in play mode, end to end, through the real scene.
//   guided start (SandboxStart.ApplyPumpMission) -> FW_PUMP_A_VIB lamp lights -> acknowledge -> pump B START and pump A STOP through the
//   binder's own PressButton (the real desk buttons) -> the real OperatorController walks control room - east door - corridor - turbine hall
//   (WalkRoutePlan legs) to route.feed_pump_a -> PumpStationModel offers each field action in turn and the check presses E through
//   PumpStationInteraction.ProcessInput, which submits it as issuer "operator" -> pump A START at the desk is
//   REFUSED while locked out (AE2) -> repair heartbeats to half, snapshot capture + restore keeps progress and holder -> repaired -> test ->
//   test passed -> remove lockout -> pump A START -> Running; delivered feed recovers, both lamps clear, every Mission 4 step is complete.
// The E key itself cannot be pressed from here (Input is not scriptable), so the station runs with ScriptedInput and the check feeds press, hold
// and release into PumpStationInteraction.ProcessInput, the same method Update feeds from the keyboard: every field intent in the log came out of
// the station's own action and heartbeat code, and its per-frame view is cross-checked against the model's.
//   "<Unity.exe>" -batchmode -nographics -projectPath ReactorSim.Unity -executeMethod PumpRepairCheck.Run -logFile out/unity-PumpRepairCheck.Run.log
//   PumpRepairCheck.RunNegative   hand-run control. The Core interlock cannot be removed from here without editing Core, so the control proves
//                                 the check's interlock verdict is not vacuous: after the real locked-out START press it re-judges the
//                                 intent log with that entry flipped to "accepted" (what a missing interlock would log) and expects the
//                                 verdict to FAIL. The check passes (exit 0) only when that forged log is caught, the real one was not, and
//                                 the run recorded no other failure.
// Do NOT pass -quit: the work finishes asynchronously in play mode and the method exits the editor itself (0/1), the same pattern as
// RoundTripCheck and WalkRouteCheck. No graphics device is needed. Like RoundTripCheck, PlantBridge is disabled and the sim is ticked by hand.
[InitializeOnLoad]
public static class PumpRepairCheck
{
    private const string ScenePath = "Assets/Scenes/Bootstrap.unity";
    private const double WarmupSeconds = 2.0;
    private const double TimeoutSeconds = 420.0;
    private const float WaypointTolerance = 0.45f;
    private const float StallWindowSeconds = 1.0f;
    private const float LegTimeoutPerMetre = 2.5f;
    private const int MaxAlarmTicks = 4000;       // sim seconds allowed for the fault to reach the vibration alarm
    private const int MaxTestTicks = 30;          // the test lasts PumpMaintenance.TestDurationSeconds (10 s)
    private const int RecoveryTicks = 180;        // sim seconds the plant runs after the restart before the feed is judged
    private const float InputFrameSeconds = (float)PumpStationModel.RepairHeartbeatSeconds;   // scripted real time per driven frame: one heartbeat per frame, one repair quantum per sim tick
    private const int MaxRepairFrames = 400;
    private const string Operator = PumpStationInteraction.HostOperatorName;   // PumpStationInteraction.HostOperatorName
    private const string PumpA = PumpStationLayout.EquipmentId;
    private static readonly string PumpB = FeedPumps.EquipmentIds[1];

    private const string StageKey = "ReactorSim_PumpRepair_Stage";   // 0 idle, 1 play mode: warm-up then run, 2 wait for exit from play
    private const string StartKey = "ReactorSim_PumpRepair_Start";
    private const string CodeKey = "ReactorSim_PumpRepair_Code";
    private const string ModeKey = "ReactorSim_PumpRepair_Mode";     // "positive" | "negative"
    private const string ModePositive = "positive";
    private const string ModeNegative = "negative";

    private static bool playSeen, routineStarted;
    private static double startRealtime;
    private static readonly Stack<IEnumerator> stack = new Stack<IEnumerator>();

    private static PlantBridge bridge;
    private static ControlRoom3DBinder binder;
    private static Transform root;
    private static OperatorController op;
    private static PumpStationInteraction station;
    private static int failures;
    private static bool trackFeed;
    private static double minCapA;           // lowest pump A capacity while it ran, from the fault until the restart
    private static double minFeed;           // lowest delivered feed seen from the fault until the restart
    private static float inputClock;         // scripted real (unscaled) seconds handed to PumpStationInteraction.ProcessInput
    private static string interlockFailure;   // set by JudgeStartRefused when the log shows the locked-out START accepted

    static PumpRepairCheck()
    {
        if (SessionState.GetInt(StageKey, 0) == 0) return;
        Arm();
    }

    private static void Arm()
    {
        EditorApplication.update -= Poll;
        EditorApplication.update += Poll;
    }

    public static void Run() { Begin(ModePositive); }

    /// <summary>Negative control, run by hand: see the class comment. Exit 0 means the forged accepted START was caught.</summary>
    public static void RunNegative() { Begin(ModeNegative); }

    private static void Begin(string mode)
    {
        try
        {
            if (!System.IO.File.Exists(ScenePath)) { Fail("scene not found: " + ScenePath); return; }
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            SessionState.SetString(ModeKey, mode);
            SessionState.SetInt(CodeKey, 0);
            SessionState.SetFloat(StartKey, (float)EditorApplication.timeSinceStartup);
            SessionState.SetInt(StageKey, 1);
            playSeen = false;
            routineStarted = false;
            Arm();
            PlayModeGuard.Prepare();   // no script compile / domain reload after Awake
            EditorApplication.isPlaying = true;
        }
        catch (Exception e)
        {
            Fail("could not enter play mode: " + e);
        }
    }

    private static void Poll()
    {
        int stage = SessionState.GetInt(StageKey, 0);
        if (stage == 0) { EditorApplication.update -= Poll; return; }

        double start = SessionState.GetFloat(StartKey, (float)EditorApplication.timeSinceStartup);
        if (EditorApplication.timeSinceStartup - start > TimeoutSeconds)
        {
            Debug.LogError("[PumpRepairCheck] FAIL timed out (stage " + stage + ")");
            SessionState.SetInt(CodeKey, 1);
            if (stage == 1 && EditorApplication.isPlaying)
            {
                SessionState.SetInt(StageKey, 2);
                SessionState.SetFloat(StartKey, (float)EditorApplication.timeSinceStartup);
                EditorApplication.isPlaying = false;
            }
            else Finish(1);
            return;
        }

        if (stage == 1)
        {
            if (!EditorApplication.isPlaying) return;
            if (!playSeen)
            {
                playSeen = true;
                startRealtime = Time.realtimeSinceStartupAsDouble;
                return;
            }
            if (!routineStarted)
            {
                if (Time.realtimeSinceStartupAsDouble - startRealtime < WarmupSeconds) return;
                routineStarted = true;
                stack.Clear();
                stack.Push(Execute());
            }
            bool more;
            try { more = Advance(); }
            catch (Exception e)
            {
                Debug.LogError("[PumpRepairCheck] FAIL exception: " + e);
                SessionState.SetInt(CodeKey, 1);
                more = false;
            }
            if (!more)
            {
                Time.captureFramerate = 0;
                SessionState.SetInt(StageKey, 2);
                SessionState.SetFloat(StartKey, (float)EditorApplication.timeSinceStartup);
                EditorApplication.isPlaying = false;
            }
        }
        else if (stage == 2)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            Finish(SessionState.GetInt(CodeKey, 1));
        }
    }

    private static bool Advance()
    {
        while (stack.Count > 0)
        {
            var top = stack.Peek();
            if (!top.MoveNext()) { stack.Pop(); continue; }
            var nested = top.Current as IEnumerator;
            if (nested != null) { stack.Push(nested); continue; }
            return true;
        }
        return false;
    }

    private static void Fail(string msg)
    {
        Debug.LogError("[PumpRepairCheck] FAIL " + msg);
        Finish(1);
    }

    private static void Finish(int code)
    {
        EditorApplication.update -= Poll;
        SessionState.EraseInt(StageKey);
        SessionState.EraseFloat(StartKey);
        SessionState.EraseInt(CodeKey);
        SessionState.EraseString(ModeKey);
        Debug.Log("[PumpRepairCheck] exit " + code);
        if (Application.isBatchMode) EditorApplication.Exit(code);
    }

    private static bool Bad(string what)
    {
        failures++;
        Debug.LogError("[PumpRepairCheck] FAIL " + what);
        return false;
    }

    private static void Ok(string what) { Debug.Log("[PumpRepairCheck] OK   " + what); }

    private static bool Require(bool condition, string what)
    {
        if (!condition) return Bad(what);
        return true;
    }

    // ---- sim access ----

    private static Simulation Sim { get { return bridge.Sim; } }

    private static PlantSnapshot Capture()
    {
        lock (bridge.SimLock) { return bridge.Sim.CaptureSnapshot(); }
    }

    private static FeedPumpState StateA()
    {
        lock (bridge.SimLock) { return bridge.Sim.Plant.Pumps.StateOf(FeedPumps.FaultablePumpIndex); }
    }

    private static double Delivered()
    {
        lock (bridge.SimLock) { return bridge.Sim.Plant.Thermal.FeedwaterDeliveredFrac; }
    }

    private static bool LampLit(string lamp) { return LampPredicates.Evaluate(lamp, Capture(), LampContext.Default); }

    private static string TickSim(int ticks)
    {
        try
        {
            lock (bridge.SimLock)
            {
                for (int i = 0; i < ticks; i++)
                {
                    bridge.Sim.Tick();
                    if (!trackFeed) continue;
                    minFeed = Math.Min(minFeed, bridge.Sim.Plant.Thermal.FeedwaterDeliveredFrac);
                    double cap = bridge.Sim.Plant.Pumps.CapacityFrac(FeedPumps.FaultablePumpIndex);
                    if (cap > 0.0) minCapA = Math.Min(minCapA, cap);
                }
            }
            return null;
        }
        catch (Exception e)
        {
            return "sim tick threw " + e.GetType().Name + ": " + e.Message;
        }
    }

    // One tick, then a player-loop frame so PlantBridge.GetSnapshot (cached per frame) and the station component see the new state.
    private static IEnumerator Step()
    {
        string err = TickSim(1);
        if (err != null) { Bad(err); yield break; }
        yield return null;
    }

    private static IEnumerator Wait(int frames) { for (int i = 0; i < frames; i++) yield return null; }

    private static long LogCount()
    {
        lock (bridge.SimLock) { return bridge.Sim.GetIntentLogSnapshot().Count; }
    }

    // The newest log entry of a kind on a target at or after index `from`, or null.
    private static IntentLogEntry LastEntry(IntentKind kind, string target, long from)
    {
        List<IntentLogEntry> log;
        lock (bridge.SimLock) { log = bridge.Sim.GetIntentLogSnapshot(); }
        for (int i = log.Count - 1; i >= from && i >= 0; i--)
            if (log[i].Intent.Kind == kind && log[i].Intent.Target == target) return log[i];
        return null;
    }

    // ---- the interlock verdict (shared by the real run and the negative control) ----

    // Returns null when the START logged at `entry` was refused as the lockout interlock requires, else the failure message.
    internal static string JudgeStartRefused(IntentLogEntry entry)
    {
        if (entry == null) return "the pump A START press while locked out left no intent log entry";
        if (!entry.Rejected) return "pump A START was ACCEPTED while locked out (interlock missing): issuer " + entry.Intent.Issuer;
        return null;
    }

    // ---- the desk buttons ----

    private static DiegeticInteractable FindButton(string rowId)
    {
        var ctl = ControlRoomSceneBuilder.FindDeep(root, "CTL_" + rowId);
        if (ctl == null) { Bad("no CTL_" + rowId + " object"); return null; }
        foreach (var t in ctl.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("INT_BTN_")) continue;
            var inter = t.GetComponent<DiegeticInteractable>();
            if (inter != null && inter.Spec != null) return inter;
        }
        Bad("no INT_BTN_ pivot with a DiegeticInteractable under CTL_" + rowId);
        return null;
    }

    // Presses a desk button through the binder, ticks once and returns the log entry the press produced (or null).
    private static IEnumerator PressDesk(string rowId, IntentKind kind, string target, Action<IntentLogEntry> result)
    {
        result(null);
        var inter = FindButton(rowId);
        if (inter == null) yield break;
        yield return Wait(2);
        long from = LogCount();
        binder.PressButton(inter);
        yield return Step();
        yield return Step();
        var entry = LastEntry(kind, target, from);
        if (entry == null) { Bad(rowId + ": the press logged no " + kind + " intent for " + target); yield break; }
        result(entry);
    }

    // ---- the station ----

    private static PumpStationView View()
    {
        Vector3 feet = op.FeetPosition;
        bool available = !op.Seated && LiftCallModel.Available(op.enabled, PauseMenu.IsOpen);
        return PumpStationModel.Evaluate(bridge.GetSnapshot(), RouteFrame.UnityX(feet.x), RouteFrame.UnityZ(feet.z), available, station.LocalOperatorName());
    }

    private static PlantIntent IntentFor(PumpAction action)
    {
        switch (action)
        {
            case PumpAction.Inspect: return PlantIntent.InspectPump(PumpA, Operator);
            case PumpAction.Lockout: return PlantIntent.LockoutPump(PumpA, Operator);
            case PumpAction.Repair: return PlantIntent.RepairPump(PumpA, Operator);
            case PumpAction.Test: return PlantIntent.TestPump(PumpA, Operator);
            case PumpAction.RemoveLockout: return PlantIntent.RemovePumpLockout(PumpA, Operator);
            default: return null;
        }
    }

    // Feeds one frame of scripted E key state to the station (the method Update feeds from the keyboard), then ticks the sim once.
    private static IEnumerator DriveFrame(bool pressed, bool held)
    {
        inputClock += InputFrameSeconds;
        station.ProcessInput(pressed, held, inputClock);
        yield return Step();
    }

    private static int CountEntries(IntentKind kind, long from, out int rejected, out int wrong)
    {
        List<IntentLogEntry> log;
        lock (bridge.SimLock) { log = bridge.Sim.GetIntentLogSnapshot(); }
        int n = 0;
        rejected = 0;
        wrong = 0;
        for (int i = Math.Max(0, (int)from); i < log.Count; i++)
        {
            if (log[i].Intent.Kind != kind) continue;
            n++;
            if (log[i].Rejected) rejected++;
            if (log[i].Intent.Target != PumpA || log[i].Intent.Issuer != Operator) wrong++;
        }
        return n;
    }

    // The station offers `expected` right now (model view and the component's own live view), then E is pressed and released through
    // PumpStationInteraction.ProcessInput. The one intent that results is read back from the log: applied, issuer "operator", target pump A.
    private static IEnumerator StationAct(PumpAction expected, string promptPart)
    {
        yield return Wait(2);
        var v = View();
        if (!Require(v.InRange, "station: " + expected + ": the operator is not in range of the pump A station")) yield break;
        if (!Require(v.Action == expected, "station: expected action " + expected + " but the model offers " + v.Action + " (prompt \"" + v.Prompt + "\")")) yield break;
        if (!Require(v.Prompt != null && v.Prompt.Contains(promptPart), "station: prompt \"" + v.Prompt + "\" does not contain \"" + promptPart + "\"")) yield break;
        var live = station.Current;
        if (!Require(live.Action == v.Action && live.Prompt == v.Prompt,
            "station: the PumpStationInteraction view (" + live.Action + " \"" + live.Prompt + "\") differs from the model view (" + v.Action + " \"" + v.Prompt + "\")")) yield break;
        var kind = IntentFor(expected).Kind;
        long from = LogCount();
        int submittedBefore = station.Submitted;
        yield return DriveFrame(true, true);
        yield return DriveFrame(false, false);
        if (!Require(station.Submitted == submittedBefore + 1, "station: " + expected + " pressed E but the station submitted " + (station.Submitted - submittedBefore) + " intents, expected 1")) yield break;
        int rejected, wrong;
        int n = CountEntries(kind, from, out rejected, out wrong);
        if (!Require(n == 1, "station: " + expected + " logged " + n + " " + kind + " intents, expected 1")) yield break;
        var entry = LastEntry(kind, PumpA, from);
        if (!Require(entry != null, "station: " + expected + " logged no intent for " + PumpA)) yield break;
        if (!Require(!entry.Rejected, "station: " + expected + " was rejected: " + entry.Error)) yield break;
        Require(wrong == 0 && entry.Intent.Issuer == Operator, "station: " + expected + " carried issuer " + entry.Intent.Issuer + " target " + entry.Intent.Target);
    }

    // Holds E through the station, press on the first frame, until `done` or the frame budget ends, then releases. heldBeats is the number of
    // repair intents the station submitted; every one must be in the log as an applied "operator" intent for pump A.
    private static int heldBeats;
    private static IEnumerator HoldRepair(Func<bool> done, string what)
    {
        yield return Wait(2);
        var v = View();
        if (!Require(v.Action == PumpAction.Repair, "station: " + what + ": expected action Repair but the model offers " + v.Action)) yield break;
        long from = LogCount();
        int before = station.Submitted;
        int frames = 0;
        while (frames < MaxRepairFrames && !done())
        {
            yield return DriveFrame(frames == 0, true);
            frames++;
            if (failures != 0) yield break;
        }
        yield return DriveFrame(false, false);
        heldBeats = station.Submitted - before;
        int rejected, wrong;
        int n = CountEntries(IntentKind.PumpRepairProgress, from, out rejected, out wrong);
        if (!Require(heldBeats > 0 && n == heldBeats, "station: " + what + ": the station submitted " + heldBeats + " repair intents but the log holds " + n)) yield break;
        Require(rejected == 0 && wrong == 0, "station: " + what + ": " + rejected + " repair intents were rejected and " + wrong + " did not carry issuer " + Operator + " and target " + PumpA);
    }

    // ---- walking (same body as WalkRouteCheck: real controller, stall detection) ----

    private static Vector3 ToUnity(float x, float y, float floorH) { return new Vector3(RouteFrame.UnityX(x), floorH, RouteFrame.UnityZ(y)); }

    private static IEnumerator WalkTo(string name, Vector3 target, float tolerance)
    {
        Vector3 start = op.FeetPosition;
        float planar = Vector3.Distance(new Vector3(start.x, 0f, start.z), new Vector3(target.x, 0f, target.z));
        float budget = planar * LegTimeoutPerMetre * Mathf.Max(1f, OperatorMath.WalkSpeed / Mathf.Max(0.05f, op.walkSpeed)) + 4f, spent = 0f;
        float windowT = 0f; Vector3 windowStart = start; float windowIntended = 0f;
        float lastTime = Time.time;
        while (true)
        {
            Vector3 f = op.FeetPosition;
            Vector3 d = new Vector3(target.x - f.x, 0f, target.z - f.z);
            if (d.magnitude <= tolerance) break;
            op.SetScriptedWalk(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, 1f);
            yield return null;
            float dt = Time.time - lastTime;
            lastTime = Time.time;
            if (dt <= 0f) continue;
            spent += dt;
            windowT += dt;
            windowIntended += op.walkSpeed * dt;
            if (windowT >= StallWindowSeconds)
            {
                Vector3 now = op.FeetPosition;
                float achieved = Vector3.Distance(new Vector3(now.x, 0f, now.z), new Vector3(windowStart.x, 0f, windowStart.z));
                if (OperatorMath.IsStall(windowIntended, achieved))
                {
                    Bad(name + ": stalled for " + windowT.ToString("0.0") + " s at " + now + " (moved " + achieved.ToString("0.00") + " of " + windowIntended.ToString("0.00") + " m) heading to " + target);
                    yield break;
                }
                windowT = 0f; windowStart = now; windowIntended = 0f;
            }
            if (spent > budget)
            {
                Bad(name + ": did not reach " + target + " within " + budget.ToString("0") + " s (at " + op.FeetPosition + ")");
                yield break;
            }
        }
    }

    private static IEnumerator WalkLeg(WalkRoutePlan.Leg leg)
    {
        string name = leg.DoorwayId + " " + leg.FromRoomId + " -> " + leg.ToRoomId;
        int before = failures;
        for (int i = 1; i < leg.Points.Count; i++)
        {
            var p = leg.Points[i];
            bool last = i == leg.Points.Count - 1;
            yield return WalkTo(name, ToUnity(p.X, p.Y, leg.ToFloorH), last ? WaypointTolerance : 0.3f);
            if (failures != before) yield break;
        }
        op.ClearScriptedWalk();
        yield return Wait(3);
        Ok(name);
    }

    private static WalkRoutePlan.Leg FindLeg(List<WalkRoutePlan.Leg> legs, string doorway, string fromRoom)
    {
        foreach (var l in legs) if (l.DoorwayId == doorway && l.FromRoomId == fromRoom) return l;
        return null;
    }

    // ---- the run ----

    private static IEnumerator Execute()
    {
        failures = 0;
        trackFeed = false;
        interlockFailure = null;
        bool negative = SessionState.GetString(ModeKey, ModePositive) == ModeNegative;
        bridge = UnityEngine.Object.FindAnyObjectByType<PlantBridge>();
        binder = UnityEngine.Object.FindAnyObjectByType<ControlRoom3DBinder>();
        var rootGo = ControlRoomSceneBuilder.FindRoot();
        var cam = Camera.main;
        op = cam != null ? cam.GetComponent<OperatorController>() : null;
        station = UnityEngine.Object.FindAnyObjectByType<PumpStationInteraction>();
        if (bridge == null || bridge.Sim == null || binder == null || rootGo == null || op == null || station == null)
        {
            Debug.LogError("[PumpRepairCheck] FAIL setup: PlantBridge " + (bridge != null && bridge.Sim != null) + ", ControlRoom3DBinder " + (binder != null)
                + ", ControlRoom " + (rootGo != null) + ", OperatorController " + (op != null) + ", PumpStationInteraction " + (station != null)
                + " (rebuild with ReactorSim > Build Phase-2 Scene)");
            SessionState.SetInt(CodeKey, 1);
            yield break;
        }
        root = rootGo.transform;
        station.ScriptedInput = true;   // Update keeps the view and prompt fresh but leaves the keys to this check
        inputClock = 0f;
        bridge.enabled = false;        // nothing ticks the sim behind the check
        Time.captureFramerate = 60;    // a fixed game clock, as in WalkRouteCheck: the walk needs a sane step

        // 1. the guided start
        lock (bridge.SimLock) { SandboxStart.ApplyPumpMission(Sim); }
        yield return Wait(2);
        var mission = Sim.Plant.Assistant.CurrentMission;
        if (!Require(mission != null && mission.Id == "mission-4-feed-pump-repair", "the guided start did not select the feed pump repair mission")) { Conclude(negative); yield break; }
        if (!Require(StateA() == FeedPumpState.Faulted, "pump A is " + StateA() + " after the guided start, expected Faulted")) { Conclude(negative); yield break; }
        // The first ticks settle the plant (delivered feed reads 0 before the first tick); the faulted minimum is tracked from then on.
        string settle = TickSim(5);
        if (settle != null) { Bad(settle); Conclude(negative); yield break; }
        double startFeed = Delivered();
        minFeed = startFeed;
        minCapA = double.MaxValue;
        trackFeed = true;

        // 2. the fault shows up at the desk
        int alarmTicks = 5;
        while (alarmTicks < MaxAlarmTicks && !LampLit("FW_PUMP_A_VIB"))
        {
            string err = TickSim(1);
            if (err != null) { Bad(err); Conclude(negative); yield break; }
            alarmTicks++;
        }
        if (!Require(LampLit("FW_PUMP_A_VIB"), "FW_PUMP_A_VIB did not light within " + MaxAlarmTicks + " sim s of the guided start")) { Conclude(negative); yield break; }
        double alarmSimSeconds = Sim.SimSeconds;
        Ok("FW_PUMP_A_VIB lit after " + alarmTicks + " ticks (sim " + alarmSimSeconds.ToString("0") + " s); delivered feed " + startFeed.ToString("0.000") + " -> " + Delivered().ToString("0.000"));

        // 3. acknowledge, start standby B, stop A through the real desk buttons
        long ackFrom = LogCount();
        bridge.SubmitIntent(PlantIntent.AcknowledgeAlarms(Operator));
        yield return Step();
        var ack = LastEntry(IntentKind.AcknowledgeAlarms, "Alarms", ackFrom);
        if (!Require(ack != null && !ack.Rejected, "acknowledge alarms was not applied")) { Conclude(negative); yield break; }

        IntentLogEntry entry = null;
        yield return PressDesk("feed_pump_b_start", IntentKind.PumpStartDesk, PumpB, e => entry = e);
        if (!Require(entry != null && !entry.Rejected, "pump B START at the desk was not applied" + (entry != null ? ": " + entry.Error : ""))) { Conclude(negative); yield break; }
        yield return PressDesk("feed_pump_a_stop", IntentKind.PumpStopDesk, PumpA, e => entry = e);
        if (!Require(entry != null && !entry.Rejected, "pump A STOP at the desk was not applied" + (entry != null ? ": " + entry.Error : ""))) { Conclude(negative); yield break; }
        if (!Require(StateA() == FeedPumpState.Stopped, "pump A is " + StateA() + " after STOP, expected Stopped")) { Conclude(negative); yield break; }
        Ok("acknowledged, pump B started, pump A stopped through the desk buttons");

        // 4. walk the real operator to the pump
        var legs = WalkRoutePlan.Legs();
        var east = FindLeg(legs, "door.control_east", "room.control");
        var turbine = FindLeg(legs, "door.corridor_turbine", "room.corridor");
        if (!Require(east != null && turbine != null, "WalkRoutePlan has no control-east or corridor-turbine leg")) { Conclude(negative); yield break; }
        var p0 = east.Points[0];
        op.PlaceAt(ToUnity(p0.X, p0.Y, east.FromFloorH), RouteGraph.Heading(east.Points[1].X - p0.X, east.Points[1].Y - p0.Y));
        yield return Wait(5);
        yield return WalkLeg(east);
        if (failures == 0) yield return WalkLeg(turbine);
        RouteGraph.RoutePoint pumpPoint = null;
        foreach (var rp in RouteGraph.RoutePoints) if (rp.Id == PumpStationLayout.RoutePointId) pumpPoint = rp;
        if (!Require(pumpPoint != null, "no route point " + PumpStationLayout.RoutePointId)) { Conclude(negative); yield break; }
        if (failures == 0) yield return WalkTo("feed pump A station", ToUnity(pumpPoint.X, pumpPoint.Y, pumpPoint.FloorH), WaypointTolerance);
        if (failures != 0) { Conclude(negative); yield break; }
        op.ClearScriptedWalk();
        yield return Wait(3);
        Ok("operator at " + PumpStationLayout.RoutePointId);

        // 5. inspect and lock out through the station
        yield return StationAct(PumpAction.Inspect, "E: inspect");
        if (failures != 0) { Conclude(negative); yield break; }
        yield return StationAct(PumpAction.Lockout, "lock out");
        if (failures != 0) { Conclude(negative); yield break; }
        if (!Require(StateA() == FeedPumpState.LockedOut, "pump A is " + StateA() + " after the lockout")) { Conclude(negative); yield break; }
        if (!Require(LampLit("FW_PUMP_A_LOCKOUT"), "FW_PUMP_A_LOCKOUT is not lit while pump A is locked out")) { Conclude(negative); yield break; }

        // 6. AE2: the desk START is refused while locked out
        yield return PressDesk("feed_pump_a_start", IntentKind.PumpStartDesk, PumpA, e => entry = e);
        string verdict = JudgeStartRefused(entry);
        if (verdict != null) { interlockFailure = verdict; Bad(verdict); }
        if (negative)
        {
            // Control: the same judge on a log entry forged as accepted must object.
            var forged = new IntentLogEntry { Intent = entry != null ? entry.Intent : PlantIntent.StartPumpAtDesk(PumpA, "diegetic"), Rejected = false };
            string forgedVerdict = JudgeStartRefused(forged);
            Debug.Log("[PumpRepairCheck] negative: forged accepted START judged: " + (forgedVerdict ?? "NOT caught"));
            bool controlOk = failures == 0 && verdict == null && forgedVerdict != null;
            SessionState.SetInt(CodeKey, controlOk ? 0 : 1);
            Debug.Log("[PumpRepairCheck] negative control: " + (controlOk
                ? "the check caught a START accepted while locked out, as it should"
                : "the negative control FAILED: failures " + failures + ", real verdict " + (verdict ?? "clean") + ", forged verdict " + (forgedVerdict ?? "NOT caught")));
            yield break;
        }
        if (!Require(StateA() == FeedPumpState.LockedOut && !Sim.Plant.Pumps.IsRunning(FeedPumps.FaultablePumpIndex), "pump A is " + StateA() + " after the refused START, expected LockedOut and stopped")) { Conclude(false); yield break; }
        Ok("pump A START refused while locked out: " + (entry != null ? entry.Error : ""));

        // 7. repair with heartbeats (E held through the station); snapshot capture + restore into a fresh simulation at about half
        int beats = 0;
        double progressBefore = 0.0;
        string holderBefore = null;
        yield return HoldRepair(() => Capture().PumpRepairProgress >= 0.5 - 1e-9 || StateA() != FeedPumpState.LockedOut, "repair to half");
        if (failures != 0) { Conclude(false); yield break; }
        beats += heldBeats;
        var half = Capture();
        if (!Require(StateA() == FeedPumpState.LockedOut && half.PumpRepairProgress >= 0.5 - 1e-9, "the repair did not reach the half-way point while locked out (progress " + half.PumpRepairProgress + ", pump A " + StateA() + ")")) { Conclude(false); yield break; }
        progressBefore = half.PumpRepairProgress;
        holderBefore = half.PumpRepairHolder;
        string lockoutHolderBefore = half.PumpLockoutHolder;
        if (!Require(holderBefore == Operator && lockoutHolderBefore == Operator, "before the restore the repair holder is \"" + holderBefore + "\" and the lockout holder \"" + lockoutHolderBefore + "\", expected \"" + Operator + "\"")) { Conclude(false); yield break; }
        var decoded = PlantSnapshot.FromJson(half.ToJson());
        if (!Require(decoded != null, "the captured snapshot did not decode from its own JSON")) { Conclude(false); yield break; }
        // The recipient is a fresh simulation that holds none of the repair state, so the restore has to bring all of it in.
        var fresh = new Simulation();
        var blank = fresh.CaptureSnapshot();
        if (!Require(blank.PumpRepairProgress < progressBefore - 1e-9 && blank.PumpRepairHolder != holderBefore && fresh.Plant.Pumps.StateOf(FeedPumps.FaultablePumpIndex) != FeedPumpState.LockedOut,
            "test setup: the fresh simulation already holds repair progress " + blank.PumpRepairProgress + ", holder \"" + blank.PumpRepairHolder + "\" or the lockout")) { Conclude(false); yield break; }
        fresh.RestoreSnapshot(decoded);
        var restored = fresh.CaptureSnapshot();
        if (!Require(Math.Abs(restored.PumpRepairProgress - progressBefore) < 1e-9, "restore changed the repair progress " + progressBefore + " -> " + restored.PumpRepairProgress)) { Conclude(false); yield break; }
        if (!Require(restored.PumpRepairHolder == holderBefore, "restore changed the repair holder \"" + holderBefore + "\" -> \"" + restored.PumpRepairHolder + "\"")) { Conclude(false); yield break; }
        if (!Require(restored.PumpLockoutHolder == lockoutHolderBefore, "restore changed the lockout holder \"" + lockoutHolderBefore + "\" -> \"" + restored.PumpLockoutHolder + "\"")) { Conclude(false); yield break; }
        if (!Require(fresh.Plant.Pumps.StateOf(FeedPumps.FaultablePumpIndex) == FeedPumpState.LockedOut, "pump A is " + fresh.Plant.Pumps.StateOf(FeedPumps.FaultablePumpIndex) + " after the restore, expected LockedOut")) { Conclude(false); yield break; }
        Ok("snapshot restored into a fresh simulation at " + (progressBefore * 100.0).ToString("0") + "% repair after " + beats + " heartbeats; progress, repair holder and lockout reinstated");

        yield return HoldRepair(() => StateA() != FeedPumpState.LockedOut, "repair to done");
        if (failures != 0) { Conclude(false); yield break; }
        beats += heldBeats;
        int restoredAt = beats;
        if (!Require(StateA() == FeedPumpState.Repaired, "pump A is " + StateA() + " after " + beats + " repair heartbeats, expected Repaired")) { Conclude(false); yield break; }
        Ok("repaired after " + beats + " heartbeats");

        // 8. test, then remove the lockout
        yield return StationAct(PumpAction.Test, "run test");
        if (failures != 0) { Conclude(false); yield break; }
        int testTicks = 0;
        while (testTicks < MaxTestTicks && StateA() == FeedPumpState.Testing)
        {
            yield return Step();
            testTicks++;
        }
        if (!Require(StateA() == FeedPumpState.TestPassed, "pump A is " + StateA() + " after " + testTicks + " test ticks, expected TestPassed")) { Conclude(false); yield break; }
        Ok("test passed after " + testTicks + " ticks");
        yield return StationAct(PumpAction.RemoveLockout, "remove lockout");
        if (failures != 0) { Conclude(false); yield break; }

        // 9. restart from the desk, then the plant recovers
        yield return PressDesk("feed_pump_a_start", IntentKind.PumpStartDesk, PumpA, e => entry = e);
        if (!Require(entry != null && !entry.Rejected, "pump A START after the lockout was removed was not applied" + (entry != null ? ": " + entry.Error : ""))) { Conclude(false); yield break; }
        if (!Require(StateA() == FeedPumpState.Running, "pump A is " + StateA() + " after START, expected Running")) { Conclude(false); yield break; }
        trackFeed = false;
        double feedAtRestart = Delivered();
        for (int i = 0; i < RecoveryTicks; i++)
        {
            string err = TickSim(1);
            if (err != null) { Bad(err); Conclude(false); yield break; }
        }
        yield return Wait(2);
        double finalFeed = Delivered();
        double capAfter = Sim.Plant.Pumps.CapacityFrac(FeedPumps.FaultablePumpIndex);
        // The standby pump and the feed controller hold the delivered feed up through a mild fault, so the faulted pump's own capacity is
        // what proves the repair; delivered feed must end near where it started.
        Require(minCapA < FeedPumps.RatedCapacityFrac - 0.05, "pump A capacity never degraded: minimum " + minCapA.ToString("0.000") + " of rated " + FeedPumps.RatedCapacityFrac);
        Require(Math.Abs(capAfter - FeedPumps.RatedCapacityFrac) < 1e-3, "pump A capacity after the restart is " + capAfter.ToString("0.000000") + ", expected the rated " + FeedPumps.RatedCapacityFrac);
        Require(capAfter > minCapA + 0.05, "pump A capacity did not recover: faulted minimum " + minCapA.ToString("0.000") + ", after the restart " + capAfter.ToString("0.000"));
        Require(finalFeed >= startFeed - 0.05, "delivered feed did not recover: start " + startFeed.ToString("0.000") + ", " + RecoveryTicks + " s after the restart " + finalFeed.ToString("0.000"));
        Require(!LampLit("FW_PUMP_A_VIB"), "FW_PUMP_A_VIB is still lit after the restart");
        Require(!LampLit("FW_PUMP_A_LOCKOUT"), "FW_PUMP_A_LOCKOUT is still lit after the restart");
        var m = Sim.Plant.Assistant.CurrentMission;
        int done = 0;
        foreach (var st in m.Steps) if (st.Completed) done++;
        Require(m.Completed && done == m.Steps.Count, "mission 4 is not complete: " + done + "/" + m.Steps.Count + " steps (current " + m.CurrentStepIndex + ")");
        Require(!Sim.Plant.Scrammed, "the plant scrammed during the loop");
        Ok("pump A capacity faulted minimum " + minCapA.ToString("0.000") + " -> " + capAfter.ToString("0.000") + "; delivered feed start " + startFeed.ToString("0.000") + ", faulted minimum " + minFeed.ToString("0.000") + ", at restart " + feedAtRestart.ToString("0.000") + ", " + RecoveryTicks + " s later " + finalFeed.ToString("0.000") + "; lamps clear; mission " + done + "/" + m.Steps.Count);

        Debug.Log("[PumpRepairCheck] timings: alarm after " + alarmTicks + " ticks (sim " + alarmSimSeconds.ToString("0") + " s), " + beats + " repair heartbeats, snapshot restored at heartbeat "
            + restoredAt + ", test " + testTicks + " ticks, end sim " + Sim.SimSeconds.ToString("0") + " s");
        Conclude(false);
    }

    private static void Conclude(bool negative)
    {
        Time.captureFramerate = 0;
        if (negative) { SessionState.SetInt(CodeKey, 1); return; }
        Debug.Log("[PumpRepairCheck] " + (failures == 0 ? "PASS" : "FAILED") + ", " + failures + " failures");
        SessionState.SetInt(CodeKey, failures == 0 ? 0 : 1);
    }
}
#endif
