using System.Collections.Generic;
using UnityEngine;

namespace PersonalAI.Character
{
    // Draws the ways that lead from a stand or from the walk to a goal, onto a route, or round to another direction. It does not
    // matter whether she is there already or only thinks of it: the walk and the forecast of a walk use the same ways.
    internal sealed class WayFinder
    {
        // What is left of the way after setting off has to be long enough for the last steps.
        private const float LeastRest = 1.05f;
        // From the walk she can still turn towards a goal this far aside, and without the local clips.
        private const float CurveAngle = 100f, StraightAngle = 45f;
        // How far she turns on the last metre before she stands, in degrees.
        private const float TurnPerMetre = 100f;
        // With more than this to turn in the end, she takes the last steps as early as she can. Degrees.
        private const float EarlyTurn = 30f;
        // Turning by half a circle needs this much of a way.
        private const float HalfTurnLength = 0.55f;
        // The first steps onto a route may bend by this many degrees without a second thought.
        private const float EasyBend = 70f;
        // How far she comes from where she looked round, in metres.
        private static readonly float[] RoundLengths = { 0.42f, 0.32f, 0.52f, 0.25f, 0.65f };
        // How much shorter than the clip a way of many steps may be.
        private const float LeastShare = 0.5f;
        private static readonly float[] RoundSides = { 0f, 30f, -30f, 60f, -60f, 90f, -90f, 130f, -130f, 180f };
        private static readonly float[] Leads = { 0.7f, 0.85f, 0.5f, 1f, 0.3f };
        private static readonly float[] Asides = { 0f, 35f, -35f };
        private static readonly float[] Joins = { 1f, 0.87f, 1.13f, 0.74f, 0.61f, 0.48f };
        // Further than this she always looks where she goes.
        private const float AsideLength = 1.5f;
        // How much of the way she looks where she goes on a short walk.
        private static readonly float[] Faces = { 1f, 0.7f, 0.4f, 0f };
        private static readonly float[] Shares = { 1f, 0.6f, 0.2f };
        private static readonly float[] Ends = { 0f, 0.4f, 0.8f };
        private static readonly float[] Bulges = { 0f, 0.12f, -0.12f, 0.25f, -0.25f };
        // How much she slows down where she turns, and the metres in which a longer way bends at both ends.
        private static readonly float[] Cares = { 0f, 0.5f, 1.2f }, Handles = { float.PositiveInfinity, 0.4f };
        private static readonly float[] WideShares = { 1f, 0.7f, 0.4f, 0f }, WideEnds = { 0f, 0.5f, 1f }, Widths = { 0.3f, 0.5f, 0.75f };
        // The metres on which she turns to the way and away from it.
        private static readonly float[] TurnLengths = { 0.6f, 1f, 0.4f };
        // The share of the last steps after which she begins to turn.
        private static readonly float[] FromWalk = { 0.12f, 0.35f }, FromStand = { 0.04f };
        private static readonly float[] StandShares = { 0.75f, 0.5f }, RoundShares = { 1f, 0.6f }, Behind = { 0.5f, 0.8f }, BehindSides = { 0f, 35f, -35f, 70f, -70f };
        // Where the first steps may lead when none of them gets onto the route: how far, and how much they bend on their way. With a lead
        // of more than one she goes aside from what is in front of her before she has turned.
        private static readonly float[] OpenLengths = { 0.7f, 0.8f, 0.9f }, OpenBends = { 0f, 30f, -30f, 45f, -45f }, OpenLeads = { 1.2f, 1.6f, 2f };
        // Degrees between two directions, how far she may then still have to turn while she walks on, and the room ahead for that.
        private const float OpenStep = 15f, OpenTurn = 100f, OpenRoom = 0.35f;
        private readonly WalkTurn clips;
        private readonly WalkRoute onwards = new WalkRoute();
        public readonly WayChoice Choice;
        // Where she is and which way she faces, the way she follows, and where it ends. Near: she may go close to furniture.
        public Pose From;
        public WalkRoute Route;
        public Vector3 Goal;
        public float? Facing;
        public bool Near;

        public WayFinder(WalkTurn clips, WayChoice choice)
        {
            this.clips = clips;
            Choice = choice;
        }

        private float Heading => From.rotation.eulerAngles.y;

        // Whether the local clips know where the feet stand.
        public bool Curved
        {
            get
            {
                foreach (var option in clips.Steps)
                    if (option.walkIn < 0f && option.contacts.Length > 0 && clips.Supports(option)) return true;
                return false;
            }
        }

