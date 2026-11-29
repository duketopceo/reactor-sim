using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using ReactorSim;

// Batchmode check for the east wing (World rework U5), read from the BUILT objects: one root per RouteGraph space, every wing space inside
// its four caps (triangles, renderers, lights, colliders, measured here and judged by RouteGraph.EvaluateCaps), everything on the Wing
// layer (bar the control-room doorway frame and plate, which stay on the room layer), wing lights lighting only the Wing layer and never
// casting shadows, no room or hall light reaching the wing, the hall keeping no colliders and the deck no second deck mesh, and a rebuild
// twice giving identical counts. A negative control proves an over-cap count is reported. Prints "[WingCheck] OK/FAIL ..." and exits 0/1.
//   "<Unity.exe>" -batchmode -nographics -projectPath ReactorSim.Unity -executeMethod WingCheck.Run -quit -logFile out/unity-WingCheck.log
public static class WingCheck
{
    public static void Run()
    {
        int failures = 0;
        try
        {
            ControlRoomSceneBuilder.Build(false);
            var first = Measure();
            failures += CheckCaps(first);
            failures += CheckRules();
            failures += CheckNegativeControl();

            ControlRoomSceneBuilder.Build(false);
            var second = Measure();
            failures += Report(RootCount() == WingBuilder.RootNames.Length, "rebuilding twice leaves one root per wing space");
            foreach (var kv in first)
                failures += Report(second.ContainsKey(kv.Key) && Same(kv.Value, second[kv.Key]),
                    $"rebuilding twice gives identical counts for {kv.Key} ({Format(kv.Value)} / {(second.ContainsKey(kv.Key) ? Format(second[kv.Key]) : "missing")})");
        }
        catch (System.Exception ex)
        {
            Debug.LogError("[WingCheck] FAIL exception: " + ex);
            failures++;
        }
        Debug.Log("[WingCheck] " + (failures == 0 ? "PASS" : "FAILED") + ", " + failures + " failures");
        if (Application.isBatchMode) EditorApplication.Exit(failures == 0 ? 0 : 1);
    }

    private static Dictionary<string, RouteGraph.Caps> Measure()
    {
        var measured = new Dictionary<string, RouteGraph.Caps>();
        foreach (var space in RouteGraph.Spaces)
        {
            if (space.Existing) continue;
            var root = GameObject.Find(space.RootName);
            if (root != null) measured[space.Id] = WingBuilder.Measure(root);
        }
        return measured;
    }

    private static string Format(RouteGraph.Caps c) { return $"tris {c.Triangles}, renderers {c.Renderers}, lights {c.Lights}, colliders {c.Colliders}"; }

    private static bool Same(RouteGraph.Caps a, RouteGraph.Caps b)
    {
        return a.Triangles == b.Triangles && a.Renderers == b.Renderers && a.Lights == b.Lights && a.Colliders == b.Colliders;
    }

    private static int CheckCaps(Dictionary<string, RouteGraph.Caps> measured)
    {
        foreach (var space in RouteGraph.Spaces)
        {
            if (space.Existing) continue;
            RouteGraph.Caps m;
            if (!measured.TryGetValue(space.Id, out m)) continue;
            Debug.Log($"[WingCheck] usage {space.Id}: tris {m.Triangles}/{space.Caps.Triangles}, renderers {m.Renderers}/{space.Caps.Renderers}, "
                      + $"colliders {m.Colliders}/{space.Caps.Colliders}, lights {m.Lights}/{space.Caps.Lights}");
        }
        var bad = RouteGraph.EvaluateCaps(measured);
        foreach (var line in bad) Debug.LogError("[WingCheck] FAIL " + line);
        return Report(bad.Count == 0, $"every wing space is within its caps ({bad.Count} breaches)") ;
    }

    // Deliberately low caps: the evaluator must name the space and the metric (and an unmeasured space must fail, not pass silently).
    private static int CheckNegativeControl()
    {
        var space = RouteGraph.Spaces[2];
        var over = RouteGraph.OverCap(new RouteGraph.Caps(1, 1, 0, 0), 2, 2, 1, 1);
        int f = Report(over.Count == 4, $"negative control: a deliberately low cap reports all four metrics ({string.Join(",", over.ToArray())})");
        var none = RouteGraph.EvaluateCaps(new Dictionary<string, RouteGraph.Caps>());
        f += Report(none.Count >= 4 && none.Exists(s => s.Contains(space.Id)), "negative control: unmeasured spaces fail, naming the space");
        return f;
    }

