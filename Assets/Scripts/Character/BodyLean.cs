using UnityEngine;

namespace PersonalAI.Character
{
    // How the body helps an arm: degrees forward, metres down into the knees, and degrees by which the chest turns, to the right.
    public struct Bend
    {
        public float forward, down, turn;
    }

    // Bends the upper body so that the hands get further, turns the reaching shoulder forward and bends the knees for something
    // low. The feet stay where they are. At zero it changes nothing. Runs after KeiPosture and before GazeMotion, which keeps
    // the eyes on their target from the bent body.
    [DefaultExecutionOrder(5)]
    public sealed class BodyLean : MonoBehaviour
    {
        // How the angle is shared out. Spine and chest have the same.
        private const float HipShare = 0.6f;
        // To keep the balance: the upper body is more than half of the weight, so the hips go back while it leans forward, and the
        // weight stays over the feet. It may come forward a little, as it does when someone reaches for something.
        private const float HipsBack = 0.11f, KneesBack = 0.3f;
        // Per second, when the goal changes on the way.
        private const float AngleChange = 40f, DownChange = 0.15f;
        private Transform body, hips, spine, chest;
        private readonly Transform[] legs = new Transform[6];
        // Seen from the hip joints while Kei stands upright.
        private Vector3 toSpine, toChest;
        private readonly Vector3[] toShoulder = new Vector3[2];
        private float hipHeight;
        private Bend goal;

        // The posture in the end, and how much of it is done, from 0 to 1.
        public Bend Goal { get; set; }
        public float Share { get; set; }
        // Degrees forward.
        public float Angle => goal.forward * Share;
        public Quaternion Turn
        {
            get
            {
                var twist = Quaternion.AngleAxis(goal.turn * Share, Vector3.up);
                return Quaternion.AngleAxis(Angle, twist * body.right);
            }
        }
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

        private static float Back(Bend bend) => HipsBack * Mathf.Sin(bend.forward * Mathf.Deg2Rad) + KneesBack * bend.down;

        // Where a shoulder of Kei would be if she stood there like this.
        internal Vector3 Shoulder(Vector3 stand, Quaternion heading, Bend bend, bool left)
        {
            float low = bend.forward * HipShare, step = (bend.forward - low) * 0.5f;
            var at = new Vector3(0f, hipHeight - bend.down, -Back(bend));
            at += Quaternion.Euler(low, 0f, 0f) * toSpine;
            at += Quaternion.Euler(0f, bend.turn * 0.5f, 0f) * Quaternion.Euler(low + step, 0f, 0f) * (toChest - toSpine);
            at += Quaternion.Euler(0f, bend.turn, 0f) * Quaternion.Euler(bend.forward, 0f, 0f) * (toShoulder[left ? 0 : 1] - toChest);
            return stand + heading * at;
        }

        private void LateUpdate()
        {
            // Kei stands a little beside the place she aimed for, so the goal may change once she is there.
            if (Share <= 0f) goal = Goal;
            goal.forward = Mathf.MoveTowards(goal.forward, Goal.forward, AngleChange * Time.deltaTime);
            goal.turn = Mathf.MoveTowards(goal.turn, Goal.turn, AngleChange * Time.deltaTime);
            goal.down = Mathf.MoveTowards(goal.down, Goal.down, DownChange * Time.deltaTime);
            if (Share <= 0f || !Ready) return;
            var bend = new Bend { forward = goal.forward * Share, down = goal.down * Share, turn = goal.turn * Share };
            var right = body.right;
            var joint = Joint;
            Vector3 leftFoot = legs[2].position, rightFoot = legs[5].position;
            Quaternion leftTurn = legs[2].rotation, rightTurn = legs[5].rotation;
            float leftLength = Vector3.Distance(legs[0].position, leftFoot), rightLength = Vector3.Distance(legs[3].position, rightFoot);
            Vector3 leftKnee = Limb.Pole(legs[0], legs[1], legs[2]), rightKnee = Limb.Pole(legs[3], legs[4], legs[5]);
            float low = bend.forward * HipShare, step = (bend.forward - low) * 0.5f;
            var turn = Quaternion.AngleAxis(low, right);
            hips.SetPositionAndRotation(joint + turn * (hips.position - joint) - body.forward * Back(bend) + Vector3.down * bend.down, turn * hips.rotation);
            // Low enough for legs that are no longer than before.
            hips.position += Vector3.down * Mathf.Max(0f, Drop(legs[0].position, leftFoot, leftLength), Drop(legs[3].position, rightFoot, rightLength));
            float share = chest ? 1f : 2f;
            var part = Quaternion.AngleAxis(bend.turn * 0.5f * share, Vector3.up) * Quaternion.AngleAxis(step * share, right);
            spine.rotation = part * spine.rotation;
            if (chest) chest.rotation = part * chest.rotation;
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
