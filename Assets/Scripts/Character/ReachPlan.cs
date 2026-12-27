using System.Collections.Generic;
using PersonalAI.Interactions;
using UnityEngine;

namespace PersonalAI.Character
{
    // Where to stand, how to bend and which hand to use for bringing the palm to one place.
    public struct ReachPlan
    {
        public Vector3 Stand;
        // Degrees clockwise from the world's z axis.
        public float Heading;
        public Bend Bend;
        public bool Left;
        // Index into the grips.
        public int Grip;
        // By how many degrees the hand slopes down towards the fingers.
        internal float Slope;
        // The palm at the end, and the foot of the item there. Flat is the palm without a slope, seen from the foot.
        internal Pose Palm, Foot, Flat;
        // Where the elbow points, seen from the body.
        internal Vector3 Pole;
        internal float Cost;
    }

    // Tries places round the item and picks the posture that is easiest for the back, the knees and the wrist.
    // Nothing about a certain table or thing is written down here.
    internal sealed class ReachPlanner
    {
        // Shares of the arm's length. Stretched out fully it looks stiff, and too close the elbow has no room.
        private const float Furthest = 0.96f, Closest = 0.45f, Stretched = 0.88f;
        // She never stops exactly where she wanted to. From where she stands a little more is allowed, or she would have
        // walked there for nothing.
        private const float Allowance = 0.03f, AllowedTurn = 8f, AllowedAside = 0.05f;
        // How far the back may bend, in degrees, and the knees, in metres.
        private const float LargestBend = 44f, LowestKnees = 0.24f, BendStep = 4f;
        // Bending far is much harder than bending a little: 20 degrees or 10 centimetres count as one.
        private const float BackEffort = 20f * 20f, KneeEffort = 0.1f * 0.1f;
        // How far a wrist goes: to the back or the inside of the hand, towards the little finger, and towards the thumb.
        private const float WristBack = 55f, WristOut = 32f, WristIn = 20f;
        private const float Step = 0.05f, FirstStep = 0.2f, LastStep = 0.8f;
        private static readonly float[] Aside = { 0f, 15f, -15f, 30f, -30f, 45f, -45f };
        // In front of the shoulder, and a little towards the middle.
        private static readonly float[] Across = { 0.14f, 0.07f };
        private static readonly float[] Slopes = { 0f, 15f, 30f, 45f };
        // The elbow hangs, near the body or a little away from it.
        private static readonly Vector3[] Poles = { new Vector3(0.25f, -0.8f, -0.55f), new Vector3(0.6f, -0.7f, -0.4f) };
        private const float RoundStep = 15f, LargestTurn = 180f, WalkedRound = 60f;
        // From the palm to the pads of the fingers.
        private const float Pads = 0.055f;
        // Half the thickness of the forearm and the hand, and how far the hand reaches past the palm.
        private const float ArmRadius = 0.03f, HandRadius = 0.014f, HandLength = 0.07f;
        private static readonly float[] Samples = { 0.3f, 0.45f, 0.6f, 0.75f, 0.9f, 1f };
        private static readonly Collider[] touched = new Collider[16];
        private readonly BodyLean body;
        private readonly Arm left, right;
        private readonly Transform carrier;
        // The way from which Kei comes.
        private Vector3 arrival;
        // Ways that cost this much more than the best one so far are left out.
        private const float Margin = 0.6f;
        private float spare, limit;
        private readonly List<ReachPlan> found = new List<ReachPlan>();

        public ReachPlanner(BodyLean body, Arm left, Arm right, Transform carrier)
        {
            this.body = body;
            this.left = left;
            this.right = right;
            this.carrier = carrier;
        }

        // The hand slopes down towards its fingers, as it does at the end of an arm that comes from above. On something flat the
        // pads of the fingers stay where they are, and beside something the palm does.
        public static Pose Sloped(Pose flat, float degrees)
        {
            var fingers = flat.rotation * Vector3.forward;
            var axis = Vector3.Cross(Vector3.up, fingers);
            if (degrees == 0f || axis.magnitude < 0.3f) return flat;
            var turn = Quaternion.AngleAxis(degrees, axis);
            var pivot = flat.position + fingers * (Pads * Mathf.Abs((flat.rotation * Vector3.up).y));
            return new Pose(pivot + turn * (flat.position - pivot), turn * flat.rotation);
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
                {
                    var round = Quaternion.Euler(0f, turn, 0f);
                    var flat = new Pose(round * palm.position, round * palm.rotation);
                    foreach (bool left in new[] { false, true })
                        if ((grip.hand & (left ? GripHand.Left : GripHand.Right)) != 0)
                            foreach (float slope in Slopes)
                                if (slope <= grip.slope) yield return new ReachPlan { Grip = i, Left = left, Foot = foot, Flat = flat, Slope = slope };
                }
            }
        }

