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
        private float stopDistance;
        private float stopElapsed;
        private float stopSpeed;
        private const float StopDuration = 0.30f;
        private bool walking;
        private bool alignOnly;
        private bool tightCorner;
        private Vector3 lastPivot;
        private bool pivoted;
        private MoveState result;
        public MoveState State { get; private set; }
        public Vector3 Position => motor.transform.position;
        public Vector3 Target { get; private set; }
        public string Failure { get; private set; }
        public float Speed { get; private set; }
        public int CommandId { get; private set; }
        public int LastCommandId { get; private set; }
        public MoveState LastResult { get; private set; }
        public bool Legacy { get; set; }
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
            BeginCommand();
            Target = target;
            Failure = null;
            alignOnly = false;
            tightCorner = false;
            pivoted = false;
            if (!route.Plan(Position, target))
            {
                Fail("Unreachable");
                return false;
            }
            if (turn.enabled) turn.Cancel();
            State = MoveState.Starting;
            return true;
        }

        public bool TurnInPlace(float degrees)
        {
            if (Active) return false;
            BeginCommand();
            Target = Position;
            Failure = null;
            alignOnly = true;
            BeginTurn(Mathf.Clamp(degrees, -180f, 180f));
            return true;
        }

        private void BeginCommand()
        {
            if (Active) Report(MoveState.Cancelled);
            CommandId++;
            stopDistance = 0f;
        }

        private void Report(MoveState outcome)
        {
            LastCommandId = CommandId;
            LastResult = outcome;
        }

        public bool Cancel()
        {
            if (!Active) return false;
            Stop(MoveState.Cancelled);
            return true;
        }

        private void Fail(string reason)
        {
            Failure = reason;
            Stop(MoveState.Failed);
        }

        private void Stop(MoveState outcome, float remaining = 0f)
        {
            if (turn.enabled) turn.Cancel();
            if (walking)
            {
                animator.CrossFadeInFixedTime("Stand", StopDuration);
                stopElapsed = 0f;
                stopSpeed = Speed;
                stopDistance = Legacy ? 0f : remaining;
            }
            else stopDistance = 0f;
            walking = false;
            result = outcome;
            State = MoveState.Stopping;
        }

        private void BeginTurn(float angle)
        {
            contact.enabled = false;
            turn.Legacy = Legacy;
            turn.Begin(angle);
            State = MoveState.Turning;
        }

        private void PauseForTurn()
        {
            if (pivoted && Vector3.Distance(lastPivot, Position) < 0.05f)
            {
                Fail("Blocked");
                return;
            }
            lastPivot = Position;
            pivoted = true;
            tightCorner = true;
            Stop(MoveState.Starting);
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
                if (stopDistance <= 0f && !animator.IsInTransition(0) && animator.GetCurrentAnimatorStateInfo(0).IsName("Stand"))
                {
                    State = result;
                    if (!Active) Report(result);
                }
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
            if (Time.deltaTime <= 0f) return;
            if (!walking)
            {
                Settle();
                return;
            }
            var direction = route.LookAhead(Position, out float remaining);
            float brakingDistance = Legacy ? 0.035f : Mathf.Max(0.035f, Speed * StopDuration * 0.5f);
            if (remaining <= brakingDistance && Vector3.Distance(Position, Target) <= brakingDistance)
            {
                Stop(MoveState.Arrived, remaining);
                Settle();
                return;
            }
            var actor = motor.transform;
            float angle = Vector3.SignedAngle(actor.forward, direction, Vector3.up);
            if (!Legacy && Mathf.Abs(angle) > 70f)
            {
                PauseForTurn();
                return;
            }
            float desired = Mathf.Min(speed, Mathf.Sqrt(2f * acceleration * remaining));
            desired *= Mathf.Lerp(1f, 0.45f, Mathf.Abs(angle) / 65f);
            pace = Mathf.MoveTowards(pace, desired, acceleration * Time.deltaTime);
            animator.speed = Mathf.Clamp(pace / 0.93f, 0.25f, 1.2f);
            float distance = Vector3.ProjectOnPlane(animator.deltaPosition, Vector3.up).magnitude;
            if (!Legacy && (animator.IsInTransition(0) || animator.GetCurrentAnimatorStateInfo(0).normalizedTime < 0.35f))
                distance = Mathf.Min(distance, (Speed + acceleration * Time.deltaTime) * Time.deltaTime);
            float yaw = Mathf.Clamp(angle, -degreesPerSecond * Time.deltaTime, degreesPerSecond * Time.deltaTime);
            var rotation = Quaternion.AngleAxis(yaw, Vector3.up) * actor.rotation;
            var heading = rotation * Vector3.forward;
            if (!Legacy) heading = WalkRoute.SteerFromEdge(Position, heading, actor.forward, degreesPerSecond * Time.deltaTime);
            if (!WalkRoute.TryAdvance(Position, heading, Mathf.Min(distance, remaining), out var next))
            {
                if (Mathf.Abs(angle) < 10f)
                {
                    Fail("Blocked");
                    return;
                }
                // A tight corner leaves no room for an arc. Settle before taking a step turn.
                PauseForTurn();
                return;
            }
            Speed = Vector3.Distance(Position, next) / Time.deltaTime;
            if (!Legacy && Speed > 0f)
            {
                rotation = Quaternion.LookRotation(next - Position);
                if (Quaternion.Angle(actor.rotation, rotation) > degreesPerSecond * Time.deltaTime + 0.1f)
                {
                    PauseForTurn();
                    return;
                }
            }
            motor.ApplyPose(next, rotation);
        }

        private void Settle()
        {
            Speed = 0f;
            if (stopDistance <= 0f) return;
            stopElapsed = Mathf.Min(StopDuration, stopElapsed + Time.deltaTime);
            float fraction = stopElapsed / StopDuration;
            float distance = Mathf.Min(stopDistance, stopSpeed * (1f - fraction) * Time.deltaTime);
            var next = Vector3.MoveTowards(Position, new Vector3(Target.x, Position.y, Target.z), distance);
            if (!WalkRoute.Clear(Position, next))
            {
                stopDistance = 0f;
                Fail("Blocked");
                return;
            }
            Speed = Vector3.Distance(Position, next) / Time.deltaTime;
            motor.ApplyPose(next, motor.transform.rotation);
            stopDistance -= distance;
            if (fraction >= 1f || stopDistance < 0.001f) stopDistance = 0f;
        }

        private void LateUpdate()
        {
            if (posture) posture.WalkingBlend = Mathf.MoveTowards(posture.WalkingBlend, walking ? 1f : 0f, Time.deltaTime / StopDuration);
            if (!walking) animator.speed = Mathf.MoveTowards(animator.speed, 1f, Time.deltaTime / StopDuration);
        }

        private void OnDisable()
        {
            if (turn) turn.Cancel();
            if (animator) animator.speed = 1f;
            if (Active) Report(State = MoveState.Cancelled);
            walking = false;
            Speed = 0f;
        }
    }
}
