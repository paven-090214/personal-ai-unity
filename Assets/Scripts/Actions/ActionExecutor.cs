using System;
using System.Collections.Generic;
using PersonalAI.Character;
using PersonalAI.Interactions;
using UnityEngine;

namespace PersonalAI.Actions
{
    public enum ActionStatus { Accepted, Rejected, Succeeded, Failed, Cancelled }
    public enum Posture { Standing, Sitting }
    // What the eyes do about the thing Kei was told to look at. Hidden is for something behind furniture and is not found out yet.
    public enum LookState { Ahead, Moving, OnTarget, OutOfReach, Hidden }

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

    // Runs one action at a time and passes the body from walking to sitting and back. Picking things up is in its other file.
    // Sitting down and getting up are separate actions. In between, Kei stays seated and other actions can follow.
    // Reading and using a computer have files of their own too.
    // Looking at something does not need the body, so it runs beside all of these and lasts until Kei is told otherwise.
    public sealed partial class ActionExecutor : MonoBehaviour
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
        private string sitId, sitName, lost;
        // Between the first step back and the end of getting up.
        private bool sitting;

        // Seconds in which the eyes should be on their target, once nothing keeps Kei from facing it.
        private const float LookTime = 5f;
        // Seconds for all of it, with the waiting for other actions. Enough to cross the room and sit down.
        private const float LookLimit = 30f;
        // Something too high or too low does not come into reach by turning.
        private const float LeastTurn = 30f;
        private GazeMotion gaze;
        private SceneObject sight;
        // The request to look or to look ahead again that has no outcome yet, and the one that chose what Kei looks at.
        private string lookId, lookType, sightId, sightName;
        private float lookElapsed, lookWaited;
        // The turn on the spot towards something behind Kei.
        private int lookCommand;
        private bool turning, turned;

        public event Action<ActionResult> Completed;
        // What an earlier action had achieved is over: Kei had to leave her seat, or what she looked at is gone.
        // Carries that action's ID and the reason.
        public event Action<ActionResult> Interrupted;
        public Posture Posture { get; private set; }
        public bool Busy => actionId != null || lost != null || PuttingAway || GoingBack;
        public string CurrentAction => actionId;
        public string CurrentLook => lookId;
        // What Kei was told to look at. She keeps to it while it is out of reach. Null when she looks ahead.
        public SceneObject LookTarget => sight;
        // The part that turns her eyes is there and works. It may be taken away at any time.
        private bool Sees => gaze && gaze.Ready;
        // What her eyes really are on now, or null.
        public SceneObject LookingAt => Watched && gaze && gaze.OnTarget ? Watched : null;
        public LookState LookState => !sight ? LookState.Ahead : LookingAt == sight ? LookState.OnTarget :
            Watched != sight || gaze && gaze.InReach || turning ? LookState.Moving : LookState.OutOfReach;
        // Her hands need her eyes for a moment. After that she looks where she was told to again.
        private SceneObject glance;
        private SceneObject Watched => glance ? glance : sight;
        // The seat Kei is on or on her way to.
        public Seat Seat => seat;

        private void Awake()
        {
            walker = GetComponentInChildren<OfficeLocomotion>();
            motion = GetComponentInChildren<SitMotion>();
            gaze = GetComponentInChildren<GazeMotion>();
            hands = GetComponentInChildren<HandMotion>();
            desk = GetComponentInChildren<DeskMotion>();
        }

        private void OnEnable() => walker.Completed += Walked;

        private void OnDisable()
        {
            walker.Completed -= Walked;
            StopLooking(ActionStatus.Cancelled, "Disabled");
            glance = null;
            if (Handling)
            {
                StopHands();
                return;
            }
            if (InBook)
            {
                StopBook();
                return;
            }
            if (AtDesk)
            {
                StopDesk();
                return;
            }
            // On the way to a seat. Once Kei is sitting down she finishes, and the outcome follows when this is enabled again.
            if (actionId == null || sitting) return;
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
                // A turn just to look at something gives way.
                else if (walker.Active && !turning || !walker.Available) refusal = "Moving";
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
            // Both hands are on the open book.
            else if (refusal == null && hands && hands.Reading) refusal = "Reading";
            else if (refusal == null && desk && desk.Active) refusal = "UsingComputer";
            else if (refusal == null && !(motion.RoomToStand && seat && seat.Clear(transform))) refusal = "NoRoomToStand";
            if (refusal != null) return new ActionResult(id, "stand", null, ActionStatus.Rejected, refusal, Posture);
            var accepted = Begin(id, "stand", seat ? seat.Id : null);
            motion.StandUp();
            return accepted;
        }

