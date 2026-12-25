using UnityEngine;

namespace PersonalAI.Character
{
    [RequireComponent(typeof(Animator))]
    public sealed class RootMotionPreview : MonoBehaviour
    {
        private Animator animator;
        private CharacterMotor motor;

        private void Awake()
        {
            animator = GetComponent<Animator>();
            motor = GetComponentInParent<CharacterMotor>();
        }

        private void OnAnimatorMove()
        {
            if (!enabled || !animator.applyRootMotion) return;
            var actor = motor.transform;
            motor.ApplyPose(actor.position + Vector3.ProjectOnPlane(animator.deltaPosition, Vector3.up),
                actor.rotation * animator.deltaRotation);
        }
    }
}
