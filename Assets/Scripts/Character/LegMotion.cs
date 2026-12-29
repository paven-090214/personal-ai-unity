using UnityEngine;

namespace PersonalAI.Character
{
    // The joints of one leg, in the world.
    internal struct Leg
    {
        public Vector3 upper, lower, foot, toe;

        public static Leg Between(Leg a, Leg b, float share) => new Leg
        {
            upper = Vector3.Lerp(a.upper, b.upper, share),
            lower = Vector3.Lerp(a.lower, b.lower, share),
            foot = Vector3.Lerp(a.foot, b.foot, share),
            toe = Vector3.Lerp(a.toe, b.toe, share)
        };
    }

    // Works out where both legs are while a clip that walks straight follows a curved way. Every foot is set down where the body
    // will be when it stands on that foot, and stays there until it is lifted. Knows nothing of the model: Footwork moves the
    // bones with it, and Rehearsal goes through a way with it before she takes it.
    internal sealed class LegMotion
    {
        // How far a standing foot may be turned away from the body before it turns along on its ball, in degrees.
        private const float LargestTwist = 38f, Yield = 16f;
        // Between the middle lines of both feet, in metres.
        private const float Gap = 0.105f;
        private const float AnkleToBall = 0.12f, EasyStep = 0.33f;
        // Feet further apart than this to the sides begin to look like a lunge.
        private const float EasyStance = 0.28f;
        // On a curve a foot far behind may stand a little across the other one.
        private const float LooseCross = 0.08f, LargestDetour = 0.22f;
        // Seconds: how the hips come up again after a leg had to reach far, and how a foot gives up the weight.
        private const float RiseTime = 0.15f, LiftTime = 0.1f, AsideTime = 0.04f;
        // From the ankle to the tip of the shoe.
        private const float Tip = 0.2f;
        private WalkTurnSet.Step step;
        private StepPlan plan;
        private float travel, covered;
        private Pose actor;
        // The step that each foot is on, the side on which it passes the other foot, and how far it gives way to it now.
        private readonly int[] steps = new int[2];
        private readonly Vector3[] sides = new Vector3[2], aside = new Vector3[2];
        // How far it goes round from the beginning, so that it does not have to jump aside.
        private readonly float[] detours = new float[2];
        private readonly Placed[] placed = new Placed[2];
        // Seen from the start of the clip: where the straight walk of the clip has to be laid down for each contact.
        private Pose[] prints = System.Array.Empty<Pose>();
        // In: the legs as the clip has them. Out: where they belong, with the hips lowered.
        public readonly Leg[] Legs = new Leg[2];
        // Which way the knees point, and by how many degrees the feet are turned against the clip.
        public readonly Vector3[] Knees = new Vector3[2];
        public readonly float[] Turned = new float[2];
        // How far apart the middle lines of two feet have to be, so that the shoes do not touch.
        public float Least;
        // How much of the weight a foot may take now, from 0 in the air to 1.
        public float Stands(int foot) => placed[foot].stands;
        // How far the hips are lowered.
        public float Drop { get; private set; }
        // How much this way differs from the straight walk of the clip, from 0 to 1.
        public float Bent { get; private set; }

        private struct Placed
        {
            public Vector3 ankle, ball;
            public float yaw;
            // How much of the weight the foot may take, from 0 in the air to 1.
            public float stands;
            // The contact it goes to, and the share of the way.
            public int next;
            public float along;
        }

        public void Begin(WalkTurnSet.Step next, StepPlan way, float length)
        {
            Bent = Straight(way) ? 0f : Mathf.InverseLerp(5f, 40f, Mathf.Abs(way.Turned) + Vector3.Angle(way.End - way.At(0f).position, way.At(0f).rotation * Vector3.forward));
            step = next;
            plan = way;
            travel = length;
            steps[0] = steps[1] = -1;
            aside[0] = aside[1] = Vector3.zero;
            Lay(next, way, length, ref prints);
        }

