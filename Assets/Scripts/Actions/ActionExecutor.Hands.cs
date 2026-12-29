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
        private ReachPlan reach;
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
            ReachPlan plan = default;
            string refusal = Refusal(id) ?? Unready();
            if (refusal == null)
            {
                if (holdId != null) refusal = "HandsFull";
                else if (!target) refusal = SceneObject.Find(objectId) ? "NotGrabbable" : "UnknownObject";
                else if (target.State != GrabState.Available) refusal = "ObjectTaken";
                else refusal = hands.FindPick(target, false, out plan);
            }
            if (refusal != null) return new ActionResult(id, "pick_up", objectId, ActionStatus.Rejected, refusal, Posture);
            var accepted = Begin(id, "pick_up", objectId);
            thing = target;
            thing.Reserve(hands);
            Approach(plan);
            return accepted;
        }

        public ActionResult Place(string id, string placeId)
        {
            var target = RestPlace.Find(placeId);
            ReachPlan plan = default;
            string refusal = Refusal(id) ?? Unready();
            if (refusal == null)
            {
                if (!Holding) refusal = "NotHolding";
                else if (!target) refusal = "UnknownPlace";
                else refusal = Unusable(target, false, out plan);
            }
            if (refusal != null) return new ActionResult(id, "place", placeId, ActionStatus.Rejected, refusal, Posture);
            var accepted = Begin(id, "place", placeId);
            thing = Holding;
            place = target;
            Approach(plan);
            return accepted;
        }

        private string Unready()
        {
            if (Posture != Posture.Standing) return "NotStanding";
            // A turn just to look at something gives way.
            if (walker.Active && !turning || !walker.Available) return "Moving";
            return hands && hands.Ready ? null : "MotionMissing";
        }

        // Tells an occupied place from one that is only too far away.
        private string Unusable(RestPlace target, bool stay, out ReachPlan plan)
        {
            plan = default;
            if (target.Misplaced != null) return "UnsuitablePlace";
            bool fits = false, clear = false;
            for (float heading = 0f; heading < 360f && !clear; heading += 15f)
            {
                if (!target.Fits(Holding, target.Heading + heading)) continue;
                fits = true;
                clear = target.Clear(Holding, target.Heading + heading, transform);
            }
            return !fits ? "UnsuitablePlace" : !clear ? "PlaceBlocked" : hands.FindPlace(target, stay, out plan);
        }

        private void Approach(ReachPlan plan)
        {
            noted = Now;
            reach = plan;
            arrived = handling = settled = stopped = false;
            if (type == "place") hands.Head(plan);
            walker.Approach(plan.Stand, plan.Heading);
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
            if (GivenUp || handling && !hands.Withdraw()) return false;
            stopped = true;
            if (!arrived) walker.Cancel();
            return true;
        }

        // What Kei is about to take, or the place where she is about to put something, once she is near enough to see to it.
        private SceneObject Ahead => !Handling || handling || GivenUp ? null :
            Vector3.Distance(transform.position, Level(Now.position)) > NoticeDistance ? null : type == "place" ? place : thing;

        // The hand sets off while Kei takes her last step. Returns what went wrong.
        private string Handle()
        {
            // Once she has it in her hand or has let go of it, it no longer matters where it was.
            if (handling && hands.Stage != HandStage.Reaching && hands.Stage != HandStage.Lowering) return null;
            string problem = Changed();
            if (problem == null && handling && type == "place" && !place.Clear(thing, hands.Target.rotation.eulerAngles.y, transform)) problem = "PlaceBlocked";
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

        private void UpdateHands()
        {
            if (Handling && !GivenUp)
            {
                string problem = Handle();
                if (problem != null && (!handling || hands.Withdraw(true)))
                {
                    failure = problem;
                    if (!arrived) walker.Cancel();
                }
            }
            if (Handling && arrived && (handling ? !hands.Moving : GivenUp))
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
            Interrupted?.Invoke(lostHold);
        }

        private void EndHands(ActionStatus status, string reason)
        {
            if (type == "pick_up" && thing && thing.State == GrabState.Reserved) thing.Release(hands);
            if (type == "place" && !Holding && status == ActionStatus.Succeeded) holdId = null;
            thing = null;
            place = null;
            End(status, reason);
        }

        // The executor is switched off. The hands finish by themselves, and the outcome follows when it is enabled again.
        private void StopHands()
        {
            if (handling)
            {
                stopped = hands.Withdraw() || stopped;
                if (!arrived) walker.Cancel();
                arrived = true;
                return;
            }
            walker.Cancel();
            EndHands(ActionStatus.Cancelled, "Disabled");
        }
    }
}
