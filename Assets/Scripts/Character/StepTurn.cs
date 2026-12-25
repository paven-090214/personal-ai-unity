using UnityEngine;

namespace PersonalAI.Character
{
    [RequireComponent(typeof(Animator))]
    public sealed class StepTurn : MonoBehaviour
    {
        private Animator animator;
        private Transform actor;
        private Quaternion heading;
        private Vector3 center;
        private float degreesPerStep;
        private float elapsed;
        private int steps;
        private const float StepTime = 0.31f;
        public float ArmSwing { get; private set; }
        private Vector3 leftOffset, rightOffset;
        private Quaternion leftRotation, rightRotation;
        private bool calibrated;
        public bool Complete => elapsed >= steps * StepTime;

        private void Awake()
        {
            animator = GetComponent<Animator>();
            actor = GetComponentInParent<CharacterMotor>().transform;
        }

        public void Begin(float degrees)
        {
            center = actor.position;
            heading = actor.rotation;
            steps = Mathf.Max(2, Mathf.CeilToInt(Mathf.Abs(degrees) / 45f) * 2);
            degreesPerStep = degrees / steps;
            elapsed = 0f;
            calibrated = false;
            enabled = true;
        }

        private void Update()
        {
            elapsed = Mathf.Min(elapsed + Time.deltaTime, steps * StepTime);
            float progress = elapsed / StepTime;
            int step = Mathf.Min(Mathf.FloorToInt(progress), steps - 1);
            float blend = Mathf.SmoothStep(0f, 1f, progress - step);
            actor.rotation = Quaternion.AngleAxis((step + blend) * degreesPerStep, Vector3.up) * heading;
            ArmSwing = Mathf.Sin(progress * Mathf.PI) * 5f;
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

            float progress = elapsed / StepTime;
            int step = Mathf.Min(Mathf.FloorToInt(progress), steps - 1);
            float fraction = progress - step;
            float swing = Mathf.Sin(fraction * Mathf.PI);
            bool rightMoves = (step % 2 == 0) == (degreesPerStep > 0f);
            float support = rightMoves ? -1f : 1f;
            animator.bodyPosition += actor.right * (support * 0.035f * swing)
                + Vector3.down * (0.015f + 0.008f * swing);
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
            // The Stand mesh sits 18 mm above the grid in this rig.
            target.y += (moving ? 0.048f * swing : 0f) - 0.018f;
            animator.SetIKPositionWeight(foot, 1f);
            animator.SetIKRotationWeight(foot, 1f);
            animator.SetIKPosition(foot, target);
            animator.SetIKRotation(foot, yaw * rotation);
        }
    }
}
