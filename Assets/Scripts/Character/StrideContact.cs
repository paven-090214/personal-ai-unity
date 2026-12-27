using UnityEngine;

namespace PersonalAI.Character
{
    [System.Flags]
    public enum FootCorrections
    {
        None = 0, Height = 1, Lock = 2, Rotation = 4, Width = 8,
        All = Height | Lock | Rotation | Width
    }

    [RequireComponent(typeof(Animator))]
    public sealed class StrideContact : MonoBehaviour
    {
        private sealed class Support
        {
            public Vector3 Previous;
            public Vector3 Anchor;
            public bool HasPrevious;
            public bool Locked;
            public float Grip;
            public Quaternion LastRotation;
        }

        private readonly Support left = new Support();
        private readonly Support right = new Support();
        private Animator animator;
        private Transform actor;
        [SerializeField] private LayerMask groundLayers = 1 << 30;
        [SerializeField] private float soleOffset = 0.018f;
        [SerializeField] private float toeLength = 0.16f;
        [SerializeField] private float shoeClearance = 0.004f;
        [SerializeField] private float stanceDrop = 0.013f;
        public float SoleOffset => soleOffset;
        public bool CorrectSoles { get; set; }
        public FootCorrections Corrections { get; set; } = FootCorrections.All;
        public bool StraightWalk { get; set; }

        // The local retargeted copies share the original controller's transitions and root motion.
        internal static AnimatorOverrideController CalibratedWalk(RuntimeAnimatorController source)
        {
            var walk = Resources.Load<AnimationClip>("KeiCasual");
            var stand = Resources.Load<AnimationClip>("KeiStand");
            if (!walk || !stand || !source) return null;
            var result = new AnimatorOverrideController(source);
            foreach (var original in source.animationClips)
            {
                if (original.name == "StrideCasual") result[original] = walk;
                else if (original.name == "Stand") result[original] = stand;
            }
            return result;
        }

        private void Awake()
        {
            animator = GetComponent<Animator>();
            actor = GetComponentInParent<CharacterMotor>().transform;
        }

        private void OnDisable()
        {
            left.HasPrevious = right.HasPrevious = false;
            left.Locked = right.Locked = false;
            left.Grip = right.Grip = 0f;
        }

        private void OnAnimatorIK(int layerIndex)
        {
            if (!enabled || Time.deltaTime <= 0f) return;
            var l = animator.GetIKPosition(AvatarIKGoal.LeftFoot);
            var r = animator.GetIKPosition(AvatarIKGoal.RightFoot);
            var lr = animator.GetIKRotation(AvatarIKGoal.LeftFoot);
            var rr = animator.GetIKRotation(AvatarIKGoal.RightFoot);
            float lh = Clearance(l, lr, animator.leftFeetBottomHeight);
            float rh = Clearance(r, rr, animator.rightFeetBottomHeight);
            float width = Vector3.Dot(r - l, actor.right);
            if (CorrectSoles)
            {
                float lateral = Corrections.HasFlag(FootCorrections.Width)
                    ? Mathf.Clamp((0.05f - width) * 0.5f, 0f, 0.055f) : 0f;
                CorrectSole(AvatarIKGoal.LeftFoot, left, l, lr, lh, -lateral);
                CorrectSole(AvatarIKGoal.RightFoot, right, r, rr, rh, lateral);
                return;
            }
            float separation = StraightWalk ? Mathf.Clamp((0.045f - width) * 0.5f, 0f, 0.05f)
                : Mathf.Clamp(-width * 0.25f, 0f, 0.035f);
            float lift = Mathf.Clamp(-Mathf.Min(lh, rh) * 0.35f, 0f, 0.018f);
            animator.bodyPosition += Vector3.up * lift;
            Correct(AvatarIKGoal.LeftFoot, left, l, lr, lh, -separation, lift);
            Correct(AvatarIKGoal.RightFoot, right, r, rr, rh, separation, lift);
        }

        private float Clearance(Vector3 position, Quaternion rotation, float bottom)
        {
            var sole = position - rotation * Vector3.up * bottom;
            var forward = rotation * Vector3.forward;
            float reach = CorrectSoles ? toeLength : 0.13f;
            float height = Mathf.Min(Height(sole - forward * 0.05f), Height(sole + forward * reach));
            // The IK goal follows the ankle, while the shoe extends below it as the toes roll.
            if (!CorrectSoles) return height;
            float trailing = Mathf.Clamp01(-Vector3.Dot(position - actor.position, actor.forward) / 0.3f);
            return height - shoeClearance - 0.06f * Mathf.Max(0f, -forward.y) - 0.018f * trailing;
        }

        public float GroundAt(Vector3 point, float fallback)
        {
            return Physics.Raycast(point + Vector3.up * 0.4f, Vector3.down, out var hit,
                0.8f, groundLayers, QueryTriggerInteraction.Ignore) ? hit.point.y : fallback;
        }

