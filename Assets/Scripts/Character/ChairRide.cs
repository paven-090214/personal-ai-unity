using PersonalAI.Interactions;
using UnityEngine;

namespace PersonalAI.Character
{
    // The way of a rolling chair from where Kei sat down to the desk and back. She pushes it with her feet, which stand on the floor and
    // step after it one at a time.
    internal sealed class ChairRide
    {
        // The feet go this fast on average, in metres per second, and a ride never takes less than this, in seconds.
        private const float FeetSpeed = 0.3f, ShortestTime = 1.2f;
        // A foot steps when it is this far from where it rests, in metres and degrees, and puts down this far ahead, in seconds.
        private const float Late = 0.05f, LateTurn = 12f, Settled = 0.008f, StepTime = 0.3f, Ahead = 0.12f, AheadFirst = 0.3f, Lift = 0.035f;
        // From ankle to ankle, seen from the side to which the body faces. A foot that follows does not get past the other one.
        private const float Apart = 0.115f;
        private const float Creep = 0.02f, CreepTurn = 5f;
        private const int Samples = 24;
        // Between which shares of the way the chair turns and rolls. Later ones keep the armrests longer away from the desk.
        private static readonly Vector4[] Orders = { new Vector4(0f, 0.75f, 0.15f, 1f), new Vector4(0f, 0.6f, 0.35f, 1f), new Vector4(0f, 0.5f, 0.5f, 1f) };

        private sealed class Foot
        {
            public Transform upper, lower, end;
            // On the floor, and where a step began and leads to.
            public Pose stands, from, to;
            public float step = -1f;
            public bool planted;
        }

        private readonly Foot[] feet;
        // The one that stepped last, and the one on the side to which they go.
        private Foot before, first;
        private Pose home, there;
        private Vector4 order;
        private float time, length;
        private bool back;

        // The legs: hip, knee and ankle, left and right.
        public ChairRide(Transform[] legs)
        {
            feet = new[] { new Foot { upper = legs[0], lower = legs[1], end = legs[2] }, new Foot { upper = legs[3], lower = legs[4], end = legs[5] } };
        }

        public bool Rolling { get; private set; }
        // Whether both feet are where they rest.
        public bool FeetRest { get; private set; } = true;
        public Pose Home => home;
        // Back where she sat down.
        public bool AtHome => back && !Rolling;
        public Pose Now => At(time);
        // Seconds until it stops, and how far it is from the desk.
        public float Left => Rolling ? length - time : 0f;
        public float FromDesk => Vector3.Distance(Now.position, there.position);

        // Looks for an order of turning and rolling that touches nothing. Null when there is none.
        public static Vector4? Way(Seat seat, Pose from, Pose to, Transform sitter)
        {
            foreach (var order in Orders)
            {
                bool clear = true;
                for (int i = 1; i <= Samples && clear; i++) clear = seat.ClearAt(Between(from, to, order, i / (float)Samples), sitter);
                if (clear) return order;
            }
            return null;
        }

