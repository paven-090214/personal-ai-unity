using PersonalAI.Interactions;
using UnityEngine;

namespace PersonalAI.Character
{
    // One arm with its hand. It brings the palm to a pose and closes the fingers round what is there.
    // Z of the palm is the way the fingers point and Y the back of the hand.
    internal sealed class Arm
    {
        // Half the thickness of a finger and of the thumb, and how far the skin of the palm lies below the bones.
        private const float Finger = 0.0065f, Thumb = 0.0125f, PalmDepth = 0.012f;
        // From the wrist to the middle of the palm, as a share of the way to the knuckles.
        private const float PalmShare = 0.72f;
        private const float ClosingStep = 2f;
        // How far a finger gives way towards the back of the hand when it is pressed onto something, in degrees.
        private const float GivesWay = 36f;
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
        public readonly Transform Upper, Lower, Hand;
        // From shoulder to wrist.
        public readonly float Length;
        // The palm seen from the bone of the hand, and the other way round.
        private readonly Pose palm, wrist;
        // Three joints for the thumb and each finger. A joint that a model lacks is empty.
        private readonly Transform[] joints = new Transform[15];
        private readonly Quaternion[] rest = new Quaternion[15], open = new Quaternion[15], posed = new Quaternion[15];
        // Round something in the hand as it is taken, and as it is carried.
        private readonly Quaternion[] taking = new Quaternion[15], carrying = new Quaternion[15];
        private readonly float upper, lower;
        private readonly float[] tips = new float[5];
        private bool changed;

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
            upper = Vector3.Distance(Upper.position, Lower.position);
            lower = Vector3.Distance(Lower.position, Hand.position);
            Length = upper + lower;
            for (int i = 0; i < joints.Length; i++)
            {
                joints[i] = Limb.Find(animator, model, names[i + 3]);
                if (joints[i]) rest[i] = joints[i].localRotation;
            }
            var knuckle = joints[6] ? joints[6].position : Hand.position + (Hand.position - Lower.position).normalized * 0.06f;
            var fingers = knuckle - Hand.position;
            var across = joints[3] && joints[12] ? joints[3].position - joints[12].position : Vector3.Cross(Vector3.up, fingers);
            var back = Vector3.Cross(fingers, across).normalized;
            if (back.y < 0f) back = -back;
            var frame = new Pose(Hand.position + fingers * PalmShare - back * PalmDepth, Quaternion.LookRotation(fingers, back));
            var bone = new Pose(Hand.position, Hand.rotation);
            palm = bone.See(frame);
            wrist = frame.See(bone);
            for (int finger = 0; finger < 5; finger++)
            {
                Transform last = joints[finger * 3 + 2], before = joints[finger * 3 + 1];
                tips[finger] = last && before ? Vector3.Distance(last.position, before.position) * 0.8f : 0f;
            }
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

