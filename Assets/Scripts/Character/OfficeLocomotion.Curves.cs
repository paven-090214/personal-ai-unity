using System.Collections.Generic;
using UnityEngine;

namespace PersonalAI.Character
{
    // Setting off, arriving and looking round as one movement. The way is planned before the first step, and the clips that walk
    // straight follow it. See StepPlan and Footwork.
    public sealed partial class OfficeLocomotion
    {
        // Walks shorter than this are quicker than the clip, up to this pace.
        private const float BriskLength = 1.2f, BriskPace = 1.3f;
        // How much of the choosing is done in one frame. It is about five milliseconds.
        private const int WorkPerFrame = 100;
        private enum Choosing { Nothing, Goal, Route, Open, Between }
        private Choosing choosing;
        // How often she may come to a stand on the way to one goal, where that is, and how far she turns there.
        private const int MostStands = 2;
        // So much is left to the goal from a stand before it.
        private const float LeastRestAway = 0.4f;
        // When the last steps cannot end at the goal and no more than this is left, she looks for such a stand.
        private const float RestDistance = 1.5f;
        private int stands;
        // How this walk begins, when it was gone through before, and how exactly she has to stand where it was.
        private FirstSteps first;
        private const float SamePlace = 0.002f, SameHeading = 0.5f;
        // The first steps do not lead onto the route, so after them she looks for the way again while she walks, and turns to it slowly.
        private bool astray, joining;
        internal const float Joined = 30f;
        private float crowded;
        // Last steps that cannot end at the goal from where they would begin, and whether the others cannot either.
        private readonly List<WalkTurnSet.Step> refused = new List<WalkTurnSet.Step>();
        private bool hopeless;
        // The ways that were looked at on the last metres, and whether one of them leads there in one go.
        private int tried;
        private bool sure, stuck;
        private const float EndRange = 2.5f;
        // With less than this left, and none that can still begin, she does not get there. Metres.
        internal const float LastChance = 0.7f;
        private WayChoice choice;
        private WayFinder finder;
        private Footwork footwork;
        private StepPlan plan;

        // The ways that lead on from where she is now.
        private WayFinder Ways
        {
            get
            {
                finder.From = new Pose(Position, motor.transform.rotation);
                finder.Route = route;
                finder.Goal = ResolvedTarget;
                finder.Facing = RequestedHeading;
                finder.Near = near;
                return finder;
            }
        }

        private bool Curved => finder.Curved;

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

        // From a stand. The whole way in a few steps when it is short, otherwise the first steps of a longer walk. Choosing may take a
        // few frames, and she stands meanwhile.
        private bool SetOff(float remaining)
        {
            if (!Curved) return false;
            // The clip before has to be gone, or the same one could not begin anew.
            if (animator.IsInTransition(0)) return true;
            var known = first;
            first = null;
            if (known != null && choosing == Choosing.Nothing && Vector3.Distance(known.from.position, Position) < SamePlace && Quaternion.Angle(known.from.rotation, motor.transform.rotation) < SameHeading)
            {
                Begin(known.way, known.open);
                return true;
            }
            if (choosing == Choosing.Nothing)
            {
                choice.Clear();
                var ways = Ways;
                choosing = remaining <= ways.Longest ? Choosing.Goal : Choosing.Route;
                if (choosing == Choosing.Goal) ways.ToGoal(ways.Longest);
                else ways.ToRoute();
            }
            // With fewer frames there is more time for each.
            var chosen = choice.Best(near, Mathf.RoundToInt(WorkPerFrame * Mathf.Clamp(Time.deltaTime * 60f, 1f, 2f)));
            if (chosen == null && choice.Count > 0) return true;
            if (chosen == null && choosing != Choosing.Between)
            {
                choosing++;
                if (choosing == Choosing.Route) Ways.ToRoute();
                else if (choosing == Choosing.Open) Ways.ToOpen();
                else if (stands++ < MostStands) Ways.ToStand(remaining);
                return true;
            }
            var found = choosing;
            choosing = Choosing.Nothing;
            if (chosen == null) return false;
            Begin(chosen, found == Choosing.Open);
            if (found != Choosing.Between) return true;
            // From there she looks for the way again.
            step = null;
            State = MoveState.Turning;
            return true;
        }

        // After a long way her feet are never exactly where they were expected. On the last metres she looks once more whether she gets
        // there in one go from where she is now, one way in each frame, and otherwise takes another one that does. Returns whether she
        // changes to another way.
        private bool LookAhead(float remaining)
        {
            if (!approach || !Curved || sure || !walkTurn.InLoop || remaining > EndRange) return false;
            var body = new Pose(Position, motor.transform.rotation);
            float phase = animator.GetCurrentAnimatorStateInfo(0).normalizedTime;
            int way = tried++;
            if (way == 0)
            {
                sure = ahead.GoesOn(body, phase, route, RequestedTarget, ResolvedTarget, RequestedHeading, refused, joining);
                stuck = ahead.Stands > 0;
                return false;
            }
            if (way <= WalkRoute.Straights.Length)
            {
                sure = ahead.GoesBy(WalkRoute.Straights[way - 1], body, phase, RequestedTarget, ResolvedTarget, RequestedHeading.Value, near);
                if (!sure) return false;
                route.Follow(ahead.Route);
                refused.Clear();
                hopeless = false;
                return true;
            }
            // None from here. A little further on it may be different.
            hopeless = stuck && refused.Count > 0;
            tried = 0;
            return false;
        }

        private void LookAgain()
        {
            sure = hopeless = stuck = false;
            tried = 0;
        }

        private void Begin(WayChoice.Option steps, bool open)
        {
            if (steps.joined > 0f) route.Join(Position, steps.joined);
            astray = open;
            tightCorner = false;
            BeginPlan(steps);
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
                Ways.ToBehind(goal, longest, last);
                for (float length = last.shortest; length <= Mathf.Min(last.longest, remaining - LeastRestAway); length += 0.15f)
                {
                    var place = route.Ahead(Position, length, out _);
                    place.y = Position.y;
                    if (WalkRoute.Contains(place, near)) Ways.ToPlace(place, null, longest, last);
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

        // The last steps from the walk.
        private bool Arrive(WalkTurnSet.Step last)
        {
            choice.Clear();
            // It was chosen up to one frame before its turn.
            Ways.ToGoal(last.longest + WalkSpeed * Time.deltaTime + 0.01f, last);
            var chosen = choice.Best(near, 3 * WorkPerFrame);
            choice.Clear();
            if (chosen == null) return false;
            BeginPlan(chosen);
            return true;
        }

        // Turns round in a few steps on a small curve, to a free place beside this one. Null when there is none.
        private WayChoice.Option Round(float degrees)
        {
            if (Time.time < crowded) return null;
            choice.Clear();
            Ways.OfferRound(degrees);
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
