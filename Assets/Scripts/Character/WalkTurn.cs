using System;
using System.Collections.Generic;
using UnityEngine;

namespace PersonalAI.Character
{
    // Turns by walking through a small arc. Each clip starts and ends in Stand or in the walk loop,
    // with the feet already planted for Kei, and carries the travel and heading as root motion.
    [RequireComponent(typeof(Animator))]
    public sealed class WalkTurn : MonoBehaviour
    {
        // The poses already match at both ends. The fade only absorbs the idle sway and posture.
        private const float BlendTime = 0.12f;
        private Animator animator;
        private CharacterMotor motor;
        private WalkTurnSet set;
        private WalkTurnSet.Turn turn;
        private Quaternion heading;
        private int state;
        private float leaving;
        public bool Complete { get; private set; }
        // The walk continues after this turn instead of settling into Stand.
        public bool Continues => turn != null && turn.walkOut >= 0f;
        // The clips are local assets, so there may be none.
        public IReadOnlyList<WalkTurnSet.Turn> Turns => set ? set.turns : Array.Empty<WalkTurnSet.Turn>();
        public float Cycle => set ? set.cycle : 0f;

        private void Awake()
        {
            animator = GetComponent<Animator>();
            motor = GetComponentInParent<CharacterMotor>();
            set = Resources.Load<WalkTurnSet>("KeiTurns");
            enabled = false;
        }

        // The animator in use may not contain the local clips.
        public bool Supports(WalkTurnSet.Turn next) => animator.HasState(0, Animator.StringToHash(next.state));

        // Seconds until the walk loop reaches the step where this turn takes over.
        public float Wait(WalkTurnSet.Turn next)
        {
            var current = animator.GetCurrentAnimatorStateInfo(0);
            if (animator.IsInTransition(0) || !current.IsName("Casual")) return float.PositiveInfinity;
            return Mathf.Repeat(next.walkIn - current.normalizedTime, 1f) * set.cycle;
        }

        public void Begin(WalkTurnSet.Turn next)
        {
            turn = next;
            state = Animator.StringToHash(next.state);
            heading = Quaternion.AngleAxis(next.angle, Vector3.up) * motor.transform.rotation;
            leaving = 0f;
            Complete = false;
            animator.speed = 1f;
            animator.CrossFadeInFixedTime(state, BlendTime, 0, 0f);
            enabled = true;
        }

        public void Cancel()
        {
            enabled = false;
        }

        private void Update()
        {
            if (!Complete)
            {
                var current = animator.GetCurrentAnimatorStateInfo(0);
                if (current.shortNameHash != state) return;
                float remaining = (1f - current.normalizedTime) * current.length;
                if (remaining > (Continues ? BlendTime : 0f)) return;
                Complete = true;
                if (Continues) animator.CrossFadeInFixedTime("Casual", BlendTime, 0, turn.walkOut * set.cycle - remaining);
                else animator.CrossFadeInFixedTime("Stand", BlendTime);
            }
            leaving += Time.deltaTime;
            // The blends drop a fraction of a degree of the clip's rotation.
            var actor = motor.transform;
            motor.ApplyPose(actor.position, Quaternion.Slerp(actor.rotation, heading, leaving / BlendTime));
            if (leaving >= BlendTime) enabled = false;
        }
    }
}
