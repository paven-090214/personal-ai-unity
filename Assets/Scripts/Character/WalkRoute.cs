using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace PersonalAI.Character
{
    // The baked mesh already includes the actor's clearance from furniture. Near stands for the area with less of it.
    internal sealed class WalkRoute
    {
        private readonly List<Vector3> points = new List<Vector3>();
        private int next;
        // The way begins or ends close to furniture, and Kei may pass its points at some distance.
        private bool leaving;
        public IReadOnlyList<Vector3> Points => points;

        // The same way from the same place on.
        public void Follow(WalkRoute other)
        {
            points.Clear();
            points.AddRange(other.points);
            next = other.next;
            leaving = other.leaving;
            Entry = other.Entry;
            Straight = other.Straight;
            Near = other.Near;
        }

        public int Next => next;
        // How far from a corner she may leave the straight way to it.
        internal const float Rounding = 0.72f;
        private const float SampleRadius = 0.1f, Deeper = 0.1f, Aslant = 0.5f;
        // So far outside a place still counts as inside.
        private const float EdgeTolerance = 0.02f;
        // The direction in which she comes to a place is that of so many metres before it.
        private const float LastPart = 1f;
        // Lengths of the straight line at the end of a walk that has to end facing something.
        internal static readonly float[] Straights = { 1.5f, 1.2f, 0.9f, 0.6f, 0.4f };
        // How tightly she walks round a corner, how far she needs to stop after it, and what a missing metre of that and a turn
        // on the spot count for, in metres of a longer way.
        private const float Radius = 0.35f, StopRoom = 0.2f, ShortLine = 5f, SpotTurn = 2.5f, SpotAngle = 12f;

        private static NavMeshQueryFilter Area(bool near) => near ? WalkSurface.Near : WalkSurface.Usual;

        public static bool Clear(Vector3 from, Vector3 to, bool near = false)
        {
            if (!NavMesh.Raycast(from, to, out _, Area(near))) return true;
            // A place on the edge may be a hair outside, and no way would lead from there. She may go along the edge and away from it,
            // but not further out.
            if (!NavMesh.SamplePosition(from, out var hit, SampleRadius, Area(near))) return false;
            var inside = Vector3.ProjectOnPlane(hit.position - from, Vector3.up);
            return inside.magnitude < EdgeTolerance && !NavMesh.Raycast(from + inside.normalized * (inside.magnitude + 0.001f), to + inside.normalized * (inside.magnitude + 0.001f), out _, Area(near));
        }

        // Free way between two places close to furniture. Kei may have come to stand a little closer to it than she should.
        public static bool Beside(Vector3 from, Vector3 to)
        {
            return NavMesh.SamplePosition(from, out var hit, SampleRadius, Area(true)) &&
                Vector3.ProjectOnPlane(hit.position - from, Vector3.up).magnitude < 0.05f && Clear(hit.position, to, true);
        }

        public static bool Contains(Vector3 place, bool near = false)
        {
            return NavMesh.SamplePosition(place, out var hit, SampleRadius, Area(near)) &&
                Vector3.ProjectOnPlane(hit.position - place, Vector3.up).magnitude < EdgeTolerance;
        }

        // Well inside, with free way ahead.
        public static bool Roomy(Vector3 place, Vector3 ahead)
        {
            return Contains(place) && NavMesh.FindClosestEdge(place, out var edge, Area(false)) && edge.distance > 0.03f && Clear(place, place + ahead * 0.3f);
        }

        // The nearest place where Kei can stand.
        public static bool Nearest(Vector3 place, out Vector3 found)
        {
            bool any = NavMesh.SamplePosition(place, out var hit, 3f, Area(false));
            found = hit.position;
            return any;
        }

        public static Vector3 SteerFromEdge(Vector3 position, Vector3 heading, Vector3 forward, float maxDegrees, bool near = false)
        {
            if (Clear(position, position + heading * 0.18f, near) ||
                !NavMesh.FindClosestEdge(position, out var edge, Area(near))) return heading;
            var inward = Vector3.ProjectOnPlane(position - edge.position, Vector3.up).normalized;
            if (inward.sqrMagnitude < 0.01f) inward = edge.normal;
            var safe = Vector3.ProjectOnPlane(heading, inward) + inward * 0.18f;
            return Vector3.RotateTowards(forward, safe.normalized, maxDegrees * Mathf.Deg2Rad, 0f);
        }

        // One step along the way of the walk, turning by up to so many degrees. False when there is no room for it.
        public static bool Steer(Pose body, Vector3 goal, float angle, float distance, float remaining, float maxDegrees, bool near, out Pose next)
        {
            var heading = Quaternion.AngleAxis(Mathf.Clamp(angle, -maxDegrees, maxDegrees), Vector3.up) * body.rotation * Vector3.forward;
            // A goal beside furniture is approached directly.
            if (remaining >= 0.8f || !Clear(body.position, goal, near))
                heading = SteerFromEdge(body.position, heading, body.rotation * Vector3.forward, maxDegrees, near);
            bool free = TryAdvance(body.position, ref heading, Mathf.Min(distance, remaining), out var place, near);
            // Subtracting rounded world positions loses the direction of tiny first steps.
            next = new Pose(place, Quaternion.LookRotation(heading));
            return free;
        }

        public static bool TryAdvance(Vector3 position, ref Vector3 heading, float distance, out Vector3 next, bool near = false)
        {
            next = position + heading * distance;
            if (Clear(position, next, near)) return true;
            // A path corner can lie exactly on a polygon edge. Try a short inward arc.
            if (!NavMesh.FindClosestEdge(position, out var boundary, Area(near))) return false;
            var inward = Vector3.ProjectOnPlane(position - boundary.position, Vector3.up).normalized;
            if (inward.sqrMagnitude < 0.01f) inward = boundary.normal;
            var tangent = Vector3.ProjectOnPlane(heading, inward);
            if (tangent.sqrMagnitude < 0.1f) return false;
            heading = (tangent.normalized + inward * 0.15f).normalized;
            next = position + heading * distance;
            return Clear(position, next, near);
        }

        // How far a straight move can go before it leaves the walkable area.
        public static float Reach(Vector3 from, Vector3 direction, float distance, bool near = false)
        {
            return NavMesh.Raycast(from, from + direction * distance, out var hit, Area(near)) ? hit.distance : distance;
        }

        // Length of the remaining route, and the direction in which it leaves.
        public static bool Measure(Vector3 from, Vector3 target, out float length, out Vector3 direction, bool near = false)
        {
            length = 0f;
            direction = Vector3.zero;
            var path = new NavMeshPath();
            if (!NavMesh.SamplePosition(from, out var origin, SampleRadius, Area(near)) ||
                !NavMesh.SamplePosition(target, out var end, SampleRadius, Area(near)) ||
                !NavMesh.CalculatePath(origin.position, end.position, Area(near), path) ||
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

        // Where the straight line to the target begins, and its length. Zero for a walk that may end facing any way.
        public Vector3 Entry { get; private set; }
        public float Straight { get; private set; }
        // Whether the next steps may go through the area near furniture.
        public bool Near { get; set; }

        // The direction in which Kei would come to a place, or nothing when she is there already.
        public static Vector3 Arrival(Vector3 from, Vector3 place)
        {
            if (!Nearest(place, out var goal) || !Corners(from, goal, !Contains(from), out var corners)) return Vector3.zero;
            if (Vector3.Distance(from, goal) < 0.8f) return Vector3.zero;
            // After a corner shortly before the place she still comes partly from the way before it.
            var way = Vector3.zero;
            float left = LastPart;
            for (int i = corners.Count - 1; i > 0 && left > 0f; i--)
            {
                var part = Vector3.ClampMagnitude(Vector3.ProjectOnPlane(corners[i] - corners[i - 1], Vector3.up), left);
                way += part;
                left -= part.magnitude;
            }
            return way.normalized;
        }

        // Near: Kei is still close to something she used, outside the usual area.
        public bool Plan(Vector3 start, Vector3 target, bool near = false)
        {
            Straight = 0f;
            leaving = near;
            return Corners(start, target, near, out var corners) && Round(corners, near);
        }

        // Ends with a straight line along the heading, so that Kei turns while she walks and not after she has arrived.
        // Every length of that line is another way. The shortest one with the least turning is taken, or with a length that way.
        public bool PlanApproach(Vector3 start, Vector3 target, float heading, bool near, float? only = null)
        {
            var ahead = Quaternion.Euler(0f, heading, 0f) * Vector3.forward;
            List<Vector3> chosen = null;
            float best = float.PositiveInfinity;
            Straight = 0f;
            leaving = true;
            // The target may lie right on the edge.
            if (NavMesh.SamplePosition(target, out var edge, SampleRadius, WalkSurface.Near)) target = new Vector3(edge.position.x, target.y, edge.position.z) - ahead * 0.01f;
            float distance = Vector3.Distance(start, target);
            if (distance < 0.05f || distance < OfficeLocomotion.ShuffleRange && Beside(start, target))
                return Round(new List<Vector3> { start, target }, true);
            foreach (float length in Straights)
            {
                if (only.HasValue && length != only.Value) continue;
                var entry = target - ahead * length;
                if (!NavMesh.SamplePosition(entry, out var hit, SampleRadius, WalkSurface.Usual) || !Clear(hit.position, target, true) ||
                    !Corners(start, hit.position, near, out var corners)) continue;
                float turn = Mathf.Min(150f, Vector3.Angle(corners[corners.Count - 1] - corners[corners.Count - 2], ahead));
                float needed = Radius * Mathf.Tan(turn * 0.5f * Mathf.Deg2Rad) + StopRoom;
                float cost = length + Mathf.Max(0f, needed - length) * ShortLine + Turning(corners, ahead);
                if (cost >= best) continue;
                corners.Add(new Vector3(target.x, hit.position.y, target.z));
                best = cost;
                chosen = corners;
                Entry = hit.position;
                Straight = length;
            }
            // From close by, or where there is no room for a line. She turns on the spot in the end.
            if (!only.HasValue && (chosen == null || Vector3.Distance(start, target) < Straights[0]) && Corners(start, target, true, out var direct))
            {
                float turn = Vector3.Angle(direct[direct.Count - 1] - direct[direct.Count - 2], ahead);
                if (chosen == null || Turning(direct, ahead) + (turn > SpotAngle ? SpotTurn : 0f) < best)
                {
                    chosen = direct;
                    Straight = 0f;
                }
            }
            return chosen != null && Round(chosen, near);
        }

        // Metres, with every turn counted like a longer way.
        private static float Turning(List<Vector3> corners, Vector3 last)
        {
            float cost = 0f;
            for (int i = 1; i < corners.Count; i++)
            {
                var way = corners[i] - corners[i - 1];
                cost += way.magnitude + Vector3.Angle(way, i + 1 < corners.Count ? corners[i + 1] - corners[i] : last) / 90f;
            }
            return cost;
        }

        private static bool Corners(Vector3 start, Vector3 target, bool near, out List<Vector3> corners)
        {
            corners = null;
            var path = new NavMeshPath();
            // Back to where she usually walks first.
            bool outside = near && !Contains(start);
            var from = start;
            if (outside && NavMesh.SamplePosition(start, out var back, 1f, WalkSurface.Usual) && Clear(start, back.position, true))
            {
                // Not only to its edge, or she would walk along the furniture.
                var deeper = back.position + Vector3.ProjectOnPlane(back.position - start, Vector3.up).normalized * Deeper;
                from = Clear(back.position, deeper) ? deeper : back.position;
            }
            else outside = false;
            bool usual = NavMesh.SamplePosition(target, out var end, SampleRadius, WalkSurface.Usual);
            var filter = usual ? WalkSurface.Usual : WalkSurface.Near;
            if (!usual && !(near && NavMesh.SamplePosition(target, out end, SampleRadius, filter)) ||
                !NavMesh.SamplePosition(from, out var origin, SampleRadius, filter) ||
                !NavMesh.CalculatePath(origin.position, end.position, filter, path) ||
                path.status != NavMeshPathStatus.PathComplete) return false;
            corners = new List<Vector3>(path.corners);
            for (int i = 1; i < corners.Count - 1; i++)
            {
                var corner = corners[i];
                var inward = (corners[i - 1] - corner).normalized + (corners[i + 1] - corner).normalized;
                var candidate = corner - inward.normalized * 0.32f;
                if (NavMesh.SamplePosition(candidate, out var hit, SampleRadius, filter) &&
                    Clear(corners[i - 1], hit.position, near) && Clear(hit.position, corners[i + 1], near))
                    corners[i] = hit.position;
            }
            if (outside)
            {
                // Aslant, already on the way to where she goes.
                var further = Vector3.MoveTowards(corners[0], corners[1], Aslant);
                if (corners.Count > 1 && Clear(start, further, true)) corners[0] = further;
                corners.Insert(0, start);
            }
            if (corners.Count < 2) corners.Add(end.position);
            return true;
        }

        private bool Round(List<Vector3> corners, bool near)
        {
            points.Clear();
            next = 0;
            for (int i = 1; i < corners.Count - 1; i++)
            {
                var corner = corners[i];
                float radius = Mathf.Min(Rounding, Mathf.Min(Vector3.Distance(corner, corners[i - 1]),
                    Vector3.Distance(corner, corners[i + 1])) * 0.45f);
                var entry = Vector3.MoveTowards(corner, corners[i - 1], radius);
                var exit = Vector3.MoveTowards(corner, corners[i + 1], radius);
                // Round only corners whose entire shortcut stays inside the walkable area. The last one of an approach is close to its goal.
                bool close = near || Straight > 0f && i == corners.Count - 2;
                while (radius > 0.05f && !Clear(entry, exit, close))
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
            points.Add(corners[corners.Count - 1]);
            return true;
        }

        private bool Passed(Vector3 position)
        {
            var way = points[next + 1] - points[next];
            return Vector3.Distance(position, points[next]) < 1f && Vector3.Dot(position - points[next], way) > 0f;
        }

        // The place this far along the route, and how much of the route follows.
        public Vector3 Ahead(Vector3 position, float distance, out float rest) => Ahead(position, distance, out rest, out _);

        // Kei goes to a place this far along the route by a way of her own. The points before it are done.
        public void Join(Vector3 position, float distance)
        {
            Ahead(position, distance, out _, out int point);
            next = point;
        }

        private Vector3 Ahead(Vector3 position, float distance, out float rest, out int point)
        {
            var from = position;
            var found = position;
            rest = -distance;
            point = next;
            for (int i = next; i < points.Count; i++)
            {
                float length = Vector3.Distance(from, points[i]);
                if (rest < 0f)
                {
                    found = Vector3.MoveTowards(from, points[i], -rest);
                    point = i;
                }
                rest += length;
                from = points[i];
            }
            return found;
        }

        public Vector3 LookAhead(Vector3 position, out float remaining)
        {
            while (next < points.Count - 1 && (Vector3.Distance(position, points[next]) < 0.22f || leaving && Passed(position)) &&
                   Clear(position, points[next + 1], Near)) next++;
            var aim = points[next];
            remaining = Vector3.Distance(position, aim);
            for (int i = next + 1; i < points.Count; i++)
            {
                var segment = points[i] - points[i - 1];
                if (remaining < 0.55f)
                {
                    var candidate = Vector3.MoveTowards(points[i - 1], points[i], 0.55f - remaining);
                    if (Clear(position, candidate, Near)) aim = candidate;
                }
                remaining += segment.magnitude;
            }
            return Vector3.ProjectOnPlane(aim - position, Vector3.up);
        }
    }
}
