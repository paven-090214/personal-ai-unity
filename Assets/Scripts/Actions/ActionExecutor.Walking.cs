using PersonalAI.Character;
using PersonalAI.Interactions;
using UnityEngine;

namespace PersonalAI.Actions
{
    // Walking up to something without using it. Kei stops near it and faces it.
    public sealed partial class ActionExecutor
    {
        // How far it may move away meanwhile.
        private const float GoalTolerance = 0.3f;
        private SceneObject goal;
        private Vector3 goalPlace;
        // She thinks about where to stand, she stands there already, or she was told to leave it before she set off.
        private ReachSearch way;
        private bool there, dropped;

        private bool Going => actionId != null && type == "approach";

        public ActionResult Approach(string id, string objectId)
        {
            var target = SceneObject.Find(objectId);
            string refusal = Refusal(id) ?? CannotApproach(target);
            if (refusal != null) return new ActionResult(id, "approach", objectId, ActionStatus.Rejected, refusal, Posture);
            var accepted = Begin(id, "approach", objectId);
            if (turning) turned = false;
            StopTurning();
            goal = target;
            goalPlace = target.transform.position;
            dropped = false;
            command = 0;
            there = Vicinity.With(new Pose(walker.Position, walker.transform.rotation), goalPlace, goal.Front);
            way = there ? null : Vicinity.Look(walker, goalPlace, goal.Front);
            return accepted;
        }

        private string CannotApproach(SceneObject target)
        {
            if (Posture != Posture.Standing) return "NotStanding";
            // A turn just to look at something gives way.
            if (walker.Active && !turning || !walker.Available) return "Moving";
            if (!target) return "UnknownObject";
            return target == Holding ? "InHand" : null;
        }

        private void UpdateWalk()
        {
            if (!Going) return;
            if (dropped)
            {
                End(ActionStatus.Cancelled, null);
                return;
            }
            string problem = !(goal && goal.isActiveAndEnabled) ? "ObjectGone" : Vector3.Distance(goal.transform.position, goalPlace) > GoalTolerance ? "ObjectMoved" : null;
            if (command != 0)
            {
                if (problem == null || failure != null) return;
                failure = problem;
                walker.Cancel();
                return;
            }
            // A turn that gave way still comes to its end.
            if (problem == null && walker.Active) return;
            if (problem == null && !there)
            {
                if (!way.Step(Mathf.Clamp(Time.deltaTime * ThinkShare, LeastThinking, MostThinking))) return;
                problem = way.Problem ?? (walker.Available ? null : "Moving");
            }
            if (problem != null || there)
            {
                End(problem == null ? ActionStatus.Succeeded : ActionStatus.Failed, problem);
                return;
            }
            walker.Approach(way.Plan);
            command = walker.CommandId;
        }

        private void EndWalk(MoveResult result)
        {
            if (failure != null) End(ActionStatus.Failed, failure);
            else if (result.State == MoveState.Arrived) End(ActionStatus.Succeeded, null);
            else End(result.State == MoveState.Cancelled ? ActionStatus.Cancelled : ActionStatus.Failed, result.Reason);
        }

        private bool CancelWalk()
        {
            if (dropped || failure != null) return false;
            if (command != 0) return walker.Cancel();
            return dropped = true;
        }
    }
}