        // Every way to put it down with the hand that holds it. Flat is that hand's palm seen from the foot.
        public static IEnumerable<ReachPlan> Rests(Grabbable item, RestPlace place, Pose flat, int grip, bool left, Transform carrier)
        {
            for (float heading = 0f; heading < 360f; heading += RoundStep)
            {
                if (!place.Fits(item, place.Heading + heading) || !place.Clear(item, place.Heading + heading, carrier)) continue;
                foreach (float slope in Slopes)
                    if (slope <= item.Grips[grip].slope)
                        yield return new ReachPlan { Grip = grip, Left = left, Foot = place.Stand(place.Heading + heading), Flat = flat, Slope = slope };
            }
        }

        // The best way from where Kei stands now, or from anywhere she can walk to.
        // "OutOfReach", "PathBlocked" or "Unreachable" when there is none.
        public string Choose(Grabbable item, IEnumerable<ReachPlan> ways, Pose now, bool stay, out ReachPlan best)
        {
            // Nearly always one of the easiest ways is free. The others are only worked out when none is.
            var options = new List<ReachPlan>(ways);
            string problem = Choose(item, options, now, stay, Margin, out best);
            return problem == null || problem == "OutOfReach" ? problem : Choose(item, options, now, stay, float.PositiveInfinity, out best);
        }

