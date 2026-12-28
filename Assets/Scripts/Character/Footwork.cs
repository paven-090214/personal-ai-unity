using UnityEngine;

namespace PersonalAI.Character
{
    // The walking clips go straight ahead. This lets them follow a curved way. LegMotion says where the legs belong, and only the
    // place and the direction of the feet change on the floor, so the heels and toes roll as they do in the clip. The shoulders
    // and the head look into the turn, and the arms swing less in small steps. Runs before KeiPosture.
    [DefaultExecutionOrder(-5)]
    [RequireComponent(typeof(Animator))]
    public sealed class Footwork : MonoBehaviour
    {
        // The head and the chest look into the turn: this many metres ahead, at most this many degrees.
        private const float LookAhead = 0.28f, LargestLead = 24f;
        // The arms swing less in a few small steps than in a walk, and next to furniture. Metres, share and seconds.
        private const float SmallWay = 0.4f, LongWay = 1.4f, Calmest = 0.85f, CalmTime = 0.3f;
        private readonly Transform[] uppers = new Transform[2], lowers = new Transform[2], feet = new Transform[2], toes = new Transform[2];
        private Transform hips, spine, chest, head, actor;
        // Shoulders to hands, and how they hang when she stands.
        private readonly Transform[] arms = new Transform[8];
        private readonly Quaternion[] hanging = new Quaternion[8];
        private bool stood, hangs;
        private float calm, calmest;
        private WalkTurn walk;
        private WalkTurnSet.Step step;
        private StepPlan plan;
        private float travel, lead;
        private readonly LegMotion motion = new LegMotion();
        public float Passing { set => motion.Least = value; }
        // How far the clip has gone, in metres.
        internal float Covered { private get; set; }

        private void Awake()
        {
            var animator = GetComponent<Animator>();
            actor = GetComponentInParent<CharacterMotor>().transform;
            walk = GetComponent<WalkTurn>();
            Transform Bone(HumanBodyBones bone) => animator.isHuman ? animator.GetBoneTransform(bone) : null;
            for (int i = 0; i < 2; i++)
            {
                uppers[i] = Bone(i == 0 ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg);
                lowers[i] = Bone(i == 0 ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
                feet[i] = Bone(i == 0 ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);
                toes[i] = Bone(i == 0 ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes);
            }
            hips = Bone(HumanBodyBones.Hips);
            spine = Bone(HumanBodyBones.Spine);
            chest = Bone(HumanBodyBones.Chest);
            head = Bone(HumanBodyBones.Neck);
            for (int i = 0; i < arms.Length; i++)
                arms[i] = Bone(new[] { HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
                    HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand }[i]);
            enabled = false;
        }

        internal void Begin(WalkTurnSet.Step next, StepPlan way, float length, bool close)
        {
            stood = next.walkIn < 0f;
            motion.Begin(next, way, length);
            // A straight walk swings the arms as it always does.
            calmest = motion.Bent * Mathf.Max(close ? 0.6f : 0f, Calmest * Mathf.InverseLerp(LongWay, SmallWay, next.walkIn < 0f && next.walkOut < 0f ? length : LongWay));
            step = next;
            plan = way;
            travel = length;
            Covered = 0f;
            enabled = next.contacts.Length > 0 && toes[0] && toes[1] && hips;
        }

        // The clip hands over to a pose that needs no help.
        internal void End() => plan = null;

        private void LateUpdate()
        {
            float goal = plan == null ? 0f : Mathf.Clamp(plan.Heading((Covered + LookAhead) / travel) - plan.Heading(Covered / travel), -LargestLead, LargestLead);
            lead = Mathf.Lerp(lead, goal, 1f - Mathf.Exp(-Time.deltaTime / 0.08f));
            Calm();
            Turn(lead);
            if (plan != null) Place();
            else
            {
                motion.Rise(Time.deltaTime);
                if (Mathf.Abs(lead) < 0.05f && motion.Drop < 0.0005f && calm <= 0f) enabled = false;
            }
        }

        private void Calm()
        {
            if (stood)
            {
                for (int i = 0; i < arms.Length; i++)
                    if (arms[i]) hanging[i] = arms[i].localRotation;
                stood = false;
                hangs = true;
            }
            float goal = plan == null || !hangs || step.walkOut >= 0f && Covered > travel * 0.6f ? 0f : calmest;
            calm = Mathf.MoveTowards(calm, goal, Time.deltaTime / CalmTime);
            if (calm <= 0f) return;
            float share = Mathf.SmoothStep(0f, 1f, calm);
            for (int i = 0; i < arms.Length; i++)
                if (arms[i]) arms[i].localRotation = Quaternion.Slerp(arms[i].localRotation, hanging[i], share);
        }

        // The eyes and shoulders go first.
        private void Turn(float degrees)
        {
            foreach (var bone in new[] { spine, chest, head })
                if (bone) bone.rotation = Quaternion.AngleAxis(degrees * (bone == head ? 0.5f : 0.25f), Vector3.up) * bone.rotation;
        }

        private void Place()
        {
            for (int foot = 0; foot < 2; foot++)
                motion.Legs[foot] = new Leg { upper = uppers[foot].position, lower = lowers[foot].position, foot = feet[foot].position, toe = toes[foot].position };
            motion.Place(walk.Elapsed, Covered, new Pose(actor.position, actor.rotation), Time.deltaTime);
            hips.position += Vector3.down * motion.Drop;
            for (int foot = 0; foot < 2; foot++)
            {
                var rotation = Quaternion.AngleAxis(motion.Turned[foot], Vector3.up) * feet[foot].rotation;
                Limb.Solve(uppers[foot], lowers[foot], feet[foot], motion.Legs[foot].foot, motion.Knees[foot]);
                feet[foot].rotation = rotation;
            }
        }

        private void OnDisable()
        {
            plan = null;
            lead = calm = 0f;
            motion.Reset();
        }
    }
}
