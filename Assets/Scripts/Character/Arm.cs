using PersonalAI.Interactions;
using UnityEngine;

namespace PersonalAI.Character
{
    // One arm. It brings the palm of its hand to a pose.
    // Z of the palm is the way the fingers point and Y the back of the hand.
    internal sealed class Arm
    {
        // How far the skin of the palm lies below the bones.
        private const float PalmDepth = 0.012f;
        // From the wrist to the middle of the palm, as a share of the way to the knuckles.
        private const float PalmShare = 0.72f;
        private static readonly HumanBodyBones[] LeftBones =
        {
            HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.LeftThumbDistal,
            HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal,
            HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal,
            HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal,
            HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal
        };
        private static readonly HumanBodyBones[] RightBones =
        {
            HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.RightThumbProximal, HumanBodyBones.RightThumbIntermediate, HumanBodyBones.RightThumbDistal,
            HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal,
            HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal,
            HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal,
            HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal
        };

        public readonly bool Left;
        // Whoever reaches far brings the shoulder along: from this share of the arm's length on, up to this many degrees.
        private const float GivesFrom = 0.7f, LargestGive = 20f;
        public readonly Transform Upper, Lower, Hand;
        private readonly Transform collar;
        public readonly Fingers Fingers;
        // From shoulder to wrist.
        public readonly float Length;
        // The palm seen from the bone of the hand, and the other way round.
        private readonly Pose palm, wrist;
        private readonly float upper, lower;

        // The armrest on this side of the seat, or null. The elbow goes round it.
        public Rail? Beside { get; set; }
        // The sleeve round the elbow. How far the elbow turns out of the way, in steps and at most, and how fast, in degrees. So many metres deep a sleeve
        // only rubs.
        private const float Sleeve = 0.045f, AwayStep = 6f, LargestAway = 90f, AwaySpeed = 260f, Rub = 0.004f;
        private float away;

        public bool Ready => Upper && Lower && Hand;
        public float Side => Left ? -1f : 1f;
        public Pose Palm => new Pose(Hand.position, Hand.rotation).In(palm);
        // The bone of the hand for a pose of the palm.
        public Vector3 Wrist(Pose place) => place.In(wrist).position;

        // The model has its rest pose, with the arms stretched out and the palms down.
        public Arm(bool left, Animator animator, Transform model)
        {
            Left = left;
            var names = left ? LeftBones : RightBones;
            Upper = Limb.Find(animator, model, names[0]);
            Lower = Limb.Find(animator, model, names[1]);
            Hand = Limb.Find(animator, model, names[2]);
            if (!Ready) return;
            collar = Limb.Find(animator, model, left ? HumanBodyBones.LeftShoulder : HumanBodyBones.RightShoulder);
            upper = Vector3.Distance(Upper.position, Lower.position);
            lower = Vector3.Distance(Lower.position, Hand.position);
            Length = upper + lower;
            // Three for the thumb and each finger. One that a model lacks is empty.
            var joints = new Transform[15];
            for (int i = 0; i < joints.Length; i++) joints[i] = Limb.Find(animator, model, names[i + 3]);
            var knuckle = joints[6] ? joints[6].position : Hand.position + (Hand.position - Lower.position).normalized * 0.06f;
            var fingers = knuckle - Hand.position;
            var across = joints[3] && joints[12] ? joints[3].position - joints[12].position : Vector3.Cross(Vector3.up, fingers);
            var back = Vector3.Cross(fingers, across).normalized;
            if (back.y < 0f) back = -back;
            var frame = new Pose(Hand.position + fingers * PalmShare - back * PalmDepth, Quaternion.LookRotation(fingers, back));
            var bone = new Pose(Hand.position, Hand.rotation);
            palm = bone.See(frame);
            wrist = frame.See(bone);
            Fingers = new Fingers(joints, frame, left);
        }

        // Where the shoulder goes for a wrist there, when its collarbone turns about its inner end.
        public Vector3 Give(Vector3 inner, Vector3 shoulder, Vector3 end)
        {
            Vector3 bone = shoulder - inner, way = end - shoulder;
            float share = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(GivesFrom, 1f, way.magnitude / Length));
            var axis = Vector3.Cross(bone, way);
            if (!collar || share <= 0f || axis.sqrMagnitude < 1e-8f) return shoulder;
            return inner + Quaternion.AngleAxis(Mathf.Min(LargestGive * share, Vector3.Angle(bone, way)), axis) * bone;
        }

        // Where the elbow would be between a shoulder and a wrist that are not further apart than the arm is long.
        public Vector3 Elbow(Vector3 shoulder, Vector3 end, Vector3 pole)
        {
            var way = end - shoulder;
            float distance = way.magnitude;
            float along = (upper * upper + distance * distance - lower * lower) / (2f * distance);
            return shoulder + way / distance * along + Vector3.ProjectOnPlane(pole, way).normalized * Mathf.Sqrt(Mathf.Max(0f, upper * upper - along * along));
        }

        // How far the wrist is bent, in degrees: towards the back of the hand, and towards the little finger.
        public void Wrist(Vector3 forearm, Quaternion hand, out float back, out float aside)
        {
            var seen = Quaternion.Inverse(hand) * forearm.normalized;
            back = -Mathf.Asin(Mathf.Clamp(seen.y, -1f, 1f)) * Mathf.Rad2Deg;
            aside = -Mathf.Asin(Mathf.Clamp(seen.x * Side, -1f, 1f)) * Mathf.Rad2Deg;
        }

