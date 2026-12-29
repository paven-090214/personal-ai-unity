using PersonalAI.Interactions;
using UnityEngine;

namespace PersonalAI.Character
{
    // The one line along which a hand goes out to something and comes back, and how it slides into place there.
    internal static class ReachPath
    {
        // Metres. The hand comes from a little above, so the fingers close round the thing instead of pushing it, and passes over
        // the edge of the table on the way.
        private const float Clear = 0.06f, Behind = 0.05f, Above = 0.03f, Edge = 0.05f, Outside = 0.05f;
        // How far the side of the hand is below its middle when the thumb is on top.
        private const float HalfHand = 0.045f;
        // How far the fingers reach below a hand that points down, and the share of the way from which on it is above the place.
        private const float FingersBelow = 0.09f, StillAbove = 0.5f;
        // Shares of the way after which the hand has turned the way it takes hold, and how long it turns to put something down. On the
        // highest way it begins later, so that what hangs from it is above the edge of the table by then.
        private const float TurnedBy = 0.85f, LevelBy = 0.75f, HungBy = 0.15f;
        // From the palm to the pads of the fingers, and to the knuckles.
        private const float Pads = 0.055f;
        private static readonly Vector3 Knuckles = new Vector3(0f, 0.012f, 0.017f);
        // The bar of a handle in a hand that has its fingers through it.
        private static readonly Vector3 Bar = new Vector3(0f, -0.021f, 0.02f);
        // How much room a finger needs under an edge, and how far from the edge its tip begins.
        private const float FingerRoom = 0.0135f, TipOutside = 0.008f;
        // The near edge is up after this share of the slide.
        private const float RaisedBy = 0.45f;

        // The hand slopes down towards its fingers, as it does at the end of an arm that comes from above. Under an edge the fingers
        // stay flat and the hand turns at the knuckles, and with a handle it turns about the bar. On something flat the pads stay where they are, and beside something the palm.
        public static Pose Sloped(Pose flat, float degrees, GripKind kind)
        {
            var fingers = flat.rotation * Vector3.forward;
            var axis = Vector3.Cross(Vector3.up, fingers);
            if (degrees == 0f || axis.magnitude < 0.3f) return flat;
            var turn = Quaternion.AngleAxis(degrees, axis);
            var pivot = kind == GripKind.Edge ? flat.position + flat.rotation * Knuckles : kind == GripKind.Handle ? flat.position + flat.rotation * Bar :
                flat.position + fingers * (Pads * Mathf.Abs((flat.rotation * Vector3.up).y));
            return new Pose(pivot + turn * (flat.position - pivot), turn * flat.rotation);
        }

        // The palm as it carries the thing, for one that would lie along it without a slope.
        public static Pose Loaded(Pose palm, Pose flat, GripKind kind) => palm.In(flat.See(Pose.identity)).In(Sloped(flat, CarriedSlope(kind), kind));

        // How much sooner than the hand gets there it has the slope that it needs.
        public const float SlopedBy = 1.4f;

        // The slope of the hand while it carries the thing. Something held by its edge hangs between the thumb and the fingers.
        public static float CarriedSlope(GripKind kind) => kind == GripKind.Edge ? 25f : 0f;
        // Seconds between the first touch and a firm hold, and back.
        public static float GraspTime(GripKind kind) => kind == GripKind.Edge ? 0.5f : kind == GripKind.Handle ? 0.42f : 0.18f;
        // How fast the slide begins, as a multiple of its mean speed.
        public static float Entering(GripKind kind) => kind == GripKind.Edge ? 0.5f : 2f;

        // The near edge is raised by this angle, about the far edge. Flat is the palm seen from the foot.
        public static Pose Tilted(Grabbable item, Pose foot, Pose flat, float degrees)
        {
            if (degrees == 0f) return foot;
            var ahead = Vector3.ProjectOnPlane(foot.In(flat).rotation * Vector3.forward, Vector3.up).normalized;
            var edge = foot.position + ahead * item.Extent(Quaternion.Inverse(foot.rotation) * ahead);
            var turn = Quaternion.AngleAxis(degrees, Vector3.Cross(Vector3.up, ahead));
            return new Pose(edge + turn * (foot.position - edge), turn * foot.rotation);
        }

        // Taking hold and letting go. Share: 0 where the hand arrives, 1 when it holds the thing. Lying is the foot of the thing
        // meanwhile. Returns the palm.
        public static Pose Grasp(Grabbable item, Grip grip, Pose foot, Pose flat, float slope, float share, out Pose lying)
        {
            lying = Tilted(item, foot, flat, grip.tilt * Mathf.SmoothStep(0f, 1f, share / RaisedBy));
            var palm = lying.In(Sloped(flat, slope, grip.kind));
            if (grip.slide <= 0f || share >= 1f) return palm;
            if (grip.kind != GripKind.Edge)
            {
                float left = 1f - Mathf.Clamp01(share / 0.8f);
                palm.position += palm.rotation * Vector3.up * (grip.slide * left * left);
                return palm;
            }
            float start = Entering(grip.kind), inside = share * (start + share * (3f - 2f * start + share * (start - 2f)));
            var inwards = flat.rotation * Vector3.forward;
            // The fingers stay above what the thing lies on until its edge is high enough for them.
            float depth = 2f * item.Extent(inwards) - Mathf.Max(0f, grip.slide * inside - TipOutside);
            float raised = depth * Mathf.Sin(Vector3.Angle(lying.rotation * Vector3.up, foot.rotation * Vector3.up) * Mathf.Deg2Rad);
            palm.position += lying.rotation * inwards * (grip.slide * (inside - 1f)) + Vector3.up * Mathf.Max(0f, FingerRoom - raised);
            return palm;
        }

