using System.Collections.Generic;
using UnityEngine;

namespace PersonalAI.Character
{
    // Walks to a place in the mind before Kei decides to go there, by the same rules as the real walk: the first steps, the route
    // and the last steps. It tells whether she gets there in one go, or would have to stand still on the way and set off again.
    // It takes a few milliseconds, so it is done in pieces.
    internal sealed class Foresight
    {
        // Metres for each picture. The real walk takes about as much in one frame.
        private const float Stride = 0.03f;
        // So many metres before the end of the first steps the walk loop begins to take over, and she already follows the route.
        private const float Blending = 0.09f;
        // Nobody walks further than this in a room.
        private const float Furthest = 40f;
        // The real walk is never exactly where it was expected. The last steps have to work this far before and after as well.
        private static readonly float[] Early = { 0f, -0.05f, 0.05f };
        // How much of the choosing is done at once. See WayChoice.
        private const int Work = 40, MostWork = 300, Pictures = 10;
        // Walks with different first steps that are gone through until one gets there in one go.
        private const int MostTries = 4;
        private readonly OfficeLocomotion walker;
        private readonly WalkTurn clips;
        // For the first steps and for the last ones.
        private readonly WayFinder ways, ends;
        private readonly WalkRoute planned = new WalkRoute(), route = new WalkRoute();
        private readonly List<WalkTurnSet.Step> refused = new List<WalkTurnSet.Step>();
        private WayChoice.Option chosen;
        private Pose from;

        // Whether there is a way at all, how long it is in metres, and whether she would come to a stand before its end: 0 or 1.
        public bool Reachable { get; private set; }
        public float Length { get; private set; }
        public int Stands { get; private set; }
        // How often she would turn while she hardly gets on.
        public int Spins { get; private set; }
        // With which steps she has to begin for that, on a longer walk.
        public FirstSteps First { get; private set; }
        // Where she would come to a stand, or where the last steps begin.
        public Vector3 Halt { get; private set; }

        public Foresight(OfficeLocomotion walker, WalkTurn clips, Rehearsal rehearsal)
        {
            this.walker = walker;
            this.clips = clips;
            ways = new WayFinder(clips, new WayChoice(rehearsal)) { Route = planned };
            ends = new WayFinder(clips, new WayChoice(rehearsal)) { Route = route };
        }

        // From a stand to a stand that faces a heading. The outcome is known once this has come to its end.
        public IEnumerable<int> See(Pose start, bool beside, Vector3 target, float heading)
        {
            from = start;
            First = null;
            Reachable = false;
            Length = 0f;
            Stands = Spins = 0;
            bool near = beside && !WalkRoute.Roomy(from.position, from.rotation * Vector3.forward);
            ways.Facing = ends.Facing = heading;
            Halt = from.position;
            route.Near = near;
            if (!route.PlanApproach(from.position, target, heading, near)) yield break;
            Reachable = true;
            var end = route.Points[route.Points.Count - 1];
            ways.Goal = ends.Goal = new Vector3(end.x, from.position.y, end.z);
            Look(from, ref near, target);
            ways.From = from;
            ways.Near = near;
            route.LookAhead(from.position, out float remaining);
            Length = remaining;
            // Without the local clips she turns on the spot in any case.
            if (!ways.Curved || OfficeLocomotion.IsThere(remaining, Mathf.DeltaAngle(from.rotation.eulerAngles.y, heading))) yield break;
            ways.Choice.Clear();
            if (remaining <= ways.Longest)
            {
                ways.ToGoal(ways.Longest);
                foreach (int part in Choose(ways.Choice, near, int.MaxValue)) yield return part;
                if (chosen != null)
                {
                    if (chosen.spins) Spins++;
                    yield break;
                }
            }
            planned.Follow(route);
            ways.ToRoute();
            yield return 0;
            foreach (int part in Try(false, target, heading, near)) yield return part;
            if (First != null) yield break;
            ways.ToOpen();
            yield return 0;
            foreach (int part in Try(true, target, heading, near)) yield return part;
            if (First != null) yield break;
            // She has to go somewhere else first and look for the way again from there. What comes after that makes no difference.
            Stands = 1;
        }

        // Goes through the walks that begin with some of these first steps, and takes the first one that gets there in one go.
        private IEnumerable<int> Try(bool open, Vector3 target, float heading, bool near)
        {
            for (int i = 0; i < MostTries; i++)
            {
                WayChoice.Option first = null;
                while (first == null && ways.Choice.Count > 0)
                {
                    first = ways.Choice.Best(near, Work, true);
                    yield return 0;
                }
                if (first == null) break;
                Stands = Spins = 0;
                refused.Clear();
                var body = Leaves(first.way);
                bool beside = near;
                if (open)
                {
                    Look(body, ref beside, target);
                    if (!route.PlanApproach(body.position, target, heading, beside)) Stands = 1;
                }
                else
                {
                    route.Follow(planned);
                    route.Join(from.position, first.joined);
                }
                if (Stands == 0)
                    foreach (int part in Walk(body, Phase(first.step), 0f, target, beside, open)) yield return part;
                if (Stands == 0 && Spins == 0 && !first.spins)
                {
                    First = new FirstSteps { way = first, open = open, from = from };
                    break;
                }
                ways.Choice.Drop(first.to);
            }
            ways.Choice.Clear();
        }

