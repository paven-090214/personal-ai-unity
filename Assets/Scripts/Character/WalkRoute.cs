using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace PersonalAI.Character
{
    // The baked mesh already includes the actor's clearance from furniture.
    internal sealed class WalkRoute
    {
        private readonly List<Vector3> points = new List<Vector3>();
        private int next;
        public IReadOnlyList<Vector3> Points => points;
        public int Next => next;
        private const float SampleRadius = 0.1f;

        public static bool Clear(Vector3 from, Vector3 to)
        {
            return !NavMesh.Raycast(from, to, out _, NavMesh.AllAreas);
        }

        public static bool Contains(Vector3 place)
        {
            return NavMesh.SamplePosition(place, out var hit, SampleRadius, NavMesh.AllAreas) &&
                Vector3.ProjectOnPlane(hit.position - place, Vector3.up).magnitude < 0.02f;
        }

        // The nearest place where Kei can stand.
        public static bool Nearest(Vector3 place, out Vector3 found)
        {
            bool any = NavMesh.SamplePosition(place, out var hit, 3f, NavMesh.AllAreas);
            found = hit.position;
            return any;
        }

        public static Vector3 SteerFromEdge(Vector3 position, Vector3 heading, Vector3 forward, float maxDegrees)
        {
            if (Clear(position, position + heading * 0.18f) ||
                !NavMesh.FindClosestEdge(position, out var edge, NavMesh.AllAreas)) return heading;
            var inward = Vector3.ProjectOnPlane(position - edge.position, Vector3.up).normalized;
            if (inward.sqrMagnitude < 0.01f) inward = edge.normal;
            var safe = Vector3.ProjectOnPlane(heading, inward) + inward * 0.18f;
            return Vector3.RotateTowards(forward, safe.normalized, maxDegrees * Mathf.Deg2Rad, 0f);
        }

        public static bool TryAdvance(Vector3 position, ref Vector3 heading, float distance, out Vector3 next)
        {
            next = position + heading * distance;
            if (Clear(position, next)) return true;
            // A path corner can lie exactly on a polygon edge. Try a short inward arc.
            if (!NavMesh.FindClosestEdge(position, out var boundary, NavMesh.AllAreas)) return false;
            var inward = Vector3.ProjectOnPlane(position - boundary.position, Vector3.up).normalized;
            if (inward.sqrMagnitude < 0.01f) inward = boundary.normal;
            var tangent = Vector3.ProjectOnPlane(heading, inward);
            if (tangent.sqrMagnitude < 0.1f) return false;
            heading = (tangent.normalized + inward * 0.15f).normalized;
            next = position + heading * distance;
            return Clear(position, next);
        }

        // How far a straight move can go before it leaves the walkable area.
        public static float Reach(Vector3 from, Vector3 direction, float distance)
        {
            return NavMesh.Raycast(from, from + direction * distance, out var hit, NavMesh.AllAreas) ? hit.distance : distance;
        }

        // Length of the remaining route, and the direction in which it leaves.
        public static bool Measure(Vector3 from, Vector3 target, out float length, out Vector3 direction)
        {
            length = 0f;
            direction = Vector3.zero;
            var path = new NavMeshPath();
            if (!NavMesh.SamplePosition(from, out var origin, SampleRadius, NavMesh.AllAreas) ||
                !NavMesh.SamplePosition(target, out var end, SampleRadius, NavMesh.AllAreas) ||
                !NavMesh.CalculatePath(origin.position, end.position, NavMesh.AllAreas, path) ||
                path.status != NavMeshPathStatus.PathComplete) return false;
            var corners = path.corners;
            for (int i = 1; i < corners.Length; i++)
            {
                length += Vector3.Distance(corners[i - 1], corners[i]);
                if (direction == Vector3.zero && (Vector3.Distance(from, corners[i]) > 0.3f || i == corners.Length - 1))
                    direction = Vector3.ProjectOnPlane(corners[i] - from, Vector3.up);
            }
            return true;
        }

        public bool Plan(Vector3 start, Vector3 target)
        {
            points.Clear();
            next = 0;
            var path = new NavMeshPath();
            if (!NavMesh.SamplePosition(start, out var origin, SampleRadius, NavMesh.AllAreas) ||
                !NavMesh.SamplePosition(target, out var end, SampleRadius, NavMesh.AllAreas) ||
                !NavMesh.CalculatePath(origin.position, end.position, NavMesh.AllAreas, path) ||
                path.status != NavMeshPathStatus.PathComplete) return false;

            var corners = path.corners;
            for (int i = 1; i < corners.Length - 1; i++)
            {
                var corner = corners[i];
                var inward = (corners[i - 1] - corner).normalized + (corners[i + 1] - corner).normalized;
                var candidate = corner - inward.normalized * 0.32f;
                if (NavMesh.SamplePosition(candidate, out var hit, SampleRadius, NavMesh.AllAreas) &&
                    Clear(corners[i - 1], hit.position) && Clear(hit.position, corners[i + 1]))
                    corners[i] = hit.position;
            }
            for (int i = 1; i < corners.Length - 1; i++)
            {
                var corner = corners[i];
                float radius = Mathf.Min(0.72f, Mathf.Min(Vector3.Distance(corner, corners[i - 1]),
                    Vector3.Distance(corner, corners[i + 1])) * 0.45f);
                var entry = Vector3.MoveTowards(corner, corners[i - 1], radius);
                var exit = Vector3.MoveTowards(corner, corners[i + 1], radius);
                // Round only corners whose entire shortcut stays inside the walkable area.
                while (radius > 0.05f && !Clear(entry, exit))
                {
                    radius *= 0.5f;
                    entry = Vector3.MoveTowards(corner, corners[i - 1], radius);
                    exit = Vector3.MoveTowards(corner, corners[i + 1], radius);
                }
                if (radius <= 0.05f)
                {
                    points.Add(corner);
                    continue;
                }
                for (int j = 0; j <= 8; j++)
                {
                    float t = j / 8f;
                    points.Add(Vector3.Lerp(Vector3.Lerp(entry, corner, t), Vector3.Lerp(corner, exit, t), t));
                }
            }
            points.Add(end.position);
            return true;
        }

        public Vector3 LookAhead(Vector3 position, out float remaining)
        {
            while (next < points.Count - 1 && Vector3.Distance(position, points[next]) < 0.22f &&
                   Clear(position, points[next + 1])) next++;
            var aim = points[next];
            remaining = Vector3.Distance(position, aim);
            for (int i = next + 1; i < points.Count; i++)
            {
                var segment = points[i] - points[i - 1];
                if (remaining < 0.55f)
                {
                    var candidate = Vector3.MoveTowards(points[i - 1], points[i], 0.55f - remaining);
                    if (Clear(position, candidate)) aim = candidate;
                }
                remaining += segment.magnitude;
            }
            return Vector3.ProjectOnPlane(aim - position, Vector3.up);
        }
    }
}
