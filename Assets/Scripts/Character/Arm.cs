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