        private string Choose(Grabbable item, List<ReachPlan> ways, Pose now, bool stay, float margin, out ReachPlan best)
        {
            found.Clear();
            spare = margin;
            limit = float.PositiveInfinity;
            best = default;
            bool begun = false;
            arrival = Vector3.zero;
            foreach (var option in ways)
            {
                var way = option;
                way.Palm = way.Foot.In(Sloped(way.Flat, way.Slope));
                float facing = now.rotation.eulerAngles.y;
                Try(way, now.position, facing, now, found);
                if (stay) continue;
                if (!begun) arrival = WalkRoute.Arrival(now.position, way.Foot.position);
                begun = true;
                for (float turned = RoundStep; turned <= LargestTurn; turned += RoundStep)
                {
                    Try(way, now.position, facing + turned, now, found);
                    Try(way, now.position, facing - turned, now, found);
                }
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
                            Try(way, stand, straight + aside, now, found);
                        }
                }
            }
            if (found.Count == 0) return "OutOfReach";
            found.Sort((a, b) => a.Cost.CompareTo(b.Cost));
            Physics.SyncTransforms();
            bool free = false;
            // Places next to each other are reached the same way, so a few of the best tell enough.
            for (int i = 0; i < found.Count && i < 400; i += i < 5 ? 1 : 20)
            {
                best = found[i];
                if (!Free(best, item)) continue;
                free = true;
                if (stay || best.Stand == now.position || WalkRoute.Measure(now.position, best.Stand, out _, out _, true)) return null;
            }
            return free ? "Unreachable" : "PathBlocked";
        }

        // The same hand at the same place, from where Kei came to stand.
        public bool Again(ref ReachPlan plan, Pose now)
        {
            found.Clear();
            limit = float.PositiveInfinity;
            arrival = Vector3.zero;
            Try(plan, now.position, now.rotation.eulerAngles.y, now, found);
            if (found.Count > 0) plan = found[0];
            return found.Count > 0;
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
            float more = here ? AllowedAside : 0f, turned = here ? AllowedTurn : 0f;
            if (seen.z < 0.15f - more || aside > 47f + turned || seen.x * arm.Side < -0.05f - more || seen.x * arm.Side > 0.35f + more) return;
            float furthest = arm.Length * (Furthest + (here ? Allowance : 0f)), deepest = LargestBend + (here ? BendStep : 0f), best = float.PositiveInfinity;
            // Getting there counts too, and arriving from the front more than having to go round. For a few centimetres it is not
            // worth walking.
            var path = Vector3.ProjectOnPlane(stand - now.position, Vector3.up);
            float start = aside / 60f + Mathf.Abs(seen.x * arm.Side - 0.14f) * 2f + path.magnitude / 8f + Mathf.Abs(Mathf.DeltaAngle(now.rotation.eulerAngles.y, heading)) / 90f * Mathf.Exp(-path.magnitude) +
                (here ? 0f : path.magnitude < OfficeLocomotion.ShuffleRange ? 0.6f : 2f * Mathf.Exp(-path.magnitude)) + (way.Left ? 0.1f : 0f) + way.Slope / 150f +
                Coming(turn * Vector3.forward);
            if (start > limit || !here && !WalkRoute.Contains(stand, true)) return;
            for (float angle = 0f; angle <= deepest && angle * angle / BackEffort < Mathf.Min(best, limit - start); angle += BendStep)
            {
                var bend = new Bend { forward = angle, turn = angle == 0f ? 0f : -arm.Side * Mathf.Min(14f, 5f + angle * 0.3f) };
                var shoulder = body.Shoulder(stand, turn, bend, way.Left);
                var span = wrist - shoulder;
                float level = new Vector2(span.x, span.z).magnitude, high = furthest * furthest - level * level;
                if (high <= 0f) continue;
                bend.down = Mathf.Max(0f, -span.y - Mathf.Sqrt(high));
                // Bending the knees takes the hips back as well.
                if (bend.down > 0f)
                {
                    shoulder = body.Shoulder(stand, turn, bend, way.Left);
                    span = wrist - shoulder;
                    bend.down += Mathf.Max(0f, span.magnitude - furthest) * 1.5f;
                    if (bend.down > LowestKnees) continue;
                    shoulder = body.Shoulder(stand, turn, bend, way.Left);
                    span = wrist - shoulder;
                    if (span.magnitude > furthest + 0.005f) continue;
                }
                float length = span.magnitude;
                if (length < arm.Length * Closest) return;
                foreach (var pole in Poles)
                {
                    var side = new Vector3(pole.x * arm.Side, pole.y, pole.z).normalized;
                    var elbow = arm.Elbow(shoulder, wrist, turn * side);
                    arm.Wrist(wrist - elbow, way.Palm.rotation, out float back, out float out1);
                    if (Mathf.Abs(back) > WristBack + turned || out1 > WristOut + turned || out1 < -WristIn - turned) continue;
                    float cost = angle * angle / BackEffort + bend.down * bend.down / KneeEffort + Mathf.Max(0f, Mathf.Abs(back) - 15f) / 20f + Mathf.Max(0f, Mathf.Abs(out1) - 8f) / 12f +
                        Mathf.Max(0f, length / arm.Length - Stretched) * 6f + pole.x * 0.2f;
                    if (cost >= best) continue;
                    best = cost;
                    way.Stand = stand;
                    way.Heading = Mathf.Repeat(heading, 360f);
                    way.Bend = bend;
                    way.Pole = side;
                    way.Cost = start + cost;
                }
            }
            if (best == float.PositiveInfinity) return;
            results.Add(way);
            limit = Mathf.Min(limit, way.Cost + spare);
        }

        // Kei can walk round into a direction that is not too far from the one she comes from. Beyond that she would have to turn on
        // the spot in the end.
        private float Coming(Vector3 ahead)
        {
            if (arrival == Vector3.zero) return 0f;
            float round = Vector3.Angle(arrival, ahead);
            return round / 100f + Mathf.Max(0f, round - WalkedRound) / 30f;
        }

        // Whether the hand, the forearm and the thing get there without going through furniture or another thing.
        private bool Free(ReachPlan plan, Grabbable item)
        {
            var arm = plan.Left ? left : right;
            var turn = Quaternion.Euler(0f, plan.Heading, 0f);
            // The arm hangs beside the body before.
            var near = plan.Stand + turn * new Vector3(arm.Side * 0.17f, body.Shoulder(Vector3.zero, Quaternion.identity, default, plan.Left).y - arm.Length, 0.04f);
            bool held = item.State == GrabState.Held, hanging = held && item.Carry == CarryStyle.Hanging;
            float hang = hanging ? item.Hang(plan.Flat) : 0f;
            var carried = new Pose(near, hanging ? turn * ReachPath.Down(arm.Side) : plan.Palm.rotation);
            foreach (float share in Samples)
            {
                var palm = held ? ReachPath.Over(carried, plan.Palm, share, hang) : new Pose(ReachPath.At(near, plan.Palm, share), plan.Palm.rotation);
                var bend = new Bend { forward = plan.Bend.forward * share, down = plan.Bend.down * share, turn = plan.Bend.turn * share };
                var shoulder = body.Shoulder(plan.Stand, turn, bend, plan.Left);
                var wrist = shoulder + Vector3.ClampMagnitude(arm.Wrist(palm) - shoulder, arm.Length * 0.99f);
                var elbow = arm.Elbow(shoulder, wrist, turn * plan.Pole);
                if (share >= 0.6f && !Free(wrist, wrist + palm.rotation * Vector3.forward * HandLength, HandRadius, item)) return false;
                if (!Free(elbow, wrist, ArmRadius, item)) return false;
                if (held && share < 1f)
                {
                    var foot = palm.In(Sloped(plan.Flat, plan.Slope).See(Pose.identity));
                    int count = Physics.OverlapBoxNonAlloc(foot.position + foot.rotation * Vector3.up * (item.Size.y * 0.5f), item.Size * 0.5f - Vector3.one * 0.004f,
                        touched, foot.rotation, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                    if (!Free(count, item)) return false;
                }
            }
            return true;
        }

        private bool Free(Vector3 from, Vector3 to, float radius, Grabbable item)
        {
            foreach (var other in Grabbable.All)
                if (other != item && other.State != GrabState.Held)
                    for (int i = 0; i <= 4; i++)
                        if (other.Distance(other.Foot.See(new Pose(Vector3.Lerp(from, to, i / 4f), Quaternion.identity)).position) < radius) return false;
            return Free(Physics.OverlapCapsuleNonAlloc(from, to, radius, touched, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore), item);
        }

        private bool Free(int count, Grabbable item)
        {
            for (int i = 0; i < count; i++)
                if (!touched[i].transform.IsChildOf(item.transform) && !(carrier && touched[i].transform.IsChildOf(carrier))) return false;
            return true;
        }
    }

    // The one line along which a hand goes out to something and comes back.
    internal static class ReachPath
    {
        // Metres. The hand comes from behind its own back and from a little above, so the fingers close round the thing instead of
        // pushing it, and passes over the edge of the table on the way.
        private const float Clear = 0.06f, Behind = 0.05f, Above = 0.03f, Edge = 0.05f;
        // Shares of the way after which the hand has turned the way it takes hold, and the way it puts something down.
        private const float TurnedBy = 0.85f, LevelBy = 0.6f;

        // Share: 0 beside the body, 1 at the place.
        public static Vector3 At(Vector3 near, Pose far, float share) =>
            At(near, far, far.position + far.rotation * new Vector3(0f, Clear, -Behind) + Vector3.up * Above, Edge, share);

        // With empty hands.
        public static Pose To(Pose near, Pose far, float share) => new Pose(At(near.position, far, share), Turn(near, far, share / TurnedBy));

        // With a thing in the hand: straight up from its place, and high enough for what hangs below the hand.
        public static Pose Over(Pose near, Pose far, float share, float hang) =>
            new Pose(At(near.position, far, far.position + Vector3.up * (Clear + Above + hang * 0.35f), Edge + hang * 0.9f, share), Turn(near, far, share / LevelBy));

        // The palm while something hangs from the hand, seen from the body.
        public static Quaternion Down(float side) => Quaternion.LookRotation(new Vector3(0f, -1f, 0.1f), new Vector3(side, 0f, 0f));

        private static Quaternion Turn(Pose near, Pose far, float share) => Quaternion.Slerp(near.rotation, far.rotation, Mathf.SmoothStep(0f, 1f, share));

        private static Vector3 At(Vector3 near, Pose far, Vector3 before, float edge, float share)
        {
            var beside = near;
            beside.y = Mathf.Max(near.y, far.position.y + edge);
            float a = share, b = 1f - share;
            return near * (b * b * b) + beside * (3f * b * b * a) + before * (3f * b * a * a) + far.position * (a * a * a);
        }
    }
}
