#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using ReactorSim;

// Phase 2 U3 / World rework U5: walks the REAL OperatorController (CharacterController, acceleration ramp, floor following) in play mode
// along every RouteGraph edge, both ways: control room - east corridor - lift lobby - lift (ridden through LiftInteraction) - deck -
// and the corridor - turbine-hall entrance, plus the turbine floor and a short arc of the real pool-rim walkway. The legs come from
// WalkRoutePlan, so they follow the contract. It fails on
//   - a stall: the body moved under StallRatio of the distance it was asked to over a full second (snagged on geometry),
//   - the camera inside a collider (a sphere the size of the near clip, ignoring the operator's own capsule),
//   - a waypoint not reached, a lift transfer that does not land on the other landing facing out of the car, a second activation that
//     is not ignored, input that is not locked during the transfer, or an eye that does not follow the floor.
// Do NOT pass -quit: the work finishes asynchronously in play mode and the method exits the editor itself (0/1), the same pattern as
// RoundTripCheck. No graphics device is needed.
//   "<Unity.exe>" -batchmode -nographics -projectPath ReactorSim.Unity -executeMethod WalkRouteCheck.Run -logFile out/unity-WalkRouteCheck.log
[InitializeOnLoad]
public static class WalkRouteCheck
{
    private const string ScenePath = "Assets/Scenes/Bootstrap.unity";
    private const double WarmupSeconds = 2.0;
    private const double TimeoutSeconds = 420.0;
    private const float WaypointTolerance = 0.45f;     // the operator's 0.3 m capsule cannot stand on a point 0.1 m from a wall (route.deck_rim is 0.1 m from the tunnel wall)
    private const float StallWindowSeconds = 1.0f;
    private const float LegTimeoutPerMetre = 2.5f;

    private const string StageKey = "ReactorSim_WalkRoute_Stage";   // 0 idle, 1 play mode: warm-up then run, 2 wait for exit from play
    private const string StartKey = "ReactorSim_WalkRoute_Start";
    private const string CodeKey = "ReactorSim_WalkRoute_Code";
    private const string ModeKey = "ReactorSim_WalkRoute_Mode";     // "positive" | "negative"
    private const string ModePositive = "positive";
    private const string ModeNegative = "negative";
    // Negative control: a wall across the corridor that the walk route passes through, so the walker must stall.
    private static readonly Vector3 BlockerPosition = new Vector3(-20.2f, 1.5f, -2.0f);

    private static bool playSeen, routineStarted;
    private static double startRealtime;
    private static readonly Stack<IEnumerator> stack = new Stack<IEnumerator>();

    private static OperatorController op;
    private static LiftInteraction lift;
    private static Camera cam;
    private static int failures, legsRun;
    private static readonly HashSet<string> visited = new HashSet<string>();

    static WalkRouteCheck()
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

    /// <summary>Negative control, run by hand: a wall across the corridor before play. The check must FAIL with a stall (exit 0 = it did).</summary>
    public static void RunNegative() { Begin(ModeNegative); }

