using System.Collections.Generic;
using UnityEngine;

namespace PersonalAI.Character
{
    // Setting off, arriving and looking round as one movement. The way is planned before the first step, and the clips that walk
    // straight follow it. See StepPlan and Footwork.
    public sealed partial class OfficeLocomotion
    {
        // From the walk she can still turn towards a goal this far aside.
        private const float CurveAngle = 100f;
        // How far she turns on the last metre before she stands, in degrees.
        private const float TurnPerMetre = 100f;
        // What is left of the way after setting off has to be long enough for the last steps.
        private const float LeastRest = 1.05f;
        // Walks shorter than this are quicker than the clip, up to this pace.
        private const float BriskLength = 1.2f, BriskPace = 1.3f;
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
        // How much of the choosing is done in one frame. It is about five milliseconds.
        private const int WorkPerFrame = 100;
        private enum Choosing { Nothing, Goal, Route, Between }
        private Choosing choosing;
        // How often she may come to a stand on the way to one goal, where that is, and how far she turns there.
        private const int MostStands = 2;
        private static readonly float[] StandShares = { 0.75f, 0.5f }, RoundShares = { 1f, 0.6f }, Behind = { 0.5f, 0.8f }, BehindSides = { 0f, 35f, -35f, 70f, -70f };
        // So much is left to the goal from a stand before it.
        private const float LeastRestAway = 0.4f;
        // When the last steps cannot end at the goal and no more than this is left, she looks for such a stand.
        private const float RestDistance = 1.5f;
        // With more than this to turn in the end, she takes the last steps as early as she can. Degrees.
        private const float EarlyTurn = 30f;
        // The share of the last steps after which she begins to turn.
        private static readonly float[] FromWalk = { 0.12f, 0.35f }, FromStand = { 0.04f };
        private int stands;
        private float crowded;
        // Last steps that cannot end at the goal from where they would begin.
        private readonly List<WalkTurnSet.Step> refused = new List<WalkTurnSet.Step>();
        private WayChoice choice;
        private Footwork footwork;
        private StepPlan plan;

        // Whether the local clips know where the feet stand.
        private bool Curved
        {
            get
            {
                foreach (var option in walkTurn.Steps)
                    if (option.walkIn < 0f && option.contacts.Length > 0 && walkTurn.Supports(option)) return true;
                return false;
            }
        }

        private void EndPlan()
        {
            plan = null;
            if (footwork) footwork.End();
        }

        private void BeginPlan(WayChoice.Option chosen)
        {
            var next = chosen.step;
            var way = chosen.way;
            float brisk = 1f + (BriskPace - 1f) * Mathf.Clamp01(1f - way.Length / BriskLength) * Mathf.Clamp01(1.5f - Mathf.Abs(way.Turned) / 120f);
            // More steps than the way needs are quick ones.
            brisk = Mathf.Max(brisk, Mathf.Min(BriskPace, chosen.travel / way.Length));
            BeginStep(next, chosen.travel, next.walkIn < 0f && next.walkOut < 0f ? brisk : 1f);
            plan = way;
            footwork.Begin(next, way, travel, near);
        }

