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
        private readonly HashSet<string> known = new HashSet<string>();
        private OfficeLocomotion walker;
        private SitMotion motion;
        private Seat seat;
        private string actionId, type, targetId;
        private int command;
        private string failure;

        public event Action<ActionResult> Completed;
        public Posture Posture { get; private set; }
        public bool Busy => actionId != null;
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
            if (!Busy || motion.Stage != SitStage.Standing) return;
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
                else if (!motion.Fits(target.Height, Vector3.Distance(target.Approach, target.Place))) refusal = "UnsuitableSeat";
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
            else if (refusal == null && !motion.RoomToStand) refusal = "NoRoomToStand";
            if (refusal != null) return new ActionResult(id, "stand", null, ActionStatus.Rejected, refusal, Posture);
            var accepted = Begin(id, "stand", seat ? seat.Id : null);
            motion.StandUp();
            return accepted;
        }

        // Only a walk to the seat can be cancelled. Sitting down and getting up take a few seconds and are always finished,
        // because there is no safe pose halfway. Returns whether the action will end as cancelled.
        public bool Cancel()
        {
            return Busy && motion.Stage == SitStage.Standing && failure == null && walker.Cancel();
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
            if (seat) seat.Release(this);
            seat = null;
        }

        private void Walked(MoveResult result)
        {
            if (!Busy || motion.Stage != SitStage.Standing || result.CommandId != command) return;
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
            if (reason == null && !motion.SitDown(seat.Place, seat.Heading, seat.Height)) reason = "BodyInUse";
            if (reason == null) return;
            LeaveSeat();
            End(ActionStatus.Failed, reason);
        }

        private void Update()
        {
            if (!Busy) return;
            if (type == "sit" && motion.Stage == SitStage.Seated)
            {
                if (seat) seat.Occupy(this);
                Posture = Posture.Sitting;
                End(ActionStatus.Succeeded, null);
            }
            else if (type == "stand" && motion.Stage == SitStage.Standing)
            {
                LeaveSeat();
                Posture = Posture.Standing;
                End(ActionStatus.Succeeded, null);
            }
        }

        private static Vector3 Level(Vector3 position) => new Vector3(position.x, 0f, position.z);
    }
}
