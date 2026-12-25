using UnityEngine;

namespace PersonalAI.Character
{
    public enum MoveState { Idle, Starting, Moving, Turning, Stopping, Arrived, Failed, Cancelled }

    [DefaultExecutionOrder(-10)]
    [RequireComponent(typeof(Animator), typeof(StrideContact), typeof(StepTurn))]
    public sealed class OfficeLocomotion : MonoBehaviour
    {
        [SerializeField] private RuntimeAnimatorController controller;
        [SerializeField, Min(0.1f)] private float speed = 0.93f;
        [SerializeField, Min(0.1f)] private float acceleration = 2.8f;
        [SerializeField, Min(1f)] private float degreesPerSecond = 105f;
        private readonly WalkRoute route = new WalkRoute();
        private Animator animator;
        private CharacterMotor motor;
        private StepTurn turn;
        private StrideContact contact;
        private KeiPosture posture;
        private float pace;
        private bool walking;
        private bool alignOnly;
        private bool tightCorner;
        private MoveState result;
        public MoveState State { get; private set; }
        public Vector3 Position => motor.transform.position;
        public Vector3 Target { get; private set; }
        public string Failure { get; private set; }
        public float Speed { get; private set; }
        public bool Active => State == MoveState.Starting || State == MoveState.Moving ||
            State == MoveState.Turning || State == MoveState.Stopping;

        private void Awake()
        {
            motor = GetComponentInParent<CharacterMotor>();
            motor.Bind(this);
            animator = GetComponent<Animator>();
            turn = GetComponent<StepTurn>();
            contact = GetComponent<StrideContact>();
            posture = GetComponent<KeiPosture>();
            turn.enabled = false;
            contact.CorrectSoles = true;
            contact.StraightWalk = true;
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = true;
            Target = Position;
        }

        private void Start()
        {
            animator.Play("Stand");
        }

        public bool MoveTo(Vector3 target)
        {
            Target = target;
            Failure = null;
            alignOnly = false;
            tightCorner = false;
            if (!route.Plan(Position, target))
            {
                Fail("Unreachable");
                return false;
            }
            if (turn.enabled) turn.Cancel();
            State = MoveState.Starting;
            return true;
        }

        public void TurnInPlace(float degrees)
        {
            if (Active) return;
            Target = Position;
            Failure = null;
            alignOnly = true;
            BeginTurn(Mathf.Clamp(degrees, -180f, 180f));
        }

        public void Cancel()
        {
            if (Active) Stop(MoveState.Cancelled);
        }

        private void Fail(string reason)
        {
            Failure = reason;
            Stop(MoveState.Failed);
        }

        private void Stop(MoveState outcome)
        {
            if (turn.enabled) turn.Cancel();
            if (walking) animator.CrossFadeInFixedTime("Stand", 0.3f);
            walking = false;
            result = outcome;
            State = MoveState.Stopping;
        }

        private void BeginTurn(float angle)
        {
            contact.enabled = false;
            turn.Begin(angle);
            State = MoveState.Turning;
        }

        private void Update()
        {
            if (turn.enabled) return;
            contact.enabled = true;
            if (State == MoveState.Turning)
            {
                if (alignOnly) Stop(MoveState.Arrived);
                else State = MoveState.Starting;
            }
            if (State == MoveState.Stopping)
            {
                if (!animator.IsInTransition(0) && animator.GetCurrentAnimatorStateInfo(0).IsName("Stand"))
                    State = result;
                return;
            }
            if (State != MoveState.Starting) return;
            var direction = route.LookAhead(Position, out float remaining);
            if (remaining <= 0.035f)
            {
                Stop(MoveState.Arrived);
                return;
            }
            float angle = Vector3.SignedAngle(motor.transform.forward, direction, Vector3.up);
            if (!walking && (tightCorner || Mathf.Abs(angle) > 70f))
            {
                tightCorner = false;
                BeginTurn(angle);
                return;
            }
            if (!walking)
            {
                animator.CrossFadeInFixedTime("Casual", 0.24f, 0, 0f);
                pace = 0.2f;
                walking = true;
            }
            State = MoveState.Moving;
        }

        private void OnAnimatorMove()
        {
            Speed = 0f;
            if (!walking || Time.deltaTime <= 0f) return;
            var direction = route.LookAhead(Position, out float remaining);
            if (remaining <= 0.035f)
            {
                Stop(MoveState.Arrived);
                return;
            }
            var actor = motor.transform;
            float angle = Vector3.SignedAngle(actor.forward, direction, Vector3.up);
            float desired = Mathf.Min(speed, Mathf.Sqrt(2f * acceleration * remaining));
            desired *= Mathf.Lerp(1f, 0.45f, Mathf.Abs(angle) / 65f);
            pace = Mathf.MoveTowards(pace, desired, acceleration * Time.deltaTime);
            animator.speed = Mathf.Clamp(pace / 0.93f, 0.25f, 1.2f);
            float distance = Vector3.ProjectOnPlane(animator.deltaPosition, Vector3.up).magnitude;
            float yaw = Mathf.Clamp(angle, -degreesPerSecond * Time.deltaTime, degreesPerSecond * Time.deltaTime);
            var rotation = Quaternion.AngleAxis(yaw, Vector3.up) * actor.rotation;
            if (!WalkRoute.TryAdvance(Position, rotation * Vector3.forward, Mathf.Min(distance, remaining), out var next))
            {
                if (Mathf.Abs(angle) < 10f)
                {
                    Fail("Blocked");
                    return;
                }
                // A tight corner leaves no room for an arc. Settle before taking a step turn.
                tightCorner = true;
                Stop(MoveState.Starting);
                return;
            }
            Speed = Vector3.Distance(Position, next) / Time.deltaTime;
            motor.ApplyPose(next, rotation);
        }

        private void LateUpdate()
        {
            if (posture) posture.WalkingBlend = walking ? 1f : 0f;
            if (!walking) animator.speed = 1f;
        }

        private void OnDisable()
        {
            if (turn) turn.Cancel();
            if (animator) animator.speed = 1f;
            if (Active) State = MoveState.Cancelled;
            walking = false;
            Speed = 0f;
        }
    }
}
