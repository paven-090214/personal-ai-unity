using System;
using System.Collections.Generic;
using PersonalAI.Character;
using PersonalAI.Interactions;
using UnityEngine;

namespace PersonalAI.Actions
{
    public enum ActionStatus { Accepted, Rejected, Succeeded, Failed, Cancelled }
    public enum Posture { Standing, Sitting }

    // The answer to a request, and later its outcome. A rejected request never starts and has no outcome.
    public readonly struct ActionResult
    {
        public readonly string ActionId;
        public readonly string Type;
        public readonly string TargetId;
        public readonly ActionStatus Status;
        public readonly string Reason;
        // Kei's posture at that moment. It lasts after the action has ended.
        public readonly Posture Posture;

        public ActionResult(string actionId, string type, string targetId, ActionStatus status, string reason, Posture posture)
        {
            ActionId = actionId;
            Type = type;
            TargetId = targetId;
            Status = status;
            Reason = reason;
            Posture = posture;
        }
    }

    // Runs one action at a time and passes the body from walking to sitting and back.
    // Sitting down and getting up are separate actions. In between, Kei stays seated and other actions can follow.
    public sealed class ActionExecutor : MonoBehaviour
    {
        // How far Kei may stand from the place in front of the seat.
        private const float PlaceTolerance = 0.035f;
        private const float HeadingTolerance = 3f;
        private const float LevelTolerance = 0.05f;
        private readonly HashSet<string> known = new HashSet<string>();
        private OfficeLocomotion walker;
        private SitMotion motion;
        private Seat seat;
        private string actionId, type, targetId;
        private int command;
        private string failure;
        // Where the seat was when Kei began to sit down.
        private Pose used;
        // The action that made Kei sit, and why she cannot stay.
        private string sitId, lost;
        // Between the first step back and the end of getting up.
        private bool sitting;

        public event Action<ActionResult> Completed;
        // Kei had to leave a seat on which an earlier action had left her. Carries that action's ID and the reason.
        public event Action<ActionResult> Interrupted;
        public Posture Posture { get; private set; }
        public bool Busy => actionId != null || lost != null;
        public string CurrentAction => actionId;
        // The seat Kei is on or on her way to.
        public Seat Seat => seat;

        private void Awake()
        {
            walker = GetComponentInChildren<OfficeLocomotion>();
            motion = GetComponentInChildren<SitMotion>();
        }

        private void OnEnable() => walker.Completed += Walked;

        private void OnDisable()
        {
            walker.Completed -= Walked;
            // On the way to a seat. Once Kei is sitting down she finishes, and the outcome follows when this is enabled again.
            if (!Busy || sitting) return;
            walker.Cancel();
            LeaveSeat();
            End(ActionStatus.Cancelled, "Disabled");
        }

        public ActionResult Sit(string id, string seatId)
        {
            var target = Seat.Find(seatId);
            string refusal = Refusal(id);
            if (refusal == null)
            {
                if (Posture != Posture.Standing) refusal = "NotStanding";
                else if (walker.Active || !walker.Available) refusal = "Moving";
                else if (!target) refusal = "UnknownSeat";
                else if (target.State != SeatState.Available) refusal = "SeatTaken";
                else if (!motion || !motion.Ready) refusal = "MotionMissing";
                else if (!Suits(target)) refusal = "UnsuitableSeat";
                else if (!target.Clear(transform)) refusal = "SeatBlocked";
            }
            if (refusal != null) return new ActionResult(id, "sit", seatId, ActionStatus.Rejected, refusal, Posture);
            var accepted = Begin(id, "sit", seatId);
            seat = target;
            seat.Reserve(this);
            walker.MoveTo(seat.Approach, seat.Heading);
            command = walker.CommandId;
            // The walk would end beside the place, too far away to sit down.
            if (walker.State != MoveState.Stopping && Vector3.Distance(Level(walker.ResolvedTarget), Level(seat.Approach)) > PlaceTolerance)
            {
                failure = "NoRoomAtSeat";
                walker.Cancel();
            }
            return accepted;
        }

        public ActionResult Stand(string id)
        {
            string refusal = Refusal(id);
            if (refusal == null && Posture != Posture.Sitting) refusal = "NotSitting";
            else if (refusal == null && !(motion.RoomToStand && seat && seat.Clear(transform))) refusal = "NoRoomToStand";
            if (refusal != null) return new ActionResult(id, "stand", null, ActionStatus.Rejected, refusal, Posture);
            var accepted = Begin(id, "stand", seat ? seat.Id : null);
            motion.StandUp();
            return accepted;
        }

        private bool Suits(Seat target)
        {
            return target.Misplaced == null && Mathf.Abs(target.Place.y - transform.position.y) <= LevelTolerance &&
                motion.Fits(target.Height, Vector3.Distance(target.Approach, target.Place));
        }