        // Brings the palm there. The pole says where the elbow goes. With a share below one the arm is still partly
        // the one of the clip. Returns by how many metres it falls short.
        public float Reach(Pose place, Vector3 pole, float share)
        {
            var goal = place.In(wrist);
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

        // Finds how the fingers lie round something that is held with its foot there, seen from the palm.
        // They bend together until they touch it. The thumb comes from below, so it closes against flat things and round ones.
        // Taking: as it is taken from where it lies. Otherwise as it is carried.
        public void Fit(Grabbable item, Pose foot, bool taken)
        {
            var closed = taken ? taking : carrying;
            Restore();
            for (int i = 0; i < joints.Length; i++)
                if (joints[i]) posed[i] = joints[i].localRotation;
            var hand = Palm;
            var place = hand.In(foot);
            var bend = hand.rotation * Vector3.right;
            for (int finger = 0; finger < 5; finger++)
            {
                int first = finger * 3;
                if (!joints[first]) continue;
                for (int i = first; i < first + 3; i++)
                    if (joints[i]) joints[i].localRotation = rest[i];
                bool thumb = finger == 0;
                if (thumb && joints[2])
                {
                    // Pointing away from the palm, on the near side.
                    var straight = joints[2].position - joints[0].position;
                    var away = Quaternion.AngleAxis(20f, bend) * (hand.rotation * Vector3.down);
                    joints[0].rotation = Quaternion.FromToRotation(straight, away) * joints[0].rotation;
                }
                for (float back = 0f; !thumb && back < GivesWay && Touching(item, place, finger) >= 0; back += ClosingStep)
                    joints[first].rotation = Quaternion.AngleAxis(-ClosingStep, bend) * joints[first].rotation;
                for (int i = first; i < first + 3 && taken; i++)
                    if (joints[i]) open[i] = joints[i].localRotation;
                int locked = 0;
                float step = thumb ? -ClosingStep : ClosingStep;
                for (float turned = 0f; turned < (thumb ? 100f : 76f) && locked < 3; turned += ClosingStep)
                {
                    // The thumb swings from its root first. Its other joints bend once it touches something.
                    int until = thumb && locked == 0 ? 1 : 3;
                    for (int i = locked; i < until; i++)
                        if (joints[first + i]) joints[first + i].rotation = Quaternion.AngleAxis(step, bend) * joints[first + i].rotation;
                    int touching = Touching(item, place, finger);
                    if (touching < 0) continue;
                    // The part that touches stays, and so does everything before it.
                    for (int i = locked; i < until; i++)
                        if (joints[first + i]) joints[first + i].rotation = Quaternion.AngleAxis(-step, bend) * joints[first + i].rotation;
                    locked = Mathf.Max(locked + 1, touching + 1);
                }
                for (int i = first; i < first + 3; i++)
                    if (joints[i]) closed[i] = joints[i].localRotation;
                // Open enough to go round it, but not stiff.
                if (!thumb && taken)
                    for (int i = first; i < first + 3; i++)
                        if (joints[i]) open[i] = Quaternion.Slerp(open[i], closed[i], 0.35f);
            }
            for (int i = 0; i < joints.Length; i++)
                if (joints[i]) joints[i].localRotation = posed[i];
        }

        // The last part of the finger that reaches into the item, or -1.
        private int Touching(Grabbable item, Pose place, int finger)
        {
            for (int part = 2; part >= 0; part--)
            {
                var joint = joints[finger * 3 + part];
                if (!joint) continue;
                var next = part < 2 ? joints[finger * 3 + part + 1] : null;
                var from = joint.position;
                var to = next ? next.position : from + Tip(finger, part);
                for (int i = 1; i <= 4; i++)
                    if (item.Distance(place.See(new Pose(Vector3.Lerp(from, to, i / 4f), Quaternion.identity)).position) < (finger == 0 ? Thumb : Finger)) return part;
            }
            return -1;
        }

        // Past the last joint a finger goes on the way the bone before it points in the rest pose.
        private Vector3 Tip(int finger, int part)
        {
            var last = joints[finger * 3 + part];
            return last.rotation * Quaternion.Inverse(rest[finger * 3 + part]) * last.localPosition.normalized * tips[finger];
        }

        // Shows the fingers between the clip, open and closed. Carried: how much the thing already lies as it is carried.
        public void Curl(float share, float closing, float carried)
        {
            if (!changed)
            {
                changed = true;
                for (int i = 0; i < joints.Length; i++)
                    if (joints[i]) posed[i] = joints[i].localRotation;
            }
            for (int i = 0; i < joints.Length; i++)
                if (joints[i]) joints[i].localRotation = Quaternion.Slerp(joints[i].localRotation,
                    Quaternion.Slerp(open[i], Quaternion.Slerp(taking[i], carrying[i], carried), closing), share);
        }

        // Puts back what the clip had, before it moves the fingers again.
        public void Restore()
        {
            if (!changed) return;
            changed = false;
            for (int i = 0; i < joints.Length; i++)
                if (joints[i]) joints[i].localRotation = posed[i];
        }
    }
}
