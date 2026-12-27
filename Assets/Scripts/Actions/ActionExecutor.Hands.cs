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
        // Between the first movement of the hands and the end.
        private bool handling;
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
            walker.MoveTo(plan.Stand, plan.Heading);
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

        private void ArrivedAtThing(MoveResult result)
        {
            string reason = failure;
            if (reason == null && result.State == MoveState.Cancelled)
            {
                EndHands(ActionStatus.Cancelled, result.Reason);
                return;
            }
            if (reason == null && result.State != MoveState.Arrived) reason = result.Reason;
            reason ??= Changed();
            // She never stands exactly where she wanted to. How far to lean is worked out again from here.
            ReachPlan plan = default;
            if (reason == null) reason = type == "place" ? Unusable(place, true, out plan) : hands.FindPick(thing, true, out plan);
            if (reason == null && !(type == "place" ? hands.Place(place, plan) : hands.PickUp(thing, plan))) reason = hands.Ready ? "BodyInUse" : "MotionMissing";
            if (reason == null) handling = true;
            else EndHands(ActionStatus.Failed, reason);
        }

        private bool CancelHands()
        {
            if (failure != null) return false;
            if (!handling) return walker.Cancel();
            if (!hands.Withdraw()) return false;
            failure = "Cancelled";
            return true;
        }

        private void UpdateHands()
        {
            if (Handling && !handling && failure == null)
            {
                // No need to walk all the way to something that is no longer there.
                failure = Changed();
                if (failure != null) walker.Cancel();
            }
            else if (handling && hands.Moving)
            {
                // Once she has it in her hand or has let go of it, it no longer matters where it was.
                bool open = hands.Stage == HandStage.Reaching || hands.Stage == HandStage.Lowering;
                if (open && failure == null)
                {
                    string problem = Changed();
                    if (problem == null && type == "place" && !place.Clear(thing, hands.Target.rotation.eulerAngles.y, transform)) problem = "PlaceBlocked";
                    if (problem != null && hands.Withdraw()) failure = problem;
                }
            }
            else if (handling)
            {
                handling = false;
                bool done = type == "place" ? !Holding : Holding;
                if (failure == null && !done) failure = hands.isActiveAndEnabled ? "ObjectGone" : "Disabled";
                if (done && type == "pick_up")
                {
                    holdId = actionId;
                    holdName = targetId;
                }
                EndHands(failure == null ? ActionStatus.Succeeded : failure == "Cancelled" ? ActionStatus.Cancelled : ActionStatus.Failed,
                    failure == "Cancelled" ? null : failure);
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
                if (hands.Withdraw()) failure = "Cancelled";
                return;
            }
            walker.Cancel();
            EndHands(ActionStatus.Cancelled, "Disabled");
        }
    }
}
