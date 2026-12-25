using PersonalAI.Character;
using UnityEngine;

namespace PersonalAI.Diagnostics
{
    [DefaultExecutionOrder(-20)]
    [RequireComponent(typeof(CharacterMotor), typeof(FixedWalkDemo))]
    public sealed class GaitComparison : MonoBehaviour
    {
        [SerializeField] private RuntimeAnimatorController original;
        [SerializeField] private RuntimeAnimatorController relaxed;
        [SerializeField] private RuntimeAnimatorController formal;
        [SerializeField] private GaitPose pose;

        private const float IdleDuration = 2f;
        private const float StepDuration = 0.54f;
        private const int Steps = 4;
        private const float Distance = 1.7f;
        private const float LegDuration = IdleDuration + 2 * Steps * StepDuration;
        private CharacterMotor motor;
        private FixedWalkDemo baseline;
        private Animator animator;
        private Vector3 start;
        private Quaternion initialRotation;
        private float elapsed;
        private int profile;

        private void Awake()
        {
            motor = GetComponent<CharacterMotor>();
            baseline = GetComponent<FixedWalkDemo>();
            animator = pose.GetComponent<Animator>();
            start = transform.position;
            initialRotation = transform.rotation;
        }

        private void Start()
        {
            if (profile == 0) Select(2);
        }

        public void Select(int number)
        {
            if (number == profile || number < 1 || number > 3) return;
            profile = number;
            motor.SetVelocity(Vector3.zero);
            transform.SetPositionAndRotation(start, initialRotation);
            elapsed = 0f;
            pose.enabled = profile != 1;
            animator.runtimeAnimatorController = profile switch
            {
                1 => original,
                2 => relaxed,
                _ => formal
            };
            animator.Rebind();
            baseline.enabled = profile == 1;
            if (baseline.enabled) baseline.Restart();
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.Alpha1)) Select(1);
            if (Input.GetKeyDown(KeyCode.Alpha2)) Select(2);
            if (Input.GetKeyDown(KeyCode.Alpha3)) Select(3);
            if (profile == 1 || Time.deltaTime <= 0f) return;

            elapsed += Time.deltaTime;
            int leg = Mathf.FloorToInt(elapsed / LegDuration);
            float t = elapsed - leg * LegDuration;
            float step = Mathf.Clamp((t - IdleDuration) / StepDuration, 0f, 2 * Steps);
            ApplyStep(leg, step);
        }

        public const float PreviewDuration = Steps * StepDuration;
        public Vector3 TurnOrigin => Body(1, 0f).position;

        public void Preview(bool turn, float fraction, bool idle)
        {
            if (idle)
            {
                ApplyStep(0, 0f);
                return;
            }
            ApplyStep(turn ? 1 : 0, Steps * (turn ? fraction : 1f + fraction));
        }

        private void ApplyStep(int leg, float step)
        {
            if (Time.deltaTime <= 0f) return;
            var body = Body(leg, step);
            motor.SetMotion((body.position - transform.position) / Time.deltaTime, body.rotation);

            float blend = Mathf.SmoothStep(0f, 1f, Mathf.Min(step, 2 * Steps - step));
            float stride = -Mathf.Sin(step * Mathf.PI);
            float arm = (profile == 2 ? 0.105f : 0.065f) * stride * blend;
            if (step < Steps) arm *= 0.35f;
            float sway = Mathf.Lerp(0.015f, -0.024f * Mathf.Cos(step * Mathf.PI), blend);
            var left = Foot(leg, step, -1);
            var right = Foot(leg, step, 1);
            pose.SetPose(left, right, blend, arm, sway);
        }

        private Pose Body(int leg, float step)
        {
            bool returning = leg % 2 == 1;
            float turn = Mathf.SmoothStep(0f, 1f, step / Steps);
            float advance = Mathf.Clamp01((step - Steps) / Steps);
            float distance = Distance * Travel(advance);
            float heading = leg == 0 ? initialRotation.eulerAngles.y + turn * 90f : (returning ? 0f : 180f) + turn * 180f;
            return new Pose(start + Vector3.forward * (returning ? Distance - distance : distance),
                Quaternion.Euler(0f, heading, 0f));
        }

        private static float Travel(float progress)
        {
            const float ramp = 0.18f;
            if (progress < ramp) return progress * progress / (2f * ramp * (1f - ramp));
            if (progress > 1f - ramp)
            {
                float remaining = 1f - progress;
                return 1f - remaining * remaining / (2f * ramp * (1f - ramp));
            }
            return (progress - 0.5f * ramp) / (1f - ramp);
        }

        private Pose Foot(int leg, float step, int side)
        {
            int index = Mathf.Min(Mathf.FloorToInt(step), 2 * Steps - 1);
            bool moving = (index % 2 == 0) == (side == 1);
            int previous = moving ? index - 1 : index;
            var from = Plant(leg, previous, side);
            if (!moving) return from;
            var to = Plant(leg, index + 1, side);
            float t = step - index;
            float fraction = Mathf.SmoothStep(0f, 1f, t);
            Vector3 position = Vector3.Lerp(from.position, to.position, fraction);
            position.y += (index < Steps ? 0.043f : 0.065f) * Mathf.Sin(t * Mathf.PI);
            var rotation = Quaternion.Slerp(from.rotation, to.rotation, fraction);
            if (index >= Steps) rotation *= Quaternion.Euler(-8f * Mathf.Sin(t * Mathf.PI), 0f, 0f);
            return new Pose(position, rotation);
        }

        private Pose Plant(int leg, int boundary, int side)
        {
            bool idle = boundary <= 0 || boundary >= 2 * Steps - 1;
            float sample = boundary <= 0 ? 0f : idle ? 2 * Steps : boundary + 0.5f;
            var body = Body(leg, sample);
            float halfWidth = idle ? (profile == 2 ? 0.095f : 0.085f) : 0.077f;
            float stagger = idle ? (profile == 2 ? 0.045f : 0.025f) : 0f;
            // Kei's ankle pivot is 9.2 cm above the floor in this scene.
            Vector3 offset = new Vector3(side * halfWidth, 0.092f, -side * stagger);
            return new Pose(body.position + body.rotation * offset,
                body.rotation * Quaternion.Euler(0f, side * 6f, 0f));
        }
    }
}
