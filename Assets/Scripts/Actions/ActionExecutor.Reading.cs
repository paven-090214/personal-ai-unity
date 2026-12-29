using PersonalAI.Character;
using PersonalAI.Interactions;
using UnityEngine;

namespace PersonalAI.Actions
{
    // Reading the book Kei holds while she sits. Like sitting itself, it lasts after the action has ended: she opens the book and
    // keeps it open until she is told to shut it. Whether something was read is not known here. That is the affair of whoever reads
    // the document behind the book.
    public sealed partial class ActionExecutor
    {
        // Seconds in which the eyes should be on the page once the book is open.
        private const float PageTime = 5f;
        // The action that opened the book, and what it was called.
        private string readId, readName;
        private float pageWaited;
        private bool shutting, watching;
        // Since the last frame her eyes have been asked to go to the page of the open book, not to where that is going to be.
        private bool pageShown;

        private bool InBook => actionId != null && (type == "read" || type == "turn_page" || type == "close_book");
        // The book that is open before her, or null.
        public Book Reading => readId != null && Holding && hands.Reading ? Holding.GetComponent<Book>() : null;
        // Nobody reads any more, but the book is still being shut. Her hands are not free before that.
        private bool PuttingAway => readId == null && hands && hands.Reading;
        private Vector3? Page => hands ? hands.ReadingSight : null;

        // Opens the book in her hands at its bookmark. It succeeds once her eyes are on the page. She looks at the book from now on,
        // unless she is told to look at something else. Before her eyes have been on the page that keeps the action from succeeding.
        public ActionResult Read(string id)
        {
            string refusal = Refusal(id) ?? CannotRead() ?? hands.OpenBook(), name = Holding ? Holding.Id : null;
            if (refusal != null) return new ActionResult(id, "read", name, ActionStatus.Rejected, refusal, Posture);
            var accepted = Begin(id, "read", name);
            shutting = stopped = false;
            pageWaited = 0f;
            sight = null;
            AimEyes();
            if (lookId != null) EndLook(ActionStatus.Cancelled, "Replaced");
            return accepted;
        }

        private string CannotRead()
        {
            if (!hands || !Sees) return "MotionMissing";
            if (Posture != Posture.Sitting) return "NotSitting";
            return !hands.Idle && !hands.Reading ? "Moving" : hands.CannotOpenBook();
        }

        public ActionResult TurnPage(string id)
        {
            string refusal = Refusal(id) ?? CannotTurnPage();
            if (refusal == null && !hands.TurnLeaf()) refusal = "Moving";
            return refusal != null ? new ActionResult(id, "turn_page", readName, ActionStatus.Rejected, refusal, Posture) : Begin(id, "turn_page", readName);
        }

        private string CannotTurnPage()
        {
            var book = Reading;
            return !book ? "NotReading" : !book.HasNext ? "LastPage" : null;
        }

        private string CannotCloseBook() => Reading ? null : "NotReading";

        // Shuts it. She keeps it on her lap.
        public ActionResult CloseBook(string id)
        {
            string refusal = Refusal(id) ?? CannotCloseBook();
            if (refusal != null) return new ActionResult(id, "close_book", readName, ActionStatus.Rejected, refusal, Posture);
            var accepted = Begin(id, "close_book", readName);
            hands.ShutBook();
            return accepted;
        }

        // Opening can be given up. A leaf that is on its way and a book that is being shut are finished.
        private bool CancelBook()
        {
            if (type != "read" || shutting) return false;
            stopped = shutting = true;
            hands.ShutBook();
            return true;
        }

        private void StopBook()
        {
            if (type == "read") CancelBook();
        }

        // Where her eyes are while she reads or uses the computer, when she was not told to look at something else.
        private Vector3? WorkSight => Page ?? Display;

        private void FollowWork()
        {
            var work = WorkSight;
            if (work.HasValue)
            {
                if (gaze.Target.HasValue) gaze.Follow(work.Value);
                else gaze.LookAt(work);
            }
            else if (watching) gaze.LookAt(null);
            watching = work.HasValue;
            pageShown = hands && hands.BookStage == BookStage.Open;
            screenShown = !Page.HasValue && desk && desk.Stage == DeskStage.Working;
        }

        // Whether her eyes are on the page now, and not on something else she was told to look at.
        private bool OnPage => Sees && !Watched && pageShown && gaze.OnTarget;

        private void UpdateBook()
        {
            if (InBook)
            {
                bool open = hands.BookStage == BookStage.Open;
                if (type == "read" && !shutting)
                {
                    if (!hands.Reading) EndBook(ActionStatus.Failed, Lost);
                    else if (motion.Stage != SitStage.Seated) shutting = true;
                    else if (open && OnPage)
                    {
                        readId = actionId;
                        readName = targetId;
                        EndBook(ActionStatus.Succeeded, null);
                    }
                    else if (open && (pageWaited += Time.deltaTime) > PageTime)
                    {
                        failure = !Sees ? "MotionMissing" : Watched ? "LookingAway" : "OutOfReach";
                        shutting = true;
                        hands.ShutBook();
                    }
                }
                else if (type == "read" && !hands.Reading) EndBook(stopped ? ActionStatus.Cancelled : ActionStatus.Failed, stopped ? null : failure ?? Lost);
                else if (type == "turn_page" && open && !hands.LeafAsked) EndBook(ActionStatus.Succeeded, null);
                else if (type != "read" && !hands.Reading)
                {
                    bool done = type == "close_book" && Holding && Lost != "NotReadable";
                    if (done) readId = null;
                    EndBook(done ? ActionStatus.Succeeded : ActionStatus.Failed, done ? null : Lost);
                }
            }
            if (InBook || readId == null || hands.Reading && motion.Stage == SitStage.Seated) return;
            // The book is not open any more although nobody asked for that.
            var over = new ActionResult(readId, "read", readName, ActionStatus.Failed, Lost, Posture);
            readId = null;
            Interrupt(over);
        }

        // Why she had to stop reading.
        private string Lost => !hands.isActiveAndEnabled ? "Disabled" : !Holding ? "ObjectGone" :
            !Holding.TryGetComponent<Book>(out var book) || !book.Ready ? "NotReadable" : lost ?? failure ?? motion.Failure ?? "NotSitting";

        private void EndBook(ActionStatus status, string reason)
        {
            shutting = stopped = false;
            End(status, reason);
        }
    }
}