        // Furniture in use has to stay where it is. What happened when it did not.
        private string Disturbed()
        {
            if (!(seat && seat.isActiveAndEnabled)) return "SeatGone";
            return Vector3.Distance(seat.Place, used.position) > PlaceTolerance ||
                Quaternion.Angle(seat.transform.rotation, used.rotation) > HeadingTolerance ? "SeatMoved" : null;
        }

        // Only a walk to the seat can be cancelled. Sitting down and getting up take a few seconds and are always finished,
        // because there is no safe pose halfway. Returns whether the action will end as cancelled.
        public bool Cancel()
        {
            return Busy && !sitting && failure == null && walker.Cancel();
        }

        private string Refusal(string id)
        {
            if (!isActiveAndEnabled) return "Disabled";
            if (string.IsNullOrEmpty(id)) return "NoActionId";
            // The same request may arrive twice.
            if (known.Contains(id)) return "RepeatedAction";
            return Busy ? "Busy" : null;
        }

        private ActionResult Begin(string id, string kind, string target)
        {
            known.Add(id);
            actionId = id;
            type = kind;
            targetId = target;
            failure = null;
            return new ActionResult(id, kind, target, ActionStatus.Accepted, null, Posture);
        }

        private void End(ActionStatus status, string reason)
        {
            var result = new ActionResult(actionId, type, targetId, status, reason, Posture);
            actionId = null;
            Completed?.Invoke(result);
        }

        private void LeaveSeat()
        {
            sitId = null;
            if (seat) seat.Release(this);
            seat = null;
        }

        private void Walked(MoveResult result)
        {
            if (!Busy || sitting || result.CommandId != command) return;
            string reason = failure;
            // The seat may have moved or gone since the walk began. Compare with where it is now, not with the walk's own goal.
            if (reason == null && !(seat && seat.isActiveAndEnabled)) reason = "SeatGone";
            if (reason == null && result.State == MoveState.Cancelled)
            {
                LeaveSeat();
                End(ActionStatus.Cancelled, result.Reason);
                return;
            }
            if (reason == null && result.State != MoveState.Arrived) reason = result.Reason;
            if (reason == null && (Vector3.Distance(Level(result.FinalPosition), Level(seat.Approach)) > PlaceTolerance ||
                Mathf.Abs(Mathf.DeltaAngle(result.FinalHeading, seat.Heading)) > HeadingTolerance)) reason = "NotAtSeat";
            if (reason == null && !Suits(seat)) reason = "UnsuitableSeat";
            if (reason == null && !seat.Clear(transform)) reason = "SeatBlocked";
            if (reason == null && !motion.SitDown(seat.Place, seat.Heading, seat.Height, seat.Space)) reason = motion.Ready ? "BodyInUse" : "MotionMissing";
            if (reason == null)
            {
                used = new Pose(seat.Place, seat.transform.rotation);
                sitting = true;
                return;
            }
            LeaveSeat();
            End(ActionStatus.Failed, reason);
        }

        private void Update()
        {
            if (!sitting) return;
            if (motion.Stage == SitStage.Standing) Stood();
            else if (motion.Stage == SitStage.Seated) Seated();
            else if (failure != null || lost != null) return;
            else if (motion.Stage == SitStage.SittingDown)
            {
                failure = Disturbed();
                if (failure == null) return;
                if (motion.RoomToStand) motion.TurnBack();
                else motion.Recover(failure);
            }
            // Something was put where Kei is about to stand. Without a seat to go back to she gets up all the same.
            else if (motion.Stage == SitStage.StandingUp && Disturbed() == null && !(motion.RoomToStand && seat.Clear(transform)))
            {
                failure = "NoRoomToStand";
                motion.TurnBack();
            }
        }

        private void Seated()
        {
            string problem = Disturbed();
            if (type == "sit" && actionId != null && problem == null)
            {
                seat.Occupy(this);
                Posture = Posture.Sitting;
                sitId = actionId;
                End(ActionStatus.Succeeded, null);
            }
            // Getting up was not possible, so Kei is back on the seat.
            else if (type == "stand" && actionId != null && failure != null && problem == null) End(ActionStatus.Failed, failure);
            else if (problem != null)
            {
                if (actionId != null) failure = problem;
                else lost = problem;
                if (motion.RoomToStand) motion.StandUp();
                else motion.Recover(problem);
            }
        }

        // Every way of sitting and getting up ends here, also when the motion was given up.
        private void Stood()
        {
            string reason = failure ?? motion.Failure;
            string from = sitId;
            sitting = false;
            LeaveSeat();
            Posture = Posture.Standing;
            if (actionId != null)
            {
                End(type == "stand" && reason == null ? ActionStatus.Succeeded : ActionStatus.Failed, reason);
                return;
            }
            var result = new ActionResult(from, "sit", targetId, ActionStatus.Failed, lost ?? reason, Posture);
            lost = null;
            Interrupted?.Invoke(result);
        }

        private static Vector3 Level(Vector3 position) => new Vector3(position.x, 0f, position.z);
    }
}