        // Looks at a registered object. It succeeds once the eyes are on it, and Kei keeps looking while she walks or sits.
        // When it falls behind her she looks ahead, and looks again once it is back in reach. A new request replaces this one.
        public ActionResult LookAt(string id, string objectId)
        {
            var target = SceneObject.Find(objectId);
            string refusal = Unfit(id);
            if (refusal == null)
            {
                if (!Sees) refusal = "MotionMissing";
                else if (!target) refusal = "UnknownObject";
                else if (motion && motion.Stage == SitStage.Seated && !gaze.CanReach(target.SightPoint)) refusal = "OutOfReach";
            }
            if (refusal != null) return new ActionResult(id, "look_at", objectId, ActionStatus.Rejected, refusal, Posture);
            sight = target;
            return BeginLook(id, "look_at", objectId);
        }

        public ActionResult LookAhead(string id)
        {
            string refusal = Unfit(id) ?? (sight ? null : "NotLooking");
            if (refusal != null) return new ActionResult(id, "look_ahead", null, ActionStatus.Rejected, refusal, Posture);
            sight = null;
            return BeginLook(id, "look_ahead", null);
        }

        // Gives up a look that has not reached its target yet.
        public bool CancelLook()
        {
            if (lookId == null || lookType != "look_at") return false;
            StopLooking(ActionStatus.Cancelled, null);
            return true;
        }

        private ActionResult BeginLook(string id, string kind, string target)
        {
            var replaced = lookId == null ? (ActionResult?)null :
                new ActionResult(lookId, lookType, sightName, ActionStatus.Cancelled, "Replaced", Posture);
            known.Add(id);
            lookId = sightId = id;
            lookType = kind;
            sightName = target;
            lookElapsed = lookWaited = 0f;
            StopTurning();
            turned = false;
            if (!glance) AimEyes();
            var accepted = new ActionResult(id, kind, target, ActionStatus.Accepted, null, Posture);
            if (replaced.HasValue) Completed?.Invoke(replaced.Value);
            return accepted;
        }

        private void EndLook(ActionStatus status, string reason)
        {
            var result = new ActionResult(lookId, lookType, sightName, status, reason, Posture);
            lookId = null;
            StopTurning();
            Completed?.Invoke(result);
        }

        // Looks ahead again and reports why, also when the look had already succeeded.
        private void StopLooking(ActionStatus status, string reason)
        {
            bool held = !ReferenceEquals(sight, null);
            sight = null;
            if (!glance) AimEyes();
            if (lookId != null) EndLook(status, reason);
            else if (held) Interrupted?.Invoke(new ActionResult(sightId, "look_at", sightName, ActionStatus.Failed, reason, Posture));
        }

        private void AimEyes()
        {
            if (gaze) gaze.LookAt(Watched ? Seen(Watched) : WorkSight);
        }

        private void StopTurning()
        {
            bool stop = turning && walker.Active && walker.CommandId == lookCommand;
            turning = false;
            if (gaze) gaze.Leading = false;
            if (stop) walker.Cancel();
        }

        private void UpdateLook()
        {
            if (!ReferenceEquals(sight, null) && !(sight && sight.isActiveAndEnabled)) StopLooking(ActionStatus.Failed, "ObjectGone");
            // Kei looks at a thing before she takes it.
            var focus = hands ? hands.Focus ?? Ahead : null;
            if (gaze && !ReferenceEquals(focus, glance))
            {
                bool same = Watched == (focus ? focus : sight);
                glance = focus;
                if (!same) AimEyes();
            }
            pageShown = screenShown = false;
            if (!gaze)
            {
                if (lookId != null || !ReferenceEquals(sight, null)) StopLooking(ActionStatus.Failed, "MotionMissing");
                return;
            }
            if (Watched) gaze.Follow(Seen(Watched));
            else FollowWork();
            if (lookId == null) return;
            if (!gaze.Ready) StopLooking(ActionStatus.Failed, "MotionMissing");
            else if (lookType == "look_ahead" ? gaze.AtRest || WorkSight.HasValue && gaze.OnTarget : LookingAt == sight && !turning) EndLook(ActionStatus.Succeeded, null);
            // One action after the other could keep Kei from it for ever.
            else if ((lookWaited += Time.deltaTime) > LookLimit) StopLooking(ActionStatus.Failed, gaze.InReach ? "LookTimeout" : "WaitTimeout");
            // Walking, sitting down and getting up change what is in reach.
            else if (walker.Active || Busy || motion && motion.Stage != SitStage.Standing && motion.Stage != SitStage.Seated) lookElapsed = 0f;
            else if ((lookElapsed += Time.deltaTime) > LookTime) StopLooking(ActionStatus.Failed, gaze.InReach ? "LookTimeout" : "OutOfReach");
            else if (sight && !turned && Posture == Posture.Standing && !gaze.CanReach(sight.SightPoint) && Mathf.Abs(gaze.Yaw) > LeastTurn && walker.Turn(gaze.Yaw))
            {
                turning = turned = true;
                lookCommand = walker.CommandId;
                gaze.Leading = true;
            }
        }

