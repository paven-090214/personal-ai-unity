using UnityEngine;

namespace PersonalAI.Character
{
    // Turns by walking through a small arc. Each clip runs from Stand to Stand with the feet
    // already planted for Kei, and carries the travel and heading as root motion.
    [RequireComponent(typeof(Animator))]
    public sealed class WalkTurn : MonoBehaviour
    {
        // Only absorbs the idle sway, since the clips start and end in the standing pose.
        private const float BlendTime = 0.12f;
        private Animator animator;
        private Transform actor;
        private Quaternion heading;
        private int state;
        private float leaving;
        public bool Complete { get; private set; }

        private void Awake()
        {
            animator = GetComponent<Animator>();
            actor = GetComponentInParent<CharacterMotor>().transform;
            enabled = false;
        }

        private static string Clip(int angle, bool walkFirst)
        {
            string turn = angle switch
            {
                -90 => "TurnLeft90",
                90 => "TurnRight90",
                180 => "Turn180",
                _ => null
            };
            return turn != null && walkFirst ? "Walk" + turn : turn;
        }

        // The clips are local assets, so a controller may not have them.
        public bool Supports(int angle, bool walkFirst)
        {
            var clip = Clip(angle, walkFirst);
            return clip != null && animator.HasState(0, Animator.StringToHash(clip));
        }

        public bool Begin(int angle, bool walkFirst)
        {
            if (!Supports(angle, walkFirst)) return false;
            state = Animator.StringToHash(Clip(angle, walkFirst));
            heading = Quaternion.AngleAxis(angle, Vector3.up) * actor.rotation;
            leaving = 0f;
            Complete = false;
            animator.CrossFadeInFixedTime(state, BlendTime, 0, 0f);
            enabled = true;
            return true;
        }

        private void Update()
        {
            if (!Complete)
            {
                var current = animator.GetCurrentAnimatorStateInfo(0);
                if (current.shortNameHash != state || current.normalizedTime < 1f) return;
                Complete = true;
                animator.CrossFadeInFixedTime("Stand", BlendTime);
            }
            leaving += Time.deltaTime;
            // The blends drop a fraction of a degree of the clip's rotation.
            actor.rotation = Quaternion.Slerp(actor.rotation, heading, leaving / BlendTime);
            if (leaving >= BlendTime) enabled = false;
        }
    }
}
