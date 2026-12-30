using System.Collections.Generic;
using UnityEngine;

namespace PersonalAI.Character
{
    // Where to stand to be with something: as near as Kei usually walks, facing it, and so that she gets there in one go. Nothing about
    // a certain thing is written down here.
    internal static class Vicinity
    {
        // Metres from its middle. What stands on a deep table is further away than what stands free.
        private const float Closest = 0.5f, Furthest = 1.6f, Step = 0.05f, RoundStep = 15f;
        // So much further away, turned aside and away from its front she is still with it. She never stands exactly where she wanted to.
        private const float Beside = 0.25f, Aside = 25f, AsideFront = 15f;
        // The directions from which something is used that has a front, in degrees to each side.
        private const float FrontAngle = 45f;
        // Metres of a longer way that a turn at its end by 90 degrees counts for, and a stand on the way.
        private const float TurnWorth = 4f, StandWorth = 15f;
        // How many walks are gone through at most. She stands and thinks meanwhile.
        private const int MostWalks = 8;

        // Whether she need not walk for it.
        public static bool With(Pose body, Vector3 thing, Vector3? front)
        {
            var way = Vector3.ProjectOnPlane(body.position - thing, Vector3.up);
            return way.magnitude > Step && Vector3.Angle(body.rotation * Vector3.forward, -way) <= Aside && Before(way, front, FrontAngle + AsideFront) &&
                Stand(thing, way.normalized, body.position.y, out var nearest) && way.magnitude <= Vector3.ProjectOnPlane(nearest - thing, Vector3.up).magnitude + Beside;
        }

        public static ReachSearch Look(OfficeLocomotion walker, Vector3 thing, Vector3? front) => new ReachSearch(search => Look(search, walker, thing, front));

        private static IEnumerable<int> Look(ReachSearch search, OfficeLocomotion walker, Vector3 thing, Vector3? front)
        {
            search.Problem = "Unreachable";
            var stands = new List<ReachPlan>();
            for (float round = 0f; round < 360f; round += RoundStep)
            {
                var away = Quaternion.Euler(0f, round, 0f) * Vector3.forward;
                if (!Before(away, front, FrontAngle) || !Stand(thing, away, walker.Position.y, out var stand) || !WalkRoute.Measure(walker.Position, stand, out float length, out _, true)) continue;
                var arrival = WalkRoute.Arrival(walker.Position, stand);
                float turn = arrival == Vector3.zero ? 0f : Vector3.Angle(arrival, -away);
                stands.Add(new ReachPlan { Stand = stand, Heading = Mathf.Repeat(round + 180f, 360f), Cost = length + Vector3.Distance(stand, thing) + turn / 90f * TurnWorth });
                yield return 0;
            }
            stands.Sort((a, b) => a.Cost.CompareTo(b.Cost));
            float least = float.PositiveInfinity;
            for (int i = 0; i < stands.Count && i < MostWalks && stands[i].Cost < least; i++)
            {
                var plan = stands[i];
                foreach (int part in walker.Foresee(plan.Stand, plan.Heading)) yield return part;
                var seen = walker.Foresight;
                if (!seen.Reachable) continue;
                plan.Cost += (seen.Stands + seen.Spins) * StandWorth;
                if (plan.Cost >= least) continue;
                least = plan.Cost;
                plan.Begins = seen.First;
                search.Plan = plan;
                search.Problem = null;
            }
        }

        private static bool Before(Vector3 away, Vector3? front, float angle) => !front.HasValue || Vector3.Angle(Vector3.ProjectOnPlane(front.Value, Vector3.up), away) <= angle;

        // The nearest place in that direction where she usually walks.
        private static bool Stand(Vector3 thing, Vector3 away, float level, out Vector3 stand)
        {
            for (float far = Closest; far <= Furthest; far += Step)
            {
                stand = new Vector3(thing.x, level, thing.z) + away * far;
                if (WalkRoute.Contains(stand)) return true;
            }
            stand = default;
            return false;
        }
    }
}
