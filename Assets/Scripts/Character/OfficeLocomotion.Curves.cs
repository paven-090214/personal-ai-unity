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
        // What a metre of furniture in front of her counts for when ways are compared.
        private const float CrowdCost = 8f;
        // The first steps onto a route may bend by this many degrees without a second thought.
        private const float EasyBend = 70f;
        // How far she comes from where she looked round, in metres.
        private static readonly float[] RoundLengths = { 0.32f, 0.25f, 0.4f };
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

        private void BeginPlan(WalkTurnSet.Step chosen, StepPlan way, float length)
        {
            float brisk = 1f + (BriskPace - 1f) * Mathf.Clamp01(1f - length / BriskLength) * Mathf.Clamp01(1.5f - Mathf.Abs(way.Turned) / 120f);
            BeginStep(chosen, length, chosen.walkIn < 0f && chosen.walkOut < 0f ? brisk : 1f);
            plan = way;
            footwork.Begin(chosen, way, travel, near);
        }

        // A clip that begins in Stand with the foot on the side to which she goes.
        private WalkTurnSet.Step Find(float length, bool through, bool right)
        {
            WalkTurnSet.Step chosen = null;
            float best = float.PositiveInfinity;
            foreach (var option in walkTurn.Steps)
            {
                if (option.walkIn >= 0f || option.walkOut >= 0f != through || option.contacts.Length == 0 || !walkTurn.Supports(option)) continue;
                float cost = through ? 0f : Mathf.Abs(Mathf.Log(Mathf.Max(length, 0.01f) / option.natural));
                if (!through && length > option.longest + 0.02f) continue;
                if (LiftsRight(option) != right) cost += 0.1f;
                if (cost >= best) continue;
                best = cost;
                chosen = option;
            }
            return chosen;
        }

        // The clip for a short way, and how hard the way is with it. On a curve more and smaller steps may be easier.
        private WalkTurnSet.Step Fit(StepPlan way, bool right, out float strain)
        {
            var chosen = Find(way.Length, false, right);
            strain = Footwork.Strain(chosen, way, way.Length);
            if (strain < 0.2f) return chosen;
            foreach (var option in walkTurn.Steps)
            {
                if (option == chosen || option.walkIn >= 0f || option.walkOut >= 0f || option.contacts.Length <= chosen.contacts.Length) continue;
                if (way.Length < option.shortest || way.Length > option.longest || !walkTurn.Supports(option)) continue;
                float other = Footwork.Strain(option, way, way.Length) + 0.2f;
                if (other >= strain) continue;
                strain = other;
                chosen = option;
            }
            return chosen;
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

        // From a stand. The whole way in a few steps when it is short, otherwise the first steps of a longer walk.
        private bool SetOff(float remaining)
        {
            if (!Curved) return false;
            float longest = Longest;
            var way = remaining <= longest ? ToGoal(longest) : null;
            if (way != null)
            {
                BeginPlan(Fit(way, GoesRight(way), out _), way, way.Length);
                return true;
            }
            var first = Find(0f, true, false);
            float joined = 0f;
            way = first == null ? null : ToRoute(first.natural, out joined);
            if (way == null) return false;
            tightCorner = false;
            first = Find(0f, true, GoesRight(way));
            route.Join(Position, joined);
            BeginPlan(first, way, first.natural);
            return true;
        }

        private bool GoesRight(StepPlan way)
        {
            float turn = way.Heading(0.6f) - way.Heading(0f);
            return Mathf.Abs(turn) > 12f ? turn > 0f : Vector3.Dot(way.End - Position, motor.transform.right) > 0f;
        }

        // The last steps from the walk.
        private bool Arrive(WalkTurnSet.Step last, float remaining)
        {
            // It was chosen up to one frame before its turn.
            var way = ToGoal(last.longest + WalkSpeed * Time.deltaTime + 0.01f, last);
            if (way == null || way.Length < last.shortest - 0.02f) return false;
            BeginPlan(last, way, way.Length);
            return true;
        }

        private StepPlan ToGoal(float longest, WalkTurnSet.Step ending = null)
        {
            bool moving = ending != null;
            var from = new Pose(Position, motor.transform.rotation);
            var goal = new Vector3(ResolvedTarget.x, Position.y, ResolvedTarget.z);
            var line = goal - Position;
            float distance = line.magnitude, start = Heading;
            float direction = distance > 0.02f ? Quaternion.LookRotation(line).eulerAngles.y : start;
            float last = RequestedHeading ?? direction;
            // For a step or two to the side she does not turn towards where she goes.
            float faces = moving ? 1f : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.35f, 0.95f, distance));
            float toWay = Mathf.DeltaAngle(start, direction), toLast = Mathf.DeltaAngle(start, last);
            StepPlan chosen = null;
            float best = float.PositiveInfinity;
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
                            {
                                if (moving && bulge != 0f) continue;
                                var way = StepPlan.Reach(from, goal, leaving, arriving, bulge, middle, end, moving ? 0.12f : 0.04f);
                                if (way.Length > longest) continue;
                                float missing = Mathf.Max(0f, Mathf.Max(0.12f, turning / 180f * HalfTurnLength) - way.Length);
                                float cost = way.Length + turning / 150f + missing * 6f + Mathf.Abs(bulge) * 0.5f + Mathf.Abs(turned - 0.4f) * 0.05f + (1f - share) * 0.1f + (1f - part) * 0.4f;
                                if (cost >= best || !way.Clear(near)) continue;
                                float strain;
                                if (moving) strain = Footwork.Strain(ending, way, way.Length);
                                else Fit(way, GoesRight(way), out strain);
                                cost += way.Crowded() * CrowdCost + strain;
                                if (cost >= best) continue;
                                best = cost;
                                chosen = way;
                            }
                        }
                    }
                }
            }
            return chosen;
        }

        // The first steps onto the route, and how far along it they join it.
        private StepPlan ToRoute(float natural, out float joined)
        {
            joined = 0f;
            var from = new Pose(Position, motor.transform.rotation);
            // Something may be in front of her, so that she has to step back or aside first.
            var away = Vector3.ProjectOnPlane(route.Ahead(Position, 0.25f, out _) - Position, Vector3.up);
            StepPlan chosen = null;
            float best = float.PositiveInfinity;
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
                        if (cost >= best) continue;
                        var way = StepPlan.Leave(from, turn, leaving, join, along, natural);
                        // Going out and nearly back again would look lost.
                        cost += Mathf.Max(0f, way.Bend() - EasyBend) / 30f;
                        if (cost >= best) continue;
                        cost += way.Crowded() * CrowdCost + Footwork.Strain(Find(0f, true, GoesRight(way)), way, natural);
                        if (cost >= best || !way.Clear(near)) continue;
                        best = cost;
                        chosen = way;
                        joined = length;
                    }
                }
            }
            return chosen;
        }

        // Turns round in two or three steps on a small curve, to a free place beside this one.
        private bool LookRound(float degrees)
        {
            if (!Curved) return false;
            var from = new Pose(Position, motor.transform.rotation);
            StepPlan chosen = null;
            float best = float.PositiveInfinity;
            foreach (float length in RoundLengths)
                foreach (float aside in RoundSides)
                {
                    float direction = Heading + degrees * 0.6f + aside * Mathf.Sign(degrees);
                    float wanted = length * Mathf.Lerp(0.6f, 1.2f, Mathf.Abs(degrees) / 180f);
                    var goal = Position + Quaternion.Euler(0f, direction, 0f) * Vector3.forward * wanted;
                    if (!WalkRoute.Contains(goal, near)) continue;
                    var leaving = Quaternion.Euler(0f, direction - degrees * 0.35f, 0f) * Vector3.forward;
                    var arriving = Quaternion.Euler(0f, direction + degrees * 0.35f, 0f) * Vector3.forward;
                    float cost = Mathf.Abs(aside) / 90f + Mathf.Abs(length - 0.32f) * 2f;
                    if (cost >= best) continue;
                    var way = StepPlan.Reach(from, goal, leaving, arriving, 0f, degrees * 0.5f, degrees, 0.04f);
                    cost += way.Crowded() * CrowdCost + Footwork.Strain(Find(way.Length, false, degrees > 0f), way, way.Length);
                    if (cost >= best || !way.Clear(near)) continue;
                    best = cost;
                    chosen = way;
                }
            if (chosen == null) return false;
            ResolvedTarget = chosen.End;
            BeginPlan(Find(chosen.Length, false, degrees > 0f), chosen, chosen.Length);
            return true;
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
