using System.Collections.Generic;
using EmergencyVR.Patient.Presentation;
using UnityEngine;

namespace EmergencyVR.Medical.Interaction
{
    /// <summary>The patient lying on the ground as a segment from the feet to the top of the head (horizontal plane).</summary>
    public readonly struct PatientFootprint
    {
        public readonly Vector3 Feet, Head, Chest;
        public readonly bool Valid;
        PatientFootprint(Vector3 feet, Vector3 head, Vector3 chest) { Feet = feet; Head = head; Chest = chest; Valid = true; }

        public static PatientFootprint Of(PatientVisualController visuals)
        {
            if (visuals == null || visuals.Rig == null || visuals.Rig.head == null || visuals.ChestAnchor == null) return default;
            var chest = visuals.ChestRestPosition; var head = visuals.Rig.head.position;
            var axis = Flat(head - chest);
            if (axis.sqrMagnitude < 1e-4f) axis = Vector3.forward;
            axis.Normalize();
            var body = visuals.Rig.GetComponent<ArticulatedPatient>();
            Vector3 feet = chest - axis * 1.25f;
            if (body != null && body.ankles != null && body.ankles.Length >= 2 && body.ankles[0] != null && body.ankles[1] != null)
                feet = (body.ankles[0].position + body.ankles[1].position) * .5f - axis * .08f;
            return new PatientFootprint(Flat(feet), Flat(head + axis * .14f), Flat(chest));
        }

        public Vector3 HeadAxis { get { var a = Head - Feet; return a.sqrMagnitude < 1e-4f ? Vector3.forward : a.normalized; } }
        /// <summary>Unit vector across the body (right of the head axis, seen from above).</summary>
        public Vector3 Lateral => Vector3.Cross(Vector3.up, HeadAxis).normalized;
        public static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0, v.z);

        public Vector3 Closest(Vector3 point)
        {
            var p = Flat(point); var d = Head - Feet; float length = d.sqrMagnitude;
            float t = length < 1e-6f ? 0 : Mathf.Clamp01(Vector3.Dot(p - Feet, d) / length);
            return Feet + d * t;
        }
        public float Distance(Vector3 point) => Vector3.Distance(Flat(point), Closest(point));

        /// <summary>Moves a point horizontally out of the body to <paramref name="clearance"/> metres from its axis.</summary>
        public Vector3 PushOut(Vector3 point, float clearance)
        {
            var closest = Closest(point); var away = Flat(point) - closest;
            if (away.sqrMagnitude < 1e-4f) away = Lateral;
            var result = closest + away.normalized * clearance;
            return new Vector3(result.x, point.y, result.z);
        }

