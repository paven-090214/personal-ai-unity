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

        private bool InBook => actionId != null && (type == "read" || type == "turn_page" || type == "close_book");
        // The book that is open before her, or null.
        public Book Reading => readId != null && Holding ? Holding.GetComponent<Book>() : null;
        private Vector3? Page => hands ? hands.ReadingSight : null;

        // Opens the book in her hands at its bookmark. It succeeds once her eyes are on the page. She looks at the book from now on,
        // unless she is told to look at something else while she reads.
        public ActionResult Read(string id)
        {
            string refusal = Refusal(id), name = Holding ? Holding.Id : null;
            if (refusal == null)
            {
                if (!hands) refusal = "MotionMissing";
                else if (Posture != Posture.Sitting) refusal = "NotSitting";
                else if (!hands.Idle && !hands.Reading) refusal = "Moving";
                else refusal = hands.OpenBook();
            }
            if (refusal != null) return new ActionResult(id, "read", name, ActionStatus.Rejected, refusal, Posture);
            var accepted = Begin(id, "read", name);
            shutting = stopped = false;
            pageWaited = 0f;
            sight = null;
            if (gaze) AimEyes();
            if (lookId != null) EndLook(ActionStatus.Cancelled, "Replaced");
            return accepted;
        }

        public ActionResult TurnPage(string id)
        {
            var book = Reading;
            string refusal = Refusal(id) ?? (!book ? "NotReading" : !book.HasNext ? "LastPage" : null);
            if (refusal == null && !hands.TurnLeaf()) refusal = "Moving";
            return refusal != null ? new ActionResult(id, "turn_page", readName, ActionStatus.Rejected, refusal, Posture) : Begin(id, "turn_page", readName);
        }

        // Shuts it. She keeps it on her lap.
        public ActionResult CloseBook(string id)
        {
            string refusal = Refusal(id) ?? (!Reading ? "NotReading" : null);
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

        private void FollowBook()
        {
            if (!gaze) return;
            var page = Page;
            if (page.HasValue)
            {
                if (gaze.Target.HasValue) gaze.Follow(page.Value);
                else gaze.LookAt(page);
            }
            else if (watching) gaze.LookAt(null);
            watching = page.HasValue;
        }

        private void UpdateBook()
        {
            if (InBook)
            {
                bool open = hands.BookStage == BookStage.Open;
                if (type == "read" && !shutting)
                {
                    if (!hands.Reading) EndBook(ActionStatus.Failed, Lost);
                    else if (sitting && motion.Stage != SitStage.Seated) shutting = true;
                    else if (open && (!gaze || !gaze.Ready || gaze.OnTarget))
                    {
                        readId = actionId;
                        readName = targetId;
                        EndBook(ActionStatus.Succeeded, null);
                    }
                    else if (open && (pageWaited += Time.deltaTime) > PageTime)
                    {
                        failure = "OutOfReach";
                        shutting = true;
                        hands.ShutBook();
                    }
                }
                else if (type == "read" && !hands.Reading) EndBook(stopped ? ActionStatus.Cancelled : ActionStatus.Failed, stopped ? null : failure ?? Lost);
                else if (type == "turn_page" && open && !hands.LeafAsked) EndBook(ActionStatus.Succeeded, null);
                else if (type != "read" && !hands.Reading)
                {
                    bool done = type == "close_book" && Holding;
                    if (done) readId = null;
                    EndBook(done ? ActionStatus.Succeeded : ActionStatus.Failed, done ? null : Lost);
                }
            }
            if (InBook || readId == null || hands.Reading && motion.Stage == SitStage.Seated) return;
            // The book is not open any more although nobody asked for that.
            var over = new ActionResult(readId, "read", readName, ActionStatus.Failed, Lost, Posture);
            readId = null;
            Interrupted?.Invoke(over);
        }

        // Why she had to stop reading.
        private string Lost => !hands.isActiveAndEnabled ? "Disabled" : !Holding ? "ObjectGone" : lost ?? "NotSitting";

        private void EndBook(ActionStatus status, string reason)
        {
            shutting = stopped = false;
            End(status, reason);
        }
    }
}