        private static Pose Leaves(StepPlan first) => first.At(1f - Blending / first.Length);
        private float Phase(WalkTurnSet.Step first) => Mathf.Repeat(first.walkOut - Blending / clips.Stride, 1f);

        // Whether she still gets to the end of this route in one go, when she walks already and some last steps did not lead there.
        public bool GoesOn(Pose body, float phase, WalkRoute way, Vector3 target, Vector3 goal, float? heading, IEnumerable<WalkTurnSet.Step> without, bool joining)
        {
            Stands = Spins = 0;
            route.Follow(way);
            refused.Clear();
            refused.AddRange(without);
            ends.Facing = heading;
            ends.Goal = goal;
            foreach (int _ in Walk(body, Mathf.Repeat(phase, 1f), Blending, target, way.Near, joining)) { }
            return Stands == 0 && Spins == 0;
        }

        // The same by another way to the goal, which ends with a straight line of that length. See Route.
        public bool GoesBy(float straight, Pose body, float phase, Vector3 target, Vector3 goal, float heading, bool near)
        {
            if (!route.PlanApproach(body.position, target, heading, near, straight)) return false;
            other.Follow(route);
            return GoesOn(body, phase, other, target, goal, heading, None, false);
        }

        // The way that was gone through last, from its beginning.
        public WalkRoute Route => other;
        private readonly WalkRoute other = new WalkRoute();
        private static readonly WalkTurnSet.Step[] None = new WalkTurnSet.Step[0];

        // Along the route to the last steps. Phase is where she is in the walk loop, and gone how far she has walked in it.
        private IEnumerable<int> Walk(Pose body, float phase, float gone, Vector3 target, bool near, bool joining)
        {
            // Whatever ends this walk before its last steps is a stand on the way.
            Stands++;
            for (int i = 0; gone < Furthest; i++)
            {
                if (i % Pictures == 0) yield return 0;
                Halt = body.position;
                Look(body, ref near, target);
                var direction = route.LookAhead(body.position, out float remaining);
                float angle = Vector3.SignedAngle(body.rotation * Vector3.forward, direction, Vector3.up);
                // She would stop and turn there, or has come past the place from which the last steps begin.
                joining &= Mathf.Abs(angle) > OfficeLocomotion.Joined;
                if (remaining < Stride || Mathf.Abs(angle) > OfficeLocomotion.Sharpest(near || joining)) yield break;
                float at = phase;
                var last = ends.Last(remaining, gone < Blending ? null : (System.Func<WalkTurnSet.Turn, float>)(next => Mathf.Repeat(next.walkIn - at, 1f)), Stride / clips.Stride, refused, out _, out bool possible);
                if (last == null && refused.Count > 0 && !possible && remaining < OfficeLocomotion.LastChance) yield break;
                if (last != null)
                {
                    bool spins = false;
                    foreach (float early in Early)
                    {
                        ends.From = new Pose(body.position + body.rotation * Vector3.forward * early, body.rotation);
                        ends.Choice.Clear();
                        ends.ToGoal(last.longest + Stride + 0.01f, last);
                        yield return 0;
                        foreach (int part in Choose(ends.Choice, near, MostWork)) yield return part;
                        if (chosen == null) break;
                        spins |= chosen.spins;
                    }
                    if (chosen != null)
                    {
                        if (spins) Spins++;
                        Stands--;
                        yield break;
                    }
                    // Another one may begin with the next foot.
                    refused.Add(last);
                    Look(body, ref near, target);
                }
                if (!WalkRoute.Steer(body, ends.Goal, angle, Stride, remaining, walker.TurnsPerSecond * Stride / walker.Pace(remaining, angle), near, out body)) yield break;
                gone += Stride;
                phase = Mathf.Repeat(phase + Stride / clips.Stride, 1f);
            }
        }

        // The same as in the walk: beside the goal and where she comes from she may be closer to the furniture.
        private void Look(Pose body, ref bool near, Vector3 target)
        {
            near = OfficeLocomotion.Close(body, near, target, route.Straight);
            route.Near = near;
            ends.From = body;
            ends.Near = near;
        }

        private IEnumerable<int> Choose(WayChoice choice, bool near, int most)
        {
            chosen = null;
            while (chosen == null && choice.Count > 0 && most > 0)
            {
                chosen = choice.Best(near, Work);
                most -= Work;
                yield return 0;
            }
            choice.Clear();
        }
    }

    // The steps with which a walk begins that gets there in one go, and from where. Open: they do not lead onto the route.
    internal sealed class FirstSteps
    {
        public WayChoice.Option way;
        public bool open;
        public Pose from;
    }
}
