using UnityEngine;

namespace PersonalAI.Character
{
    [RequireComponent(typeof(Animator))]
    public sealed class RootMotionPreview : MonoBehaviour
    {
        private Animator animator;
        private Transform actor;

        private void Awake()
        {
            animator = GetComponent<Animator>();
            actor = GetComponentInParent<CharacterMotor>().transform;
        }

        private void OnAnimatorMove()
        {
            if (!enabled || !animator.applyRootMotion) return;
            actor.position += Vector3.ProjectOnPlane(animator.deltaPosition, Vector3.up);
            actor.rotation *= animator.deltaRotation;
        }
    }
}