        // The hips come up again when nothing holds them down.
        public void Rise(float seconds) => Drop *= Mathf.Exp(-seconds / RiseTime);
        public void Reset() => Drop = 0f;

        private static Pose[] tried = System.Array.Empty<Pose>();

        // Where the clip has to be laid down for each contact. A foot stands where the body passes over it, but not so far away that
        // the leg could not reach, and not across the other foot.
        private static void Lay(WalkTurnSet.Step step, StepPlan way, float length, ref Pose[] places)
        {
            var contacts = step.contacts;
            if (places.Length < contacts.Length) places = new Pose[contacts.Length];
            float stretch = Mathf.InverseLerp(step.shortest, step.longest, length);
            for (int i = 0; i < contacts.Length; i++)
            {
                float body = Mathf.Lerp(contacts[i].bodyShort, contacts[i].bodyLong, stretch);
                var pose = way.At(body / length);
                places[i] = new Pose(pose.position - pose.rotation * Vector3.forward * body, pose.rotation);
            }
            if (Straight(way)) return;
            for (int round = 0; round < 4; round++)
                for (int i = 0; i < contacts.Length; i++)
                {
                    // Where she starts, where she ends, and where the walk goes on, nothing can move.
                    float share = Mathf.Lerp(contacts[i].bodyShort, contacts[i].bodyLong, stretch) / length;
                    if (share < 0.01f || share > (step.walkOut >= 0f ? 0.78f : 0.99f)) continue;
                    for (int j = i - 1; j <= i + 1; j += 2)
                    {
                        int other = j;
                        while (other >= 0 && other < contacts.Length && contacts[other].left == contacts[i].left) other += j - i;
                        if (other >= 0 && other < contacts.Length) places[i].position += Aside(contacts, places, i, other, stretch);
                    }
                    for (int end = 0; end < 2; end++)
                    {
                        var range = end == 0 ? contacts[i].landing : contacts[i].leaving;
                        var far = Flat(Ankle(contacts[i], places[i], stretch) - way.At(Mathf.Lerp(range.x, range.y, stretch) / length).position);
                        places[i].position -= Vector3.ClampMagnitude(far, Mathf.Max(0f, far.magnitude - Easy(contacts[i], range, stretch)));
                    }
                    var ankle = Ankle(contacts[i], places[i], stretch);
                    places[i].position += Out(ankle, ankle + places[i].rotation * Vector3.forward * Tip);
                }
        }

        private static bool Straight(StepPlan way) => Mathf.Abs(way.Turned) < 1f && way.Length < Vector3.Distance(way.At(0f).position, way.End) + 0.002f &&
            Vector3.Angle(way.End - way.At(0f).position, way.At(0f).rotation * Vector3.forward) < 5f;

        // How a foot gets out of the furniture.
        private static Vector3 Out(Vector3 ankle, Vector3 tip)
        {
            Vector3 heel = WalkSurface.WayOut(ankle), toe = WalkSurface.WayOut(tip);
            return heel.sqrMagnitude > toe.sqrMagnitude ? heel : toe;
        }

        // The clip itself may take longer steps.
        private static float Easy(WalkTurnSet.Contact contact, Vector2 body, float stretch) =>
            Mathf.Max(EasyStep, Flat(Ball(contact, stretch) + Vector3.back * (AnkleToBall + Mathf.Lerp(body.x, body.y, stretch))).magnitude + 0.005f);

        private static Vector3 Ball(WalkTurnSet.Contact contact, float stretch) => new Vector3(contact.side, 0f, Mathf.Lerp(contact.aheadShort, contact.aheadLong, stretch));

        private static Vector3 Ankle(WalkTurnSet.Contact contact, Pose place, float stretch) =>
            place.position + place.rotation * (Ball(contact, stretch) + Vector3.back * AnkleToBall);