    private static void Begin(string mode)
    {
        try
        {
            if (!System.IO.File.Exists(ScenePath)) { Fail("scene not found: " + ScenePath); return; }
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            SessionState.SetString(ModeKey, mode);
            if (mode == ModeNegative)
            {
                var wall = new GameObject("WalkBlocker");
                wall.transform.position = BlockerPosition;
                wall.AddComponent<BoxCollider>().size = new Vector3(0.5f, 3f, 3f);
                wall.layer = ControlRoomSceneBuilder.IgnoreRaycastLayer;
            }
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
            Debug.LogError("[WalkRouteCheck] FAIL timed out (stage " + stage + ")");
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
                Debug.LogError("[WalkRouteCheck] FAIL exception: " + e);
                SessionState.SetInt(CodeKey, 1);
                more = false;
            }
            if (!more)
            {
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
        Debug.LogError("[WalkRouteCheck] FAIL " + msg);
        Finish(1);
    }

    private static void Finish(int code)
    {
        EditorApplication.update -= Poll;
        SessionState.EraseInt(StageKey);
        SessionState.EraseFloat(StartKey);
        SessionState.EraseInt(CodeKey);
        SessionState.EraseString(ModeKey);
        Debug.Log("[WalkRouteCheck] exit " + code);
        if (Application.isBatchMode) EditorApplication.Exit(code);
    }

    private static void Bad(string what)
    {
        failures++;
        Debug.LogError("[WalkRouteCheck] FAIL " + what);
    }

    private static void Ok(string what) { Debug.Log("[WalkRouteCheck] OK   " + what); }

    // ---- the run ----

    private static IEnumerator Execute()
    {
        failures = 0; legsRun = 0;
        visited.Clear();
        cam = Camera.main;
        op = cam != null ? cam.GetComponent<OperatorController>() : null;
        lift = UnityEngine.Object.FindAnyObjectByType<LiftInteraction>();
        if (op == null || lift == null)
        {
            Debug.LogError("[WalkRouteCheck] FAIL setup: OperatorController " + (op != null) + ", LiftInteraction " + (lift != null) + " (rebuild with ReactorSim > Build Phase-2 Scene)");
            SessionState.SetInt(CodeKey, 1);
            yield break;
        }
        var bridge = UnityEngine.Object.FindAnyObjectByType<PlantBridge>();
        if (bridge != null) bridge.enabled = false;   // nothing else needs to run while walking
        // A headless player loop with nothing to draw runs thousands of frames a second; at that step CharacterController.Move falls under its
        // minimum move distance and the body would never move. A fixed 60 Hz game clock is what a real session sees.
        Time.captureFramerate = 60;

        var legs = WalkRoutePlan.Legs();
        var used = new HashSet<WalkRoutePlan.Leg>();
        Func<string, string, WalkRoutePlan.Leg> walk = (door, from) => Pick(legs, used, l => l.DoorwayId == door && l.FromRoomId == from);
        Func<string, WalkRoutePlan.Leg> ride = landing => Pick(legs, used, l => l.Kind == WalkRoutePlan.LegKind.Lift && l.LandingId == landing);

        // The tour: no leg needs a teleport except the very first placement.
        var first = walk("door.control_east", "room.control");
        var start = Point(first, 0);
        op.PlaceAt(ToUnity(start.X, start.Y, first.FromFloorH), RouteHeading(first, 0));
        yield return Wait(5);

        yield return RunLeg(first);
        yield return RunLeg(walk("door.corridor_turbine", "room.corridor"));
        yield return WalkExtra("turbine floor", "route.turbine_floor", "room.turbine_hall");
        yield return WalkExtra("feed pump A station", "route.feed_pump_a", "room.turbine_hall");
        yield return WalkExtra("turbine entrance", "route.turbine_entrance", "room.turbine_hall");
        yield return RunLeg(walk("door.corridor_turbine", "room.turbine_hall"));
        yield return RunLeg(walk("door.corridor_lobby", "room.corridor"));
        yield return RunLeg(walk("door.lobby_lift", "room.lift_lobby"));
        yield return RunLeg(ride("landing.lift_lower"));
        yield return RunLeg(walk("door.lift_deck", "room.lift"));
        yield return WalkRim();
        yield return RunLeg(walk("door.lift_deck", "room.reactor_deck"));
        yield return RunLeg(ride("landing.lift_upper"));
        yield return RunLeg(walk("door.lobby_lift", "room.lift"));
        yield return RunLeg(walk("door.corridor_lobby", "room.lift_lobby"));
        yield return RunLeg(walk("door.control_east", "room.corridor"));

        foreach (var l in legs) if (!used.Contains(l)) Bad("leg never driven: " + Describe(l));
        foreach (var p in RouteGraph.RoutePoints) if (!visited.Contains(p.Id)) Bad("route point never reached: " + p.Id);
        Debug.Log("[WalkRouteCheck] " + (failures == 0 ? "PASS" : "FAILED") + ": " + legsRun + " legs driven, " + visited.Count + "/" + RouteGraph.RoutePoints.Count
            + " route points reached, " + failures + " failures, lift transfers " + lift.Arrivals);
        Time.captureFramerate = 0;
        if (SessionState.GetString(ModeKey, ModePositive) == ModeNegative)
        {
            Debug.Log("[WalkRouteCheck] negative control: " + (failures > 0 ? "the check failed on the blocked corridor, as it should" : "the check did NOT notice the blocked corridor"));
            SessionState.SetInt(CodeKey, failures > 0 ? 0 : 1);
        }
        else SessionState.SetInt(CodeKey, failures == 0 ? 0 : 1);
    }

    private static WalkRoutePlan.Leg Pick(List<WalkRoutePlan.Leg> legs, HashSet<WalkRoutePlan.Leg> used, Func<WalkRoutePlan.Leg, bool> match)
    {
        foreach (var l in legs) if (match(l) && used.Add(l)) return l;
        throw new InvalidOperationException("no unused leg matches the tour step");
    }

    private static string Describe(WalkRoutePlan.Leg l)
    {
        return (l.Kind == WalkRoutePlan.LegKind.Lift ? l.LandingId : l.DoorwayId) + " " + l.FromRoomId + " -> " + l.ToRoomId;
    }

    private static WalkRoutePlan.Point Point(WalkRoutePlan.Leg l, int i) { return l.Points[i]; }

    private static float RouteHeading(WalkRoutePlan.Leg l, int i)
    {
        var a = l.Points[i]; var b = l.Points[Mathf.Min(i + 1, l.Points.Count - 1)];
        return RouteGraph.Heading(b.X - a.X, b.Y - a.Y);
    }

    private static Vector3 ToUnity(float x, float y, float floorH) { return new Vector3(RouteFrame.UnityX(x), floorH, RouteFrame.UnityZ(y)); }

    private static IEnumerator Wait(int frames) { for (int i = 0; i < frames; i++) yield return null; }

    // ---- legs ----

    private static IEnumerator RunLeg(WalkRoutePlan.Leg leg)
    {
        legsRun++;
        int before = failures;
        string name = Describe(leg);
        // Every leg starts where the previous one ended; verify it, and re-place the operator if a failure left it elsewhere.
        var p0 = leg.Points[0];
        Vector3 want = ToUnity(p0.X, p0.Y, leg.FromFloorH);
        Vector3 feet = op.FeetPosition;
        if (Vector3.Distance(new Vector3(feet.x, 0f, feet.z), new Vector3(want.x, 0f, want.z)) > 1.0f)
        {
            Debug.LogWarning("[WalkRouteCheck] " + name + ": operator is not at the leg start; placing it");
            op.PlaceAt(want, RouteHeading(leg, 0));
            yield return Wait(5);
        }
        if (leg.Kind == WalkRoutePlan.LegKind.Lift) yield return Ride(leg);
        else
        {
            for (int i = 1; i < leg.Points.Count; i++)
            {
                var p = leg.Points[i];
                bool last = i == leg.Points.Count - 1;
                yield return WalkTo(name, ToUnity(p.X, p.Y, leg.ToFloorH), last ? WaypointTolerance : 0.3f);
                if (failures != before) break;
            }
            if (failures == before)
            {
                if (Mathf.Abs(op.FloorY - leg.ToFloorH) > 0.2f) Bad(name + ": the floor under the operator is " + op.FloorY.ToString("0.00") + " m, expected " + leg.ToFloorH.ToString("0.00"));
                else if (Mathf.Abs(op.EyeWorldPosition.y - (leg.ToFloorH + OperatorMath.StandingEyeHeight)) > 0.35f)
                    Bad(name + ": the eye is at " + op.EyeWorldPosition.y.ToString("0.00") + " m, not following the floor");
                visited.Add(leg.ToPointId);
                visited.Add(leg.FromPointId);
            }
        }
        op.ClearScriptedWalk();
        yield return Wait(3);
        if (failures == before) Ok(name);
    }

    // Walks to a Unity floor point; fails on a stall, the camera inside a collider, or not arriving.
    private static IEnumerator WalkTo(string name, Vector3 target, float tolerance)
    {
        Vector3 start = op.FeetPosition;
        float planar = Vector3.Distance(new Vector3(start.x, 0f, start.z), new Vector3(target.x, 0f, target.z));
        // The timeout scales with the controller's configured walk speed (LegTimeoutPerMetre is calibrated at the shipped OperatorMath.WalkSpeed).
        float budget = planar * LegTimeoutPerMetre * Mathf.Max(1f, OperatorMath.WalkSpeed / Mathf.Max(0.05f, op.walkSpeed)) + 4f, spent = 0f;
        float windowT = 0f; Vector3 windowStart = start; float windowIntended = 0f;
        int cameraHits = 0;
        // Game time, not editor updates: in a headless play session the player loop may tick less often than the editor updates, and a
        // stall is a second of GAME time without progress.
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
            if (CameraInsideCollider(out string hit)) { cameraHits++; if (cameraHits == 1) Bad(name + ": the camera is inside collider " + hit + " at " + cam.transform.position); }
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

    private static bool CameraInsideCollider(out string hit)
    {
        hit = null;
        // The sphere is the size of the near clip plane: anything it overlaps would cut the picture open.
        var cols = UnityEngine.Physics.OverlapSphere(cam.transform.position, OperatorMath.NearClip, ~0, QueryTriggerInteraction.Ignore);
        foreach (var c in cols)
        {
            if (c.GetComponentInParent<CharacterController>() != null) continue;
            hit = c.name;
            return true;
        }
        return false;
    }

    // ---- the lift ----

    private static IEnumerator Ride(WalkRoutePlan.Leg leg)
    {
        string name = Describe(leg);
        var from = RouteGraph.FindLanding(leg.LandingId);
        var to = LiftTransitionModel.OtherLanding(leg.LandingId);
        op.ClearScriptedWalk();   // scripted look would override the arrival yaw; with no scripted walk and no keys the body stands still
        yield return Wait(3);
        var reach = lift.LandingInReach();
        if (reach == null || reach.Id != from.Id) { Bad(name + ": the operator is not within reach of " + from.Id + " (found " + (reach != null ? reach.Id : "none") + ")"); yield break; }
        int arrivals = lift.Arrivals;
        if (!lift.TryRide()) { Bad(name + ": activation was refused at " + from.Id); yield break; }
        if (lift.TryRide()) Bad(name + ": a second activation during the transfer was accepted");
        bool lockedThroughout = true;
        float spent = 0f, lastReal = Time.unscaledTime;
        while (lift.Busy && spent < 8f)
        {
            if (!op.InputLocked) lockedThroughout = false;
            yield return null;
            spent += Time.unscaledTime - lastReal;
            lastReal = Time.unscaledTime;
            if (lift.Busy && lift.TryRide()) Bad(name + ": an activation while the transfer ran was accepted");
        }
        if (lift.Busy) { Bad(name + ": the transfer did not finish"); yield break; }
        if (!lockedThroughout) Bad(name + ": input was not locked for the whole transfer");
        if (lift.Arrivals != arrivals + 1) Bad(name + ": expected one arrival, saw " + (lift.Arrivals - arrivals));
        yield return Wait(3);
        Vector3 feet = op.FeetPosition;
        Vector3 want = ToUnity(to.X, to.Y, to.FloorH);
        if (Vector3.Distance(new Vector3(feet.x, 0f, feet.z), new Vector3(want.x, 0f, want.z)) > 0.3f) Bad(name + ": arrived at " + feet + ", not on " + to.Id + " (" + want + ")");
        if (Mathf.Abs(op.FloorY - to.FloorH) > 0.1f) Bad(name + ": the floor under the operator is " + op.FloorY.ToString("0.00") + " m after the ride, expected " + to.FloorH.ToString("0.00"));
        if (Mathf.Abs(Mathf.DeltaAngle(op.Yaw, RouteFrame.UnityYawDeg(to.ExitHeadingDeg))) > 2f)
            Bad(name + ": the operator faces yaw " + op.Yaw.ToString("0") + ", not out of the car (" + RouteFrame.UnityYawDeg(to.ExitHeadingDeg).ToString("0") + ")");
        if (op.InputLocked) Bad(name + ": input is still locked after arrival");
        if (CameraInsideCollider(out string hit)) Bad(name + ": the camera is inside collider " + hit + " after arrival");
        visited.Add(leg.FromPointId);
        visited.Add(leg.ToPointId);
    }

    // ---- extras beyond the plan's legs ----

    // A point of a room from the contract, walked to from wherever the operator stands in that room.
    private static IEnumerator WalkExtra(string label, string pointId, string roomId)
    {
        RouteGraph.RoutePoint p = null;
        foreach (var r in RouteGraph.RoutePoints) if (r.Id == pointId) p = r;
        if (p == null) { Bad(label + ": no route point " + pointId); yield break; }
        int before = failures;
        yield return WalkTo(label, ToUnity(p.X, p.Y, p.FloorH), WaypointTolerance);
        if (failures == before) { visited.Add(pointId); Ok(label); }
    }

    // route.deck_rim: the contract's rim point. It is 0.1 m from the tunnel wall here (see the report), so the walk then goes on to the pool
    // rim as BUILT (the hall's real axis) and along a short arc of it, proving the Hall_Deck walkway collider carries the operator.
    private static IEnumerator WalkRim()
    {
        int before = failures;
        yield return WalkExtra("deck rim point", "route.deck_rim", "room.reactor_deck");
        var hall = GameObject.Find(HallBuilder.RootName);
        if (hall == null) { Bad("rim: no hall in the scene"); yield break; }
        float cx, cy;
        HallBuilder.RouteAxis(hall.transform, out cx, out cy);
        float rimR = 0.5f * (HallDimensions.PoolRadius + HallDimensions.HallRadius);
        var open = RouteGraph.HallLiftOpening;
        float ox = HallBuilder.WallXAtRouteY(hall.transform, open.Y);
        float bearing = RouteGraph.Heading(ox - cx, open.Y - cy);
        var angles = new List<float> { 0f, -15f, -30f, -45f, -30f, -15f, 0f, 15f, 30f, 45f, 30f, 15f, 0f };
        foreach (float off in angles)
        {
            float b = (bearing + off) * Mathf.Deg2Rad;
            float x = cx + rimR * Mathf.Sin(b), y = cy + rimR * Mathf.Cos(b);
            if (!HallBuilder.OnDeckFootprint(hall.transform, x, y)) continue;   // the arc ends where the deck does
            yield return WalkTo("rim arc " + off.ToString("0") + " deg", ToUnity(x, y, RouteGraph.DeckFloorH), WaypointTolerance);
            if (failures != before) yield break;
            if (Mathf.Abs(op.FloorY - RouteGraph.DeckFloorH) > 0.1f) { Bad("rim arc: the floor under the operator is " + op.FloorY.ToString("0.00") + " m, not the deck"); yield break; }
        }
        // back to the tunnel along the opening's centre line
        yield return WalkTo("rim to tunnel", ToUnity(ox + 1.5f, open.Y, RouteGraph.DeckFloorH), WaypointTolerance);
        if (failures == before) Ok("pool rim walkway");
    }
}
#endif