        private static Pose Between(Pose from, Pose to, Vector4 order, float share)
        {
            return new Pose(Vector3.Lerp(from.position, to.position, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(order.z, order.w, share))),
                Quaternion.Slerp(from.rotation, to.rotation, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(order.x, order.y, share))));
        }

        public void Begin(Pose from, Pose to, Vector4 way, float reach)
        {
            home = from;
            there = to;
            order = way;
            float far = 0f;
            for (int i = 0; i < Samples; i++)
            {
                Pose a = Between(from, to, way, i / (float)Samples), b = Between(from, to, way, (i + 1f) / Samples);
                far += Vector3.Distance(a.position + a.rotation * Vector3.forward * reach, b.position + b.rotation * Vector3.forward * reach);
            }
            length = Mathf.Max(ShortestTime, far / FeetSpeed);
            time = 0f;
            back = false;
            Rolling = true;
            foreach (var foot in feet) foot.planted = false;
            before = null;
        }

        // Home again, from wherever it is.
        public void Return()
        {
            if (back) return;
            back = true;
            before = null;
            time = Rolling ? length - time : 0f;
            Rolling = true;
        }

        private Pose At(float when)
        {
            float share = Mathf.Clamp01(when / length);
            return Between(home, there, order, back ? 1f - share : share);
        }

        public Pose Advance()
        {
            if (!Rolling) return Now;
            time += Time.deltaTime;
            if (time >= length)
            {
                time = length;
                Rolling = false;
            }
            return Now;
        }

        // Next to the other foot and not over it.
        private Pose Beside(Foot foot, Pose place)
        {
            var other = foot == feet[0] ? feet[1] : feet[0];
            var aside = Now.rotation * (foot == feet[0] ? Vector3.left : Vector3.right);
            place.position += aside * Mathf.Max(0f, Apart - Vector3.Dot(place.position - other.stands.position, aside));
            return place;
        }

        // After the clip has posed the legs. Where they have the feet is where those rest.
        public void Step(Transform body)
        {
            Pose Rest(Foot foot, float later)
            {
                var seen = new Pose(body.position, body.rotation).See(new Pose(foot.end.position, foot.end.rotation));
                if (!Rolling || later <= 0f) return new Pose(foot.end.position, foot.end.rotation);
                var then = At(time + later);
                return new Pose(new Vector3(then.position.x, body.position.y, then.position.z), then.rotation).In(seen);
            }
            Foot next = null;
            float worst = 0f;
            bool stepping = false;
            FeetRest = true;
            // The foot on the side to which they go sets off, and then they take turns. So one never has to pass the other.
            if (before == null && Rolling)
            {
                Vector3 left = feet[0].end.position, right = feet[1].end.position;
                var way = Rest(feet[0], 0.5f).position + Rest(feet[1], 0.5f).position - left - right;
                before = Vector3.Dot(way, left - right) > 0f ? feet[1] : feet[0];
                first = before == feet[1] ? feet[0] : feet[1];
            }
            foreach (var foot in feet)
            {
                var rest = Rest(foot, 0f);
                if (!foot.planted)
                {
                    foot.stands = rest;
                    foot.planted = true;
                    foot.step = -1f;
                }
                stepping |= foot.step >= 0f;
                float far = Vector3.Distance(rest.position, foot.stands.position), turned = Quaternion.Angle(rest.rotation, foot.stands.rotation);
                bool late = Rolling ? far > Late || turned > LateTurn : far > Settled || turned > 1.5f;
                FeetRest &= !late && foot.step < 0f;
                float need = far / Late + turned / LateTurn;
                if (!late || foot.step >= 0f || need <= worst || Rolling && foot == before) continue;
                worst = need;
                next = foot;
            }
            if (!stepping && next != null)
            {
                before = next;
                next.from = next.stands;
                next.step = 0f;
            }
            foreach (var foot in feet)
            {
                Vector3 pole = Limb.Pole(foot.upper, foot.lower, foot.end);
                if (foot.step >= 0f)
                {
                    foot.step += Time.deltaTime / StepTime;
                    float share = Mathf.Clamp01(foot.step);
                    foot.to = Beside(foot, Rest(foot, (1f - share) * StepTime + (foot == first ? AheadFirst : Ahead)));
                    float moved = Mathf.SmoothStep(0f, 1f, share);
                    foot.stands = new Pose(Vector3.Lerp(foot.from.position, foot.to.position, moved) + Vector3.up * (Lift * Mathf.Sin(Mathf.PI * share)),
                        Quaternion.Slerp(foot.from.rotation, foot.to.rotation, moved));
                    foot.stands = Beside(foot, foot.stands);
                    if (share >= 1f) foot.step = -1f;
                }
                // What little is missing in the end goes away slowly.
                else if (!Rolling)
                {
                    var rest = Rest(foot, 0f);
                    foot.stands = new Pose(Vector3.MoveTowards(foot.stands.position, rest.position, Creep * Time.deltaTime), Quaternion.RotateTowards(foot.stands.rotation, rest.rotation, CreepTurn * Time.deltaTime));
                }
                Limb.Solve(foot.upper, foot.lower, foot.end, foot.stands.position, pole);
                foot.end.rotation = foot.stands.rotation;
            }
        }
    }
}