        // By how much a foot has to go to its own side, so that it does not stand across the other one.
        private static Vector3 Aside(WalkTurnSet.Contact[] contacts, Pose[] places, int mine, int other, float stretch)
        {
            var between = Ankle(contacts[mine], places[mine], stretch) - Ankle(contacts[other], places[other], stretch);
            var facing = Quaternion.Slerp(places[mine].rotation, places[other].rotation, 0.5f);
            var seen = Quaternion.Inverse(facing) * between;
            float side = contacts[mine].left ? -1f : 1f, needed = Mathf.Lerp(Gap, -LooseCross, Mathf.InverseLerp(0.12f, 0.4f, Mathf.Abs(seen.z)));
            return facing * (Vector3.right * (side * Mathf.Max(0f, needed - side * seen.x)));
        }

        // How hard the way is for the legs: how far the feet are from the body and how far they are turned away from it, beyond
        // what an easy step takes. Furniture under a foot, or where it passes, counts too. Zero is easy.
        internal static float Strain(WalkTurnSet.Step step, StepPlan way, float length, ref float widest)
        {
            float strain = 0f, stretch = Mathf.InverseLerp(step.shortest, step.longest, length);
            Lay(step, way, length, ref tried);
            for (int i = 0; i < step.contacts.Length; i++)
            {
                var contact = step.contacts[i];
                var ankle = Ankle(contact, tried[i], stretch);
                for (int end = 0; end < 2; end++)
                {
                    var range = end == 0 ? contact.landing : contact.leaving;
                    var body = way.At(Mathf.Lerp(range.x, range.y, stretch) / length);
                    float wide = Flat(ankle - body.position).magnitude, twist = Mathf.Abs(Mathf.DeltaAngle(tried[i].rotation.eulerAngles.y, body.rotation.eulerAngles.y));
                    strain += Mathf.Max(0f, wide - Easy(contact, range, stretch)) * 6f + Mathf.Max(0f, twist - LargestTwist) / 45f;
                }
            }
            for (int i = 0; i < step.contacts.Length; i++)
            {
                var mine = tried[i];
                var ankle = Ankle(step.contacts[i], mine, stretch);
                strain += Out(ankle, ankle + mine.rotation * Vector3.forward * Tip).magnitude * 8f;
                float width = Width(step.contacts, tried, i, stretch, way, length);
                widest = Mathf.Max(widest, width);
                strain += Mathf.Max(0f, width - EasyStance) * 8f;
                int next = i + 1;
                while (next < step.contacts.Length && step.contacts[next].left != step.contacts[i].left) next++;
                if (next == step.contacts.Length) continue;
                // Halfway to its next place, the foot is halfway between both as seen from the body.
                Vector2 leaves = step.contacts[i].leaving, lands = step.contacts[next].landing;
                float a = Mathf.Lerp(leaves.x, leaves.y, stretch) / length, b = Mathf.Lerp(lands.x, lands.y, stretch) / length;
                Pose from = way.At(a), to = way.At(b), body = way.At((a + b) * 0.5f);
                var seen = Vector3.Lerp(Quaternion.Inverse(from.rotation) * (ankle - from.position), Quaternion.Inverse(to.rotation) * (Ankle(step.contacts[next], tried[next], stretch) - to.position), 0.5f);
                ankle = body.position + body.rotation * seen;
                strain += Out(ankle, ankle + body.rotation * Vector3.forward * Tip).magnitude * 8f;
            }
            return strain;
        }

        // How far the feet are apart to the sides, seen from the body, while a foot and the one before it both stand.
        private static float Width(WalkTurnSet.Contact[] contacts, Pose[] places, int mine, float stretch, StepPlan way, float length)
        {
            int other = -1;
            for (int i = 0; i < contacts.Length; i++)
                if (contacts[i].left != contacts[mine].left && contacts[i].from < contacts[mine].from && contacts[i].to > contacts[mine].low) other = i;
            if (other < 0) return 0f;
            var between = Ankle(contacts[mine], places[mine], stretch) - Ankle(contacts[other], places[other], stretch);
            float Seen(Vector2 body) => Mathf.Abs((Quaternion.Inverse(way.At(Mathf.Lerp(body.x, body.y, stretch) / length).rotation) * between).x);
            // The body may turn before the other foot leaves.
            return Mathf.Max(Seen(contacts[mine].landing), Seen(contacts[other].leaving));
        }