        // Every clip that begins in Stand and may walk the way. Two or three steps are preferred, and the foot on the side to which
        // she goes. More steps than the way needs are shorter ones.
        private void Offer(System.Func<StepPlan> plan, float length, bool right, float cost)
        {
            var draft = new WayChoice.Draft(plan);
            foreach (var option in walkTurn.Steps)
            {
                if (option.walkIn >= 0f || option.walkOut >= 0f || option.contacts.Length == 0 || !walkTurn.Supports(option) || length > option.longest + 0.02f) continue;
                // Many tiny steps look like marching on the spot.
                if (length < option.shortest * LeastShare && option.contacts.Length > 5) continue;
                bool more = option.contacts.Length > 5;
                foreach (float care in Cares)
                {
                    float travel = Mathf.Clamp(length * (1f + care), option.shortest, option.longest);
                    if (care > 0f && travel < length * 1.1f) continue;
                    choice.Add(new WayChoice.Option { draft = draft, care = care, step = option, travel = travel,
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

        private float Longest
        {
            get
            {
                float longest = 0f;
                foreach (var option in walkTurn.Steps)
                    if (option.walkIn < 0f && option.walkOut < 0f && option.contacts.Length > 0) longest = Mathf.Max(longest, option.longest);
                return longest;
            }
        }

        // From a stand. The whole way in a few steps when it is short, otherwise the first steps of a longer walk. Choosing may take a
        // few frames, and she stands meanwhile.
        private bool SetOff(float remaining)
        {
            if (!Curved) return false;
            // The clip before has to be gone, or the same one could not begin anew.
            if (animator.IsInTransition(0)) return true;
            if (choosing == Choosing.Nothing)
            {
                choice.Clear();
                choosing = remaining <= Longest ? Choosing.Goal : Choosing.Route;
                if (choosing == Choosing.Goal) ToGoal(Longest);
                else ToRoute();
            }
            // With fewer frames there is more time for each.
            var chosen = choice.Best(near, Mathf.RoundToInt(WorkPerFrame * Mathf.Clamp(Time.deltaTime * 60f, 1f, 2f)));
            if (chosen == null && choice.Count > 0) return true;
            if (chosen == null && choosing != Choosing.Between)
            {
                choosing = choosing == Choosing.Goal ? Choosing.Route : Choosing.Between;
                if (choosing == Choosing.Route) ToRoute();
                else if (stands++ < MostStands) ToStand(remaining);
                return true;
            }
            var found = choosing;
            choosing = Choosing.Nothing;
            if (chosen == null) return false;
            if (found == Choosing.Route) route.Join(Position, chosen.joined);
            tightCorner = false;
            BeginPlan(chosen);
            if (found != Choosing.Between) return true;
            // From there she looks for the way again.
            step = null;
            State = MoveState.Turning;
            return true;
        }

        // Nothing leads there in one movement. She walks to a place on the way first, or turns round to the way on a small curve.
        private void ToStand(float remaining)
        {
            var goal = new Vector3(ResolvedTarget.x, Position.y, ResolvedTarget.z);
            foreach (float share in StandShares)
            {
                float length = Mathf.Min(remaining * share, Longest * 0.7f);
                var place = route.Ahead(Position, length, out _);
                place.y = Position.y;
                if (Vector3.Distance(place, Position) < 0.3f || !WalkRoute.Contains(place, near)) continue;
                var onward = Vector3.ProjectOnPlane(route.Ahead(Position, length + 0.4f, out _) - place, Vector3.up);
                if (onward.magnitude < 0.05f) onward = goal - place;
                if (onward.magnitude > 0.05f) ToPlace(place, Quaternion.LookRotation(onward).eulerAngles.y, Longest, null);
            }
            ToBehind(goal, Longest, null);
            var way = Vector3.ProjectOnPlane(route.Ahead(Position, 0.6f, out _) - Position, Vector3.up);
            float angle = way.magnitude > 0.05f ? Vector3.SignedAngle(motor.transform.forward, way, Vector3.up) : HeadingLeft;
            foreach (float share in RoundShares)
                if (Mathf.Abs(angle * share) > 20f) OfferRound(angle * share, (RequestedHeading.HasValue ? 1.5f : 0f) + (1f - share) * 2f);
        }

        // Behind the goal, or a little to the side, she only has to walk on to it.
        private void ToBehind(Vector3 goal, float longest, WalkTurnSet.Step ending)
        {
            if (!RequestedHeading.HasValue) return;
            foreach (float aside in BehindSides)
                foreach (float behind in Behind)
                {
                    var ahead = Quaternion.Euler(0f, RequestedHeading.Value + aside, 0f) * Vector3.forward;
                    var place = goal - ahead * behind;
                    if (Vector3.Distance(place, Position) > 0.2f && WalkRoute.Contains(place, near) && Clear(place, goal))
                        ToPlace(place, RequestedHeading.Value + aside, longest, ending);
                }
        }

        // From the walk to a stand before the goal, along the route or behind the goal, when there is no room to stop straight ahead.
        private bool Rest(float remaining)
        {
            var goal = new Vector3(ResolvedTarget.x, Position.y, ResolvedTarget.z);
            foreach (var last in walkTurn.Steps)
            {
                if (last.walkIn < 0f || last.contacts.Length == 0 || !walkTurn.Supports(last) || walkTurn.Wait(last) > Time.deltaTime) continue;
                choice.Clear();
                float longest = last.longest + WalkSpeed * Time.deltaTime + 0.01f;
                ToBehind(goal, longest, last);
                for (float length = last.shortest; length <= Mathf.Min(last.longest, remaining - LeastRestAway); length += 0.15f)
                {
                    var place = route.Ahead(Position, length, out _);
                    place.y = Position.y;
                    if (WalkRoute.Contains(place, near)) ToPlace(place, null, longest, last);
                }
                var chosen = choice.Best(near, 3 * WorkPerFrame);
                choice.Clear();
                if (chosen == null) continue;
                BeginPlan(chosen);
                halting = true;
                result = MoveState.Starting;
                State = MoveState.Stopping;
                stopPoint = chosen.way.End;
                return true;
            }
            return false;
        }

        private static bool GoesRight(Pose from, float turn, Vector3 end) =>
            Mathf.Abs(turn) > 12f ? turn > 0f : Vector3.Dot(end - from.position, from.rotation * Vector3.right) > 0f;

        // The last steps from the walk.
        private bool Arrive(WalkTurnSet.Step last)
        {
            choice.Clear();
            // It was chosen up to one frame before its turn.
            ToGoal(last.longest + WalkSpeed * Time.deltaTime + 0.01f, last);
            var chosen = choice.Best(near, 3 * WorkPerFrame);
            choice.Clear();
            if (chosen == null) return false;
            BeginPlan(chosen);
            return true;
        }

        // Ways to the goal that end facing the way she should.
        private void ToGoal(float longest, WalkTurnSet.Step ending = null) => ToPlace(ResolvedTarget, RequestedHeading, longest, ending);

        private void ToPlace(Vector3 goal, float? heading, float longest, WalkTurnSet.Step ending)
        {
            bool moving = ending != null;
            var from = new Pose(Position, motor.transform.rotation);
            goal.y = Position.y;
            var line = goal - Position;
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
                                    choice.Add(new WayChoice.Option { way = way, step = ending, travel = Mathf.Clamp(travel, ending.shortest, ending.longest), cost = cost + care * 0.1f });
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
                                choice.Add(new WayChoice.Option { way = way, step = ending, travel = Mathf.Clamp(travel, ending.shortest, ending.longest), cost = cost + care * 0.1f });
                            }
                        }
                    }
                }
            }
        }

