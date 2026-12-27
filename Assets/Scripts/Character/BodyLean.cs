using UnityEngine;

namespace PersonalAI.Character
{
    // Bends the upper body forward so that the hands get further, puts one foot forward to come nearer, and bends the
    // knees for something low. Kei herself
    // stays where she stands, so she does not leave the area she can walk in. At zero it changes nothing. Runs after KeiPosture and before GazeMotion, which keeps the eyes
    // on their target from the bent body.
    [DefaultExecutionOrder(5)]
    public sealed class BodyLean : MonoBehaviour
    {
        public const float Largest = 52f;
        // How the angle is shared out. Spine and chest have the same.
        private const float HipShare = 0.72f;
        // To keep the balance.
        private const float HipsBack = 0.07f;
        // Little is reached by bending alone. The foot goes further than the hips, and its toes stay within the distance
        // that Kei keeps from furniture.
        private const float UprightUntil = 8f, StrideUntil = 18f, Stride = 0.16f, FootShare = 1.3f, FootLift = 0.045f;
        // How far the hips go down for the deepest lean.
        private const float Sink = 0.11f;
        private Transform body, hips, spine, chest;
        private readonly Transform[] legs = new Transform[6];
        // Seen from the hip joints while Kei stands upright.
        private Vector3 toSpine, toChest;
        private readonly Vector3[] toShoulder = new Vector3[2];
        private float hipHeight;

        // How far she leans in the end, in degrees, which foot goes forward, and how much of that is done, from 0 to 1.
        public float Goal { get; set; }
        public bool LeftFoot { get; set; }
        public float Share { get; set; }
        // Degrees forward.
        public float Angle => Goal * Share;
        public Quaternion Turn => Quaternion.AngleAxis(Angle, body.right);
        public bool Ready => isActiveAndEnabled && hips && spine && legs[5];

        private void Awake()
        {
            body = GetComponentInParent<CharacterMotor>().transform;
            var animator = GetComponent<Animator>();
            Transform Bone(HumanBodyBones bone) => Limb.Find(animator, transform, bone);
            hips = Bone(HumanBodyBones.Hips);
            spine = Bone(HumanBodyBones.Spine);
            chest = Bone(HumanBodyBones.Chest);
            legs[0] = Bone(HumanBodyBones.LeftUpperLeg);
            legs[1] = Bone(HumanBodyBones.LeftLowerLeg);
            legs[2] = Bone(HumanBodyBones.LeftFoot);
            legs[3] = Bone(HumanBodyBones.RightUpperLeg);
            legs[4] = Bone(HumanBodyBones.RightLowerLeg);
            legs[5] = Bone(HumanBodyBones.RightFoot);
            var arms = new[] { Bone(HumanBodyBones.LeftUpperArm), Bone(HumanBodyBones.RightUpperArm) };
            if (!hips || !spine || !legs[0] || !legs[3] || !arms[0] || !arms[1]) return;
            var middle = body.InverseTransformPoint(Joint);
            hipHeight = middle.y;
            toSpine = body.InverseTransformPoint(spine.position) - middle;
            toChest = chest ? body.InverseTransformPoint(chest.position) - middle : toSpine;
            for (int i = 0; i < 2; i++) toShoulder[i] = body.InverseTransformPoint(arms[i].position) - middle;
        }

        // Between the two hip joints.
        private Vector3 Joint => (legs[0].position + legs[3].position) * 0.5f;

        // How far the hips come forward for a lean.
        private static float Forward(float angle) =>
            angle <= UprightUntil ? 0f : Stride * Mathf.Lerp(0.5f, 1f, (angle - UprightUntil) / (StrideUntil - UprightUntil));

        private static float Down(float angle) => Sink * Mathf.InverseLerp(StrideUntil, Largest, angle);

        // Where a shoulder of Kei would be if she stood there and leant this far.
        internal Vector3 Shoulder(Vector3 stand, Quaternion heading, float angle, bool left)
        {
            var shoulder = toShoulder[left ? 0 : 1];
            float low = angle * HipShare, step = (angle - low) * 0.5f;
            var at = new Vector3(0f, hipHeight - Down(angle), Forward(angle) - HipsBack * Mathf.Sin(angle * Mathf.Deg2Rad));
            at += Quaternion.Euler(low, 0f, 0f) * toSpine;
            at += Quaternion.Euler(low + step, 0f, 0f) * (toChest - toSpine);
            at += Quaternion.Euler(angle, 0f, 0f) * (shoulder - toChest);
            return stand + heading * at;
        }

        private void LateUpdate()
        {
            if (Angle <= 0f || !Ready) return;
            var right = body.right;
            var joint = Joint;
            Vector3 leftFoot = legs[2].position, rightFoot = legs[5].position;
            Quaternion leftTurn = legs[2].rotation, rightTurn = legs[5].rotation;
            float leftLength = Vector3.Distance(legs[0].position, leftFoot), rightLength = Vector3.Distance(legs[3].position, rightFoot);
            Vector3 leftKnee = Limb.Pole(legs[0], legs[1], legs[2]), rightKnee = Limb.Pole(legs[3], legs[4], legs[5]);
            float low = Angle * HipShare, step = (Angle - low) * 0.5f, forward = Forward(Goal);
            var turn = Quaternion.AngleAxis(low, right);
            // The foot is down again before the hand arrives, and goes back only after the body begins to.
            float walked = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.08f, 0.8f, Share));
            var stride = body.forward * (forward * FootShare * walked) + Vector3.up * (forward / Stride * FootLift * Mathf.Sin(walked * Mathf.PI));
            if (LeftFoot) leftFoot += stride;
            else rightFoot += stride;
            hips.SetPositionAndRotation(joint + turn * (hips.position - joint) + body.forward * (forward * Share - HipsBack * Mathf.Sin(Angle * Mathf.Deg2Rad)), turn * hips.rotation);
            hips.position += Vector3.down * (Down(Goal) * Share);
            // Low enough for legs that are no longer than before.
            hips.position += Vector3.down * Mathf.Max(0f, Drop(legs[0].position, leftFoot, leftLength), Drop(legs[3].position, rightFoot, rightLength));
            var bend = Quaternion.AngleAxis(chest ? step : step * 2f, right);
            spine.rotation = bend * spine.rotation;
            if (chest) chest.rotation = bend * chest.rotation;
            Limb.Solve(legs[0], legs[1], legs[2], leftFoot, leftKnee + body.forward * 0.01f);
            Limb.Solve(legs[3], legs[4], legs[5], rightFoot, rightKnee + body.forward * 0.01f);
            legs[2].rotation = leftTurn;
            legs[5].rotation = rightTurn;
        }

        private static float Drop(Vector3 hip, Vector3 foot, float length)
        {
            var leg = hip - foot;
            float aside = new Vector2(leg.x, leg.z).sqrMagnitude;
            return leg.y - Mathf.Sqrt(Mathf.Max(0f, length * length - aside));
        }
    }
}