        // Time: seconds into the clip. Gone: metres of the way. At: where the body is now.
        public void Place(float time, float gone, Pose at, float seconds)
        {
            covered = gone;
            actor = at;
            for (int foot = 0; foot < 2; foot++)
            {
                thighs[foot] = Vector3.Distance(Legs[foot].upper, Legs[foot].lower);
                calves[foot] = Vector3.Distance(Legs[foot].lower, Legs[foot].foot);
                placed[foot] = Find(foot, time);
            }
            for (int foot = 0; foot < 2; foot++)
            {
                var give = Vector3.zero;
                if (placed[foot].stands < 1f)
                {
                    // Around the furniture, on the way.
                    var tip = placed[foot].ankle + Flat(placed[foot].ball - placed[foot].ankle).normalized * Tip;
                    var free = Out(placed[foot].ankle, tip) * (1f - placed[foot].stands);
                    placed[foot].ankle += free;
                    placed[foot].ball += free;
                    // Not further than they are in the clip, unless the shoes would touch.
                    Vector3 ankle = Legs[1 - foot].foot, ball = Legs[1 - foot].toe;
                    float room = Mathf.Min(Gap, Mathf.Max(Least, Mathf.Min(Past(Legs[foot].foot, ankle, ball).magnitude, Past(Legs[foot].toe, ankle, ball).magnitude)));
                    if (steps[foot] != placed[foot].next)
                    {
                        steps[foot] = placed[foot].next;
                        sides[foot] = Side(foot, placed[foot], placed[1 - foot], out detours[foot]);
                    }
                    var round = sides[foot] * (detours[foot] * Bent * Mathf.Sin(Mathf.PI * placed[foot].along));
                    placed[foot].ankle += round;
                    placed[foot].ball += round;
                    float far = Apart(placed[foot], placed[1 - foot], sides[foot], room);
                    give = sides[foot] * far;
                    // Once it is past the other foot, it may be on the other side of it already. It does not go through it again.
                    if (far > 0f && placed[foot].along > 0.5f)
                    {
                        float back = Apart(placed[foot], placed[1 - foot], -sides[foot], room);
                        if (back < far * 0.5f) give = -sides[foot] * back;
                    }
                }
                aside[foot] = Vector3.Lerp(aside[foot], give, 1f - Mathf.Exp(-seconds / AsideTime));
                placed[foot].ankle += aside[foot];
                placed[foot].ball += aside[foot];
            }
            float needed = 0f;
            for (int foot = 0; foot < 2; foot++)
            {
                float turned = Turned[foot] = placed[foot].yaw;
                // The knee points between the foot and the hips.
                Knees[foot] = Quaternion.AngleAxis(turned * 0.55f, Vector3.up) * (Vector3.ProjectOnPlane(Legs[foot].lower - Legs[foot].upper, Legs[foot].foot - Legs[foot].upper) + actor.rotation * Vector3.forward * 0.015f);
                float length = Length(foot);
                var leg = Legs[foot].upper - placed[foot].ankle;
                needed = Mathf.Max(needed, placed[foot].stands * (leg.y - Mathf.Sqrt(Mathf.Max(0f, length * length - leg.x * leg.x - leg.z * leg.z))));
            }
            // Only a foot that stands decides how low the hips are.
            Drop = Mathf.Max(needed, Mathf.Lerp(Drop, needed, 1f - Mathf.Exp(-seconds / RiseTime)));
            for (int foot = 0; foot < 2; foot++) Legs[foot].upper += Vector3.down * Drop;
            for (int foot = 0; foot < 2; foot++)
            {
                // One in the air comes along as far as the leg allows.
                var leg = placed[foot].ankle - Legs[foot].upper;
                float reach = Mathf.Sqrt(Mathf.Max(0f, Length(foot) * Length(foot) - leg.y * leg.y)), wide = Flat(leg).magnitude;
                if (wide > reach) placed[foot].ankle -= Flat(leg) * (1f - reach / wide);
            }
            for (int foot = 0; foot < 2; foot++)
            {
                var leg = Legs[foot];
                leg.toe = placed[foot].ankle + Quaternion.AngleAxis(placed[foot].yaw, Vector3.up) * (leg.toe - leg.foot);
                leg.foot = placed[foot].ankle;
                leg.lower = Limb.Joint(leg.upper, thighs[foot], calves[foot], leg.foot, Knees[foot]);
                Legs[foot] = leg;
            }
        }

