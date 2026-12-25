using UnityEngine;

namespace PersonalAI.Character
{
    [RequireComponent(typeof(Animator))]
    public sealed class StepTurn : MonoBehaviour
    {
        private Animator animator;
        private CharacterMotor motor;
        private Transform actor;
        private float release;
        private bool releasing;
        private float weight;
        private StrideContact contact;
        [SerializeField] private float soleOffset = 0.018f;
        private Quaternion heading;
        private Vector3 center;
        private float degreesPerStep;
        private float elapsed;
        private int steps;
        private float stepTime;
        public bool Legacy { get; set; }
        public int Steps => steps;
        public float ArmSwing { get; private set; }
        private Vector3 leftOffset, rightOffset;
        private Quaternion leftRotation, rightRotation;
        private bool calibrated;
        public bool Complete { get; private set; }

        private void Awake()
        {
            animator = GetComponent<Animator>();
            motor = GetComponentInParent<CharacterMotor>();
            actor = motor.transform;
            contact = GetComponent<StrideContact>();
        }

        public void Begin(float degrees)
        {
            center = actor.position;
            heading = actor.rotation;
            float angle = Mathf.Abs(degrees);
            steps = Legacy ? Mathf.Max(2, Mathf.CeilToInt(angle / 45f) * 2)
                : Mathf.Max(2, Mathf.CeilToInt(angle / 45f));
            stepTime = Legacy ? 0.31f : Mathf.Clamp(0.15f + angle / (steps * 275f), 0.21f, 0.34f);
            degreesPerStep = degrees / steps;
            elapsed = 0f;
            calibrated = false;
            releasing = Complete = false;
            weight = 1f;
            release = 0f;
            enabled = true;
        }

        public void Cancel()
        {
            if (enabled) releasing = true;
        }

        private void Update()
        {
            if (releasing)
            {
                release += Time.deltaTime;
                weight = 1f - Mathf.SmoothStep(0f, 1f, release / 0.24f);
                if (weight <= 0f) enabled = false;
                return;
            }
            elapsed = Mathf.Min(elapsed + Time.deltaTime, steps * stepTime);
            float progress = elapsed / stepTime;
            int step = Mathf.Min(Mathf.FloorToInt(progress), steps - 1);
            float blend = Mathf.SmoothStep(0f, 1f, progress - step);
            float rotation = Legacy ? step + blend : Mathf.Lerp(progress, step + blend, 0.2f);
            motor.ApplyPose(center, Quaternion.AngleAxis(rotation * degreesPerStep, Vector3.up) * heading);
            ArmSwing = Mathf.Sin(progress * Mathf.PI) * 5f;
            if (elapsed >= steps * stepTime - 0.00001f)
            {
                Complete = true;
                releasing = true;
            }
        }

        private void OnDisable()
        {
            ArmSwing = 0f;
            weight = 0f;
        }

        private void OnAnimatorIK(int layerIndex)
        {
            if (!enabled) return;
            if (!calibrated)
            {
                leftOffset = animator.GetIKPosition(AvatarIKGoal.LeftFoot) - center;
                rightOffset = animator.GetIKPosition(AvatarIKGoal.RightFoot) - center;
                leftRotation = animator.GetIKRotation(AvatarIKGoal.LeftFoot);
                rightRotation = animator.GetIKRotation(AvatarIKGoal.RightFoot);
                calibrated = true;
            }

            float progress = elapsed / stepTime;
            int step = Mathf.Min(Mathf.FloorToInt(progress), steps - 1);
            float fraction = progress - step;
            float swing = Mathf.Sin(fraction * Mathf.PI);
            bool rightMoves = (step % 2 == 0) == (degreesPerStep > 0f);
            float support = rightMoves ? -1f : 1f;
            animator.bodyPosition += weight * (actor.right * (support * 0.035f * swing)
                + Vector3.down * (0.015f + 0.008f * swing));
            Place(AvatarIKGoal.LeftFoot, leftOffset, leftRotation, !rightMoves, step, fraction, swing);
            Place(AvatarIKGoal.RightFoot, rightOffset, rightRotation, rightMoves, step, fraction, swing);
        }

        private void Place(AvatarIKGoal foot, Vector3 offset, Quaternion rotation, bool moving,
            int step, float fraction, float swing)
        {
            int from = Mathf.Max(0, step - (moving ? 1 : 0));
            int to = moving ? Mathf.Min(steps, step + 1) : step;
            float angle = Mathf.Lerp(from, to, Mathf.SmoothStep(0f, 1f, fraction)) * degreesPerStep;
            Quaternion yaw = Quaternion.AngleAxis(angle, Vector3.up);
            var target = center + yaw * offset;
            float ground = contact ? contact.GroundAt(target, center.y) : center.y;
            float offsetY = contact ? contact.SoleOffset : soleOffset;
            if (!Legacy) offsetY = Mathf.Max(0f, offsetY - 0.008f);
            target.y += ground - center.y + (moving ? 0.048f * swing : 0f) - offsetY;
            animator.SetIKPositionWeight(foot, weight);
            animator.SetIKRotationWeight(foot, weight);
            animator.SetIKPosition(foot, target);
            animator.SetIKRotation(foot, yaw * rotation);
        }
    }
}
