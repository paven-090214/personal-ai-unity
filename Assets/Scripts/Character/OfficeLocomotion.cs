using System.Collections.Generic;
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
        private AnimatorOverrideController calibrated;
        private Vector3 modelOrigin;
        // The walk was calibrated on the grid with the model 10 mm above the office floor.
        private const float WalkModelOffset = 0.01f;
        private float pace;
        private float stopDistance;
        private float stopElapsed;
        private const float ArrivalTolerance = 0.035f;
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
        public string BlockReason { get; private set; }
        public IReadOnlyList<Vector3> Path => route.Points;
        public int NextPoint => route.Next;
        public bool Legacy { get; set; }
        public bool Calibrated => calibrated != null;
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
            calibrated = StrideContact.CalibratedWalk(controller);
            animator.runtimeAnimatorController = calibrated ? calibrated : controller;
            contact.enabled = false;
            modelOrigin = transform.localPosition;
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

        internal void ResetPreview(Pose start)
        {
            if (Active) return;
            motor.ApplyPose(start.position, start.rotation);
            Target = start.position;
            Failure = BlockReason = null;
            State = MoveState.Idle;
            Speed = 0f;
            animator.speed = 1f;
            contact.enabled = false;
            animator.Play("Stand", 0, 0f);
            animator.Update(0f);
            if (posture) posture.WalkingBlend = 0f;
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
            BlockReason = null;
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

        private void Block(string reason)
        {
            BlockReason = reason;
            Fail("Blocked");
        }

        private void PauseForTurn()
        {
            if (pivoted && Vector3.Distance(lastPivot, Position) < 0.05f)
            {
                Block("RepeatedTurn");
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
            if (State == MoveState.Turning)
            {
                if (alignOnly) Stop(MoveState.Arrived);
                else State = MoveState.Starting;
            }
            if (State == MoveState.Stopping)
            {
                if (stopDistance <= 0f && !animator.IsInTransition(0) && animator.GetCurrentAnimatorStateInfo(0).IsName("Stand"))
                {
                    if (result == MoveState.Arrived && Vector3.Distance(Position, Target) > ArrivalTolerance)
                    {
                        Failure = "OutsideTolerance";
                        result = MoveState.Failed;
                    }
                    State = result;
                    if (!Active) Report(result);
                }
                return;
            }
            if (State != MoveState.Starting) return;
            var direction = route.LookAhead(Position, out float remaining);
            if (remaining <= ArrivalTolerance)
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
            float brakingDistance = Legacy ? ArrivalTolerance : Mathf.Max(ArrivalTolerance, Speed * StopDuration * 0.5f);
            if (remaining <= brakingDistance && WalkRoute.Clear(Position, Target))
            {
                Stop(MoveState.Arrived, Vector3.Distance(Position, Target));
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
            if (distance <= 0f)
            {
                Speed = 0f;
                return;
            }
            if (!WalkRoute.TryAdvance(Position, ref heading, Mathf.Min(distance, remaining), out var next))
            {
                if (Mathf.Abs(angle) < 10f)
                {
                    Block("Boundary");
                    return;
                }
                // A tight corner leaves no room for an arc. Settle before taking a step turn.
                PauseForTurn();
                return;
            }
            if (!Legacy)
            {
                // Subtracting rounded world positions loses the direction of tiny first steps.
                rotation = Quaternion.LookRotation(heading);
                if (Quaternion.Angle(actor.rotation, rotation) > degreesPerSecond * Time.deltaTime + 0.1f)
                {
                    PauseForTurn();
                    return;
                }
            }
            Speed = Vector3.Distance(Position, next) / Time.deltaTime;
            motor.ApplyPose(next, rotation);
        }

        private void Settle()
        {
            Speed = 0f;
            if (stopDistance <= 0f) return;
            stopElapsed = Mathf.Min(StopDuration, stopElapsed + Time.deltaTime);
            float fraction = stopElapsed / StopDuration;
            // Integrate the remaining area of a linear deceleration, including the last partial frame.
            float remaining = stopDistance * (1f - fraction) * (1f - fraction);
            var destination = new Vector3(Target.x, Position.y, Target.z);
            var next = Vector3.MoveTowards(destination, Position, remaining);
            if (!WalkRoute.Clear(Position, next))
            {
                stopDistance = 0f;
                Block("StopBoundary");
                return;
            }
            Speed = Vector3.Distance(Position, next) / Time.deltaTime;
            motor.ApplyPose(next, motor.transform.rotation);
            if (fraction >= 1f) stopDistance = 0f;
        }

        private void LateUpdate()
        {
            if (posture) posture.WalkingBlend = Mathf.MoveTowards(posture.WalkingBlend, walking ? 1f : 0f, Time.deltaTime / StopDuration);
            if (calibrated && posture && transform != motor.transform)
                transform.localPosition = modelOrigin + Vector3.up * (posture.WalkingBlend * WalkModelOffset);
            if (!walking) animator.speed = Mathf.MoveTowards(animator.speed, 1f, Time.deltaTime / StopDuration);
        }

        private void OnDisable()
        {
            if (turn) turn.Cancel();
            if (calibrated && transform != motor.transform) transform.localPosition = modelOrigin;
            if (animator) animator.speed = 1f;
            if (Active) Report(State = MoveState.Cancelled);
            walking = false;
            Speed = 0f;
        }

        private void OnDestroy()
        {
            if (calibrated) Destroy(calibrated);
        }
    }
}