        private void TurnEnded(MoveResult result)
        {
            StopTurning();
            // Kei was sent somewhere else. She may still have to turn when she is there.
            if (result.Reason == "Replaced") turned = false;
            else if (result.State == MoveState.Cancelled && lookId != null) StopLooking(ActionStatus.Cancelled, null);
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
            // It rolls with her to the desk and back.
            var there = desk && desk.Active && desk.Stage != DeskStage.Dropping ? desk.SeatPose : used;
            return Vector3.Distance(seat.Place, there.position) > PlaceTolerance ||
                Quaternion.Angle(seat.transform.rotation, there.rotation) > HeadingTolerance ? "SeatMoved" : null;
        }

        // On the way everything can be cancelled, and picking up or putting down also until the fingers close or open.
        // Sitting down and getting up take a few seconds and are always finished, because there is no safe pose halfway.
        // Returns whether the action will end as cancelled.
        public bool Cancel()
        {
            if (Handling) return CancelHands();
            if (InBook) return CancelBook();
            if (AtDesk) return CancelDesk();
            return actionId != null && !sitting && failure == null && walker.Cancel();
        }

        private string Refusal(string id) => Unfit(id) ?? (Busy ? "Busy" : null);

        private string Unfit(string id)
        {
            if (!isActiveAndEnabled) return "Disabled";
            if (string.IsNullOrEmpty(id)) return "NoActionId";
            // The same request may arrive twice.
            return known.Contains(id) ? "RepeatedAction" : null;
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
            actionId = failure = null;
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
            if (turning && result.CommandId == lookCommand) TurnEnded(result);
            if (actionId == null || sitting || result.CommandId != command) return;
            if (Handling)
            {
                ArrivedAtThing(result);
                return;
            }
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
            UpdateHands();
            UpdateBook();
            UpdateDesk();
            UpdateLook();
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
                sitName = targetId;
                End(ActionStatus.Succeeded, null);
            }
            // Getting up was not possible, so Kei is back on the seat.
            else if (type == "stand" && actionId != null && failure != null && problem == null) End(ActionStatus.Failed, failure);
            else if (problem != null)
            {
                // What she does with the book or at the desk comes to its own end. That she sat is over in any case.
                bool own = InBook || AtDesk;
                if (actionId == null || own) lost = problem;
                if (own) failure ??= problem;
                else if (actionId != null) failure = problem;
                // Away from where she sat down there is no way to get up as usual.
                if (desk && desk.Active)
                {
                    desk.Drop(problem, false);
                    motion.Recover(problem);
                }
                else if (motion.RoomToStand) motion.StandUp();
                else motion.Recover(problem);
            }
        }

        // Every way of sitting and getting up ends here, also when the motion was given up.
        private void Stood()
        {
            string reason = lost ?? failure ?? motion.Failure;
            string from = sitId;
            sitting = false;
            LeaveSeat();
            Posture = Posture.Standing;
            lost = null;
            if (InBook || AtDesk) failure ??= reason;
            else if (actionId != null)
            {
                End(type == "stand" && reason == null ? ActionStatus.Succeeded : ActionStatus.Failed, reason);
                return;
            }
            Interrupted?.Invoke(new ActionResult(from, "sit", sitName, ActionStatus.Failed, reason, Posture));
        }

        private static Vector3 Level(Vector3 position) => new Vector3(position.x, 0f, position.z);
    }
}
