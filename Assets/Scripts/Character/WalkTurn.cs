using System;
using System.Collections.Generic;
using UnityEngine;

namespace PersonalAI.Character
{
    // Plays the walking turns, starts and stops. Each clip starts and ends in Stand or in the walk loop,
    // with the feet already planted for Kei, and carries the travel and heading as root motion.
    [RequireComponent(typeof(Animator))]
    public sealed class WalkTurn : MonoBehaviour
    {
        // The poses already match at both ends. The fade only absorbs the idle sway and posture.
        private const float BlendTime = 0.12f;
        // How long the weight takes to come onto the last foot.
        private const float LandTime = 0.2f;
        private static readonly int Travel = Animator.StringToHash("Travel");
        private static readonly int Angle = Animator.StringToHash("Angle");
        private Animator animator;
        private CharacterMotor motor;
        private WalkTurnSet set;
        private WalkTurnSet.Turn turn;
        private Quaternion heading;
        private int state;
        private float leaving, rate;
        public bool Complete { get; private set; }
        // The walk continues after this turn instead of settling into Stand.
        public bool Continues => turn != null && turn.walkOut >= 0f;
        // The clips are local assets, so there may be none.
        public IReadOnlyList<WalkTurnSet.Turn> Turns => set ? set.turns : Array.Empty<WalkTurnSet.Turn>();

        // Straight walks that begin or end in Stand.
        public IReadOnlyList<WalkTurnSet.Step> Steps => set ? set.steps : Array.Empty<WalkTurnSet.Step>();
        // A small turn on or near the spot. Returns null when no local clip covers the angle.
        public WalkTurnSet.Turn Pivot(float degrees, float travel)
        {
            if (!set) return null;
            float size = Mathf.Abs(degrees);
            foreach (var option in set.pivots)
            {
                var arcs = option.arcs;
                if (arcs[0].angle * degrees < 0f || size < option.smallest || size > option.largest ||
                    !animator.HasState(0, Animator.StringToHash(option.state))) continue;
                int next = 1;
                while (next < arcs.Length - 1 && size > Mathf.Abs(arcs[next].angle)) next++;
                var from = arcs[next - 1];
                var to = arcs[next];
                float blend = Mathf.InverseLerp(Mathf.Abs(from.angle), Mathf.Abs(to.angle), size);
                var path = new Vector3[from.path.Length];
                for (int i = 0; i < path.Length; i++) path[i] = Vector3.Lerp(from.path[i], to.path[i], blend) * travel;
                return new WalkTurnSet.Turn { state = option.state, angle = degrees, path = path };
            }
            return null;
        }

        public void BeginPivot(WalkTurnSet.Turn next, float travel)
        {
            animator.SetFloat(Travel, travel);
            animator.SetFloat(Angle, Mathf.Abs(next.angle));
            Begin(next);
        }

        // Seconds into the current clip, as it was recorded. The length of a state is shorter when the animator plays faster.
        public float Elapsed
        {
            get
            {
                // While it fades in, the clip before may be the same one.
                var current = animator.IsInTransition(0) && animator.GetNextAnimatorStateInfo(0).shortNameHash == state
                    ? animator.GetNextAnimatorStateInfo(0) : animator.GetCurrentAnimatorStateInfo(0);
                return current.shortNameHash == state ? current.normalizedTime * current.length * animator.speed : 0f;
            }
        }
        // Both feet are down again and the body has come after them. The rest of the clip only settles into Stand.
        public bool Landed
        {
            get
            {
                if (!enabled || Continues || !(turn is WalkTurnSet.Step last) || last.contacts.Length == 0) return false;
                float landed = 0f;
                foreach (var contact in last.contacts) landed = Mathf.Max(landed, contact.from);
                return Elapsed >= landed + LandTime;
            }
        }
        // Seconds until she stands in Stand again. Zero for a turn that goes on walking.
        public float EndsIn
        {
            get
            {
                if (!enabled || Continues) return 0f;
                var current = animator.IsInTransition(0) && animator.GetNextAnimatorStateInfo(0).shortNameHash == state
                    ? animator.GetNextAnimatorStateInfo(0) : animator.GetCurrentAnimatorStateInfo(0);
                return current.shortNameHash == state ? Mathf.Max(0f, 1f - current.normalizedTime) * current.length + BlendTime : 0f;
            }
        }
        // Turns can only take over while the walk loop plays on its own.
        public bool InLoop => !animator.IsInTransition(0) && animator.GetCurrentAnimatorStateInfo(0).IsName("Casual");

        private void Awake()
        {
            animator = GetComponent<Animator>();
            motor = GetComponentInParent<CharacterMotor>();
            if (!set) set = Resources.Load<WalkTurnSet>("KeiTurns");
            enabled = false;
        }

        // Replaces the local clips, for example in tests.
        public void Use(WalkTurnSet other) => set = other;

        // The animator in use may not contain the local clips.
        public bool Supports(WalkTurnSet.Turn next) => animator.HasState(0, Animator.StringToHash(next.state));

        // Share of the walk loop left until the step where this clip takes over.
        public float Ahead(WalkTurnSet.Turn next)
        {
            if (!InLoop) return float.PositiveInfinity;
            return Mathf.Repeat(next.walkIn - animator.GetCurrentAnimatorStateInfo(0).normalizedTime, 1f);
        }

        // Real seconds until then. A slower walk reaches the step later.
        public float Wait(WalkTurnSet.Turn next) => Ahead(next) * set.cycle / Mathf.Max(animator.speed, 0.01f);

        // Metres until then. The feet cover the same ground at any speed.
        public float Distance(WalkTurnSet.Turn next) => Ahead(next) * set.stride;
        public float Stride => set.stride;
        // The share of the walk loop that passes in so many seconds, when the walk may get faster by so much meanwhile.
        public float Within(float seconds, float faster) => set ? seconds * (animator.speed + faster) / set.cycle : 0f;

        // Pace is how fast the clip plays, compared with how it was recorded.
        public void Begin(WalkTurnSet.Step next, float travel, float pace = 1f)
        {
            animator.SetFloat(Travel, travel);
            Begin(next);
            rate = pace;
        }

        public void Begin(WalkTurnSet.Turn next)
        {
            turn = next;
            state = Animator.StringToHash(next.state);
            heading = Quaternion.AngleAxis(next.angle, Vector3.up) * motor.transform.rotation;
            leaving = 0f;
            rate = 1f;
            Complete = false;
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
                // The clips play at their own speed. A slower walk eases into it.
                animator.speed = Mathf.MoveTowards(animator.speed, rate, 2f * Time.deltaTime);
                var current = animator.GetCurrentAnimatorStateInfo(0);
                if (current.shortNameHash != state || animator.IsInTransition(0)) return;
                float remaining = (1f - current.normalizedTime) * current.length;
                if (remaining > (Continues ? BlendTime : 0f)) return;
                Complete = true;
                if (Continues) animator.CrossFadeInFixedTime("Casual", BlendTime, 0, turn.walkOut * set.cycle - remaining);
                else animator.CrossFadeInFixedTime("Stand", BlendTime);
            }
            leaving += Time.deltaTime;
            if (leaving >= BlendTime) enabled = false;
            // Straight walks may be steered on the way.
            if (turn is WalkTurnSet.Step) return;
            // The blends drop a fraction of a degree of the clip's rotation.
            var actor = motor.transform;
            motor.ApplyPose(actor.position, Quaternion.Slerp(actor.rotation, heading, leaving / BlendTime));
        }
    }
}
