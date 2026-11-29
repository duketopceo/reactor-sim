using System.Collections.Generic;
using UnityEngine;
using ReactorSim.Session;

// Shows one tinted crew avatar per remote crew row (world rework U4, KTD7, KTD8). It consumes plain CrewRow data, so it works
// with whatever supplies a session snapshot; nothing in the Net code exposes a world snapshot yet, so nothing calls Apply today
// and solo play is unchanged. The template is the inactive crew FBX instance the scene builder places under this object.
public class CrewAvatarSpawner : MonoBehaviour
{
    public GameObject template;
    public string localPeerId = "";

    private readonly Dictionary<string, CrewAvatar> avatars = new Dictionary<string, CrewAvatar>();
    private readonly HashSet<string> keep = new HashSet<string>();
    private readonly List<string> gone = new List<string>();
    private float lastApplyTime;
    private bool hasLastApply;

    public int AvatarCount { get { return avatars.Count; } }

    /// <summary>The scene's crew spawner (inactive objects included), or null in a scene built without one.</summary>
    public static CrewAvatarSpawner Find()
    {
        return Object.FindAnyObjectByType<CrewAvatarSpawner>(FindObjectsInactive.Include);
    }

    /// <summary>Adapter from the session's crew entries to plain rows. The coordinates are the route frame (x, y plan, z height).</summary>
    public static List<CrewAvatarPoseModel.CrewRow> RowsFrom(IList<CrewMember> crew)
    {
        var rows = new List<CrewAvatarPoseModel.CrewRow>();
        if (crew == null) return rows;
        for (int i = 0; i < crew.Count; i++)
        {
            CrewMember m = crew[i];
            if (m == null) continue;
            rows.Add(new CrewAvatarPoseModel.CrewRow
            {
                PeerId = m.PeerId,
                LocationId = m.LocationId,
                X = (float)m.X,
                Y = (float)m.Y,
                Z = (float)m.Z,
                YawDeg = (float)m.YawDeg,
                Seated = m.Pose == CrewPose.Seated,
            });
        }
        return rows;
    }

    /// <summary>The wiring point for a session: call with each world snapshot once a session is active. A null snapshot clears the crew.</summary>
    public void ApplySnapshot(WorldSnapshot world)
    {
        Apply(world == null ? null : RowsFrom(world.Crew));
    }

    /// <summary>Creates, moves and removes avatars to match the rows. Rows that are the local peer, unplaced or non-finite spawn nothing.</summary>
    public void Apply(IList<CrewAvatarPoseModel.CrewRow> rows)
    {
        List<CrewAvatarPoseModel.Placement> plan = CrewAvatarPoseModel.Plan(rows, localPeerId);
        keep.Clear();
        float dt = CrewAvatarPoseModel.SnapshotInterval(hasLastApply, lastApplyTime, Time.time);
        lastApplyTime = Time.time;
        hasLastApply = true;
        foreach (var p in plan)
        {
            keep.Add(p.PeerId);
            CrewAvatar avatar;
            if (!avatars.TryGetValue(p.PeerId, out avatar) || avatar == null)
            {
                avatar = CrewAvatar.Create(template, "Crew_" + p.PeerId, transform);
                if (avatar == null) continue;
                avatars[p.PeerId] = avatar;
            }
            avatar.SetTintSlot(p.Slot);
            avatar.Drive(new Vector3(p.UnityX, p.UnityY, p.UnityZ), p.UnityYawDeg, p.Seated, dt);
        }
        gone.Clear();
        foreach (var kv in avatars) if (!keep.Contains(kv.Key)) gone.Add(kv.Key);
        foreach (string id in gone)
        {
            if (avatars[id] != null) Destroy(avatars[id].gameObject);
            avatars.Remove(id);
        }
    }

    /// <summary>Places an avatar directly (editor renders): a tinted model standing at a point with a yaw.</summary>
    public CrewAvatar Place(string name, Vector3 position, float yawDeg, int slot)
    {
        var avatar = CrewAvatar.Create(template, name, transform);
        if (avatar == null) return null;
        avatar.SetTint(CrewAvatarPoseModel.TintFor(slot));
        avatar.Drive(position, yawDeg, false, 0f);
        return avatar;
    }
}