        // Every clip that begins in Stand and may walk the way. Two or three steps are preferred, and the foot on the side to which
        // she goes. More steps than the way needs are shorter ones.
        private void Offer(System.Func<StepPlan> plan, float length, bool right, float cost)
        {
            var draft = new WayChoice.Draft(plan);
            foreach (var option in clips.Steps)
            {
                if (option.walkIn >= 0f || option.walkOut >= 0f || option.contacts.Length == 0 || !clips.Supports(option) || length > option.longest + 0.02f) continue;
                // Many tiny steps look like marching on the spot.
                if (length < option.shortest * LeastShare && option.contacts.Length > 5) continue;
                bool more = option.contacts.Length > 5;
                foreach (float care in Cares)
                {
                    float travel = Mathf.Clamp(length * (1f + care), option.shortest, option.longest);
                    if (care > 0f && travel < length * 1.1f) continue;
                    Choice.Add(new WayChoice.Option { draft = draft, care = care, step = option, travel = travel,
                        cost = cost + (more ? 0.3f : 0f) + Mathf.Abs(Mathf.Log(travel / option.natural)) * 0.1f + (LiftsRight(option) == right ? 0f : 0.1f) + care * 0.2f });
                }
            }
        }

        private static bool LiftsRight(WalkTurnSet.Step option)
        {
            var first = option.contacts[0];
            foreach (var contact in option.contacts)
                if (contact.to < first.to) first = contact;
            return !first.left;
        }

        public float Longest
        {
            get
            {
                float longest = 0f;
                foreach (var option in clips.Steps)
                    if (option.walkIn < 0f && option.walkOut < 0f && option.contacts.Length > 0) longest = Mathf.Max(longest, option.longest);
                return longest;
            }
        }

        // The last steps, when they have to begin within this share of the walk loop. Possible: some can still begin later on. Ahead is
        // the share of the loop that is left until a clip can take over, and nothing while none can.
        public WalkTurnSet.Step Last(float remaining, System.Func<WalkTurnSet.Turn, float> ahead, float within, List<WalkTurnSet.Step> refused, out float length, out bool possible)
        {
            WalkTurnSet.Step chosen = null;
            length = 0f;
            possible = false;
            float best = float.PositiveInfinity;
            bool curved = Curved;
            var direction = Vector3.ProjectOnPlane(Goal - From.position, Vector3.up);
            // Turning in the end takes longer steps than coming straight.
            float turning = curved && Facing.HasValue ? Vector3.Angle(Quaternion.Euler(0f, Facing.Value, 0f) * Vector3.forward, direction) / TurnPerMetre : 0f;
            if (ahead == null || Vector3.Angle(From.rotation * Vector3.forward, direction) > (curved ? CurveAngle : StraightAngle))
            {
                // She still turns towards it. With enough of the way left, some can begin afterwards.
                foreach (var option in clips.Steps)
                    possible |= option.walkIn >= 0f && option.shortest < remaining && clips.Supports(option) && !refused.Contains(option);
                return null;
            }
            foreach (var option in clips.Steps)
            {
                if (option.walkIn < 0f || !clips.Supports(option) || refused.Contains(option)) continue;
                float share = ahead(option);
                bool now = share <= within;
                float needed = remaining - share * clips.Stride;
                for (int i = 0; i < 2; i++, needed -= clips.Stride, now = false)
                {
                    float cost = Mathf.Abs(Mathf.Log(needed / option.natural)) + Mathf.Max(0f, turning - needed) * 2f;
                    if (needed < option.shortest || needed > option.longest) continue;
                    // The more there is left, the easier she turns on it. So the first chance is the best one.
                    if (now && turning * TurnPerMetre > EarlyTurn)
                    {
                        possible = true;
                        length = needed;
                        return option;
                    }
                    if (cost >= best) continue;
                    best = cost;
                    possible = true;
                    chosen = now ? option : null;
                    length = needed;
                }
            }
            return chosen;
        }

        // Ways to the goal that end facing the way she should.
        public void ToGoal(float longest, WalkTurnSet.Step ending = null) => ToPlace(Goal, Facing, longest, ending);

