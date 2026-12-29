using PersonalAI.Character;
using PersonalAI.Interactions;
using UnityEngine;

namespace PersonalAI.Actions
{
    // Picking something up and putting it down. Both walk to a place from which the hands reach it. Kei can carry the thing
    // through other actions in between.
    public sealed partial class ActionExecutor
    {
        // How far a thing may be from where it was when Kei set off.
        private const float ThingTolerance = 0.03f, ThingTurn = 5f;
        private HandMotion hands;
        private Grabbable thing;
        private RestPlace place;
        // Where the thing or the place was when Kei set off.
        private Pose noted;
        // Kei has stopped walking, her hands are at work, and they have the body for themselves.
        private bool arrived, handling, settled;
        // She gave up because she was told to, not because something went wrong.
        private bool stopped;
        // From where she came to stand it does not work. The hand goes back and she looks for another place, once.
        private bool again, retried;
        private ReachPlan reach;
        // She thinks about where to stand and how to reach it. This much of a frame is used for that, in seconds.
        private bool thinking;
        private ReachSearch search;
        private const float ThinkShare = 0.3f, LeastThinking = 0.002f, MostThinking = 0.008f;
        // From here on Kei looks at what she is going to use, in metres.
        private const float NoticeDistance = 2.2f;
        // The action that brought the thing into her hands.
        private string holdId, holdName;

        // What Kei carries, or null.
        public Grabbable Holding => hands ? hands.Held : null;
        private bool Handling => actionId != null && (type == "pick_up" || type == "place");

        public ActionResult PickUp(string id, string objectId)
        {
            var target = Grabbable.Find(objectId);
            string refusal = Refusal(id) ?? CannotPickUp(objectId, target);
            if (refusal != null) return new ActionResult(id, "pick_up", objectId, ActionStatus.Rejected, refusal, Posture);
            var accepted = Begin(id, "pick_up", objectId);
            thing = target;
            thing.Reserve(hands);
            Consider();
            return accepted;
        }

        private string CannotPickUp(string objectId, Grabbable target)
        {
            string unready = Unready();
            if (unready != null) return unready;
            if (holdId != null) return "HandsFull";
            if (!target) return SceneObject.Find(objectId) ? "NotGrabbable" : "UnknownObject";
            return target.State == GrabState.Available ? null : "ObjectTaken";
        }

        public ActionResult Place(string id, string placeId)
        {
            var target = RestPlace.Find(placeId);
            string refusal = Refusal(id) ?? CannotPlace(target);
            if (refusal != null) return new ActionResult(id, "place", placeId, ActionStatus.Rejected, refusal, Posture);
            var accepted = Begin(id, "place", placeId);
            thing = Holding;
            place = target;
            Consider();
            return accepted;
        }

        private string CannotPlace(RestPlace target) => Unready() ?? (!Holding ? "NotHolding" : !target ? "UnknownPlace" : null);

        private string Unready()
        {
            if (Posture != Posture.Standing) return "NotStanding";
            // A turn just to look at something gives way.
            if (walker.Active && !turning || !walker.Available) return "Moving";
            return hands && hands.Ready ? null : "MotionMissing";
        }

        // Where to stand and how to reach it takes a few frames to find out. Whether there is such a way comes with the outcome.
        private void Consider()
        {
            if (turning) turned = false;
            StopTurning();
            retried = arrived = handling = settled = stopped = again = false;
            command = 0;
            noted = Now;
            thinking = true;
        }

        private ReachSearch Look(From from) => type == "place" ? hands.FindPlace(place, from) : hands.FindPick(thing, from);

        // Returns whether she is still at it. Then nothing else happens.
        private bool Think()
        {
            if (!thinking || GivenUp) return false;
            string problem = hands.Ready ? Changed() : "MotionMissing";
            if (problem == null)
            {
                // On the way to another spot she walks on meanwhile. A turn has to come to its end first.
                if (search == null && command == 0 && walker.Active) return true;
                search ??= Look(command == 0 ? From.Anywhere : From.Elsewhere);
                if (!search.Step(Mathf.Clamp(Time.deltaTime * ThinkShare, LeastThinking, MostThinking))) return true;
                problem = search.Problem;
            }
            var found = search;
            search = null;
            thinking = false;
            if (problem == null)
            {
                Approach(found.Plan);
                return false;
            }
            failure = problem;
            if (command == 0) arrived = true;
            else if (!arrived) walker.Cancel();
            return false;
        }

        private void Approach(ReachPlan plan)
        {
            noted = Now;
            reach = plan;
            arrived = handling = settled = stopped = again = false;
            if (type == "place") hands.Head(plan);
            // She may still be on the way to another spot. That walk is given up, not the action.
            command = 0;
            walker.Approach(plan);
            command = walker.CommandId;
        }

        private Pose Now => type == "place" ? new Pose(place.Place, place.transform.rotation) : thing.Foot;

        // What became of the thing or the place on the way, or null.
        private string Changed()
        {
            if (!(thing && thing.isActiveAndEnabled)) return "ObjectGone";
            if (type == "place" && !(place && place.isActiveAndEnabled)) return "PlaceGone";
            var now = Now;
            return Vector3.Distance(now.position, noted.position) <= ThingTolerance && Quaternion.Angle(now.rotation, noted.rotation) <= ThingTurn ? null :
                type == "place" ? "PlaceMoved" : "ObjectMoved";
        }

        private bool GivenUp => failure != null || stopped;