        // How far the forearm is rolled, in degrees: 0 with the thumb on the inside of the elbow, positive with the palm turned up.
        public float Roll(Vector3 forearm, Vector3 pole, Quaternion hand)
        {
            var thumb = hand * new Vector3(-Side, 0f, 0f);
            return -Side * Vector3.SignedAngle(Vector3.ProjectOnPlane(-pole, forearm), Vector3.ProjectOnPlane(thumb, forearm), forearm);
        }

        // A solid armrest, seen from the seat.
        public struct Rail
        {
            public Pose seat;
            public Vector3 low, high;

            public Rail(Pose seat, SeatSpace space, float height, bool left)
            {
                this.seat = seat;
                float inner = left ? -space.left : space.right, outer = inner + (left ? -space.armWidth : space.armWidth);
                low = new Vector3(Mathf.Min(inner, outer), height, -space.armBack);
                high = new Vector3(Mathf.Max(inner, outer), height + space.armHeight, space.armFront);
            }

            // Below zero inside.
            public float Distance(Vector3 point)
            {
                point = Quaternion.Inverse(seat.rotation) * (point - seat.position) - (low + high) * 0.5f;
                var half = (high - low) * 0.5f;
                var off = new Vector3(Mathf.Abs(point.x) - half.x, Mathf.Abs(point.y) - half.y, Mathf.Abs(point.z) - half.z);
                return Mathf.Min(Mathf.Max(off.x, off.y, off.z), 0f) + Vector3.Max(off, Vector3.zero).magnitude;
            }
        }

        // The armrests of what she sits on, for both arms. None while she stands.
        public static void Rests(SitMotion sitting, Arm left, Arm right)
        {
            bool there = sitting && sitting.Stage != SitStage.Standing && sitting.Stage != SitStage.Recovering && sitting.Space.armHeight > 0f;
            left.Beside = there ? new Rail(sitting.SeatPose, sitting.Space, sitting.SeatHeight, true) : (Rail?)null;
            right.Beside = there ? new Rail(sitting.SeatPose, sitting.Space, sitting.SeatHeight, false) : (Rail?)null;
        }

        // How far the sleeve is from the armrest with the elbow there. Below zero it goes through it.
        public float Gap(Rail rail, Vector3 shoulder, Vector3 elbow, Vector3 end)
        {
            float least = float.PositiveInfinity;
            for (int i = 1; i <= 5; i++)
                least = Mathf.Min(least, rail.Distance(Vector3.Lerp(shoulder, elbow, i / 5f)), rail.Distance(Vector3.Lerp(elbow, end, i / 6f)));
            return least - Sleeve;
        }

        // Turns the elbow round the line from the shoulder to the hand, no further than it has to, until the sleeve passes the armrest.
        private Vector3 Past(Vector3 end, Vector3 pole)
        {
            float wanted = 0f;
            var way = end - Upper.position;
            if (Beside is Rail rail && way.sqrMagnitude > 1e-6f)
            {
                var hand = Upper.position + Vector3.ClampMagnitude(way, Length * 0.999f);
                float most = float.NegativeInfinity;
                void Try(float turn)
                {
                    if (most >= -Rub) return;
                    float gap = Mathf.Min(0f, Gap(rail, Upper.position, Elbow(Upper.position, hand, Quaternion.AngleAxis(turn, way) * pole), hand));
                    if (gap <= most + 0.0005f) return;
                    most = gap;
                    wanted = turn;
                }
                // Over the armrest or inside it: the side on which it already is comes first, because the way to the other one leads through it.
                bool settled = Mathf.Abs(away) > AwayStep;
                for (float turn = 0f; turn <= LargestAway; turn += AwayStep)
                {
                    Try(away < 0f ? -turn : turn);
                    if (!settled) Try(away < 0f ? turn : -turn);
                }
                for (float turn = AwayStep; settled && turn <= LargestAway; turn += AwayStep) Try(away < 0f ? turn : -turn);
            }
            away = Mathf.MoveTowards(away, wanted, AwaySpeed * Time.deltaTime);
            return Mathf.Abs(away) < 0.01f ? pole : Quaternion.AngleAxis(away, way) * pole;
        }

        // Brings the palm there. The pole says where the elbow goes. With a share below one the arm is still partly
        // the one of the clip. Returns by how many metres it falls short.
        public float Reach(Pose place, Vector3 pole, float share)
        {
            var goal = place.In(wrist);
            if (collar)
            {
                var bone = Upper.position - collar.position;
                var given = Quaternion.FromToRotation(bone, Give(collar.position, Upper.position, goal.position) - collar.position);
                collar.rotation = Quaternion.Slerp(Quaternion.identity, given, share) * collar.rotation;
            }
            pole = Past(goal.position, pole);
            float missing = Limb.Solve(Upper, Lower, Hand, goal.position, pole);
            // The forearm takes half of the roll, so the wrist does not twist like a rope.
            var along = (Hand.position - Lower.position).normalized;
            var turn = goal.rotation * Quaternion.Inverse(Hand.rotation);
            if (turn.w < 0f) turn = new Quaternion(-turn.x, -turn.y, -turn.z, -turn.w);
            float roll = 2f * Mathf.Atan2(Vector3.Dot(new Vector3(turn.x, turn.y, turn.z), along), turn.w) * Mathf.Rad2Deg;
            Lower.rotation = Quaternion.AngleAxis(Mathf.DeltaAngle(0f, roll) * 0.5f * share, along) * Lower.rotation;
            Hand.rotation = goal.rotation;
            return missing;
        }
    }
}
