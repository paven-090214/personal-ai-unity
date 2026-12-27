using System;
using System.Collections.Generic;
using UnityEngine;

namespace PersonalAI.Character
{
    public enum MoveState { Idle, Starting, Moving, Turning, Stopping, Arrived, Failed, Cancelled }

    // One outcome per command. Listeners receive every result, including replaced commands.
    public readonly struct MoveResult
    {
        public readonly int CommandId;
        public readonly Vector3 Target;
        public readonly MoveState State;
        public readonly float Duration;
        public readonly string Reason;

        public MoveResult(int commandId, Vector3 target, MoveState state, float duration, string reason)
        {
            CommandId = commandId;
            Target = target;
            State = state;
            Duration = duration;
            Reason = reason;
        }
    }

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
        private WalkTurn walkTurn;
        // A turn that starts when the walk reaches its matching step.
        private WalkTurnSet.Turn upcoming;
        private StrideContact contact;
        private KeiPosture posture;
        private AnimatorOverrideController calibrated;
        private Vector3 modelOrigin;
        private float pace;
        private float stopDistance;
        private Vector3 stopPoint;
        private Vector3 velocity;
        private float started;
        private float stopElapsed;
        private const float ArrivalTolerance = 0.035f;
        private const float StopDuration = 0.30f;
        private const float SharpAngle = 70f;
        private const float CloseDistance = 0.15f;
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
        public event Action<MoveResult> Completed;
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
            walkTurn = gameObject.AddComponent<WalkTurn>();
            contact = GetComponent<StrideContact>();
            posture = GetComponent<KeiPosture>();
            turn.enabled = false;
            calibrated = StrideContact.CalibratedWalk(controller);
            animator.runtimeAnimatorController = calibrated ? calibrated : controller;
            contact.enabled = false;
            modelOrigin = transform.localPosition;
            if (calibrated && transform != motor.transform) transform.localPosition = modelOrigin + Vector3.up * KeiPosture.FloorDepth;
            animator.applyRootMotion = true;
            Target = Position;
        }

        private void Start()
        {
            animator.Play("Stand");
        }

        private void OnEnable()
        {
            WalkSurface.Changed += Replan;
        }

        // A goal up to 10 cm inside the clearance around furniture moves to the nearest place Kei can stand.
        private bool PlanRoute()
        {
            if (!route.Plan(Position, Target)) return false;
            var end = route.Points[route.Points.Count - 1];
            Target = new Vector3(end.x, Target.y, end.z);
            return true;
        }

        private void Replan()
        {
            if (!Active || alignOnly || State == MoveState.Stopping) return;
            upcoming = null;
            if (!PlanRoute()) Fail("Unreachable");
        }

        public bool MoveTo(Vector3 target)
        {
            var replaced = BeginCommand(target);
            alignOnly = false;
            tightCorner = false;
            pivoted = false;
            bool planned = PlanRoute();
            if (!planned) Fail("Unreachable");
            // A walking turn finishes its steps. The new route starts from where it ends.
            else if (walkTurn.enabled) State = MoveState.Turning;
            else
            {
                if (turn.enabled) turn.Cancel();
                State = MoveState.Starting;
            }
            if (replaced.HasValue) Completed?.Invoke(replaced.Value);
            return planned;
        }

        internal void ResetPreview(Pose start)
        {
            if (Active) return;
            motor.ApplyPose(start.position, start.rotation);
            Target = start.position;
            Failure = BlockReason = null;
            State = MoveState.Idle;
            Speed = 0f;
            velocity = Vector3.zero;
            stopDistance = 0f;
            animator.speed = 1f;
            contact.enabled = false;
            animator.Play("Stand", 0, 0f);
            animator.Update(0f);
            if (posture) posture.WalkingBlend = 0f;
        }

        // Takes a few steps while turning, or turns on the spot when there is no room.
        public bool Turn(float degrees)
        {
            if (Active) return false;
            BeginCommand(Position);
            alignOnly = true;
            degrees = Mathf.Clamp(degrees, -180f, 180f);
            WalkTurnSet.Turn chosen = null;
            if (!Legacy)
                foreach (var option in walkTurn.Turns)
                    if (option.walkIn < 0f && option.walkOut < 0f && Mathf.Abs(Mathf.DeltaAngle(option.angle, degrees)) < 1f &&
                        (chosen == null || option.path.Length < chosen.path.Length) && Fits(option, Position, out _))
                        chosen = option;
            if (chosen != null) BeginWalkTurn(chosen);
            else BeginTurn(degrees);
            return true;
        }

        private MoveResult? BeginCommand(Vector3 target)
        {
            MoveResult? replaced = null;
            if (Active) replaced = Report(MoveState.Cancelled, "Replaced");
            CommandId++;
            Target = target;
            Failure = BlockReason = null;
            started = Time.time;
            stopDistance = 0f;
            upcoming = null;
            return replaced;
        }

        private MoveResult Report(MoveState outcome, string reason)
        {
            LastCommandId = CommandId;
            LastResult = outcome;
            return new MoveResult(CommandId, Target, outcome, Time.time - started, reason);
        }

        private void Finish(MoveState outcome)
        {
            State = outcome;
            Completed?.Invoke(Report(outcome, BlockReason ?? Failure));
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

        // Slows down over the same steps whether the goal was reached or the command was cancelled.
        private void Stop(MoveState outcome)
        {
            if (turn.enabled) turn.Cancel();
            stopDistance = 0f;
            if (walking || walkTurn.enabled && !walkTurn.Complete)
            {
                walkTurn.Cancel();
                animator.CrossFadeInFixedTime("Stand", StopDuration);
                stopElapsed = 0f;
                stopPoint = Target;
                if (outcome != MoveState.Arrived)
                {
                    float coast = velocity.magnitude * StopDuration * 0.5f;
                    var direction = velocity.normalized;
                    stopPoint = Position + direction * Mathf.Max(0f, WalkRoute.Reach(Position, direction, coast) - 0.01f);
                }
                if (!Legacy) stopDistance = Vector3.Distance(Position, stopPoint);
            }
            walking = false;
            upcoming = null;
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

        private void BeginWalkTurn(WalkTurnSet.Turn chosen)
        {
            contact.enabled = false;
            walking = false;
            upcoming = null;
            walkTurn.Begin(chosen);
            State = MoveState.Turning;
        }

        // The whole arc has to stay inside the walkable area.
        private bool Fits(WalkTurnSet.Turn option, Vector3 origin, out Vector3 end)
        {
            var rotation = motor.transform.rotation;
            end = origin;
            if (!walkTurn.Supports(option)) return false;
            foreach (var point in option.path)
            {
                var next = origin + rotation * point;
                if (!WalkRoute.Clear(end, next)) return false;
                end = next;
            }
            return true;
        }

        // Picks the turn that leaves the shortest way to the target, without having to turn sharply again.
        private WalkTurnSet.Turn ChooseTurn()
        {
            WalkTurnSet.Turn chosen = null;
            float best = float.PositiveInfinity;
            var forward = motor.transform.forward;
            foreach (var option in walkTurn.Turns)
            {
                if (walking != option.walkIn >= 0f) continue;
                float ahead = walking ? walkTurn.Wait(option) * pace : 0f;
                if (float.IsInfinity(ahead)) continue;
                var origin = Position + forward * ahead;
                if (ahead > 0f && !WalkRoute.Clear(Position, origin) || !Fits(option, origin, out var end) ||
                    !WalkRoute.Measure(end, Target, out float length, out var direction)) continue;
                float left = Vector3.Angle(Quaternion.AngleAxis(option.angle, Vector3.up) * forward, direction);
                // The walk needs a step to straighten up before it can stop.
                if (left > 50f || length < 0.4f) continue;
                float cost = ahead + (option.path.Length - 1) * 0.1f + length + left * 0.01f;
                // Prefer walking on over stopping after the turn, unless that would overshoot a near target.
                if (option.walkOut < 0f) cost += 1f;
                if (cost >= best) continue;
                best = cost;
                chosen = option;
            }
            return chosen;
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
            Settle();
        }

        private void Update()
        {
            if (turn.enabled) return;
            if (State == MoveState.Turning)
            {
                walking = walkTurn.enabled && walkTurn.Complete && walkTurn.Continues;
                if (walkTurn.enabled && !walking) return;
                walkTurn.Cancel();
                if (alignOnly)
                {
                    Target = Position;
                    Stop(MoveState.Arrived);
                }
                else if (!PlanRoute())
                    Fail("Unreachable");
                else
                {
                    if (walking) pace = Mathf.Clamp(Speed, 0.2f, speed);
                    State = MoveState.Starting;
                }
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
                    if (result != MoveState.Starting) Finish(result);
                    else if (PlanRoute()) State = result;
                    else Fail("Unreachable");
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
            if (!walking && (tightCorner || Mathf.Abs(angle) > SharpAngle))
            {
                tightCorner = false;
                var chosen = Legacy || Mathf.Abs(angle) <= SharpAngle ? null : ChooseTurn();
                if (chosen != null) BeginWalkTurn(chosen);
                else BeginTurn(angle);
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
            if (walkTurn.enabled)
            {
                FollowClip();
                return;
            }
            if (!walking)
            {
                Settle();
                return;
            }
            var direction = route.LookAhead(Position, out float remaining);
            float brakingDistance = Legacy ? ArrivalTolerance : Mathf.Max(ArrivalTolerance, Speed * StopDuration * 0.5f);
            if (remaining <= brakingDistance && WalkRoute.Clear(Position, Target))
            {
                Stop(MoveState.Arrived);
                Settle();
                return;
            }
            var actor = motor.transform;
            float angle = Vector3.SignedAngle(actor.forward, direction, Vector3.up);
            // Close beside the goal, the last step covers the rest. Turning back would only circle it.
            if (!Legacy && upcoming == null && Mathf.Abs(angle) > SharpAngle && remaining < CloseDistance && WalkRoute.Clear(Position, Target))
            {
                Stop(MoveState.Arrived);
                Settle();
                return;
            }
            if (!Legacy && (upcoming != null || Mathf.Abs(angle) > SharpAngle))
            {
                if (upcoming == null) upcoming = ChooseTurn();
                if (upcoming == null || !WalkRoute.Clear(Position, Position + actor.forward * 0.05f))
                {
                    PauseForTurn();
                    return;
                }
                if (walkTurn.Wait(upcoming) <= Time.deltaTime)
                {
                    if (Fits(upcoming, Position, out _))
                    {
                        BeginWalkTurn(upcoming);
                        FollowClip();
                    }
                    else PauseForTurn();
                    return;
                }
                // Keep walking straight until the feet reach the step where the turn begins.
                direction = actor.forward;
                angle = 0f;
                remaining = float.PositiveInfinity;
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
            // A goal beside furniture is approached directly.
            if (!Legacy && !(remaining < 0.8f && WalkRoute.Clear(Position, Target)))
                heading = WalkRoute.SteerFromEdge(Position, heading, actor.forward, degreesPerSecond * Time.deltaTime);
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
            Advance(next, rotation);
        }

        private void Advance(Vector3 next, Quaternion rotation)
        {
            velocity = (next - Position) / Time.deltaTime;
            Speed = velocity.magnitude;
            motor.ApplyPose(next, rotation);
        }

        private void FollowClip()
        {
            var step = Vector3.ProjectOnPlane(animator.deltaPosition, Vector3.up);
            // The arc was checked before it began. Furniture may still have moved since.
            step = step.normalized * WalkRoute.Reach(Position, step.normalized, step.magnitude);
            Advance(Position + step, motor.transform.rotation * animator.deltaRotation);
        }

        private void Settle()
        {
            Speed = 0f;
            if (stopDistance <= 0f)
            {
                velocity = Vector3.zero;
                return;
            }
            stopElapsed = Mathf.Min(StopDuration, stopElapsed + Time.deltaTime);
            float fraction = stopElapsed / StopDuration;
            // Integrate the remaining area of a linear deceleration, including the last partial frame.
            float remaining = stopDistance * (1f - fraction) * (1f - fraction);
            var destination = new Vector3(stopPoint.x, Position.y, stopPoint.z);
            var next = Vector3.MoveTowards(destination, Position, remaining);
            if (!WalkRoute.Clear(Position, next))
            {
                stopDistance = 0f;
                Block("StopBoundary");
                return;
            }
            Advance(next, motor.transform.rotation);
            if (fraction >= 1f) stopDistance = 0f;
        }

        private void LateUpdate()
        {
            if (posture) posture.WalkingBlend = Mathf.MoveTowards(posture.WalkingBlend, walking ? 1f : 0f, Time.deltaTime / StopDuration);
            if (!walking && !walkTurn.enabled) animator.speed = Mathf.MoveTowards(animator.speed, 1f, Time.deltaTime / StopDuration);
        }

        private void OnDisable()
        {
            WalkSurface.Changed -= Replan;
            if (turn) turn.Cancel();
            if (walkTurn) walkTurn.Cancel();
            if (animator) animator.speed = 1f;
            walking = false;
            Speed = 0f;
            if (Active) Finish(MoveState.Cancelled);
        }

        private void OnDestroy()
        {
            if (calibrated) Destroy(calibrated);
        }
    }
}
