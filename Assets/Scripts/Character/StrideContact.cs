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
            float separation = StraightWalk ? Mathf.Clamp((0.045f - width) * 0.5f, 0f, 0.05f)
                : Mathf.Clamp(-width * 0.25f, 0f, 0.035f);
            float lift = Mathf.Clamp(-Mathf.Min(lh, rh) * 0.35f, 0f, 0.018f);
            animator.bodyPosition += Vector3.up * lift;
            Correct(AvatarIKGoal.LeftFoot, left, l, lr, lh, -separation, lift);
            Correct(AvatarIKGoal.RightFoot, right, r, rr, rh, separation, lift);
        }

        private static float Clearance(Vector3 position, Quaternion rotation, float bottom)
        {
            var sole = position - rotation * Vector3.up * bottom;
            var forward = rotation * Vector3.forward;
            return Mathf.Min(Height(sole - forward * 0.05f), Height(sole + forward * 0.13f));
        }

        private static float Height(Vector3 point)
        {
            if (Physics.Raycast(point + Vector3.up * 0.4f, Vector3.down, out var hit, 0.8f, 1 << 30))
                return point.y - hit.point.y;
            return float.PositiveInfinity;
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
