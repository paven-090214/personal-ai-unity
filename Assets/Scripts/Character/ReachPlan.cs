using System.Collections.Generic;
using PersonalAI.Interactions;
using UnityEngine;

namespace PersonalAI.Character
{
    // Where to stand, how far to lean and which hand to use for bringing the palm to one place.
    public struct ReachPlan
    {
        public Vector3 Stand;
        // Degrees clockwise from the world's z axis.
        public float Heading, Lean;
        public bool Left;
        // Index into the grips.
        public int Grip;
        // The palm at the end, and the foot of the item there.
        internal Pose Palm, Foot;
        internal float Cost;
    }

    // Tries places round the item. Nothing about a certain table or thing is written down here.
    internal sealed class ReachPlanner
    {
        // Shares of the arm's length. Stretched out fully it looks stiff, and too close the elbow has no room.
        private const float Furthest = 0.97f, Closest = 0.45f;
        // She never stops exactly where she wanted to. From where she stands a little more is allowed, or she would have
        // walked there for nothing.
        private const float Allowance = 0.025f, AllowedTurn = 8f, AllowedAside = 0.05f, KeptLean = 6f;
        // Degrees between the forearm and the hand.
        private const float LargestBend = 75f;
        private const float Step = 0.03f, FirstStep = 0.2f, LastStep = 0.95f;
        private static readonly float[] Aside = { 0f, 15f, -15f, 30f, -30f };
        // In front of the shoulder, and a little towards the middle.
        private static readonly float[] Across = { 0.13f, 0.06f };
        private const float RoundStep = 15f;
        private readonly BodyLean body;
        private readonly Arm left, right;
        private readonly List<ReachPlan> found = new List<ReachPlan>();

        public ReachPlanner(BodyLean body, Arm left, Arm right)
        {
            this.body = body;
            this.left = left;
            this.right = right;
        }

        // Every way to take hold of an item whose foot is there.
        public static IEnumerable<ReachPlan> Grips(Grabbable item)
        {
            var foot = item.Foot;
            for (int i = 0; i < item.Grips.Count; i++)
            {
                var grip = item.Grips[i];
                var palm = foot.See(new Pose(grip.palm.position, grip.palm.rotation));
                for (float turn = -grip.spread; turn <= grip.spread; turn += RoundStep)
                    foreach (bool left in new[] { false, true })
                        if ((grip.hand & (left ? GripHand.Left : GripHand.Right)) != 0)
                            yield return new ReachPlan { Grip = i, Left = left, Foot = foot, Palm = new Pose(foot.position, foot.rotation * Quaternion.Euler(0f, turn, 0f)).In(palm) };
            }
        }

        // Every way to put it down with the hand that holds it. The hold is the foot seen from the palm.
        public static IEnumerable<ReachPlan> Rests(Grabbable item, RestPlace place, Pose hold, bool left, Transform carrier)
        {
            var palm = new Pose(-(Quaternion.Inverse(hold.rotation) * hold.position), Quaternion.Inverse(hold.rotation));
            for (float heading = 0f; heading < 360f; heading += RoundStep)
            {
                if (!place.Fits(item, place.Heading + heading) || !place.Clear(item, place.Heading + heading, carrier)) continue;
                var foot = place.Stand(place.Heading + heading);
                yield return new ReachPlan { Left = left, Foot = foot, Palm = foot.In(palm) };
            }
        }

        // The best way from where Kei stands now, or from anywhere she can walk to. "OutOfReach" or "Unreachable" when there is none.
        public string Choose(IEnumerable<ReachPlan> ways, Pose now, bool stay, out ReachPlan best)
        {
            found.Clear();
            best = default;
            foreach (var way in ways)
            {
                Try(way, now.position, now.rotation.eulerAngles.y, now, found);
                if (stay) continue;
                var arm = way.Left ? left : right;
                var ahead = Vector3.ProjectOnPlane(way.Palm.rotation * Vector3.forward, Vector3.up);
                // A hand that points straight down can come from every side.
                if (ahead.magnitude < 0.3f) ahead = now.rotation * Vector3.forward;
                float straight = Quaternion.LookRotation(ahead).eulerAngles.y;
                foreach (float aside in Aside)
                {
                    var turn = Quaternion.Euler(0f, straight + aside, 0f);
                    foreach (float across in Across)
                        for (float away = FirstStep; away < LastStep; away += Step)
                        {
                            var stand = way.Palm.position - turn * new Vector3(arm.Side * across, 0f, away);
                            stand.y = now.position.y;
                            if (WalkRoute.Contains(stand)) Try(way, stand, straight + aside, now, found);
                        }
                }
            }
            if (found.Count == 0) return "OutOfReach";
            found.Sort((a, b) => a.Cost.CompareTo(b.Cost));
            // Places next to each other are reached the same way, so a few of the best tell enough.
            for (int i = 0; i < found.Count && i < 200; i += i < 5 ? 1 : 20)
            {
                best = found[i];
                if (stay || best.Stand == now.position || WalkRoute.Measure(now.position, best.Stand, out _, out _)) return null;
            }
            return "Unreachable";
        }

        private void Try(ReachPlan way, Vector3 stand, float heading, Pose now, List<ReachPlan> results)
        {
            var arm = way.Left ? left : right;
            var turn = Quaternion.Euler(0f, heading, 0f);
            var wrist = arm.Wrist(way.Palm);
            // Reaching across the body or to something behind looks wrong even when it is near enough.
            var seen = Quaternion.Inverse(turn) * (way.Palm.position - stand);
            var ahead = Quaternion.Inverse(turn) * (way.Palm.rotation * Vector3.forward);
            float aside = new Vector2(ahead.x, ahead.z).magnitude < 0.3f ? 0f : Mathf.Abs(Mathf.Atan2(ahead.x, ahead.z)) * Mathf.Rad2Deg;
            bool here = stand == now.position;
            float more = here ? AllowedAside : 0f;
            if (seen.z < 0.15f - more || aside > 40f + (here ? AllowedTurn : 0f) || seen.x * arm.Side < -0.05f - more || seen.x * arm.Side > 0.35f + more) return;
            float most = BodyLean.Largest - (here ? 0f : KeptLean), furthest = arm.Length * (Furthest + (here ? Allowance : 0f));
            for (float lean = 0f; lean <= most; lean += 2f)
            {
                var shoulder = body.Shoulder(stand, turn, lean, way.Left);
                var span = wrist - shoulder;
                if (span.magnitude > furthest) continue;
                float bend = Vector3.Angle(span, way.Palm.rotation * Vector3.forward);
                if (span.magnitude < arm.Length * Closest || bend > LargestBend + (here ? AllowedTurn : 0f)) return;
                way.Stand = stand;
                way.Heading = Mathf.Repeat(heading, 360f);
                way.Lean = lean;
                way.Cost = lean / 40f + aside / 60f + bend / 200f + Mathf.Abs(seen.x * arm.Side - 0.12f) * 2f +
                    Vector3.Distance(stand, now.position) / 15f + (way.Left ? 0.1f : 0f);
                results.Add(way);
                return;
            }
        }
    }
}
