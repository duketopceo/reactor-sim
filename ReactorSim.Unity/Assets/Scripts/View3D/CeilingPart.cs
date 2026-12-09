using System.Collections.Generic;
using UnityEngine;

// Marker for the ceiling parts Blender tags with the custom property "ceiling" (Ceiling, fixture panels, housings, frames, room lights).
// BlenderAssetPostprocessor adds it on import. No logic here beyond the shared helpers the render and perf tools use, so the top view hides
// the ceiling and the fixture scan finds its panels in one place.
public class CeilingPart : MonoBehaviour
{
    // A fixture light panel is named Fixture_<digits>; FixtureHousing_*, FixtureFrame* and the rest of the tagged parts are not panels.
    public static bool IsFixturePanelName(string name)
    {
        const string prefix = "Fixture_";
        if (name == null || name.Length <= prefix.Length || !name.StartsWith(prefix, System.StringComparison.Ordinal)) return false;
        for (int i = prefix.Length; i < name.Length; i++)
            if (name[i] < '0' || name[i] > '9') return false;
        return true;
    }

    // Disables every enabled renderer that carries the marker and returns them so the caller can restore them.
    public static List<Renderer> HideRenderers()
    {
        var hidden = new List<Renderer>();
        foreach (var part in FindObjectsByType<CeilingPart>(FindObjectsSortMode.None))
            foreach (var r in part.GetComponents<Renderer>())
                if (r.enabled) { r.enabled = false; hidden.Add(r); }
        return hidden;
    }

    // Screen rectangles (x, y, w, h in pixels, y from the bottom like a render texture) of the marked Fixture_<digits> panel renderers that are
    // in front of the camera, each grown by expand (0.1 = 10 percent) on every side.
    public static List<int[]> FixtureScreenRects(Camera cam, int width, int height, float expand)
    {
        var rects = new List<int[]>();
        foreach (var part in FindObjectsByType<CeilingPart>(FindObjectsSortMode.None))
        {
            if (!IsFixturePanelName(part.gameObject.name)) continue;
            var r = part.GetComponent<Renderer>();
            if (r == null || !r.enabled) continue;
            var rect = ProjectBounds(cam, r.bounds, width, height, expand);
            if (rect != null) rects.Add(rect);
        }
        return rects;
    }

    static int[] ProjectBounds(Camera cam, Bounds b, int width, int height, float expand)
    {
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        Vector3 c = b.center, e = b.extents;
        for (int i = 0; i < 8; i++)
        {
            var corner = c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
            Vector3 sp = cam.WorldToScreenPoint(corner);
            if (sp.z <= 0f) return null;
            if (sp.x < minX) minX = sp.x;
            if (sp.x > maxX) maxX = sp.x;
            if (sp.y < minY) minY = sp.y;
            if (sp.y > maxY) maxY = sp.y;
        }
        float w = maxX - minX, h = maxY - minY;
        minX -= w * expand; maxX += w * expand; minY -= h * expand; maxY += h * expand;
        int x0 = Mathf.FloorToInt(minX), y0 = Mathf.FloorToInt(minY);
        return new[] { x0, y0, Mathf.CeilToInt(maxX) - x0, Mathf.CeilToInt(maxY) - y0 };
    }
}