        public void ToPlace(Vector3 goal, float? heading, float longest, WalkTurnSet.Step ending)
        {
            bool moving = ending != null;
            var from = new Pose(From.position, From.rotation);
            goal.y = From.position.y;
            var line = goal - From.position;
            float distance = line.magnitude, start = Heading;
            float direction = distance > 0.02f ? Quaternion.LookRotation(line).eulerAngles.y : start;
            // For a step or two to the side she does not turn towards where she goes.
            float faces = moving ? 1f : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.35f, 0.95f, distance));
            float last = heading ?? Mathf.LerpAngle(start, direction, faces);
            float toWay = Mathf.DeltaAngle(start, direction), toLast = Mathf.DeltaAngle(start, last);
            if (distance > 0.5f) AlongTheWay(from, goal, toWay, toLast, longest, ending);
            foreach (float round in new[] { 0f, -360f * Mathf.Sign(toWay) })
            foreach (float part in Faces)
            {
                if (round != 0f && (Mathf.Abs(toWay) < 120f || moving)) continue;
                if (part < 1f && (moving || round != 0f || Mathf.Abs(toWay) < 40f || distance > AsideLength)) continue;
                float middle = Mathf.Lerp(toLast * 0.5f, toWay + round, faces * part);
                for (float more = -360f; more <= 360f; more += 360f)
                {
                    float end = toLast + more, turning = Mathf.Abs(middle) + Mathf.Abs(end - middle);
                    if (turning > 330f || Mathf.Abs(end - middle) > 200f) continue;
                    foreach (float share in Shares)
                    {
                        if (moving && share < 1f) continue;
                        var leaving = Quaternion.Euler(0f, moving ? start : start + (toWay + round) * share, 0f) * Vector3.forward;
                        foreach (float turned in Ends)
                        {
                            var arriving = Quaternion.Euler(0f, direction + turned * Mathf.Clamp(Mathf.DeltaAngle(direction, last), -90f, 90f), 0f) * Vector3.forward;
                            foreach (float bulge in Bulges)
                            foreach (float handles in Handles)
                            foreach (float begin in moving ? FromWalk : FromStand)
                            {
                                if (moving && bulge != 0f || handles < 1f && distance < 1f) continue;
                                StepPlan Plan() => StepPlan.Reach(from, goal, leaving, arriving, bulge, middle, end, begin, handles);
                                // Going round costs less than turning where she stands.
                                float around = Mathf.Sqrt(distance * distance + 4f * bulge * bulge);
                                float missing = Mathf.Max(0f, Mathf.Max(0.12f, turning / 180f * HalfTurnLength) - around);
                                float cost = distance + turning / 150f + missing * 6f + Mathf.Abs(bulge) * 0.5f + Mathf.Abs(turned - 0.4f) * 0.05f + (1f - share) * 0.1f + (1f - part) * 0.4f + (handles < 1f ? 0.1f : 0f);
                                if (!moving)
                                {
                                    Offer(Plan, distance * 1.05f, GoesRight(from, middle, goal), cost);
                                    continue;
                                }
                                foreach (float care in Cares)
                                {
                                    var way = Plan();
                                    // At first she keeps the pace of the walk.
                                    float travel = way.Ease(care);
                                    if (travel > longest || travel < ending.shortest - 0.02f) continue;
                                    Choice.Add(new WayChoice.Option { way = way, step = ending, travel = Mathf.Clamp(travel, ending.shortest, ending.longest), cost = cost + care * 0.1f });
                                }
                            }
                        }
                    }
                }
            }
        }

        // Ways on which she looks where she goes.
        private void AlongTheWay(Pose from, Vector3 goal, float toWay, float toLast, float longest, WalkTurnSet.Step ending)
        {
            float distance = Vector3.Distance(from.position, goal);
            foreach (float round in new[] { 0f, -360f * Mathf.Sign(toWay) })
            {
                if (round != 0f && (Mathf.Abs(toWay) < 120f || ending != null)) continue;
                foreach (float share in WideShares)
                {
                    float leaving = ending == null ? (toWay + round) * share : 0f;
                    if (ending != null && share < 1f) continue;
                    foreach (float turned in WideEnds)
                    {
                        float arriving = toWay + turned * Mathf.DeltaAngle(toWay, toLast);
                        foreach (float handles in Widths)
                        foreach (float bending in TurnLengths)
                        {
                            StepPlan Plan() => StepPlan.Follow(from, goal, leaving, arriving, toLast, handles, bending);
                            // The wider the curve, the longer it is.
                            float aside = Mathf.Abs(leaving - toWay - round) + Mathf.Abs(arriving - toWay), length = distance * (1f + aside * handles / 400f);
                            float cost = length + (Mathf.Abs(leaving) + aside + Mathf.Abs(Mathf.DeltaAngle(arriving, toLast))) / 150f + 0.05f + Mathf.Abs(bending - 0.6f) * 0.2f;
                            if (ending == null)
                            {
                                Offer(Plan, length, GoesRight(from, toWay + round, goal), cost);
                                continue;
                            }
                            foreach (float care in Cares)
                            {
                                var way = Plan();
                                float travel = way.Ease(care);
                                if (travel > longest || travel < ending.shortest - 0.02f) continue;
                                Choice.Add(new WayChoice.Option { way = way, step = ending, travel = Mathf.Clamp(travel, ending.shortest, ending.longest), cost = cost + care * 0.1f });
                            }
                        }
                    }
                }
            }
        }

        // The first steps onto the Route.
        public void ToRoute()
        {
            var from = new Pose(From.position, From.rotation);
            // Something may be in front of her, so that she has to step back or aside first.
            var away = Vector3.ProjectOnPlane(Route.Ahead(From.position, 0.25f, out _) - From.position, Vector3.up);
            foreach (var first in clips.Steps)
            {
                if (first.walkIn >= 0f || first.walkOut < 0f || first.contacts.Length == 0 || !clips.Supports(first)) continue;
                float natural = first.natural;
                foreach (float share in Joins)
                {
                    // Straight ahead, the clip gets there by itself.
                    float length = share * natural * StepPlan.Turning;
                    var join = Route.Ahead(From.position, length, out float rest);
                    if (rest < LeastRest + natural * 0.2f) continue;
                    var along = Route.Ahead(From.position, length + 0.35f, out _) - join;
                    join.y = From.position.y;
                    along.y = 0f;
                    if (along.magnitude < 0.05f) continue;
                    float angle = Vector3.SignedAngle((From.rotation * Vector3.forward), along, Vector3.up);
                    foreach (float turn in new[] { angle, angle - 360f * Mathf.Sign(angle) })
                    {
                        if (turn != angle && Mathf.Abs(angle) < 135f) continue;
                        for (int i = 0; i < Leads.Length + Asides.Length; i++)
                        {
                            // A share of the turn, or about the way the route goes.
                            float lead = i < Leads.Length ? Leads[i] : 0f, aside = i < Leads.Length ? 0f : Asides[i - Leads.Length];
                            var leaving = i < Leads.Length ? Quaternion.AngleAxis(turn * lead, Vector3.up) * (From.rotation * Vector3.forward) : Quaternion.AngleAxis(aside, Vector3.up) * away;
                            float cost = Mathf.Abs(share - 1f) * 0.35f + (i < Leads.Length ? Mathf.Abs(lead - 0.7f) * 0.3f : 0.3f + Mathf.Abs(aside) / 300f) + Mathf.Abs(turn) / 90f;
                            var way = StepPlan.Leave(from, turn, leaving, join, along, natural);
                            // Going out and nearly back again would look lost.
                            cost += Mathf.Max(0f, way.Bend() - EasyBend) / 30f + (LiftsRight(first) == GoesRight(from, way.Heading(0.6f) - way.Heading(0f), way.End) ? 0f : 0.1f);
                            Choice.Add(new WayChoice.Option { way = way, step = first, travel = natural, cost = cost, joined = length, to = new Pose(join, Quaternion.LookRotation(along)) });
                        }
                    }
                }
            }
        }

        // No first steps lead onto the route. She walks to where there is room instead, and finds the way from there without coming to
        // a stand.
        public void ToOpen()
        {
            var from = From;
            var forward = from.rotation * Vector3.forward;
            for (float side = 0f; side < 360f; side += OpenStep)
                foreach (float reach in OpenLengths)
                {
                    var away = Quaternion.Euler(0f, side, 0f) * Vector3.forward;
                    var place = from.position + away * reach;
                    if (!WalkRoute.Contains(place, Near) || !onwards.Plan(place, Goal, Near)) continue;
                    var onward = onwards.LookAhead(place, out float rest);
                    if (rest < LeastRest) continue;
                    foreach (float bend in OpenBends)
                    {
                        var along = Quaternion.Euler(0f, bend, 0f) * away;
                        float left = Vector3.Angle(along, onward), angle = Vector3.SignedAngle(forward, along, Vector3.up);
                        if (left > OpenTurn || !WalkRoute.Clear(place, place + along * OpenRoom, Near)) continue;
                        foreach (float turn in new[] { angle, angle - 360f * Mathf.Sign(angle) })
                        {
                            if (turn != angle && Mathf.Abs(angle) < 135f) continue;
                            foreach (float lead in OpenLeads)
                                foreach (var first in clips.Steps)
                                {
                                    if (first.walkIn >= 0f || first.walkOut < 0f || first.contacts.Length == 0 || !clips.Supports(first)) continue;
                                    var leaving = Quaternion.AngleAxis(turn * lead, Vector3.up) * forward;
                                    Choice.Add(new WayChoice.Option { draft = new WayChoice.Draft(() => StepPlan.Leave(from, turn, leaving, place, along, first.natural)), step = first, travel = first.natural, to = new Pose(place, Quaternion.LookRotation(along)),
                                        cost = reach + rest + Mathf.Abs(turn) / 90f + left / 60f + Vector3.Angle(leaving, away) / 200f + (LiftsRight(first) == GoesRight(from, turn, place) ? 0f : 0.1f) });
                                }
                        }
                    }
                }
        }

        // Nothing leads there in one movement. She walks to a place on the way first, or turns round to the way on a small curve.
        public void ToStand(float remaining)
        {
            Choice.Patient = true;
            var goal = new Vector3(Goal.x, From.position.y, Goal.z);
            foreach (float share in StandShares)
            {
                float length = Mathf.Min(remaining * share, Longest * 0.7f);
                var place = Route.Ahead(From.position, length, out _);
                place.y = From.position.y;
                if (Vector3.Distance(place, From.position) < 0.3f || !WalkRoute.Contains(place, Near)) continue;
                var onward = Vector3.ProjectOnPlane(Route.Ahead(From.position, length + 0.4f, out _) - place, Vector3.up);
                if (onward.magnitude < 0.05f) onward = goal - place;
                if (onward.magnitude > 0.05f) ToPlace(place, Quaternion.LookRotation(onward).eulerAngles.y, Longest, null);
            }
            ToBehind(goal, Longest, null);
            var way = Vector3.ProjectOnPlane(Route.Ahead(From.position, 0.6f, out _) - From.position, Vector3.up);
            float angle = way.magnitude > 0.05f ? Vector3.SignedAngle((From.rotation * Vector3.forward), way, Vector3.up) : (Facing.HasValue ? Mathf.DeltaAngle(Heading, Facing.Value) : 0f);
            foreach (float share in RoundShares)
                if (Mathf.Abs(angle * share) > 20f) OfferRound(angle * share, (Facing.HasValue ? 1.5f : 0f) + (1f - share) * 2f);
        }

        // Behind the goal, or a little to the side, she only has to walk on to it.
        public void ToBehind(Vector3 goal, float longest, WalkTurnSet.Step ending)
        {
            if (!Facing.HasValue) return;
            foreach (float aside in BehindSides)
                foreach (float behind in Behind)
                {
                    var ahead = Quaternion.Euler(0f, Facing.Value + aside, 0f) * Vector3.forward;
                    var place = goal - ahead * behind;
                    if (Vector3.Distance(place, From.position) > 0.2f && WalkRoute.Contains(place, Near) && WalkRoute.Clear(place, goal, Near))
                        ToPlace(place, Facing.Value + aside, longest, ending);
                }
        }

        public void OfferRound(float degrees, float extra = 0f)
        {
            var from = new Pose(From.position, From.rotation);
            foreach (float turned in new[] { degrees, degrees - 360f * Mathf.Sign(degrees) })
            {
                if (turned != degrees && Mathf.Abs(degrees) < 110f) continue;
                foreach (float length in RoundLengths)
                    foreach (float aside in RoundSides)
                    {
                        float direction = Heading + turned * 0.6f + aside * Mathf.Sign(turned);
                        float wanted = length * Mathf.Lerp(0.6f, 1.4f, Mathf.Abs(turned) / 180f);
                        var goal = From.position + Quaternion.Euler(0f, direction, 0f) * Vector3.forward * wanted;
                        if (!WalkRoute.Contains(goal, Near)) continue;
                        var leaving = Quaternion.Euler(0f, direction - turned * 0.35f, 0f) * Vector3.forward;
                        var arriving = Quaternion.Euler(0f, direction + turned * 0.35f, 0f) * Vector3.forward;
                        Offer(() => StepPlan.Reach(from, goal, leaving, arriving, 0f, turned * 0.5f, turned, 0.04f), wanted, turned > 0f,
                            extra + Mathf.Abs(aside) / 90f + Mathf.Abs(length - 0.42f) * 2f + (Mathf.Abs(turned) - Mathf.Abs(degrees)) / 60f);
                    }
            }
        }

        private static bool GoesRight(Pose from, float turn, Vector3 end) =>
            Mathf.Abs(turn) > 12f ? turn > 0f : Vector3.Dot(end - from.position, from.rotation * Vector3.right) > 0f;
    }
}
