using UnityEngine;

namespace PersonalAI.Character
{
    [RequireComponent(typeof(Animator))]
    public sealed class FootContactPreview : MonoBehaviour
    {
        private Animator animator;
        private Transform actor;
        public bool StraightWalk { get; set; }

        private void Awake()
        {
            animator = GetComponent<Animator>();
            actor = GetComponentInParent<CharacterMotor>().transform;
        }

        private void OnAnimatorIK(int layerIndex)
        {
            if (!enabled) return;
            var left = animator.GetIKPosition(AvatarIKGoal.LeftFoot);
            var right = animator.GetIKPosition(AvatarIKGoal.RightFoot);
            float width = Vector3.Dot(right - left, actor.right);
            float separation = StraightWalk ? Mathf.Clamp((0.045f - width) * 0.5f, 0f, 0.05f) : 0f;
            Correct(AvatarIKGoal.LeftFoot, left, animator.leftFeetBottomHeight, -separation);
            Correct(AvatarIKGoal.RightFoot, right, animator.rightFeetBottomHeight, separation);
        }

        private void Correct(AvatarIKGoal foot, Vector3 position, float bottom, float lateral)
        {
            var rotation = animator.GetIKRotation(foot);
            // The IK goal is at the ankle. Account for the toe or heel dipping below it.
            float slope = (rotation * Vector3.forward).y;
            float soleHeight = position.y - actor.position.y - bottom * (rotation * Vector3.up).y
                + Mathf.Min(slope * 0.13f, -slope * 0.05f) + 0.01f;
            float lift = Mathf.Clamp(-soleHeight, 0f, 0.065f);
            float contact = Mathf.Clamp01((0.025f - soleHeight) / 0.045f);
            float weight = Mathf.Max(contact, Mathf.Abs(lateral) / 0.05f) * 0.78f;
            animator.SetIKPositionWeight(foot, weight);
            animator.SetIKPosition(foot, position + actor.right * lateral + Vector3.up * lift);
            var flat = Quaternion.LookRotation(Vector3.ProjectOnPlane(rotation * Vector3.forward, Vector3.up));
            animator.SetIKRotationWeight(foot, contact * 0.12f);
            animator.SetIKRotation(foot, flat);
        }
    }
}
