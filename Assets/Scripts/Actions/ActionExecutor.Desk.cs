using PersonalAI.Character;
using PersonalAI.Interactions;
using UnityEngine;

namespace PersonalAI.Actions
{
    // Using a computer while Kei sits on a chair that rolls. Going there, typing, clicking and going back are separate actions. In between
    // her hands and eyes stay at it. What she types and what is on the display is decided somewhere else.
    public sealed partial class ActionExecutor
    {
        // Seconds in which her eyes have to be on the display once her hands are on the keyboard.
        private const float ScreenTime = 5f;
        // No action types more than this at once.
        private const int MostKeys = 2000;
        private DeskMotion desk;
        // The action that brought her to the computer, and that computer.
        private string useId, useName;
        private float screenWaited;
        private bool leavingDesk;
        // Since the last frame her eyes have been asked to go to the display, and she is at the desk.
        private bool screenShown;

        private bool AtDesk => actionId != null && (type == "use_computer" || type == "type" || type == "click_mouse" || type == "leave_computer");
        // The computer she uses, or null.
        public Computer Using => useId != null && desk && desk.Stage == DeskStage.Working ? Computer.Find(useName) : null;
        // Nobody uses the computer any more, but she is still on her way back.
        private bool GoingBack => desk && desk.Active && (useId == null || desk.Stage == DeskStage.Leaving || desk.Stage == DeskStage.Dropping);
        private Vector3? Display => desk ? desk.Sight : null;

        // Rolls to the computer on her chair. It succeeds once both hands are on the keyboard and her eyes are on the display.
        public ActionResult UseComputer(string id, string computerId)
        {
            var target = Computer.Find(computerId);
            string refusal = Refusal(id) ?? CannotUse(computerId, target) ?? desk.Begin(target, seat, this);
            if (refusal != null) return new ActionResult(id, "use_computer", computerId, ActionStatus.Rejected, refusal, Posture);
            var accepted = Begin(id, "use_computer", computerId);
            leavingDesk = stopped = false;
            screenWaited = 0f;
            sight = null;
            AimEyes();
            if (lookId != null) EndLook(ActionStatus.Cancelled, "Replaced");
            return accepted;
        }

        // Whether the chair gets there is asked apart from this, because it takes longer to find out.
        private string CannotUse(string computerId, Computer target)
        {
            if (!desk || !desk.Ready || !Sees) return "MotionMissing";
            if (!target) return SceneObject.Find(computerId) ? "NotAComputer" : "UnknownObject";
            if (Posture != Posture.Sitting) return "NotSitting";
            if (desk.Active) return "AlreadyUsing";
            if (holdId != null) return "HandsFull";
            return hands && !hands.Idle ? "Moving" : null;
        }

        private string CannotWork() => Using ? null : "NotUsing";

        // Hits so many keys.
        public ActionResult Type(string id, int keys)
        {
            string refusal = Refusal(id) ?? (keys < 1 || keys > MostKeys ? "BadCount" : null) ?? CannotWork();
            if (refusal == null && !desk.Type(keys)) refusal = "Moving";
            return Work(id, "type", refusal);
        }

        // Moves the mouse to somewhere else and clicks once.
        public ActionResult ClickMouse(string id)
        {
            string refusal = Refusal(id) ?? CannotWork();
            if (refusal == null && !desk.Click()) refusal = "Moving";
            return Work(id, "click_mouse", refusal);
        }

        // Takes her hands off and rolls back to where she sat down. Only from there she can get up.
        public ActionResult LeaveComputer(string id)
        {
            string refusal = Refusal(id) ?? CannotWork();
            if (refusal == null) desk.Leave();
            return Work(id, "leave_computer", refusal);
        }

        private ActionResult Work(string id, string kind, string refusal)
        {
            if (refusal != null) return new ActionResult(id, kind, useName, ActionStatus.Rejected, refusal, Posture);
            stopped = false;
            return Begin(id, kind, useName);
        }

        private void UpdateDesk()
        {
            if (AtDesk)
            {
                if (type == "use_computer" && !leavingDesk)
                {
                    if (desk.Stage != DeskStage.Coming && desk.Stage != DeskStage.Working) leavingDesk = true;
                    else if (desk.Settled && screenShown && !Watched && Sees && gaze.OnTarget)
                    {
                        useId = actionId;
                        useName = targetId;
                        End(ActionStatus.Succeeded, null);
                    }
                    else if (desk.Stage == DeskStage.Working && (screenWaited += Time.deltaTime) > ScreenTime)
                    {
                        failure = !Sees ? "MotionMissing" : Watched ? "LookingAway" : "OutOfReach";
                        leavingDesk = true;
                        desk.Leave();
                    }
                }
                else if (type == "type" || type == "click_mouse")
                {
                    if (desk.Stage != DeskStage.Working) End(ActionStatus.Failed, DeskLost);
                    else if (desk.AtRest) End(stopped ? ActionStatus.Cancelled : ActionStatus.Succeeded, null);
                }
                else if (!desk.Active)
                {
                    bool left = type == "leave_computer" && desk.Failure == null && failure == null && lost == null;
                    if (left) useId = null;
                    End(left ? ActionStatus.Succeeded : stopped ? ActionStatus.Cancelled : ActionStatus.Failed, left || stopped ? null : DeskLost);
                }
            }
            if (useId == null || actionId != null || desk.Active) return;
            // Something ended it that she was not told to do.
            var result = new ActionResult(useId, "use_computer", useName, ActionStatus.Failed, DeskLost, Posture);
            useId = null;
            Interrupt(result);
        }

        // Why she had to stop using it.
        private string DeskLost => desk.Failure ?? failure ?? lost ?? "NotSitting";

        // On the way to the desk she turns back. Typing and clicking just end, and she stays at the desk.
        private bool CancelDesk()
        {
            if (stopped || leavingDesk || type == "leave_computer") return false;
            stopped = true;
            if (type == "use_computer")
            {
                leavingDesk = true;
                desk.Leave();
            }
            else desk.Quiet();
            return true;
        }

        // This part was switched off. She goes back by herself.
        private void StopDesk()
        {
            useId = null;
            desk.Leave();
            End(ActionStatus.Cancelled, "Disabled");
        }
    }
}