        /// <summary>+1 or -1: the side of the body where <paramref name="viewer"/> is.</summary>
        public float SideOf(Vector3 viewer)
        {
            float d = Vector3.Dot(Flat(viewer) - Chest, Lateral);
            return d >= 0 ? 1 : -1;
        }
    }

    /// <summary>
    /// Walking routes for the supporting cast on a 20 cm grid: furniture, walls and the patient's body are avoided,
    /// characters and portable equipment are not obstacles. Cells inside an obstacle stay reachable at a high cost,
    /// so a character starting or finishing next to furniture is never stuck.
    /// </summary>
    public static class SceneWalkPlanner
    {
        const float Cell = .2f, Radius = .2f, PatientClearance = .5f;
        static readonly Collider[] overlaps = new Collider[16];

        public static List<Vector3> Plan(Vector3 from, Vector3 to, PatientFootprint patient)
        {
            from.y = to.y = 0;
            var min = Vector3.Min(from, to) - new Vector3(3, 0, 3); var max = Vector3.Max(from, to) + new Vector3(3, 0, 3);
            int width = Mathf.Clamp(Mathf.CeilToInt((max.x - min.x) / Cell) + 1, 2, 220), depth = Mathf.Clamp(Mathf.CeilToInt((max.z - min.z) / Cell) + 1, 2, 220);
            var blocked = new Dictionary<int, bool>();
            Vector3 Centre(int x, int z) => new Vector3(min.x + x * Cell, 0, min.z + z * Cell);
            bool Blocked(int x, int z)
            {
                int key = x * 1000 + z;
                if (blocked.TryGetValue(key, out var value)) return value;
                value = Obstructed(Centre(x, z), patient);
                blocked[key] = value; return value;
            }
            (int, int) Index(Vector3 p) => (Mathf.Clamp(Mathf.RoundToInt((p.x - min.x) / Cell), 0, width - 1), Mathf.Clamp(Mathf.RoundToInt((p.z - min.z) / Cell), 0, depth - 1));
            var start = Index(from); var goal = Index(to);
            var cost = new Dictionary<int, float>(); var parent = new Dictionary<int, int>();
            var open = new SortedSet<(float, int)>();
            int Key((int x, int z) c) => c.x * 1000 + c.z;
            cost[Key(start)] = 0; open.Add((Vector3.Distance(from, to), Key(start)));
            int expansions = 0; bool found = false;
            while (open.Count > 0 && expansions++ < 9000)
            {
                var current = open.Min; open.Remove(current);
                int cx = current.Item2 / 1000, cz = current.Item2 % 1000;
                if (cx == goal.Item1 && cz == goal.Item2) { found = true; break; }
                bool inside = Blocked(cx, cz);
                for (int dx = -1; dx <= 1; dx++)
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        if (dx == 0 && dz == 0) continue;
                        int nx = cx + dx, nz = cz + dz;
                        if (nx < 0 || nz < 0 || nx >= width || nz >= depth) continue;
                        bool target = nx == goal.Item1 && nz == goal.Item2;
                        float step = (dx != 0 && dz != 0 ? 1.4142f : 1) * Cell;
                        // Leaving an obstacle is cheap (start beside the patient); entering one is a last resort.
                        if (!target && Blocked(nx, nz) && !inside) step *= 30;
                        float next = cost[current.Item2] + step;
                        int key = nx * 1000 + nz;
                        if (cost.TryGetValue(key, out var known) && known <= next) continue;
                        if (cost.ContainsKey(key)) open.Remove((known + Vector3.Distance(Centre(nx, nz), to), key));
                        cost[key] = next; parent[key] = current.Item2;
                        open.Add((next + Vector3.Distance(Centre(nx, nz), to), key));
                    }
            }
            var path = new List<Vector3>();
            if (!found) { path.Add(to); return path; }
            var cells = new List<Vector3>();
            for (int key = Key(goal); ; key = parent[key])
            {
                cells.Add(Centre(key / 1000, key % 1000));
                if (key == Key(start) || !parent.ContainsKey(key)) break;
            }
            cells.Reverse();
            cells[0] = from; cells[cells.Count - 1] = to;
            // String pulling: keep only the corners needed to stay in free space.
            int anchor = 0; path.Add(from);
            while (anchor < cells.Count - 1)
            {
                int far = anchor + 1;
                for (int i = cells.Count - 1; i > anchor + 1; i--)
                    if (Clear(cells[anchor], cells[i], Blocked, Index)) { far = i; break; }
                path.Add(cells[far]); anchor = far;
            }
            path.RemoveAt(0);
            return path;
        }

        static bool Clear(Vector3 a, Vector3 b, System.Func<int, int, bool> blocked, System.Func<Vector3, (int, int)> index)
        {
            float length = Vector3.Distance(a, b);
            for (float d = .25f; d < length - .25f; d += .1f)
            {
                var cell = index(Vector3.Lerp(a, b, d / length));
                if (blocked(cell.Item1, cell.Item2)) return false;
            }
            return true;
        }

        public static bool Obstructed(Vector3 point, PatientFootprint patient)
        {
            if (patient.Valid && patient.Distance(point) < PatientClearance) return true;
            int count = Physics.OverlapCapsuleNonAlloc(point + Vector3.up * .38f, point + Vector3.up * 1.55f, Radius, overlaps, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (overlaps[i] != null && !MedicalPhysicalTool.IgnoredSurface(overlaps[i])) return true;
            return false;
        }

        /// <summary>A free standing spot near <paramref name="preferred"/> (the first of a few rings around it).</summary>
        public static Vector3 FreeSpot(Vector3 preferred, PatientFootprint patient)
        {
            preferred.y = 0;
            if (!Obstructed(preferred, patient)) return preferred;
            for (float r = .15f; r <= .6f; r += .15f)
                for (int i = 0; i < 8; i++)
                {
                    var candidate = preferred + Quaternion.Euler(0, i * 45, 0) * Vector3.forward * r;
                    if (!Obstructed(candidate, patient)) return candidate;
                }
            return preferred;
        }
    }
}
