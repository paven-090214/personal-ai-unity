using UnityEngine;

namespace PersonalAI.Character
{
    [RequireComponent(typeof(Animator))]
    public sealed class StrideContact : MonoBehaviour
    {
        private sealed class Support
        {
            public Vector3 Previous;
            public Vector3 Anchor;
            public bool HasPrevious;
            public bool Locked;
        }

        private readonly Support left = new Support();
        private readonly Support right = new Support();
        private Animator animator;
        private Transform actor;
        [SerializeField] private LayerMask groundLayers = 1 << 30;
        [SerializeField] private float soleOffset = 0.018f;
        [SerializeField] private float toeLength = 0.16f;
        [SerializeField] private float shoeClearance = 0.012f;
        public float SoleOffset => soleOffset;
        public bool CorrectSoles { get; set; }
        public bool StraightWalk { get; set; }

        private void Awake()
        {
            animator = GetComponent<Animator>();
            actor = GetComponentInParent<CharacterMotor>().transform;
        }

        private void OnDisable()
        {
            left.HasPrevious = right.HasPrevious = false;
            left.Locked = right.Locked = false;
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
                float lateral = Mathf.Clamp((0.05f - width) * 0.5f, 0f, 0.055f);
                CorrectSole(AvatarIKGoal.LeftFoot, left, l, lh, -lateral);
                CorrectSole(AvatarIKGoal.RightFoot, right, r, rh, lateral);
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
            return height - shoeClearance - 0.06f * Mathf.Max(0f, -forward.y) - 0.03f * trailing;
        }

        public float GroundAt(Vector3 point, float fallback)
        {
            return Physics.Raycast(point + Vector3.up * 0.4f, Vector3.down, out var hit,
                0.8f, groundLayers, QueryTriggerInteraction.Ignore) ? hit.point.y : fallback;
        }

        private float Height(Vector3 point) => point.y - GroundAt(point, float.NegativeInfinity);

        private void CorrectSole(AvatarIKGoal foot, Support support, Vector3 position, float height, float lateral)
        {
            float lift = Mathf.Clamp(-height, 0f, 0.075f);
            var travel = Vector3.ProjectOnPlane(position - support.Previous, Vector3.up);
            bool planted = support.HasPrevious && height < 0.025f && travel.magnitude < 0.35f * Time.deltaTime;
            if (planted && !support.Locked) support.Anchor = position;
            support.Locked = planted;
            support.Previous = position;
            support.HasPrevious = true;
            var offset = Vector3.up * lift + actor.right * lateral;
            if (planted)
            {
                var drift = Vector3.ProjectOnPlane(support.Anchor - position, Vector3.up);
                offset += Vector3.ClampMagnitude(drift, 0.025f);
            }
            animator.SetIKPositionWeight(foot, Mathf.Clamp01(offset.magnitude / 0.012f));
            animator.SetIKPosition(foot, position + offset);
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
