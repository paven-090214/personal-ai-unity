using System.Collections.Generic;
using PersonalAI.Interactions;

namespace PersonalAI.Actions
{
    // What became of an action. While it still runs its result is Accepted. Over: what it had achieved has ended since then without
    // anybody asking for that, for example when a seat was taken away. The action itself did succeed.
    public readonly struct ActionRecord
    {
        public readonly ActionResult Result;
        public readonly ActionResult? Over;
        public bool Running => Result.Status == ActionStatus.Accepted;

        public ActionRecord(ActionResult result, ActionResult? over = null)
        {
            Result = result;
            Over = over;
        }
    }

    // What can be asked about actions without starting one: what became of an earlier one, and whether another would be accepted now.
    public sealed partial class ActionExecutor
    {
        // How many of the last ones that ended are kept in order.
        private const int Remembered = 8;
        // By ID. A request that was rejected is not among them, so its ID can be used again.
        private readonly Dictionary<string, ActionRecord> records = new Dictionary<string, ActionRecord>();
        private readonly List<string> ended = new List<string>();

        // The last actions that ended or were over, the latest at the end.
        public IReadOnlyList<string> Ended => ended;

        // False when no such action was ever accepted.
        public bool Find(string id, out ActionRecord record)
        {
            record = default;
            return !string.IsNullOrEmpty(id) && records.TryGetValue(id, out record);
        }

        // Why a request like this would be rejected now, or null. It asks the same as the request itself. Being accepted does not mean
        // that it succeeds: whether there is a way or a free spot is only found out by doing it.
        public string Check(string kind, string target = null)
        {
            if (!isActiveAndEnabled) return "Disabled";
            // The eyes do not wait for the body.
            if (kind == "look_at") return CannotLook(SceneObject.Find(target));
            if (kind == "look_ahead") return CannotLookAhead();
            if (Busy) return "Busy";
            switch (kind)
            {
                case "sit": return CannotSit(Seat.Find(target));
                case "stand": return CannotStand();
                case "pick_up": return CannotPickUp(target, Grabbable.Find(target));
                case "place": return CannotPlace(RestPlace.Find(target));
                case "read": return CannotRead();
                case "turn_page": return CannotTurnPage();
                case "close_book": return CannotCloseBook();
                case "use_computer":
                    var computer = Computer.Find(target);
                    return CannotUse(target, computer) ?? desk.Cannot(computer, seat);
                case "type":
                case "click_mouse":
                case "leave_computer": return CannotWork();
                default: return "UnknownAction";
            }
        }

        private ActionResult Accept(string id, string kind, string target)
        {
            var accepted = new ActionResult(id, kind, target, ActionStatus.Accepted, null, Posture);
            records[id] = new ActionRecord(accepted);
            return accepted;
        }

        // Written down first, so that whoever hears of it finds it.
        private void Finish(ActionResult result)
        {
            records[result.ActionId] = new ActionRecord(result);
            Remember(result.ActionId);
            Completed?.Invoke(result);
        }

        private void Interrupt(ActionResult result)
        {
            if (Find(result.ActionId, out var record))
            {
                records[result.ActionId] = new ActionRecord(record.Result, result);
                Remember(result.ActionId);
            }
            Interrupted?.Invoke(result);
        }

        private void Remember(string id)
        {
            ended.Remove(id);
            ended.Add(id);
            if (ended.Count > Remembered) ended.RemoveAt(0);
        }
    }
}