        // The first steps onto the route.
        private void ToRoute()
        {
            var from = new Pose(Position, motor.transform.rotation);
            // Something may be in front of her, so that she has to step back or aside first.
            var away = Vector3.ProjectOnPlane(route.Ahead(Position, 0.25f, out _) - Position, Vector3.up);
            foreach (var first in walkTurn.Steps)
            {
                if (first.walkIn >= 0f || first.walkOut < 0f || first.contacts.Length == 0 || !walkTurn.Supports(first)) continue;
                float natural = first.natural;
                foreach (float share in Joins)
                {
                    // Straight ahead, the clip gets there by itself.
                    float length = share * natural * StepPlan.Turning;
                    var join = route.Ahead(Position, length, out float rest);
                    if (rest < LeastRest + natural * 0.2f) continue;
                    var along = route.Ahead(Position, length + 0.35f, out _) - join;
                    join.y = Position.y;
                    along.y = 0f;
                    if (along.magnitude < 0.05f) continue;
                    float angle = Vector3.SignedAngle(motor.transform.forward, along, Vector3.up);
                    foreach (float turn in new[] { angle, angle - 360f * Mathf.Sign(angle) })
                    {
                        if (turn != angle && Mathf.Abs(angle) < 135f) continue;
                        for (int i = 0; i < Leads.Length + Asides.Length; i++)
                        {
                            // A share of the turn, or about the way the route goes.
                            float lead = i < Leads.Length ? Leads[i] : 0f, aside = i < Leads.Length ? 0f : Asides[i - Leads.Length];
                            var leaving = i < Leads.Length ? Quaternion.AngleAxis(turn * lead, Vector3.up) * motor.transform.forward : Quaternion.AngleAxis(aside, Vector3.up) * away;
                            float cost = Mathf.Abs(share - 1f) * 0.35f + (i < Leads.Length ? Mathf.Abs(lead - 0.7f) * 0.3f : 0.3f + Mathf.Abs(aside) / 300f) + Mathf.Abs(turn) / 90f;
                            var way = StepPlan.Leave(from, turn, leaving, join, along, natural);
                            // Going out and nearly back again would look lost.
                            cost += Mathf.Max(0f, way.Bend() - EasyBend) / 30f + (LiftsRight(first) == GoesRight(from, way.Heading(0.6f) - way.Heading(0f), way.End) ? 0f : 0.1f);
                            choice.Add(new WayChoice.Option { way = way, step = first, travel = natural, cost = cost, joined = length });
                        }
                    }
                }
            }
        }

