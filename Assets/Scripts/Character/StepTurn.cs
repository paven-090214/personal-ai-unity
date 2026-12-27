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
        [SerializeField] private LayerMask groundLayers = 1 << 30;
        private Quaternion heading;
        private Vector3 center;
        // Beside a turn the feet may also move a little to any side. Then they come together after every step instead of crossing.
        private Vector3 shift;
        private bool leftFirst;
        private bool Shifting => shift != Vector3.zero;
        private float degreesPerStep;
        private float elapsed;
        private int steps;
        private float stepTime;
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
        }

        // Seconds for one foot, and metres that both feet cover.
        private const float ShiftTime = 0.3f, ShiftLength = 0.24f, ShiftAngle = 50f;

        public void Begin(float degrees, Vector3 way)
        {
            Begin(degrees);
            shift = way;
            if (!Shifting) return;
            steps = 2 * Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(way.magnitude / ShiftLength, Mathf.Abs(degrees) / ShiftAngle)));
            stepTime = ShiftTime;
            degreesPerStep = degrees / steps;
            leftFirst = Vector3.Dot(way, actor.right) < 0f;
        }

        public void Begin(float degrees)
        {
            shift = Vector3.zero;
            center = actor.position;
            heading = actor.rotation;
            float angle = Mathf.Abs(degrees);
            steps = Mathf.Max(2, Mathf.CeilToInt(angle / 30f));
            stepTime = Mathf.Clamp(0.15f + angle / (steps * 275f), 0.21f, 0.34f);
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
            float rotation = Mathf.Lerp(progress, step + blend, 0.2f);
            motor.ApplyPose(center + shift * (Shifting ? Mathf.SmoothStep(0f, 1f, progress / steps) : 0f), Quaternion.AngleAxis(rotation * degreesPerStep, Vector3.up) * heading);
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
            bool rightMoves = (step % 2 == 0) == (Shifting ? !leftFirst : degreesPerStep > 0f);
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
            if (Shifting)
            {
                // Both feet leave from the same place and get to the same place.
                from = moving || step % 2 == 0 ? step / 2 * 2 : step / 2 * 2 + 2;
                to = moving ? step / 2 * 2 + 2 : from;
            }
            float done = Mathf.Lerp(from, to, Mathf.SmoothStep(0f, 1f, fraction));
            float angle = done * degreesPerStep;
            Quaternion yaw = Quaternion.AngleAxis(angle, Vector3.up);
            var target = center + shift * (done / steps) + yaw * offset;
            float ground = Physics.Raycast(target + Vector3.up * 0.4f, Vector3.down, out var hit,
                0.8f, groundLayers, QueryTriggerInteraction.Ignore) ? hit.point.y : center.y;
            target.y += ground - center.y + (moving ? 0.048f * swing : 0f);
            animator.SetIKPositionWeight(foot, weight);
            animator.SetIKRotationWeight(foot, weight);
            animator.SetIKPosition(foot, target);
            animator.SetIKRotation(foot, yaw * rotation);
        }
    }
}
