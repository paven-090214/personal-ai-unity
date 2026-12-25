using UnityEngine;

namespace PersonalAI.Character
{
    [RequireComponent(typeof(Animator))]
    public sealed class KeiPosture : MonoBehaviour
    {
        private Animator animator;
        private StepTurn turn;
        private Transform actor, head;
        private Transform leftArm, rightArm;
        private readonly Transform[] fingers = new Transform[8];
        private readonly Vector3[] axes = new Vector3[8];
        private readonly Quaternion[] initial = new Quaternion[8];
        private readonly Quaternion[] applied = new Quaternion[8];

        private void Awake()
        {
            animator = GetComponent<Animator>();
            actor = GetComponentInParent<CharacterMotor>().transform;
            head = animator.GetBoneTransform(HumanBodyBones.Head);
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
                if (fingers[i]) fingers[i].localRotation = initial[i];
        }

        private void LateUpdate()
        {
            // Only soften the excess lateral tilt. Keep the motion of the torso and hips.
            float tilt = Mathf.Asin(Mathf.Clamp(Vector3.Dot(head.up, actor.right), -1f, 1f)) * Mathf.Rad2Deg;
            float excess = tilt - Mathf.Clamp(tilt, -4f, 4f);
            head.rotation = Quaternion.AngleAxis(excess * 0.55f, actor.forward) * head.rotation;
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
                var arm = i < 4 ? leftArm : rightArm;
                float swing = Vector3.Dot(arm.GetChild(0).position - arm.position, actor.forward);
                float curl = 2f + 1.5f * (i % 4) + Mathf.Clamp(swing * 20f, -2f, 2f);
                applied[i] = initial[i] * Quaternion.AngleAxis(curl, axes[i]);
                bone.localRotation = applied[i];
            }
        }
    }
}
