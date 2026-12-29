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
        // The palm when it holds the item, and where it arrives before that or leaves afterwards. The foot of the item there.
        // Flat is the palm without a slope, seen from the foot.
        internal Pose Palm, First, Foot, Flat;
        // Where the elbow points, seen from the body.
        internal Vector3 Pole;
        internal float Cost;
        // How far the hand goes up first on its way there and back, from 0 to 1. Only as much as what is in the way needs.
        internal float Lift, LiftBack;
    }

    // Tries places round the item and picks the posture that is easiest for the back, the knees and the wrist.
    // Nothing about a certain table or thing is written down here.
    internal sealed class ReachPlanner
    {
        // Shares of the arm's length. Stretched out fully it looks stiff, and too close the elbow has no room.
        private const float Furthest = 0.95f, Closest = 0.45f, Stretched = 0.88f;
        // She never stops exactly where she wanted to. From where she stands a little more is allowed, or she would have
        // walked there for nothing.
        private const float Allowance = 0.03f, AllowedTurn = 8f, AllowedAside = 0.05f;
        // How far the back may bend, in degrees, and the knees, in metres.
        private const float LargestBend = 44f, LowestKnees = 0.24f, BendStep = 4f;
        // Bending far is much harder than bending a little: 24 degrees or 5 centimetres count as one. Whoever bows also gives way in
        // the knees, by this many metres for each degree, and that is not hard at all.
        // Up to some degrees the knees have nothing to do with it.
        private const float BackEffort = 24f * 24f, KneeEffort = 0.05f * 0.05f, KneesAlong = 0.003f, KneesFrom = 16f, FirstKnee = 8f;
        // The arm comes first. If there is a place from which it reaches the thing at ease on its own, or almost, no other place
        // counts. After that she rather bends where she already stands than walks, up to this many degrees.
        private const float Almost = 0.12f, BendsInPlace = 24f, Second = 50f, Third = 100f, EaseBack = 45f, EaseAside = 25f, EaseLength = 0.94f;
        // How far a wrist goes: to the back of the hand, to the inside, towards the little finger, and towards the thumb. And how
        // far the forearm rolls with the palm up and down.
        private const float WristBack = 50f, WristInside = 60f, WristOut = 35f, WristIn = 20f, PalmUp = 90f, PalmDown = 75f;
        private const float Step = 0.05f, FirstStep = 0.2f, LastStep = 0.8f;
        private static readonly float[] Aside = { 0f, 15f, -15f, 30f, -30f, 45f, -45f }, AsideEdge = { 0f, 20f, -20f, 40f, -40f, 60f, -60f, 80f, -80f, 100f, -100f };
        // In front of the shoulder, and a little towards the middle.
        private static readonly float[] Across = { 0.14f, 0.07f };
        private static readonly float[] Slopes = { 0f, 15f, 30f, 45f, 60f, 75f };
        // Under an edge the thumb only gets over it when the hand slopes.
        private const float LeastEdge = 30f;
        // The elbow hangs, near the body or a little away from it. With the palm up it is easier close to the ribs.
        private static readonly Vector3[] Poles = { new Vector3(0.02f, -0.85f, -0.5f), new Vector3(0.25f, -0.8f, -0.55f), new Vector3(0.6f, -0.7f, -0.4f) };
        private const float RoundStep = 15f, LargestTurn = 180f, WalkedRound = 60f;
        // Half the thickness of the forearm and the hand, and how far the hand reaches past the palm.
        private const float ArmRadius = 0.03f, HandRadius = 0.014f, HandLength = 0.07f, ToKnuckles = 0.02f;
        // The least room between what she puts down and other things on the way.
        private const float Beside = 0.003f;
        // A way is looked at closely, and with some room to spare until shortly before the place. A lower one needs more of it.
        private static readonly float[] Lifts = { 0f, 0.25f, 0.5f, 0.75f, 1f }, Samples = { 0.04f, 0.09f, 0.14f, 0.18f, 0.22f, 0.26f, 0.3f, 0.38f, 0.45f, 0.52f, 0.6f, 0.68f, 0.75f, 0.82f, 0.9f, 1f };
        private const float Spare = 0.012f, SpareHigh = 0.003f, SpareUntil = 0.8f;
        private static readonly Collider[] touched = new Collider[16];
        private readonly BodyLean body;
        private readonly Arm left, right;
        private readonly Transform carrier;
        // The way from which Kei comes.
        private Vector3 arrival;
        // Ways that cost this much more than the best one so far are left out.
        private const float Margin = 0.6f;
        private float spare, limit;
        private readonly List<ReachPlan> found = new List<ReachPlan>(), blocked = new List<ReachPlan>();
        // How many different ways are tried, and what counts as nearly the same place. Metres and degrees.
        private const int MostBlocked = 40;
        // How much more a place with enough room may cost than one where something is close.
        private const float RoomWorth = 1f;
        private const float Next = 0.12f, NextTurn = 20f;

        public ReachPlanner(BodyLean body, Arm left, Arm right, Transform carrier)
        {
            this.body = body;
            this.left = left;
            this.right = right;
            this.carrier = carrier;
        }

        private static IEnumerable<float> SlopesOf(Grip grip)
        {
            foreach (float slope in Slopes)
                if (slope <= grip.slope && (grip.kind != GripKind.Edge || slope >= LeastEdge)) yield return slope;
        }

        // Every way to take hold of an item whose foot is there.
        public static IEnumerable<ReachPlan> Grips(Grabbable item)
        {
            var foot = item.Foot;
            for (int i = 0; i < item.Grips.Count; i++)
            {
                var grip = item.Grips[i];
                var palm = foot.See(new Pose(grip.palm.position, grip.palm.rotation));
                var middle = grip.middle ? Vector3.ProjectOnPlane(foot.See(new Pose(grip.middle.position, Quaternion.identity)).position, Vector3.up) : Vector3.zero;
                for (float turn = -grip.spread; turn <= grip.spread; turn += RoundStep)
                {
                    var round = Quaternion.Euler(0f, turn, 0f);
                    var flat = new Pose(middle + round * (palm.position - middle), round * palm.rotation);
                    foreach (bool left in new[] { false, true })
                        if ((grip.hand & (left ? GripHand.Left : GripHand.Right)) != 0)
                            foreach (float slope in SlopesOf(grip)) yield return new ReachPlan { Grip = i, Left = left, Foot = foot, Flat = flat, Slope = slope };
                }
            }
        }

        // Every way to put it down with the hand that holds it. Flat is that hand's palm seen from the foot.
        public static IEnumerable<ReachPlan> Rests(Grabbable item, RestPlace place, Pose flat, int grip, bool left, Transform carrier)
        {
            for (float heading = 0f; heading < 360f; heading += RoundStep)
            {
                if (!place.Fits(item, place.Heading + heading) || !place.Clear(item, place.Heading + heading, carrier)) continue;
                foreach (float slope in SlopesOf(item.Grips[grip]))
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
                var grip = item.Grips[way.Grip];
                way.Palm = ReachPath.Grasp(item, grip, way.Foot, way.Flat, way.Slope, 1f, out _);
                way.First = ReachPath.Grasp(item, grip, way.Foot, way.Flat, way.Slope, 0f, out _);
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
                foreach (float aside in grip.kind == GripKind.Edge ? AsideEdge : Aside)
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
            bool free = false, tight = false;
            ReachPlan second = default;
            blocked.Clear();
            for (int i = 0; i < found.Count && blocked.Count < MostBlocked; i++)
            {
                best = found[i];
                if (tight && best.Cost > second.Cost + RoomWorth) break;
                if (Blocked(best)) continue;
                bool there = Free(ref best, item, out bool roomy);
                if (!there || !roomy) blocked.Add(best);
                // Where it is narrow, another place may have more room.
                if (!there || !roomy && tight) continue;
                free = true;
                if (!stay && best.Stand != now.position && !WalkRoute.Measure(now.position, best.Stand, out _, out _, true)) continue;
                if (roomy) return null;
                tight = true;
                second = best;
            }
            best = second;
            if (tight) return null;
            return free ? "Unreachable" : "PathBlocked";
        }

        // Places next to each other are reached the same way. What is in the way of one is in the way of the other.
        private bool Blocked(ReachPlan plan)
        {
            foreach (var other in blocked)
                if (other.Left == plan.Left && other.Grip == plan.Grip && other.Slope == plan.Slope && other.Foot == plan.Foot &&
                    Vector3.Distance(other.Stand, plan.Stand) < Next && Mathf.Abs(Mathf.DeltaAngle(other.Heading, plan.Heading)) < NextTurn) return true;
            return false;
        }

        // The same hand at the same place, from where Kei came to stand. She never stands exactly where she wanted to, and something
        // may have moved meanwhile, so the way is looked at again. The hand is already on it and only leaves it if it has to.
        public bool Again(ref ReachPlan plan, Pose now, Grabbable item)
        {
            float lift = plan.Lift;
            found.Clear();
            limit = float.PositiveInfinity;
            arrival = Vector3.zero;
            Try(plan, now.position, now.rotation.eulerAngles.y, now, found);
            if (found.Count == 0) return false;
            plan = found[0];
            Physics.SyncTransforms();
            return Free(ref plan, item, out _, lift);
        }

        private void Try(ReachPlan way, Vector3 stand, float heading, Pose now, List<ReachPlan> results)
        {
            var arm = way.Left ? left : right;
            var turn = Quaternion.Euler(0f, heading, 0f);
            Vector3 wrist = arm.Wrist(way.Palm), first = arm.Wrist(way.First);
            // Reaching across the body or to something behind looks wrong even when it is near enough.
            var seen = Quaternion.Inverse(turn) * (way.Palm.position - stand);
            bool here = stand == now.position;
            float more = here ? AllowedAside : 0f, turned = here ? AllowedTurn : 0f;
            if (seen.z < 0.15f - more || seen.x * arm.Side < -0.05f - more || seen.x * arm.Side > 0.35f + more) return;
            float furthest = arm.Length * (Furthest + (here ? Allowance : 0f)), deepest = LargestBend + (here ? BendStep : 0f), best = float.PositiveInfinity;
            // Getting there counts too, and arriving from the front more than having to go round. For a few centimetres it is not
            // worth walking.
            var path = Vector3.ProjectOnPlane(stand - now.position, Vector3.up);
            float start = Mathf.Abs(seen.x * arm.Side - 0.14f) * 2f + path.magnitude / 8f + Mathf.Abs(Mathf.DeltaAngle(now.rotation.eulerAngles.y, heading)) / 90f * Mathf.Exp(-path.magnitude) +
                (here ? 0f : path.magnitude < OfficeLocomotion.ShuffleRange ? 0.6f : 2f * Mathf.Exp(-path.magnitude)) + (way.Left ? 0.1f : 0f) +
                Coming(turn * Vector3.forward);
            if (start > limit || !here && !WalkRoute.Contains(stand, true)) return;
            for (float angle = 0f; angle <= deepest && angle * angle / BackEffort < Mathf.Min(best, limit - start); angle += BendStep)
            {
                var bend = new Bend { forward = angle, turn = angle == 0f ? 0f : -arm.Side * Mathf.Min(14f, 5f + angle * 0.3f) };
                var shoulder = Reaching(stand, turn, bend, arm, wrist, first, out var other);
                bend.down = Mathf.Max(Lower(shoulder, wrist, furthest), Lower(other, first, furthest));
                if (bend.down > LowestKnees) continue;
                // Bending the knees takes the hips back as well.
                if (bend.down > 0f)
                {
                    shoulder = Reaching(stand, turn, bend, arm, wrist, first, out other);
                    bend.down += Mathf.Max(0f, Vector3.Distance(shoulder, wrist) - furthest, Vector3.Distance(other, first) - furthest) * 1.5f;
                    if (bend.down > LowestKnees) continue;
                    shoulder = Reaching(stand, turn, bend, arm, wrist, first, out other);
                    if (Mathf.Max(Vector3.Distance(shoulder, wrist), Vector3.Distance(other, first)) > furthest + 0.005f) continue;
                }
                var span = wrist - shoulder;
                float length = span.magnitude;
                if (length < arm.Length * Closest) break;
                foreach (var pole in Poles)
                {
                    var side = new Vector3(pole.x * arm.Side, pole.y, pole.z).normalized;
                    var elbow = arm.Elbow(shoulder, wrist, turn * side);
                    arm.Wrist(wrist - elbow, way.Palm.rotation, out float back, out float out1);
                    float roll = arm.Roll(wrist - elbow, turn * side, way.Palm.rotation), knees = Mathf.Max(0f, bend.down - Mathf.Max(0f, angle - KneesFrom) * KneesAlong);
                    if (back > WristBack + turned || back < -WristInside - turned || out1 > WristOut + turned || out1 < -WristIn - turned ||
                        roll > PalmUp + turned || roll < -PalmDown - turned) continue;
                    float effort = angle * angle / BackEffort + knees * knees / KneeEffort + knees * FirstKnee;
                    float cost = effort + Mathf.Max(0f, Mathf.Abs(back) - 15f) / 20f + Mathf.Max(0f, Mathf.Abs(out1) - 12f) / 20f +
                        Mathf.Max(0f, Mathf.Abs(roll) - 40f) / 30f +
                        Mathf.Max(0f, length / arm.Length - Stretched) * 6f + Mathf.Abs(pole.x - 0.25f) * 0.4f;
                    if (here && angle <= BendsInPlace) cost += effort > Almost ? Second : 0f;
                    else if (here || angle > 0f || bend.down > 0f || Mathf.Abs(back) > EaseBack || Mathf.Abs(out1) > EaseAside || length > arm.Length * EaseLength) cost += Third;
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

        // The shoulder when the hand holds the thing, and when it arrives there.
        private Vector3 Reaching(Vector3 stand, Quaternion turn, Bend bend, Arm arm, Vector3 wrist, Vector3 first, out Vector3 arriving)
        {
            var shoulder = body.Shoulder(stand, turn, bend, arm.Left, out var inner);
            arriving = arm.Give(inner, shoulder, first);
            return arm.Give(inner, shoulder, wrist);
        }

        // By how much a shoulder has to come down for an arm of this length.
        private static float Lower(Vector3 shoulder, Vector3 wrist, float furthest)
        {
            var span = wrist - shoulder;
            float high = furthest * furthest - span.x * span.x - span.z * span.z;
            return high <= 0f ? float.PositiveInfinity : Mathf.Max(0f, -span.y - Mathf.Sqrt(high));
        }

        // Kei can walk round into a direction that is not too far from the one she comes from. Beyond that she would have to turn on
        // the spot in the end.
        private float Coming(Vector3 ahead)
        {
            if (arrival == Vector3.zero) return 0f;
            float round = Vector3.Angle(arrival, ahead);
            return round / 100f + Mathf.Max(0f, round - WalkedRound) / 30f;
        }

        // Whether the hand, the forearm and the thing get there and back without going through furniture or another thing, and
        // whether there is some room to spare. The lift that the hand already uses is kept if it can be.
        private bool Free(ref ReachPlan plan, Grabbable item, out bool roomy, float kept = -1f)
        {
            bool held = item.State == GrabState.Held;
            plan.Lift = Lowest(plan, item, held, kept, out roomy);
            if (plan.Lift > 1f) return false;
            // Back with the thing in the hand, or without it.
            plan.LiftBack = Lowest(plan, item, !held, -1f, out bool easy);
            roomy &= easy;
            return plan.LiftBack <= 1f;
        }

        // Infinite when every way goes through something.
        private float Lowest(ReachPlan plan, Grabbable item, bool held, float kept, out bool roomy)
        {
            roomy = true;
            if (kept >= 0f && Free(plan, item, held, kept, true)) return kept;
            foreach (float lift in Lifts)
                if (Free(plan, item, held, lift, true)) return lift;
            // Close to something is good enough where nothing else is, but not through it.
            roomy = false;
            if (kept >= 0f && Free(plan, item, held, kept, false)) return kept;
            for (int i = Lifts.Length - 1; i >= 0; i--)
                if (Free(plan, item, held, Lifts[i], false)) return Lifts[i];
            return float.PositiveInfinity;
        }

        private bool Free(ReachPlan plan, Grabbable item, bool held, float lift, bool spacious)
        {
            var arm = plan.Left ? left : right;
            var turn = Quaternion.Euler(0f, plan.Heading, 0f);
            bool hanging = held && item.Carry == CarryStyle.Hanging, upright = held && !hanging;
            var kind = item.Grips[plan.Grip].kind;
            // Fingers that go under something touch what it lies on.
            float ahead = kind == GripKind.Edge ? ToKnuckles : HandLength;
            var far = held ? plan.Palm : plan.First;
            float hang = hanging ? item.Hang(plan.Flat) : 0f;
            var seen = ReachPath.Sloped(plan.Flat, plan.Slope, kind).See(Pose.identity);
            float carriedSlope = ReachPath.CarriedSlope(kind);
            foreach (float share in Samples)
            {
                float room = spacious && share < SpareUntil ? lift < 1f ? Spare : SpareHigh : 0f;
                var bend = new Bend { forward = plan.Bend.forward * share, down = plan.Bend.down * share, turn = plan.Bend.turn * share };
                var shoulder = body.Shoulder(plan.Stand, turn, bend, plan.Left, out var inner);
                // The same as in HandMotion: the hand hangs beside the body, or it carries the thing, and that changes on the way.
                var near = new Pose(shoulder + turn * new Vector3(arm.Side * (held ? 0.1f : 0.05f), -arm.Length * (held ? 1.05f : 1f), held ? 0.065f : 0.04f), turn * ReachPath.Down(arm.Side));
                if (hanging)
                {
                    near = ReachPath.Loaded(near, plan.Flat, kind);
                    float changed = Mathf.SmoothStep(0f, 1f, (item.State == GrabState.Held ? share : 1f - share) * ReachPath.SlopedBy);
                    seen = ReachPath.Sloped(plan.Flat, item.State == GrabState.Held ? Mathf.Lerp(carriedSlope, plan.Slope, changed) : Mathf.Lerp(plan.Slope, carriedSlope, changed), kind).See(Pose.identity);
                }
                else if (upright)
                {
                    near = new Pose(shoulder + turn * ReachPath.Upright(arm.Side, arm.Length), turn * ReachPath.Ahead(plan.Palm.rotation, arm.Side * ReachPath.UprightTurn));
                    near.position.y += Mathf.Max(0f, plan.Foot.position.y + ReachPath.OverPlace - near.In(seen).position.y);
                }
                var palm = held ? ReachPath.Over(near, far, share, hang, lift) : ReachPath.To(near, far, share, kind, lift);
                if (upright)
                {
                    var foot = palm.In(seen);
                    var aside = item.Aside(foot, plan.Foot);
                    palm.position += aside;
                    foot.position += aside;
                    foreach (var other in Grabbable.All)
                        if (other != item && other.State != GrabState.Held && item.Gap(other, foot, out _) < Mathf.Min(Beside, item.Gap(other, plan.Foot, out _) - 0.002f)) return false;
                }
                shoulder = arm.Give(inner, shoulder, arm.Wrist(palm));
                var wrist = shoulder + Vector3.ClampMagnitude(arm.Wrist(palm) - shoulder, arm.Length * 0.99f);
                var elbow = arm.Elbow(shoulder, wrist, turn * plan.Pole);
                if (share >= 0.3f && !Free(wrist, palm.position + palm.rotation * Vector3.forward * ahead, HandRadius + room, item)) return false;
                if (!Free(elbow, wrist, ArmRadius + room, item)) return false;
                // Empty again, the hand slides away from what it has put down.
                if (held && share >= 1f && !Free(arm.Wrist(plan.First), plan.First.position + plan.First.rotation * Vector3.forward * ahead, HandRadius, item)) return false;
                if (held && share < 1f)
                {
                    var foot = palm.In(seen);
                    int count = Physics.OverlapBoxNonAlloc(foot.position + foot.rotation * Vector3.up * (item.Size.y * 0.5f), item.Size * 0.5f + Vector3.one * (room - 0.004f),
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
}
