using System.Collections.Generic;
using UnityEngine;

namespace PersonalAI.Character
{
    // Where the body goes during one clip that walks straight by itself, and which way it faces. The shares run from 0 to 1 with
    // the distance that the clip covers, so the body only turns while it walks.
    internal sealed class StepPlan
    {
        private const int Parts = 40;
        // The share of the first steps after which she walks straight.
        internal const float Turning = 0.8f;
        private readonly Vector3[] points = new Vector3[Parts + 1];
        // Not wrapped at 180 degrees.
        private readonly float[] headings = new float[Parts + 1];

        public float Length { get; private set; }
        public Vector3 End => points[Parts];
        // Degrees to the right over the whole way.
        public float Turned => headings[Parts] - headings[0];

        public Pose At(float share)
        {
            float place = Mathf.Clamp01(share) * Parts;
            int i = Mathf.Min((int)place, Parts - 1);
            return new Pose(Vector3.Lerp(points[i], points[i + 1], place - i), Quaternion.Euler(0f, Mathf.Lerp(headings[i], headings[i + 1], place - i), 0f));
        }

        public float Heading(float share)
        {
            float place = Mathf.Clamp01(share) * Parts;
            int i = Mathf.Min((int)place, Parts - 1);
            return Mathf.Lerp(headings[i], headings[i + 1], place - i);
        }

        // Whether the rest of the way stays inside the walkable area.
        public bool Clear(bool near, float from = 0f)
        {
            var last = At(from).position;
            for (int i = Mathf.CeilToInt(from * Parts); i <= Parts; i += 2)
            {
                if (!WalkRoute.Clear(last, points[i], near)) return false;
                last = points[i];
            }
            return WalkRoute.Clear(last, End, near);
        }

        // How much furniture there is right in front of her on the way, in metres, beyond what is there where she starts and ends.
        // Her arms and what she carries are there.
        public float Crowded()
        {
            const int Every = 4;
            // While she walks, she needs a little more room than where she stands.
            const float Sway = 0.04f;
            float sum = 0f, least = Mathf.Max(InFront(0), InFront(Parts)) - Sway;
            for (int i = Every; i < Parts; i += Every) sum += Mathf.Max(0f, InFront(i) - least);
            return sum * Every / Parts;
        }

        // By how many degrees the way itself bends, from the first step to the last.
        public float Bend()
        {
            const int Every = 2;
            float sum = 0f;
            for (int i = 2 * Every; i <= Parts; i += Every) sum += Vector3.Angle(points[i] - points[i - Every], points[i - Every] - points[i - 2 * Every]);
            return sum;
        }

        private float InFront(int i)
        {
            const float Arms = 0.45f;
            return WalkSurface.WayOut(points[i] + Quaternion.Euler(0f, headings[i], 0f) * Vector3.forward * Arms).magnitude;
        }

        // Sets off from a stand and joins a route. She already moves towards the new direction while her body still turns to it.
        // Way is the direction of the first step. The last part is straight, because there the walk takes over.
        public static StepPlan Leave(Pose from, float turn, Vector3 way, Vector3 join, Vector3 along, float travel)
        {
            const float Straight = Turning, First = 0.06f;
            var plan = new StepPlan();
            along.Normalize();
            float distance = Vector3.Distance(from.position, join), start = from.rotation.eulerAngles.y;
            var curve = Curve(from.position, way.normalized * (distance * 0.38f), along * (distance * 0.38f), join, out float length);
            // Slower at first, so that she arrives at the straight part with the speed of the walk.
            float rest = travel * Straight / length, bend = Mathf.Clamp(rest - 1f, -0.6f, 0.9f);
            for (int i = 0; i <= Parts; i++)
            {
                float share = i / (float)Parts, u = Mathf.Min(1f, share / Straight);
                plan.points[i] = share <= Straight ? Along(curve, u * (1f - bend) + bend * u * u) : join + along * ((share - Straight) * travel);
                plan.headings[i] = start + turn * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(First, Straight, share));
            }
            plan.Length = length + travel * (1f - Straight);
            return plan;
        }

        // Goes to a place and stands there facing a heading. Out and in are the directions in which the way begins and ends.
        // Bulge moves the middle of the way to the right, in metres. Middle is the heading halfway, seen from the first one.
        public static StepPlan Reach(Pose from, Vector3 goal, Vector3 leaving, Vector3 arriving, float bulge, float middle, float last, float begin)
        {
            var plan = new StepPlan();
            float distance = Vector3.Distance(from.position, goal), start = from.rotation.eulerAngles.y;
            var side = Vector3.Cross(Vector3.up, goal - from.position).normalized;
            if (side == Vector3.zero) side = from.rotation * Vector3.right;
            float reach = Mathf.Max(distance, Mathf.Abs(bulge)) * 0.36f;
            var out1 = leaving.normalized * reach + side * (bulge * 1.33f);
            var in1 = arriving.normalized * reach - side * (bulge * 1.33f);
            var curve = Curve(from.position, out1, in1, goal, out float length);
            for (int i = 0; i <= Parts; i++)
            {
                float share = i / (float)Parts;
                plan.points[i] = Along(curve, share);
                plan.headings[i] = start + middle * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(begin, begin + 0.55f, share)) +
                    (last - middle) * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Mathf.Max(begin, 0.3f), 0.92f, share));
            }
            plan.Length = length;
            return plan;
        }

        private static readonly List<Vector3> line = new List<Vector3>();
        private static readonly List<float> lengths = new List<float>();

        // A curve with handles at both ends, as a line of short pieces.
        private static List<Vector3> Curve(Vector3 a, Vector3 leaving, Vector3 arriving, Vector3 d, out float length)
        {
            Vector3 b = a + leaving, c = d - arriving;
            line.Clear();
            lengths.Clear();
            length = 0f;
            for (int i = 0; i <= Parts; i++)
            {
                float t = i / (float)Parts, s = 1f - t;
                var point = a * (s * s * s) + b * (3f * s * s * t) + c * (3f * s * t * t) + d * (t * t * t);
                if (i > 0) length += Vector3.Distance(line[i - 1], point);
                line.Add(point);
                lengths.Add(length);
            }
            return line;
        }

        private static Vector3 Along(List<Vector3> curve, float share)
        {
            float wanted = Mathf.Clamp01(share) * lengths[lengths.Count - 1];
            int i = 1;
            while (i < curve.Count - 1 && lengths[i] < wanted) i++;
            return Vector3.Lerp(curve[i - 1], curve[i], Mathf.InverseLerp(lengths[i - 1], lengths[i], wanted));
        }
    }
}