        private float Height(Vector3 point) => point.y - GroundAt(point, float.NegativeInfinity);

        private void CorrectSole(AvatarIKGoal foot, Support support, Vector3 position,
            Quaternion rotation, float height, float lateral)
        {
            float lift = Mathf.Clamp(-height, 0f, 0.075f);
            bool wasTracking = support.HasPrevious;
            var travel = Vector3.ProjectOnPlane(position - support.Previous, Vector3.up);
            float maxSpeed = support.Locked ? 0.45f : 0.35f;
            bool planted = Corrections.HasFlag(FootCorrections.Lock) && support.HasPrevious && height < (support.Locked ? 0.035f : 0.025f)
                && travel.magnitude < maxSpeed * Time.deltaTime;
            if (planted && !support.Locked) support.Anchor = position;
            support.Locked = planted;
            support.Previous = position;
            support.HasPrevious = true;
            var offset = actor.right * lateral;
            // Lower a nearly flat shoe near the floor without pulling the swinging foot down.
            float nearGround = Mathf.Clamp01((0.035f - height) / 0.022f);
            float flat = Mathf.Clamp01(1f - Mathf.Abs((rotation * Vector3.forward).y) / 0.28f);
            if (Corrections.HasFlag(FootCorrections.Height)) offset.y = lift - nearGround * flat * stanceDrop;
            support.Grip = Mathf.MoveTowards(support.Grip, planted ? 1f : 0f, Time.deltaTime / 0.08f);
            if (support.Grip > 0f)
            {
                var drift = Vector3.ProjectOnPlane(support.Anchor - position, Vector3.up);
                offset += Vector3.ClampMagnitude(drift, 0.025f) * support.Grip;
            }
            animator.SetIKPositionWeight(foot, Mathf.Clamp01(offset.magnitude / 0.012f));
            animator.SetIKPosition(foot, position + offset);
            if (!Corrections.HasFlag(FootCorrections.Rotation)) return;
            // Keep ankle rotation continuous when position IK bends the knee during toe-off.
            var local = Quaternion.Inverse(actor.rotation) * rotation;
            if (wasTracking)
                local = Quaternion.RotateTowards(support.LastRotation, local, 420f * Time.deltaTime);
            support.LastRotation = local;
            float weight = Mathf.Clamp01((0.05f - height) / 0.04f);
            animator.SetIKRotationWeight(foot, weight);
            animator.SetIKRotation(foot, actor.rotation * local);
        }

        private void Correct(AvatarIKGoal foot, Support support, Vector3 position, Quaternion rotation,
            float height, float lateral, float pelvisLift)
        {
            float pressure = Mathf.Clamp01((0.025f - height) / 0.045f);
            float lift = Mathf.Clamp(-height - pelvisLift, 0f, 0.065f);
            if (pressure > 0f) lift = Mathf.Clamp(lift + 0.015f * pressure, 0f, 0.07f);
            var offset = actor.right * lateral + Vector3.up * lift;
            var travel = Vector3.ProjectOnPlane(position - support.Previous, Vector3.up);
            var forward = rotation * Vector3.forward;
            bool flat = Mathf.Abs(forward.y) < 0.22f;
            if (support.HasPrevious && flat && height < 0.018f && travel.magnitude < Time.deltaTime * 0.35f)
            {
                if (!support.Locked) support.Anchor = position;
                support.Locked = true;
                var drift = Vector3.ProjectOnPlane(support.Anchor - position, Vector3.up);
                offset += Vector3.ClampMagnitude(drift, 0.025f);
            }
            else support.Locked = false;
            support.Previous = position;
            support.HasPrevious = true;
            float weight = Mathf.Max(pressure, Mathf.Abs(lateral) / 0.05f) * 0.78f;
            animator.SetIKPositionWeight(foot, weight);
            animator.SetIKPosition(foot, position + offset);
            var heading = Vector3.ProjectOnPlane(forward, Vector3.up);
            if (heading.sqrMagnitude < 0.01f) return;
            var aligned = Quaternion.LookRotation(heading);
            float rotationWeight = pressure * 0.12f;
            if (!StraightWalk)
            {
                float yaw = Vector3.SignedAngle(actor.forward, heading, Vector3.up);
                float excess = yaw - Mathf.Clamp(yaw, -45f, 45f);
                if (Mathf.Abs(excess) > 0f)
                {
                    aligned = Quaternion.AngleAxis(-excess, Vector3.up) * rotation;
                    rotationWeight = Mathf.Max(rotationWeight, 0.35f * (1f - pressure));
                }
            }
            animator.SetIKRotationWeight(foot, rotationWeight);
            animator.SetIKRotation(foot, aligned);
        }
    }
}
