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
        // Where the caller asked to go, the place beside furniture chosen for it, and where Kei ended up.
        public readonly Vector3 RequestedTarget;
        public readonly Vector3 ResolvedTarget;
        public readonly Vector3 FinalPosition;
        // Degrees clockwise from the world's z axis. There is no requested heading when the caller left it open.
        public readonly float? RequestedHeading;
        public readonly float FinalHeading;
        public readonly MoveState State;
        public readonly float Duration;
        public readonly string Reason;

        public MoveResult(int commandId, Vector3 requested, Vector3 resolved, Vector3 final,
            float? requestedHeading, float finalHeading, MoveState state, float duration, string reason)
        {
            CommandId = commandId;
            RequestedTarget = requested;
            ResolvedTarget = resolved;
            FinalPosition = final;
            RequestedHeading = requestedHeading;
            FinalHeading = finalHeading;
            State = state;
            Duration = duration;
            Reason = reason;
        }
    }

    [DefaultExecutionOrder(-10)]
    [RequireComponent(typeof(Animator), typeof(StepTurn))]
    public sealed partial class OfficeLocomotion : MonoBehaviour
    {
        [SerializeField] private RuntimeAnimatorController controller;
        [SerializeField, Tooltip("Uses the local clips when empty.")] private WalkTurnSet clips;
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
        private Pose turnStart;
        private Vector3[] turnPath;
        private float blocked;
        // A start, stop or short walk in progress, and how much of its length is used up.
        private WalkTurnSet.Step step;
        private float travel, covered;
        // A cancelled walk that still has room takes its last steps.
        private bool halting;
        // The last clip still plays, but nothing comes after it unless she sets off or stands.
        private bool settling;
        private KeiPosture posture;
        private float pace;
        private float stopDistance;
        private Vector3 stopPoint;
        private Vector3 velocity;
        private float started;
        private float stopElapsed;
        private const float ArrivalTolerance = 0.035f;
        // Closer headings are not worth taking steps for.
        private const float HeadingTolerance = 3f;
        // In front of something she uses, the hands make up for a few degrees more.
        internal const float ApproachTolerance = 18f;
        // From here on an approach may leave the usual area.
        private const float NearRange = 1.6f;
        private const float SettleDistance = 0.12f;
        // Goals that are reached with a step or two to the side, and how far she may turn meanwhile.
        internal const float ShuffleRange = 0.7f;
        private const float ShuffleTurn = 60f;
        // How far she steps back from something she used while she turns away from it.
        private const float DepartLength = 0.32f, DepartAngle = 30f;
        private const int MaxAlignments = 3;
        private const float StopDuration = 0.30f;
        // Pace at which the walk loop plays at its own speed.
        private const float WalkSpeed = 0.93f;
        // A walk cancelled this close to its goal finishes there. It is about as far as a cancelled walk goes at most.
        private const float HaltDistance = 1.3f;
        // Kept above the shortest last steps, so rounding cannot rule them out.
        private const float HaltMargin = 0.03f;
        // Closer goals are faced on the spot, so the steps do not pass them.
        private const float PivotRoom = 0.8f;
        private const float SharpAngle = 70f, CornerAngle = 125f;
        private const float CloseDistance = 0.15f;
        private const float BlockedTolerance = 0.02f;
        // Short walks have no room to curve towards the goal.
        private const float ShortWalkAngle = 25f;
        private const float StuckTime = 3f;
        private Pose progress;
        private float progressTime;
        private bool walking;
        private bool alignOnly;
        // The walk ends close in front of something, facing it.
        private bool approach;
        // The feet may go closer to furniture than usual.
        private bool near;
        private bool stayOnSpot;
        private int alignments;
        private bool tightCorner;
        // She steps back from something she used, and walks on without coming to a stand.
        private bool departing;
        private Vector3 lastPivot;
        private bool pivoted;
        private MoveState result;
        public MoveState State { get; private set; }
        public Vector3 Position => motor.transform.position;
        public Vector3 RequestedTarget { get; private set; }
        public Vector3 ResolvedTarget { get; private set; }
        public float? RequestedHeading { get; private set; }
        public float Heading => motor.transform.eulerAngles.y;
        private float HeadingLeft => RequestedHeading.HasValue ? Mathf.DeltaAngle(Heading, RequestedHeading.Value) : 0f;
        public string Failure { get; private set; }
        public float Speed { get; private set; }
        public int CommandId { get; private set; }
        public int LastCommandId { get; private set; }
        public MoveState LastResult { get; private set; }
        public event Action<MoveResult> Completed;
        public string BlockReason { get; private set; }
        public IReadOnlyList<Vector3> Path => route.Points;
        public int NextPoint => route.Next;
        public bool Active => State == MoveState.Starting || State == MoveState.Moving ||
            State == MoveState.Turning || State == MoveState.Stopping;

        private void Awake()
        {
            motor = GetComponentInParent<CharacterMotor>();
            animator = GetComponent<Animator>();
            turn = GetComponent<StepTurn>();
            walkTurn = gameObject.AddComponent<WalkTurn>();
            if (clips) walkTurn.Use(clips);
            footwork = gameObject.AddComponent<Footwork>();
            choice = new WayChoice(new Rehearsal(LegShape.Measure(animator, motor.transform)));
            finder = new WayFinder(walkTurn, choice);
            Foresight = new Foresight(this, walkTurn, choice.Rehearsal);
            ahead = new Foresight(this, walkTurn, choice.Rehearsal);
            footwork.Passing = choice.Rehearsal.Passing;
            posture = GetComponent<KeiPosture>();
            turn.enabled = false;
            animator.runtimeAnimatorController = controller;
            if (transform != motor.transform) transform.localPosition += Vector3.up * KeiPosture.FloorDepth;
            animator.applyRootMotion = true;
            RequestedTarget = ResolvedTarget = Position;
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
            if (!(approach ? route.PlanApproach(Position, RequestedTarget, RequestedHeading.Value, near) : route.Plan(Position, RequestedTarget, near))) return false;
            var end = route.Points[route.Points.Count - 1];
            ResolvedTarget = new Vector3(end.x, Position.y, end.z);
            return true;
        }

        private void Replan()
        {
            if (!Active || State == MoveState.Stopping) return;
            upcoming = null;
            choosing = Choosing.Nothing;
            var before = ResolvedTarget;
            if (!alignOnly && !PlanRoute()) Fail("Unreachable");
            else if (Arriving && Vector3.Distance(before, ResolvedTarget) > BlockedTolerance || Arriving && plan == null && !Clear(Position, ResolvedTarget) ||
                     (step == null || plan != null) && walkTurn.enabled && !ArcClear())
                Interrupt();
        }

        private bool Arriving => step != null && step.walkOut < 0f;

        // Whether the rest of the current turn still fits the room.
        private bool ArcClear()
        {
            if (walkTurn.Complete) return true;
            if (plan != null) return plan.Clear(near, covered / travel);
            var from = Position;
            // A new goal arrived during the last steps. They finish straight ahead, not along a turn.
            if (turnPath == null) return Clear(from, from + motor.transform.forward * Mathf.Max(0f, travel - covered));
            for (int i = Mathf.CeilToInt(walkTurn.Elapsed / 0.1f); i < turnPath.Length; i++)
            {
                var next = turnStart.position + turnStart.rotation * turnPath[i];
                if (!Clear(from, next)) return false;
                from = next;
            }
            return true;
        }

        // A few centimetres to any side, in front of something Kei uses. Turning there, walking and turning back would take her
        // much longer. She first turns the way she has to face when that is far round.
        private bool Shuffle()
        {
            var way = Vector3.ProjectOnPlane(ResolvedTarget - Position, Vector3.up);
            if (!approach || walking || way.magnitude > ShuffleRange || !WalkRoute.Beside(Position, ResolvedTarget) ||
                Vector3.Angle(motor.transform.forward, way) < ShortWalkAngle && Mathf.Abs(HeadingLeft) < ApproachTolerance) return false;
            if (Mathf.Abs(HeadingLeft) > ShuffleTurn)
            {
                if (alignments++ > MaxAlignments || !BeginPivot(HeadingLeft, false, true)) turn.Begin(HeadingLeft);
            }
            else turn.Begin(HeadingLeft, way);
            State = MoveState.Turning;
            return true;
        }

        // Away from something she used. She steps back from it while she turns, because next to it there is no room for her arms
        // and for what she carries.
        private bool Depart()
        {
            if (walking || !near || WalkRoute.Contains(Position) || route.Points.Count < 2) return false;
            var way = Vector3.ProjectOnPlane(route.Points[0] - Position, Vector3.up);
            if (way.magnitude < 0.05f && route.Points.Count > 2) way = Vector3.ProjectOnPlane(route.Points[1] - Position, Vector3.up);
            way = Vector3.ClampMagnitude(way, DepartLength);
            var onward = Position + way;
            if (way.magnitude < 0.05f || !Clear(Position, onward) || !WalkRoute.Measure(onward, ResolvedTarget, out _, out var direction, true)) return false;
            float angle = Vector3.SignedAngle(motor.transform.forward, direction, Vector3.up);
            if (Mathf.Abs(angle) < DepartAngle) return false;
            turn.Begin(angle, way);
            departing = true;
            State = MoveState.Turning;
            return true;
        }

        // The last corner before something she uses is walked slowly instead of with a wide turn.
        // So is the turn to the route after first steps that did not lead there.
        private float Sharp => Sharpest(approach && near || joining);
        internal static float Sharpest(bool slowly) => slowly ? CornerAngle : SharpAngle;
        internal float TurnsPerSecond => degreesPerSecond;

        // Whether an approach is over with this many metres and degrees left.
        internal static bool IsThere(float remaining, float turn) => remaining <= ArrivalTolerance && Mathf.Abs(turn) <= ApproachTolerance;

        // Whether she may be closer to furniture than usual there, on an approach that ends with so much of a straight line.
        internal static bool Close(Pose body, bool before, Vector3 target, float straight) =>
            before && !WalkRoute.Roomy(body.position, body.rotation * Vector3.forward) || Vector3.Distance(body.position, target) < Mathf.Max(NearRange, straight + WalkRoute.Rounding);

        // Walks to a place in the mind, from where she stands now. See Foresight.
        internal IEnumerable<int> Foresee(Vector3 target, float heading) => Foresight.See(new Pose(Position, motor.transform.rotation), near, target, heading);
        internal Foresight Foresight { get; private set; }
        // The same for a walk that goes on already, while the other one may be thinking about the next.
        private Foresight ahead;
        // The corners of what she carries, seen from her body. The steps that she chooses leave room for it.
        internal List<Vector3> Load => choice.Rehearsal.Load;

        private bool Clear(Vector3 from, Vector3 to) => WalkRoute.Clear(from, to, near);
        private float Reach(Vector3 from, Vector3 direction, float distance) => WalkRoute.Reach(from, direction, distance, near);

        // Close to something Kei uses there is less room, until she is back where she usually walks.
        private void UpdateRoom()
        {
            var body = new Pose(Position, motor.transform.rotation);
            near = approach && Active ? Close(body, near, RequestedTarget, route.Straight) : near && !WalkRoute.Roomy(body.position, motor.transform.forward);
            route.Near = near;
        }

        // The way from a place to the goal, through the start of the straight line that leads to it.
        private bool Left(Vector3 from, out float length, out Vector3 direction)
        {
            var ahead = approach ? Quaternion.Euler(0f, RequestedHeading.Value, 0f) * Vector3.forward : Vector3.zero;
            if (route.Straight <= 0f || Vector3.Dot(ResolvedTarget - from, ahead) < route.Straight - 0.1f)
                return WalkRoute.Measure(from, ResolvedTarget, out length, out direction, near);
            if (!WalkRoute.Measure(from, route.Entry, out length, out direction, near)) return false;
            if (length < 0.3f) direction = ahead;
            length += route.Straight;
            return true;
        }

        // Stops the feet and the body together, then looks for another way.
        private void Interrupt()
        {
            Stop(MoveState.Starting);
        }

        // Whether a command would be taken now. An action such as sitting may hold the body.
        public bool Available => isActiveAndEnabled && !motor.Held;

        // Returns whether the command was taken. A command that was taken always ends with one result, also when
        // there is no way to the target. One that was refused gets no number and no result.
        // With a heading, Kei turns to it on the spot after reaching the target.
        public bool MoveTo(Vector3 target, float? heading = null) => Go(target, heading, false);

        // Walks close up to something Kei is going to use, and turns to it on the way.
        public bool Approach(Vector3 target, float heading) => Go(target, heading, true);

        // The same with the first steps with which she gets there in one go.
        internal bool Approach(ReachPlan plan)
        {
            if (!Approach(plan.Stand, plan.Heading)) return false;
            first = plan.Begins;
            return true;
        }

        // The last steps of an approach. What the hands do next can begin.
        public bool Settling => approach && Active && (State == MoveState.Stopping ? result == MoveState.Arrived : Arriving) &&
            Vector3.Distance(Position, ResolvedTarget) < SettleDistance && Mathf.Abs(HeadingLeft) <= ApproachTolerance;

        // Seconds until she stands there. Zero when that is not known.
        public float ArrivesIn => Settling && walkTurn.enabled ? walkTurn.EndsIn : 0f;

        private bool Go(Vector3 target, float? heading, bool close)
        {
            if (!Available) return false;
            var replaced = BeginCommand(target, heading);
            approach = close;
            UpdateRoom();
            halting = departing = false;
            alignOnly = false;
            tightCorner = false;
            pivoted = false;
            if (!PlanRoute()) Fail("Unreachable");
            // A start keeps walking and steers to the new route.
            else if (step != null && !Arriving) State = MoveState.Moving;
            // Turns and last steps finish first. The new route starts from where they end.
            else if (walkTurn.enabled)
            {
                step = null;
                State = MoveState.Turning;
            }
            else if (stopDistance > 0f)
            {
                result = MoveState.Starting;
                State = MoveState.Stopping;
            }
            else
            {
                if (turn.enabled) turn.Cancel();
                State = MoveState.Starting;
            }
            if (replaced.HasValue) Completed?.Invoke(replaced.Value);
            return true;
        }

        internal void ResetPreview(Pose start)
        {
            if (Active || !Available) return;
            motor.ApplyPose(start.position, start.rotation);
            approach = near = route.Near = false;
            RequestedTarget = ResolvedTarget = start.position;
            RequestedHeading = null;
            Failure = BlockReason = null;
            State = MoveState.Idle;
            Speed = 0f;
            velocity = Vector3.zero;
            stopDistance = 0f;
            animator.speed = 1f;
            animator.Play("Stand", 0, 0f);
            animator.Update(0f);
            if (posture) posture.WalkingBlend = 0f;
        }

        // Takes two or three steps on a small curve while turning, or stays on the spot when asked to. Refused while another command
        // runs, and when there is no room.
        public bool Turn(float degrees, bool onSpot = false)
        {
            if (Active || !Available) return false;
            degrees = Mathf.Clamp(degrees, -180f, 180f);
            var round = onSpot || !Curved ? null : Round(degrees);
            if (round == null && !onSpot && Curved) return false;
            BeginCommand(Position, Mathf.Repeat(Heading + degrees, 360f));
            approach = false;
            alignOnly = true;
            stayOnSpot = onSpot;
            if (round != null) LookRound(round);
            else BeginTurn(degrees, onSpot);
            return true;
        }

        private MoveResult? BeginCommand(Vector3 target, float? heading)
        {
            MoveResult? replaced = null;
            if (Active) replaced = Report(MoveState.Cancelled, "Replaced");
            CommandId++;
            RequestedTarget = ResolvedTarget = target;
            RequestedHeading = heading;
            alignments = 0;
            Failure = BlockReason = null;
            started = progressTime = Time.time;
            upcoming = null;
            choosing = Choosing.Nothing;
            first = null;
            LookAgain();
            joining = false;
            stands = 0;
            refused.Clear();
            return replaced;
        }

        private MoveResult Report(MoveState outcome, string reason)
        {
            LastCommandId = CommandId;
            LastResult = outcome;
            return new MoveResult(CommandId, RequestedTarget, ResolvedTarget, Position,
                RequestedHeading, Heading, outcome, Time.time - started, reason);
        }

        private void Finish(MoveState outcome)
        {
            State = outcome;
            Completed?.Invoke(Report(outcome, BlockReason ?? Failure));
        }

        public bool Cancel()
        {
            if (!Active) return false;
            if (!Halt(MoveState.Cancelled)) Stop(MoveState.Cancelled);
            return true;
        }

        // Ends the walk with its last steps, away from any goal. Without room for them the caller stops at once.
        private bool Halt(MoveState outcome)
        {
            if (!halting)
            {
                var forward = motor.transform.forward;
                if (Arriving && travel - covered < HaltDistance && (plan != null ? ArcClear() : Clear(Position, ResolvedTarget))) stopPoint = ResolvedTarget;
                else if (walking && step == null && ChooseHalt(out float length) != null) stopPoint = Position + forward * length;
                else return false;
            }
            halting = true;
            upcoming = null;
            result = outcome;
            State = MoveState.Stopping;
            return true;
        }

        // The last steps that bring the walk to a stand soonest.
        private WalkTurnSet.Step ChooseHalt(out float length)
        {
            WalkTurnSet.Step chosen = null;
            length = float.PositiveInfinity;
            if (!walkTurn.InLoop) return null;
            var forward = motor.transform.forward;
            foreach (var option in walkTurn.Steps)
            {
                if (option.walkIn < 0f || !walkTurn.Supports(option)) continue;
                float ahead = walkTurn.Distance(option);
                float wanted = ahead + option.shortest + HaltMargin;
                if (wanted >= length) continue;
                float room = Reach(Position, forward, wanted);
                if (room < ahead + option.shortest) continue;
                length = room;
                chosen = option;
            }
            return chosen;
        }

        private void Fail(string reason)
        {
            Failure = reason;
            if (BlockReason != null || !Halt(MoveState.Failed)) Stop(MoveState.Failed);
        }

        // Slows down over the same steps whether the goal was reached or the command was cancelled.
        private void Stop(MoveState outcome)
        {
            // Already slowing down. Only the outcome changes.
            if (State == MoveState.Stopping && (stopDistance > 0f || halting) || !walking && !walkTurn.enabled && stopDistance > 0f)
            {
                result = outcome;
                State = MoveState.Stopping;
                return;
            }
            if (turn.enabled) turn.Cancel();
            if (settling) animator.CrossFadeInFixedTime("Stand", StopDuration);
            settling = false;
            stopDistance = 0f;
            step = null;
            EndPlan();
            if (walking || walkTurn.enabled && !walkTurn.Complete)
            {
                walkTurn.Cancel();
                animator.CrossFadeInFixedTime("Stand", StopDuration);
                stopElapsed = 0f;
                stopPoint = ResolvedTarget;
                if (outcome != MoveState.Arrived)
                {
                    float coast = velocity.magnitude * StopDuration * 0.5f;
                    var direction = velocity.normalized;
                    stopPoint = Position + direction * Mathf.Max(0f, Reach(Position, direction, coast) - 0.01f);
                }
                stopDistance = Vector3.Distance(Position, stopPoint);
            }
            walking = false;
            upcoming = null;
            result = outcome;
            State = MoveState.Stopping;
        }

        // A turn towards a goal aims from the place where the steps end.
        private bool BeginPivot(float angle, bool toGoal, bool onSpot)
        {
            for (float room = onSpot ? 0f : 1f; room >= 0f; room--)
            {
                float degrees = angle;
                var pivot = walkTurn.Pivot(degrees, room);
                for (int i = 0; toGoal && room > 0f && pivot != null && i < 3; i++)
                {
                    var end = Position + motor.transform.rotation * pivot.path[pivot.path.Length - 1];
                    if (!Left(end, out float length, out var direction) || length < PivotRoom)
                    {
                        pivot = null;
                        break;
                    }
                    float turned = Vector3.SignedAngle(motor.transform.forward, direction, Vector3.up);
                    // Half a turn may go either way. Keep to the side it began on.
                    degrees = turned * angle < 0f && Mathf.Abs(turned) > 90f ? 180f * Mathf.Sign(angle) : turned;
                    pivot = walkTurn.Pivot(degrees, room);
                }
                if (pivot == null || !Fits(pivot, Position, out _)) continue;
                // A commanded turn may end a little away from where it began, unless it has to stay on the spot.
                if (alignOnly && !stayOnSpot) ResolvedTarget = Position + motor.transform.rotation * pivot.path[pivot.path.Length - 1];
                BeginWalkTurn(pivot, room);
                return true;
            }
            return false;
        }

        private void BeginTurn(float angle, bool onSpot = false)
        {
            bool started = BeginPivot(angle, !alignOnly, onSpot || tightCorner);
            tightCorner = false;
            if (started) return;
            // Without the local clips.
            if (alignOnly && !stayOnSpot) ResolvedTarget = Position;
            turn.Begin(angle);
            State = MoveState.Turning;
        }

        private void BeginWalkTurn(WalkTurnSet.Turn chosen, float room = -1f)
        {
            walking = false;
            upcoming = null;
            step = null;
            EndPlan();
            blocked = 0f;
            turnStart = new Pose(Position, motor.transform.rotation);
            turnPath = chosen.path;
            if (room < 0f) walkTurn.Begin(chosen);
            else walkTurn.BeginPivot(chosen, room);
            State = MoveState.Turning;
        }

        private void BeginStep(WalkTurnSet.Step chosen, float length, float rate = 1f)
        {
            EndPlan();
            walking = settling = false;
            upcoming = null;
            refused.Clear();
            step = chosen;
            turnPath = null;
            travel = Mathf.Clamp(length, chosen.shortest, chosen.longest);
            covered = 0f;
            blocked = 0f;
            walkTurn.Begin(chosen, travel, rate);
            State = MoveState.Moving;
        }

        // From Stand: one short walk when the goal is near, otherwise the first steps of a longer one.
        private WalkTurnSet.Step ChooseStart(float remaining)
        {
            WalkTurnSet.Step chosen = null, first = null;
            float best = float.PositiveInfinity, nearest = float.PositiveInfinity;
            foreach (var option in walkTurn.Steps)
            {
                if (option.walkIn >= 0f || !walkTurn.Supports(option)) continue;
                if (option.walkOut >= 0f)
                {
                    first = option;
                    continue;
                }
                nearest = Mathf.Min(nearest, option.shortest);
                float cost = Mathf.Abs(Mathf.Log(remaining / option.natural));
                if (remaining > option.longest || remaining < option.shortest && option.shortest > nearest || cost >= best) continue;
                best = cost;
                chosen = option;
            }
            return chosen ?? first;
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
                if (!Clear(end, next)) return false;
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
                // From Stand to Stand, the small turns are enough.
                if (!walking && option.walkOut < 0f && walkTurn.Pivot(option.angle, 0f) != null) continue;
                float ahead = walking ? walkTurn.Distance(option) : 0f;
                if (float.IsInfinity(ahead)) continue;
                var origin = Position + forward * ahead;
                if (ahead > 0f && !Clear(Position, origin) || !Fits(option, origin, out var end) ||
                    !Left(end, out float length, out var direction)) continue;
                float left = Vector3.Angle(Quaternion.AngleAxis(option.angle, Vector3.up) * forward, direction);
                // The walk needs a step to straighten up before it can stop.
                if (left > 50f || length < 0.4f) continue;
                float cost = ahead + (option.path.Length - 1) * 0.1f + length + left * 0.01f;
                // Prefer walking on over stopping after the turn, unless that would overshoot a near target.
                if (option.walkOut < 0f) cost += 1f;
                // Leave enough room for the last steps after it.
                else if (length < 1.3f && walkTurn.Steps.Count > 0) cost += 1.5f;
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
            CheckProgress();
            if (near || approach) UpdateRoom();
            // Stepping back runs into the first step ahead.
            if (turn.enabled && !(departing && turn.Complete)) return;
            departing = false;
            if (halting && result == MoveState.Starting && step != null && plan != null && walkTurn.Landed) GoOn();
            if (step != null && walkTurn.Complete) EndStep();
            if (State == MoveState.Turning)
            {
                // The clip fades out by itself. The feet stand already.
                if (plan != null && walkTurn.Complete) EndPlan();
                walking = walkTurn.enabled && walkTurn.Complete && walkTurn.Continues;
                if (walkTurn.enabled && !walking)
                {
                    if (plan == null || alignOnly || !walkTurn.Landed) return;
                    settling = true;
                }
                walkTurn.Cancel();
                EndPlan();
                if (alignOnly) Stop(MoveState.Arrived);
                else if (!PlanRoute())
                    Fail("Unreachable");
                else
                {
                    if (walking) pace = Mathf.Clamp(animator.speed * WalkSpeed, 0.2f, speed);
                    State = MoveState.Starting;
                }
            }
            if (State == MoveState.Stopping)
            {
                if (stopDistance <= 0f && !animator.IsInTransition(0) && animator.GetCurrentAnimatorStateInfo(0).IsName("Stand"))
                {
                    if (result == MoveState.Arrived && Vector3.Distance(Position, ResolvedTarget) > ArrivalTolerance)
                    {
                        Failure = "OutsideTolerance";
                        result = MoveState.Failed;
                    }
                    else if (result == MoveState.Arrived && Mathf.Abs(HeadingLeft) > (approach ? ApproachTolerance : HeadingTolerance))
                    {
                        if (alignments++ < MaxAlignments)
                        {
                            if (!Curved || stayOnSpot)
                            {
                                BeginTurn(HeadingLeft, true);
                                return;
                            }
                            // Two or three steps on a small curve that ends here.
                            result = MoveState.Starting;
                        }
                        else
                        {
                            Failure = "WrongHeading";
                            result = MoveState.Failed;
                        }
                    }
                    if (result != MoveState.Starting) Finish(result);
                    else if (alignOnly) TurnOn();
                    else if (PlanRoute()) State = result;
                    else Fail("Unreachable");
                }
                return;
            }
            if (State != MoveState.Starting) return;
            var direction = route.LookAhead(Position, out float remaining);
            if (remaining <= ArrivalTolerance && (!Curved || Mathf.Abs(HeadingLeft) <= (approach ? ApproachTolerance : HeadingTolerance)))
            {
                Stop(MoveState.Arrived);
                return;
            }
            if (!walking && Curved)
            {
                if (!SetOff(remaining)) Fail("NoRoom");
                return;
            }
            if (Shuffle()) return;
            if (Depart()) return;
            float angle = Vector3.SignedAngle(motor.transform.forward, direction, Vector3.up);
            var first = walking ? null : ChooseStart(remaining);
            if (!walking && (tightCorner || Mathf.Abs(angle) > (first != null && first.walkOut < 0f ? ShortWalkAngle : SharpAngle)))
            {
                var chosen = Mathf.Abs(angle) <= SharpAngle ? null : ChooseTurn();
                if (chosen == null) BeginTurn(angle);
                else
                {
                    tightCorner = false;
                    BeginWalkTurn(chosen);
                }
                return;
            }
            if (first != null)
            {
                BeginStep(first, first.walkOut < 0f ? remaining : first.natural);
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

        // Goes on with a turn that was interrupted.
        private void TurnOn()
        {
            if (stayOnSpot || !Curved)
            {
                BeginTurn(HeadingLeft, stayOnSpot);
                return;
            }
            var round = alignments++ < MaxAlignments ? Round(HeadingLeft) : null;
            if (round != null) LookRound(round);
            else Fail("NoRoom");
        }

        // From a stand on the way she sets off again as soon as both feet are down.
        private void GoOn()
        {
            halting = false;
            step = null;
            EndPlan();
            walkTurn.Cancel();
            settling = true;
            if (PlanRoute()) State = MoveState.Starting;
            else Fail("Unreachable");
        }

        private void EndStep()
        {
            bool arrived = Arriving;
            step = null;
            EndPlan();
            if (halting)
            {
                halting = false;
                Stop(result);
                return;
            }
            if (arrived)
            {
                Stop(MoveState.Arrived);
                return;
            }
            walkTurn.Cancel();
            walking = true;
            pace = speed;
            joining = astray;
            astray = false;
            if (joining && !PlanRoute()) Fail("Unreachable");
        }

        // Nothing should wait forever for a walk that no longer moves.
        private void CheckProgress()
        {
            var now = new Pose(Position, motor.transform.rotation);
            if (!Active || Vector3.Distance(now.position, progress.position) > 0.05f || Quaternion.Angle(now.rotation, progress.rotation) > 5f)
            {
                progress = now;
                progressTime = Time.time;
            }
            if (!Active || Time.time - progressTime < StuckTime) return;
            progressTime = Time.time;
            bool stopping = State == MoveState.Stopping;
            halting = false;
            Block("NoProgress");
            if (!stopping) return;
            stopDistance = 0f;
            Finish(MoveState.Failed);
        }

        private void OnAnimatorMove()
        {
            if (Time.deltaTime <= 0f) return;
            if (plan != null)
            {
                FollowPlan();
                return;
            }
            if (halting)
            {
                FollowHalt();
                return;
            }
            if (step != null)
            {
                FollowStep();
                return;
            }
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
            float brakingDistance = Mathf.Max(ArrivalTolerance, Speed * StopDuration * 0.5f);
            if (remaining <= brakingDistance && Clear(Position, ResolvedTarget))
            {
                Stop(MoveState.Arrived);
                Settle();
                return;
            }
            var actor = motor.transform;
            float angle = Vector3.SignedAngle(actor.forward, direction, Vector3.up);
            joining &= Mathf.Abs(angle) > Joined;
            if (upcoming == null && LookAhead(remaining)) direction = route.LookAhead(Position, out remaining);
            angle = Vector3.SignedAngle(actor.forward, direction, Vector3.up);
            // Close beside the goal, the last step covers the rest. Turning back would only circle it.
            if (upcoming == null && Mathf.Abs(angle) > SharpAngle && remaining < CloseDistance && Clear(Position, ResolvedTarget))
            {
                Stop(MoveState.Arrived);
                Settle();
                return;
            }
            if (upcoming != null || Mathf.Abs(angle) > Sharp)
            {
                if (upcoming == null) upcoming = ChooseTurn();
                bool clear = Clear(Position, Position + actor.forward * 0.05f);
                if (upcoming == null && (walkTurn.InLoop || walkTurn.Steps.Count == 0) || !clear)
                {
                    PauseForTurn();
                    return;
                }
                if (upcoming != null && walkTurn.Wait(upcoming) <= Time.deltaTime)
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
            else if (Ways.Last(remaining, walkTurn.InLoop ? walkTurn.Ahead : (System.Func<WalkTurnSet.Turn, float>)null, walkTurn.Within(Time.deltaTime, acceleration * Time.deltaTime / WalkSpeed), refused, out float length, out bool possible) is WalkTurnSet.Step last)
            {
                if (!Curved) BeginStep(last, length);
                if (!Curved || Arrive(last))
                {
                    if (plan != null) FollowPlan();
                    else FollowStep();
                    return;
                }
                refused.Add(last);
                // Others may still begin a little later, with the next foot, or by another way. She only stops before the goal when none will.
                LookAgain();
                if (!approach && remaining < RestDistance && Rest(remaining))
                {
                    refused.Clear();
                    FollowPlan();
                    return;
                }
            }
            // No last steps end there facing the right way. She comes to a stand before it, and goes the rest from there.
            else if (refused.Count > 0 && (hopeless || !possible && (!approach || remaining < LastChance)) && walkTurn.InLoop)
            {
                bool curved = false;
                if (Halt(MoveState.Starting) || (curved = Rest(remaining)))
                {
                    refused.Clear();
                    if (curved) FollowPlan();
                    else FollowHalt();
                    return;
                }
            }
            pace = Mathf.MoveTowards(pace, Pace(remaining, angle), acceleration * Time.deltaTime);
            animator.speed = Mathf.Clamp(pace / WalkSpeed, 0.25f, 1.2f);
            float distance = Vector3.ProjectOnPlane(animator.deltaPosition, Vector3.up).magnitude;
            if (animator.IsInTransition(0) || animator.GetCurrentAnimatorStateInfo(0).normalizedTime < 0.35f)
                distance = Mathf.Min(distance, (Speed + acceleration * Time.deltaTime) * Time.deltaTime);
            Walk(angle, distance, remaining, degreesPerSecond * Time.deltaTime);
        }

        // Slower towards the goal and where she has to turn.
        internal float Pace(float remaining, float angle) =>
            Mathf.Min(speed, Mathf.Sqrt(2f * acceleration * remaining)) * Mathf.Lerp(1f, 0.45f, Mathf.Abs(angle) / 65f);

        // Moves along the heading while turning it towards the route.
        private void Walk(float angle, float distance, float remaining, float maxDegrees)
        {
            if (distance <= 0f)
            {
                Speed = 0f;
                return;
            }
            var actor = motor.transform;
            if (!WalkRoute.Steer(new Pose(Position, actor.rotation), ResolvedTarget, angle, distance, remaining, maxDegrees, near, out var next))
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
            if (Quaternion.Angle(actor.rotation, next.rotation) > degreesPerSecond * Time.deltaTime + 0.1f)
            {
                PauseForTurn();
                return;
            }
            Advance(next.position, next.rotation);
        }

        private void Advance(Vector3 next, Quaternion rotation)
        {
            velocity = (next - Position) / Time.deltaTime;
            Speed = velocity.magnitude;
            motor.ApplyPose(next, rotation);
        }

        private void FollowStep()
        {
            var actor = motor.transform;
            float distance = Mathf.Max(0f, Vector3.Dot(animator.deltaPosition, actor.forward));
            float left = travel - covered;
            covered += distance;
            var direction = route.LookAhead(Position, out float remaining);
            float angle = Vector3.SignedAngle(actor.forward, direction, Vector3.up);
            // The feet turn with the body only while they step.
            float maxDegrees = degreesPerSecond * Time.deltaTime * Mathf.Clamp01(Speed / 0.6f);
            if (Arriving)
            {
                // The clip was fitted to the route. This absorbs what steering and blending change on the way.
                distance = left > 0.001f ? Mathf.Min(remaining, distance * Mathf.Clamp(remaining / left, 0.5f, 1.5f)) : 0f;
                if (remaining < (approach ? 0.4f : 0.3f) && Clear(Position, ResolvedTarget))
                {
                    var goal = new Vector3(ResolvedTarget.x, Position.y, ResolvedTarget.z);
                    Advance(Vector3.MoveTowards(Position, goal, distance),
                        approach ? Quaternion.RotateTowards(actor.rotation, Quaternion.Euler(0f, RequestedHeading.Value, 0f), maxDegrees) : actor.rotation);
                    return;
                }
            }
            if (Mathf.Abs(angle) > Sharp)
            {
                if (Arriving || !Clear(Position, Position + actor.forward * 0.05f))
                {
                    PauseForTurn();
                    return;
                }
                // Finish the first steps straight. The walk loop then turns.
                angle = 0f;
                remaining = float.PositiveInfinity;
            }
            Walk(angle, distance, remaining, maxDegrees);
        }

        private void FollowHalt()
        {
            bool clear = true;
            if (step == null)
            {
                var last = ChooseHalt(out float length);
                clear = last != null;
                if (clear) stopPoint = Position + motor.transform.forward * length;
                if (clear && walkTurn.Wait(last) <= Time.deltaTime)
                {
                    float left = length - walkTurn.Distance(last);
                    if (last.contacts.Length > 0)
                    {
                        BeginPlan(new WayChoice.Option { step = last, travel = left, way = StepPlan.Ahead(new Pose(Position, motor.transform.rotation), Mathf.Clamp(left, last.shortest, last.longest)) });
                        State = MoveState.Stopping;
                        FollowPlan();
                        return;
                    }
                    BeginStep(last, left);
                    State = MoveState.Stopping;
                }
            }
            float distance = Mathf.Max(0f, Vector3.Dot(animator.deltaPosition, motor.transform.forward));
            var goal = new Vector3(stopPoint.x, Position.y, stopPoint.z);
            var next = Vector3.MoveTowards(Position, goal, distance);
            if (clear && Clear(Position, next))
            {
                Advance(next, motor.transform.rotation);
                return;
            }
            // Something moved into the way.
            halting = false;
            Stop(result);
            Settle();
        }

        private void FollowClip()
        {
            // She has arrived, and the hands took over in this very frame.
            if (motor.Held) return;
            var step = Vector3.ProjectOnPlane(animator.deltaPosition, Vector3.up);
            // The arc was checked before it began. Furniture may still have moved since.
            float reach = Reach(Position, step.normalized, step.magnitude);
            blocked += step.magnitude - reach;
            if (blocked > BlockedTolerance && !walkTurn.Complete)
            {
                Interrupt();
                Settle();
                return;
            }
            step = step.normalized * reach;
            covered += reach;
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
            if (!Clear(Position, next))
            {
                stopDistance = 0f;
                Speed = 0f;
                velocity = Vector3.zero;
                // Away from the goal, any place to stop will do.
                if (result == MoveState.Arrived) Block("StopBoundary");
                return;
            }
            Advance(next, motor.transform.rotation);
            if (fraction >= 1f) stopDistance = 0f;
        }

        private void LateUpdate()
        {
            if (posture) posture.WalkingBlend = Mathf.MoveTowards(posture.WalkingBlend, walking || step != null ? 1f : 0f, Time.deltaTime / StopDuration);
            if (!walking && !walkTurn.enabled) animator.speed = Mathf.MoveTowards(animator.speed, 1f, Time.deltaTime / StopDuration);
        }

        private void OnDisable()
        {
            WalkSurface.Changed -= Replan;
            if (turn) turn.Cancel();
            if (walkTurn) walkTurn.Cancel();
            if (animator) animator.speed = 1f;
            walking = halting = false;
            step = null;
            EndPlan();
            stopDistance = 0f;
            Speed = 0f;
            if (Active) Finish(MoveState.Cancelled);
        }
    }
}
