using UnityEngine;

namespace PersonalAI.Character
{
    // Corrections made for standing and walking. An action such as sitting turns off the ones it conflicts with.
    [System.Flags]
    public enum PostureParts { None = 0, Body = 1, Head = 2, Ground = 4, Hands = 8, All = 15 }

    [RequireComponent(typeof(Animator))]
    public sealed class KeiPosture : MonoBehaviour
    {
        private Animator animator;
        private StepTurn turn;
        private Transform actor, head;
        private Transform hips, spine;
        // The clips were planted on a floor 10 mm below the model's origin.
        internal const float FloorDepth = 0.01f;
        private readonly Transform[] soleBones = new Transform[6];
        private readonly Vector3[] solePoints = new Vector3[6];
        private bool solesKnown;
        private const float FadeTime = 0.25f;
        public PostureParts Active { get; set; } = PostureParts.All;
        private float body = 1f, gaze = 1f, ground = 1f, hands = 1f;
        public float WalkingBlend { get; set; }
        private Transform leftArm, rightArm;
        private readonly Transform[] fingers = new Transform[8];
        private readonly Vector3[] axes = new Vector3[8];
        private readonly Quaternion[] initial = new Quaternion[8];
        private readonly Quaternion[] applied = new Quaternion[8];

        private void OnEnable()
        {
            animator = GetComponent<Animator>();
            actor = GetComponentInParent<CharacterMotor>().transform;
            head = animator.GetBoneTransform(HumanBodyBones.Head);
            hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            spine = animator.GetBoneTransform(HumanBodyBones.Spine);
            leftArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            rightArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            var bones = new[]
            {
                HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftMiddleProximal,
                HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftLittleProximal,
                HumanBodyBones.RightIndexProximal, HumanBodyBones.RightMiddleProximal,
                HumanBodyBones.RightRingProximal, HumanBodyBones.RightLittleProximal
            };
            for (int i = 0; i < bones.Length; i++)
            {
                var bone = animator.GetBoneTransform(bones[i]);
                fingers[i] = bone;
                if (!bone) continue;
                initial[i] = applied[i] = bone.localRotation;
                var hand = animator.GetBoneTransform(i < 4 ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                var direction = bone.position - hand.position;
                var axis = Vector3.Cross(direction, actor.forward);
                axes[i] = bone.InverseTransformDirection(axis.normalized);
            }
        }

        private void OnDisable()
        {
            for (int i = 0; i < fingers.Length; i++)
                if (fingers[i] && Quaternion.Angle(fingers[i].localRotation, applied[i]) < 0.01f)
                    fingers[i].localRotation = initial[i];
        }

        private void OnAnimatorIK(int layerIndex)
        {
            // Resolve the pelvis before the legs are solved, so the final pose cannot move planted feet.
            float hipExcess = Mathf.Min(0f, Tilt(hips) + 6f);
            animator.bodyRotation = Quaternion.AngleAxis(hipExcess * WalkingBlend * body * 0.3f, actor.forward) * animator.bodyRotation;
        }

        private float Floor => transform.position.y - FloorDepth;

        // Heel, ball and toe tip of both shoes, taken while standing flat on the floor.
        private void FindSoles()
        {
            for (int i = 0; i < 2; i++)
            {
                var foot = animator.GetBoneTransform(i == 0 ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);
                var toes = animator.GetBoneTransform(i == 0 ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes);
                if (!foot || !toes) return;
                var forward = Vector3.ProjectOnPlane(toes.position - foot.position, Vector3.up).normalized;
                AddSole(i * 3, foot, foot.position - forward * 0.04f);
                AddSole(i * 3 + 1, foot, toes.position);
                AddSole(i * 3 + 2, toes, toes.position + forward * 0.06f);
            }
            solesKnown = true;
        }

        private void AddSole(int index, Transform bone, Vector3 point)
        {
            point.y = Floor;
            soleBones[index] = bone;
            solePoints[index] = bone.InverseTransformPoint(point);
        }

        // Fading between two poses straightens the legs before the pelvis rises. Raise it with them.
        private void KeepAboveFloor()
        {
            if (!solesKnown)
            {
                if (animator.IsInTransition(0) || !animator.GetCurrentAnimatorStateInfo(0).IsName("Stand")) return;
                FindSoles();
                return;
            }
            float lowest = Floor;
            for (int i = 0; i < soleBones.Length; i++)
                lowest = Mathf.Min(lowest, soleBones[i].TransformPoint(solePoints[i]).y);
            hips.position += Vector3.up * ((Floor - lowest) * ground);
        }

        private void Fade(ref float weight, PostureParts part)
        {
            weight = Mathf.MoveTowards(weight, (Active & part) != 0 ? 1f : 0f, Time.deltaTime / FadeTime);
        }

        private void LateUpdate()
        {
            Fade(ref body, PostureParts.Body);
            Fade(ref gaze, PostureParts.Head);
            Fade(ref ground, PostureParts.Ground);
            Fade(ref hands, PostureParts.Hands);
            KeepAboveFloor();
            float spineExcess = Mathf.Min(0f, Tilt(spine) + 5f);
            spine.rotation = Quaternion.AngleAxis(spineExcess * WalkingBlend * body * 0.25f, actor.forward) * spine.rotation;
            float tilt = Tilt(head);
            float excess = tilt - Mathf.Clamp(tilt, -4f, 4f);
            head.rotation = Quaternion.AngleAxis(excess * gaze * 0.55f, actor.forward) * head.rotation;
            if (!turn) turn = GetComponent<StepTurn>();
            if (turn && turn.enabled)
            {
                leftArm.rotation = Quaternion.AngleAxis(turn.ArmSwing, actor.right) * leftArm.rotation;
                rightArm.rotation = Quaternion.AngleAxis(-turn.ArmSwing, actor.right) * rightArm.rotation;
            }
            for (int i = 0; i < fingers.Length; i++)
            {
                if (!fingers[i]) continue;
                var bone = fingers[i];
                if (Quaternion.Angle(bone.localRotation, applied[i]) > 0.01f)
                    initial[i] = bone.localRotation;
                if (hands <= 0f)
                {
                    bone.localRotation = applied[i] = initial[i];
                    continue;
                }
                var arm = i < 4 ? leftArm : rightArm;
                float swing = Vector3.Dot(arm.GetChild(0).position - arm.position, actor.forward);
                float curl = 2f + 1.5f * (i % 4) + Mathf.Clamp(swing * 20f, -2f, 2f);
                applied[i] = initial[i] * Quaternion.AngleAxis(curl * hands, axes[i]);
                bone.localRotation = applied[i];
            }
        }

        private float Tilt(Transform bone)
        {
            return Mathf.Asin(Mathf.Clamp(Vector3.Dot(bone.up, actor.right), -1f, 1f)) * Mathf.Rad2Deg;
        }
    }
}
