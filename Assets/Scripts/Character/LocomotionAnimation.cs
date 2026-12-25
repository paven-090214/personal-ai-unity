using UnityEngine;

namespace PersonalAI.Character
{
    [DisallowMultipleComponent, RequireComponent(typeof(Animator))]
    public sealed class LocomotionAnimation : MonoBehaviour
    {
        private static readonly int Speed = Animator.StringToHash("Speed");
        private Animator animator;

        private void Awake()
        {
            animator = GetComponent<Animator>();
            animator.applyRootMotion = false;
        }

        public void SetSpeed(float metresPerSecond)
        {
            animator.SetFloat(Speed, metresPerSecond);
        }
    }
}