    private static int RootCount()
    {
        int n = 0;
        foreach (var go in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
            if (System.Array.IndexOf(WingBuilder.RootNames, go.name) >= 0) n++;
        return n;
    }

    private static int CheckRules()
    {
        int f = Report(RootCount() == WingBuilder.RootNames.Length, "one root per wing space: " + string.Join(", ", WingBuilder.RootNames));
        int offLayer = 0, badLight = 0, shadowLight = 0, badCollider = 0, shadowRenderers = 0, unbatched = 0;
        foreach (string name in WingBuilder.RootNames)
        {
            var root = GameObject.Find(name);
            if (root == null) { f += Report(false, name + " exists"); continue; }
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                bool roomSide = IsRoomSide(t, root.transform);
                bool isCollider = t.GetComponent<Collider>() != null;
                if (isCollider) { if (t.gameObject.layer != 2) badCollider++; }
                else if (t != root.transform && t.gameObject.layer != (roomSide ? 0 : WingBuilder.WingLayer)) offLayer++;
            }
            foreach (var l in root.GetComponentsInChildren<Light>(true))
            {
                if (l.cullingMask != 1 << WingBuilder.WingLayer) badLight++;
                if (l.shadows != LightShadows.None) shadowLight++;
            }
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off || r.receiveShadows) shadowRenderers++;
                if (r is MeshRenderer && r.enabled && !GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.BatchingStatic)) unbatched++;
            }
        }
        f += Report(offLayer == 0, $"every wing object is on the Wing layer, bar the doorway frame and plate (off-layer: {offLayer})");
        f += Report(badCollider == 0, $"every wing collider is on Ignore Raycast (others: {badCollider})");
        f += Report(badLight == 0 && shadowLight == 0, $"wing lights light only the Wing layer and cast no shadows (bad mask {badLight}, shadows {shadowLight})");
        f += Report(shadowRenderers == 0, $"no wing renderer casts or receives shadows ({shadowRenderers})");
        f += Report(unbatched == 0, $"every wing renderer is flagged for static batching ({unbatched} not)");

        int roomLightsOnWing = 0, hallLightsOnWing = 0, sceneLights = 0;
        foreach (var l in Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (IsUnderAnyWing(l.transform)) continue;
            sceneLights++;
            if ((l.cullingMask & (1 << WingBuilder.WingLayer)) != 0)
            {
                if (l.cullingMask == 1 << ControlRoomSceneBuilder.HallLayer) hallLightsOnWing++; else roomLightsOnWing++;
            }
        }
        f += Report(roomLightsOnWing == 0 && hallLightsOnWing == 0, $"no room or hall light reaches the Wing layer (room {roomLightsOnWing}, hall {hallLightsOnWing} of {sceneLights})");

        var hall = GameObject.Find(HallBuilder.RootName);
        int hallColliders = hall != null ? hall.GetComponentsInChildren<Collider>(true).Length : -1;
        f += Report(hallColliders == 0, $"the hall keeps no colliders (found {hallColliders})");
        var deck = GameObject.Find(WingBuilder.DeckRoot);
        int deckMeshes = 0;
        if (deck != null)
            foreach (var mf in deck.GetComponentsInChildren<MeshFilter>(true))
                if (mf.sharedMesh != null && hall != null && mf.sharedMesh == hall.transform.Find("Hall_Deck").GetComponent<MeshFilter>().sharedMesh) deckMeshes++;
        f += Report(deckMeshes == 0, $"the deck has no duplicate Hall_Deck mesh renderer ({deckMeshes}); its walkway collider uses the Hall_Deck mesh");
        var deckCollider = deck != null ? ControlRoomSceneBuilder.FindDeep(deck.transform, "COL_Deck_Floor") : null;
        var mc = deckCollider != null ? deckCollider.GetComponent<MeshCollider>() : null;
        f += Report(mc != null && hall != null && mc.sharedMesh == hall.transform.Find("Hall_Deck").GetComponent<MeshFilter>().sharedMesh, "the deck walkway collider is the Hall_Deck mesh");
        var lift = GameObject.Find(WingBuilder.LiftRoot);
        f += Report(lift != null && lift.GetComponent<LiftInteraction>() != null && lift.GetComponent<LiftInteraction>().carLight != null, "Wing_Lift carries a LiftInteraction with the car light");
        return f;
    }

    private static bool IsUnderAnyWing(Transform t)
    {
        for (; t != null; t = t.parent) if (System.Array.IndexOf(WingBuilder.RootNames, t.name) >= 0) return true;
        return false;
    }

    // The doorway frame and the control-door plate stand in the control room's east wall and keep the room layer (lit by the room lights).
    private static bool IsRoomSide(Transform t, Transform stop)
    {
        for (; t != null && t != stop; t = t.parent)
            if (t.name == "RS_WNG_ControlDoorFrame_PIV" || t.name == "plate.control_door") return true;
        return false;
    }

    private static int Report(bool ok, string what)
    {
        Debug.Log("[WingCheck] " + (ok ? "OK   " : "FAIL") + " " + what);
        return ok ? 0 : 1;
    }
}