        private readonly float[] thighs = new float[2], calves = new float[2];
        private float Length(int foot) => (thighs[foot] + calves[foot]) * 0.998f;

        // Where the clip's foot belongs on the floor now, and by how many degrees it is turned against the clip.
        private Placed Find(int foot, float time)
        {
            var contacts = step.contacts;
            int before = -1, after = -1;
            for (int i = 0; i < contacts.Length; i++)
            {
                if (contacts[i].left != (foot == 0)) continue;
                if (contacts[i].from <= time) before = i;
                else if (after < 0) after = i;
            }
            float share = 0f, stands = 1f;
            if (after >= 0)
            {
                float lifted = before < 0 ? 0f : contacts[before].to;
                share = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(lifted, contacts[after].low, time));
                // The heel comes down first, and the weight follows until the ball stands.
                stands = Mathf.Max(1f - Mathf.SmoothStep(0f, 1f, (time - lifted) / LiftTime),
                    Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Mathf.Min(contacts[after].low, contacts[after].from - LiftTime), contacts[after].from, time)));
            }
            Vector3 ankle = Seen(Legs[foot].foot), ball = Seen(Legs[foot].toe);
            // Before the first contact the foot is still on its way from the walk.
            var from = before < 0 ? new Pose(plan.At(0f).position, plan.At(0f).rotation) : prints[before];
            var to = after < 0 ? from : prints[after];
            float now = actor.rotation.eulerAngles.y;
            float yawFrom = Mathf.DeltaAngle(now, from.rotation.eulerAngles.y), yawTo = Mathf.DeltaAngle(now, to.rotation.eulerAngles.y);
            // Straight from one place to the next, as fast as the foot goes forward in the clip.
            float along = share;
            Vector3 left = Vector3.zero, lands = Vector3.zero;
            if (after >= 0)
            {
                float stretch = Mathf.InverseLerp(step.shortest, step.longest, travel);
                lands = Ball(contacts[after], stretch);
                // Already in the air when the clip began.
                left = before < 0 ? lands : Ball(contacts[before], stretch);
                float ahead = lands.z - left.z;
                if (ahead > 0.01f) along = Mathf.Lerp(share, Mathf.Clamp01((ball.z - left.z) / ahead), Mathf.InverseLerp(0.15f, 0.45f, ahead));
            }
            var middle = Vector3.Lerp(left, lands, along);
            var spot = Vector3.Lerp(from.position + from.rotation * left, to.position + to.rotation * lands, along) +
                Quaternion.Slerp(from.rotation, to.rotation, along) * (ball - middle);
            float yaw = Mathf.Lerp(yawFrom, yawTo, share), least = Mathf.Abs(yaw);
            if (least > LargestTwist) yaw = Mathf.Sign(yaw) * (LargestTwist + Yield * (1f - Mathf.Exp((LargestTwist - least) / Yield)));
            var place = new Placed { ball = spot, yaw = yaw, stands = stands, next = after, along = along };
            place.ankle = place.ball + actor.rotation * Quaternion.Euler(0f, yaw, 0f) * (ankle - ball);
            return place;
        }

        // A place on the body, seen from the start of the clip.
        private Vector3 Seen(Vector3 world) => Quaternion.Inverse(actor.rotation) * (world - actor.position) + Vector3.forward * covered;

        // The side on which a foot comes past the standing one with the least detour, and how far that is.
        private Vector3 Side(int foot, Placed moving, Placed standing, out float detour)
        {
            float stretch = Mathf.InverseLerp(step.shortest, step.longest, travel);
            var contacts = step.contacts;
            var goal = prints[moving.next];
            var last = goal.rotation * Vector3.forward * AnkleToBall;
            Vector3 from = moving.ankle, to = Ankle(contacts[moving.next], goal, stretch), first = moving.ball - moving.ankle;
            int before = -1, beside = -1;
            for (int i = 0; i < moving.next; i++)
                if (contacts[i].left == contacts[moving.next].left) before = i;
            if (before >= 0)
            {
                // Only what is planned counts, not the moment at which this is asked. Otherwise she could go another way than she rehearsed.
                from = Ankle(contacts[before], prints[before], stretch);
                first = prints[before].rotation * Vector3.forward * AnkleToBall;
                float middle = (contacts[before].to + contacts[moving.next].low) * 0.5f;
                for (int i = 0; i < contacts.Length; i++)
                    if (contacts[i].left != contacts[moving.next].left && contacts[i].from <= middle) beside = i;
            }
            if (beside >= 0)
            {
                standing.ankle = Ankle(contacts[beside], prints[beside], stretch);
                standing.ball = standing.ankle + prints[beside].rotation * Vector3.forward * AnkleToBall;
            }
            var across = Vector3.Cross(Vector3.up, Flat(to - from)).normalized;
            if (Vector3.Dot(across, actor.rotation * Vector3.right) * (foot == 0 ? -1f : 1f) < 0f) across = -across;
            float Detour(Vector3 side)
            {
                float most = 0f;
                for (int i = 1; i < 10; i++)
                {
                    var ankle = Vector3.Lerp(from, to, i / 10f);
                    var there = new Placed { ankle = ankle, ball = ankle + Vector3.Slerp(first, last, i / 10f) };
                    most = Mathf.Max(most, Apart(there, standing, side, Gap) / Mathf.Max(0.5f, Mathf.Sin(Mathf.PI * i / 10f)));
                }
                return most;
            }
            float own = Detour(across), other = Detour(-across);
            detour = Mathf.Min(own, other, LargestDetour);
            return other < own - 0.02f ? -across : across;
        }

        // How far the swinging foot has to go to one side to pass the standing one at some distance.
        private static float Apart(Placed moving, Placed standing, Vector3 side, float room)
        {
            bool Free(float far) => Past(moving.ankle + side * far, standing.ankle, standing.ball).magnitude >= room &&
                Past(moving.ball + side * far, standing.ankle, standing.ball).magnitude >= room;
            if (Free(0f)) return 0f;
            float most = 0.03f, least = 0f;
            while (most < LargestDetour * 1.5f && !Free(most))
            {
                least = most;
                most += 0.03f;
            }
            for (int i = 0; i < 4; i++)
            {
                float middle = (least + most) * 0.5f;
                if (Free(middle)) most = middle;
                else least = middle;
            }
            return most;
        }

        // From a foot on the floor to a place beside it.
        private static Vector3 Past(Vector3 place, Vector3 ankle, Vector3 ball)
        {
            Vector3 line = Flat(ball - ankle), way = Flat(place - ankle);
            return way - line * Mathf.Clamp(Vector3.Dot(way, line) / Mathf.Max(line.sqrMagnitude, 1e-5f), -0.3f, 1.4f);
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);
    }
}