        // Turns round in a few steps on a small curve, to a free place beside this one. Null when there is none.
        private WayChoice.Option Round(float degrees)
        {
            if (Time.time < crowded) return null;
            choice.Clear();
            OfferRound(degrees);
            var chosen = choice.Best(near, 10 * WorkPerFrame);
            choice.Clear();
            // It is not worth asking for it in every frame.
            if (chosen == null) crowded = Time.time + 0.5f;
            return chosen;
        }

        private void LookRound(WayChoice.Option chosen)
        {
            ResolvedTarget = chosen.way.End;
            BeginPlan(chosen);
        }

        private void OfferRound(float degrees, float extra = 0f)
        {
            var from = new Pose(Position, motor.transform.rotation);
            foreach (float turned in new[] { degrees, degrees - 360f * Mathf.Sign(degrees) })
            {
                if (turned != degrees && Mathf.Abs(degrees) < 110f) continue;
                foreach (float length in RoundLengths)
                    foreach (float aside in RoundSides)
                    {
                        float direction = Heading + turned * 0.6f + aside * Mathf.Sign(turned);
                        float wanted = length * Mathf.Lerp(0.6f, 1.4f, Mathf.Abs(turned) / 180f);
                        var goal = Position + Quaternion.Euler(0f, direction, 0f) * Vector3.forward * wanted;
                        if (!WalkRoute.Contains(goal, near)) continue;
                        var leaving = Quaternion.Euler(0f, direction - turned * 0.35f, 0f) * Vector3.forward;
                        var arriving = Quaternion.Euler(0f, direction + turned * 0.35f, 0f) * Vector3.forward;
                        Offer(() => StepPlan.Reach(from, goal, leaving, arriving, 0f, turned * 0.5f, turned, 0.04f), wanted, turned > 0f,
                            extra + Mathf.Abs(aside) / 90f + Mathf.Abs(length - 0.42f) * 2f + (Mathf.Abs(turned) - Mathf.Abs(degrees)) / 60f);
                    }
            }
        }

        private void FollowPlan()
        {
            covered = Mathf.Min(travel, covered + Mathf.Max(0f, Vector3.Dot(animator.deltaPosition, motor.transform.forward)));
            // The fades at both ends take a few millimetres from the clip.
            if (walkTurn.Complete && !walkTurn.Continues) covered = travel;
            var next = plan.At(covered / travel);
            if (!Clear(Position, next.position))
            {
                blocked += Vector3.Distance(Position, next.position);
                if (blocked > BlockedTolerance)
                {
                    bool cancelled = halting;
                    halting = false;
                    if (cancelled) Stop(result);
                    else Interrupt();
                    Settle();
                    return;
                }
            }
            footwork.Covered = covered;
            Advance(next.position, next.rotation);
        }
    }
}