        private void ArrivedAtThing(MoveResult result)
        {
            arrived = true;
            if (GivenUp || result.State == MoveState.Arrived) return;
            failure = result.Reason;
            stopped = result.State == MoveState.Cancelled;
            if (handling) hands.Withdraw();
        }

        private bool CancelHands()
        {
            if (GivenUp || handling && !again && !hands.Withdraw()) return false;
            stopped = true;
            again = false;
            // She has not set off yet.
            if (thinking && command == 0) arrived = true;
            thinking = false;
            search = null;
            if (!arrived) walker.Cancel();
            return true;
        }

        // Where the foot of the thing is, or where it is going to stand. Null when there is no such action.
        public Pose? Aim => !Handling || !thing ? (Pose?)null : type != "place" ? thing.Foot : handling ? hands.Target : thinking ? (Pose?)null : reach.Foot;
        // The eyes go to the spot, not to the middle of the table.
        private Vector3 Seen(SceneObject target) => target == place && place && Aim.HasValue ? Aim.Value.position + Vector3.up * (thing.Size.y * 0.5f) : target.SightPoint;

        // What Kei is about to take, or the place where she is about to put something, once she is near enough to see to it.
        private SceneObject Ahead => !Aim.HasValue || handling || GivenUp ? null :
            Vector3.Distance(transform.position, Level(Aim.Value.position)) > NoticeDistance ? null : type == "place" ? place : thing;

        // The hand sets off while Kei takes her last step. Returns what went wrong.
        private string Handle()
        {
            // Once she has it in her hand or has let go of it, it no longer matters where it was.
            if (handling && hands.Stage != HandStage.Reaching && hands.Stage != HandStage.Lowering) return null;
            string problem = Changed();
            if (problem == null && type == "place" && !place.Clear(thing, Aim.Value, transform))
            {
                if (settled) problem = "PlaceBlocked";
                // Something else stands there now. There may be room beside it. Once the hand is on its way she sees to that when she
                // stands.
                else if (!handling && arrived)
                {
                    var instead = hands.FindPlace(place, From.Here).Finish();
                    problem = instead.Problem;
                    reach = instead.Plan;
                }
                else if (!handling)
                {
                    thinking = true;
                    return null;
                }
            }
            if (problem != null) return problem;
            if (!handling && (arrived || walker.Settling))
            {
                if (!hands.Ready) return "MotionMissing";
                // The last movement is still coming to its end.
                if (!hands.Idle || !arrived && !hands.Due(reach, walker.ArrivesIn)) return null;
                handling = type == "place" ? hands.Place(place, reach) : hands.PickUp(thing, reach);
            }
            if (!handling || !arrived || settled) return null;
            // She never stands exactly where she wanted to. How to reach it is worked out again from here.
            problem = hands.Arrive();
            settled = problem == null;
            return problem;
        }

        // Once the hand is back she tries it from somewhere else. Returns why there is no such place.
        private string Retry()
        {
            if (!hands.isActiveAndEnabled) return "Disabled";
            if (!hands.Idle) return null;
            string problem = Changed() ?? (type == "pick_up" && thing.State != GrabState.Available ? "ObjectTaken" : null);
            if (problem != null) return problem;
            if (type == "pick_up") thing.Reserve(hands);
            Consider();
            retried = true;
            return null;
        }

        private void UpdateHands()
        {
            if (Handling && Think()) return;
            if (Handling && again)
            {
                failure = Retry();
                if (failure != null) again = false;
            }
            else if (Handling && !GivenUp)
            {
                string problem = Handle();
                if (arrived && handling && !retried && (problem == "PathBlocked" || problem == "OutOfReach") && hands.Withdraw(true)) again = retried = true;
                else if (problem != null && (!handling || hands.Withdraw(true)))
                {
                    failure = problem;
                    if (!arrived) walker.Cancel();
                }
            }
            if (Handling && !again && arrived && (handling ? !hands.Moving : GivenUp))
            {
                bool done = handling && (type == "place" ? !Holding : Holding);
                if (!GivenUp && !done) failure = hands.isActiveAndEnabled ? hands.Failure ?? "ObjectGone" : "Disabled";
                handling = false;
                if (done && type == "pick_up")
                {
                    holdId = actionId;
                    holdName = targetId;
                }
                EndHands(stopped ? ActionStatus.Cancelled : failure != null ? ActionStatus.Failed : ActionStatus.Succeeded, failure);
            }
            if (Handling || holdId == null || Holding) return;
            // Nobody put it down, but it is no longer in her hand.
            var lostHold = new ActionResult(holdId, "pick_up", holdName, ActionStatus.Failed, hands && hands.isActiveAndEnabled ? "ObjectGone" : "Disabled", Posture);
            holdId = null;
            Interrupt(lostHold);
        }

        private void EndHands(ActionStatus status, string reason)
        {
            if (type == "pick_up" && thing && thing.State == GrabState.Reserved) thing.Release(hands);
            if (type == "place" && !Holding && status == ActionStatus.Succeeded) holdId = null;
            thinking = false;
            search = null;
            thing = null;
            place = null;
            End(status, reason);
        }

        // The executor is switched off. The hands finish by themselves, and the outcome follows when it is enabled again.
        private void StopHands()
        {
            thinking = false;
            search = null;
            if (handling)
            {
                stopped = hands.Withdraw() || stopped || again;
                again = false;
                if (!arrived) walker.Cancel();
                arrived = true;
                return;
            }
            walker.Cancel();
            EndHands(ActionStatus.Cancelled, "Disabled");
        }
    }
}