        // How far the fingers are closed meanwhile.
        public static float Closing(GripKind kind, float share) => Mathf.SmoothStep(0f, 1f, kind == GripKind.Round ? share : (share - 0.5f) / 0.5f);

        // How far a hand that has nothing in its way is already on its way at the first bend, how much its line is arched, and from
        // where something in the hand then comes down: above its place and before it. Metres.
        private const float Straight = 0.38f, Arch = 0.02f, Descent = 0.045f, Before = 0.04f;

        // Where the hand comes from, seen from the place where it arrives.
        public static Vector3 Side(GripKind kind, Pose palm)
        {
            if (kind == GripKind.Handle) return palm.rotation * Vector3.up * Clear;
            if (kind == GripKind.Edge) return Vector3.up * Outside - Vector3.ProjectOnPlane(palm.rotation * Vector3.forward, Vector3.up).normalized * Outside;
            return palm.rotation * new Vector3(0f, Clear, -Behind) + Vector3.up * Above;
        }

        // Share: 0 beside the body, 1 at the place. Lift: 0 straight there, 1 up first and then over everything.
        public static Vector3 At(Vector3 near, Pose far, float share, GripKind kind, float lift) =>
            At(near, far, far.position + Side(kind, far), Edge + HalfHand * Mathf.Abs((far.rotation * Vector3.right).y), share, lift);

        // With empty hands.
        public static Pose To(Pose near, Pose far, float share, GripKind kind, float lift)
        {
            var palm = new Pose(At(near.position, far, share, kind, lift), Turn(near, far, share / TurnedBy));
            // The fingers that point down on the way must not touch what the hand is still above.
            float down = Mathf.Max(0f, -(palm.rotation * Vector3.forward).y) - Mathf.Max(0f, -(far.rotation * Vector3.forward).y);
            palm.position.y += Mathf.Max(0f, down) * FingersBelow * lift * Mathf.SmoothStep(0f, 1f, share / StillAbove);
            return palm;
        }

        // With a thing in the hand. With the full lift: straight up from its place, and high enough for what hangs below the hand.
        public static Pose Over(Pose near, Pose far, float share, float hang, float lift)
        {
            var back = Vector3.ClampMagnitude(Vector3.ProjectOnPlane(near.position - far.position, Vector3.up), Before);
            var before = Vector3.Lerp(Vector3.up * Descent + back, Vector3.up * (Clear + Above + hang * 0.35f), lift);
            return new Pose(At(near.position, far, far.position + before, Edge + hang * 0.9f, share, lift), Turn(near, far, (share - HungBy * lift) / LevelBy));
        }

        // The palm while something hangs from the hand, seen from the body.
        public static Quaternion Down(float side) => Quaternion.LookRotation(new Vector3(0f, -1f, 0.1f), new Vector3(side, 0f, 0f));

        // What hangs from it turns along with this share of the swing of the arm.
        private const float Dangling = 0.55f;

        // The palm of a hand in which something hangs. The arm swings a little less than without it, and the thing goes along.
        public static Pose Hanging(Vector3 shoulder, Quaternion turn, float side, float length, float swing)
        {
            float angle = Mathf.Atan2(swing, length);
            return new Pose(shoulder + turn * new Vector3(side * 0.1f, -length * 1.05f * Mathf.Cos(angle), swing), turn * Quaternion.Euler(-angle * Mathf.Rad2Deg * Dangling, 0f, 0f) * Down(side));
        }

        // Where the palm carries something upright, seen from the shoulder.
        public static Vector3 Upright(float side, float length) => new Vector3(side * -0.01f, -length * 0.52f, length * 0.6f);

        public const float UprightTurn = -20f;
        // How far above the place where it stood or will stand.
        public const float OverPlace = 0.03f;

        // The palm turned about the upright, until the fingers point ahead and to the side by this angle.
        public static Quaternion Ahead(Quaternion palm, float angle)
        {
            var ahead = palm * Vector3.forward;
            return Quaternion.Euler(0f, angle - Mathf.Atan2(ahead.x, ahead.z) * Mathf.Rad2Deg, 0f) * palm;
        }

        private static Quaternion Turn(Pose near, Pose far, float share) => Quaternion.Slerp(near.rotation, far.rotation, Mathf.SmoothStep(0f, 1f, share));

        // How long the way of an empty hand is.
        public static float Length(Vector3 near, Pose far, GripKind kind, float lift)
        {
            At(near, far, 1f, kind, lift);
            return along[Parts];
        }

        // The share is one of the length of the line, so the hand goes as fast as it is told to, whatever the line looks like.
        private const int Parts = 16;
        private static readonly float[] along = new float[Parts + 1];

        private static Vector3 At(Vector3 near, Pose far, Vector3 before, float edge, float share, float lift)
        {
            var beside = near;
            beside.y = Mathf.Max(near.y, far.position.y + edge);
            beside = Vector3.Lerp(Vector3.Lerp(near, before, Straight) + Vector3.up * Arch, beside, lift);
            var last = near;
            for (int i = 1; i <= Parts; i++)
            {
                var next = Bend(near, beside, before, far.position, i / (float)Parts);
                along[i] = along[i - 1] + Vector3.Distance(last, next);
                last = next;
            }
            float gone = Mathf.Clamp01(share) * along[Parts];
            int part = 1;
            while (part < Parts && along[part] < gone) part++;
            return Bend(near, beside, before, far.position, (part - 1f + Mathf.InverseLerp(along[part - 1], along[part], gone)) / Parts);
        }

        private static Vector3 Bend(Vector3 near, Vector3 beside, Vector3 before, Vector3 far, float a)
        {
            float b = 1f - a;
            return near * (b * b * b) + beside * (3f * b * b * a) + before * (3f * b * a * a) + far * (a * a * a);
        }
    }
}
