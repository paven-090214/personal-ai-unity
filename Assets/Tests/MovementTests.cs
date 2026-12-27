#if UNITY_EDITOR
using System.Collections;
using NUnit.Framework;
using PersonalAI.Character;
using UnityEngine;
using UnityEngine.TestTools;

namespace PersonalAI.Tests
{
    public sealed class MovementTests : WalkingRoom
    {
        [UnityTest, Timeout(30000)]
        public IEnumerator ArrivesAtTheTarget()
        {
            yield return null;
            var target = new Vector3(1f, 0f, 3f);
            Assert.IsTrue(walker.MoveTo(target));
            yield return Finish();
            Assert.AreEqual(MoveState.Arrived, walker.State);
            Assert.Less(Vector3.Distance(walker.Position, target), 0.035f);
            Assert.AreEqual(1, results.Count);
            Assert.AreEqual(MoveState.Arrived, results[0].State);
            Assert.IsNull(results[0].Reason);
            Assert.Greater(results[0].Duration, 5f);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator CancelSlowsDownInsteadOfStoppingDead()
        {
            yield return null;
            walker.MoveTo(new Vector3(0f, 0f, 4f));
            yield return Wait(2f);
            float before = walker.Speed;
            Assert.Greater(before, 0.7f);
            var position = walker.Position;
            Assert.IsTrue(walker.Cancel());
            float previous = before;
            float end = Time.time + 20f;
            while (walker.Active)
            {
                Assert.Less(Time.time, end, "The command did not finish in time.");
                yield return null;
                Assert.LessOrEqual(walker.Speed, previous + 0.02f);
                Assert.Less(previous - walker.Speed, 0.2f);
                previous = walker.Speed;
            }
            Assert.That(Vector3.Distance(position, walker.Position), Is.InRange(0.08f, 0.2f));
            Assert.AreEqual(1, results.Count);
            Assert.AreEqual(MoveState.Cancelled, results[0].State);
            Assert.IsFalse(walker.Cancel());
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator EveryCommandReportsOneResult()
        {
            yield return null;
            walker.MoveTo(new Vector3(0f, 0f, 4f));
            walker.MoveTo(new Vector3(2f, 0f, 2f));
            yield return Wait(1f);
            walker.MoveTo(new Vector3(0f, 0f, 0f));
            yield return Finish();
            walker.MoveTo(new Vector3(0f, 0f, 9f));
            yield return Finish();
            Assert.AreEqual(4, results.Count);
            for (int i = 0; i < 4; i++) Assert.AreEqual(i + 1, results[i].CommandId);
            Assert.AreEqual("Replaced", results[0].Reason);
            Assert.AreEqual("Replaced", results[1].Reason);
            Assert.AreEqual(MoveState.Arrived, results[2].State);
            Assert.AreEqual(MoveState.Failed, results[3].State);
            Assert.AreEqual("Unreachable", results[3].Reason);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator ReplansWhenFurnitureMovesOntoTheRoute()
        {
            yield return null;
            var target = new Vector3(0f, 0f, 4f);
            walker.MoveTo(target);
            yield return Wait(1f);
            block.transform.position = new Vector3(0f, 0.5f, 0f);
            surface.Rebuild();
            float nearest = float.PositiveInfinity;
            float end = Time.time + 20f;
            while (walker.Active)
            {
                Assert.Less(Time.time, end, "The command did not finish in time.");
                yield return null;
                var offset = walker.Position - block.transform.position;
                nearest = Mathf.Min(nearest, Mathf.Max(Mathf.Abs(offset.x), Mathf.Abs(offset.z)) - 0.5f);
            }
            Assert.AreEqual(MoveState.Arrived, walker.State);
            Assert.Greater(nearest, 0.3f);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator FailsWhenFurnitureCoversTheTarget()
        {
            yield return null;
            var target = new Vector3(0f, 0f, 4f);
            walker.MoveTo(target);
            yield return Wait(1f);
            block.transform.position = target + Vector3.up * 0.5f;
            surface.Rebuild();
            yield return Finish();
            Assert.AreEqual(1, results.Count);
            Assert.AreEqual(MoveState.Failed, results[0].State);
            Assert.AreEqual("Unreachable", results[0].Reason);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator MovesAGoalBesideFurnitureToFreeFloor()
        {
            yield return null;
            block.transform.position = new Vector3(0f, 0.5f, 3f);
            surface.Rebuild();
            // 32 cm from the box is inside the 38 cm clearance.
            var target = new Vector3(0f, 0f, 2.18f);
            Assert.IsTrue(walker.MoveTo(target));
            yield return Finish();
            Assert.AreEqual(MoveState.Arrived, walker.State);
            Assert.Less(Vector3.Distance(walker.Position, target), 0.14f);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator TurnStopsAndFinishesOnTheSpotWhenBlocked()
        {
            yield return null;
            var start = walker.Position;
            Assert.IsTrue(walker.Turn(90f));
            yield return Wait(0.5f);
            block.transform.position = start + new Vector3(0.5f, 0.5f, 1.3f);
            surface.Rebuild();
            var stopped = walker.Position;
            yield return Finish();
            Assert.AreEqual(MoveState.Arrived, results[0].State);
            Assert.Less(Vector3.Distance(stopped, walker.Position), 0.15f);
            Assert.AreEqual(90f, walker.transform.eulerAngles.y, 1f);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator SecondCancelKeepsSlowingDown()
        {
            yield return null;
            walker.MoveTo(new Vector3(0f, 0f, 4f));
            yield return Wait(2f);
            walker.Cancel();
            yield return Wait(0.1f);
            float before = walker.Speed;
            Assert.Greater(before, 0.3f);
            walker.Cancel();
            yield return null;
            yield return null;
            Assert.Greater(walker.Speed, before * 0.6f);
            yield return Finish();
            Assert.AreEqual(1, results.Count);
            Assert.AreEqual(MoveState.Cancelled, results[0].State);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator NewTargetWhileSlowingDownIsReached()
        {
            yield return null;
            walker.MoveTo(new Vector3(0f, 0f, 4f));
            yield return Wait(2f);
            walker.Cancel();
            yield return Wait(0.1f);
            float before = walker.Speed;
            var target = new Vector3(1f, 0f, 3f);
            Assert.IsTrue(walker.MoveTo(target));
            yield return null;
            yield return null;
            Assert.Greater(walker.Speed, before * 0.6f);
            yield return Finish();
            Assert.AreEqual(2, results.Count);
            Assert.AreEqual("Replaced", results[0].Reason);
            Assert.AreEqual(MoveState.Arrived, results[1].State);
            Assert.Less(Vector3.Distance(walker.Position, target), 0.035f);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator ReportsRequestedAndResolvedTargets()
        {
            yield return null;
            block.transform.position = new Vector3(0f, 0.5f, 3f);
            surface.Rebuild();
            var target = new Vector3(0f, 0f, 2.18f);
            walker.MoveTo(target);
            yield return Finish();
            var last = results[0];
            Assert.AreEqual(target, last.RequestedTarget);
            Assert.That(Vector3.Distance(last.ResolvedTarget, target), Is.InRange(0.03f, 0.1f));
            Assert.Less(Vector3.Distance(last.FinalPosition, last.ResolvedTarget), 0.035f);
            Assert.AreEqual(walker.Position, last.FinalPosition);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator NewTargetInTheLastStepsSurvivesARebuild()
        {
            yield return null;
            UseLastSteps();
            yield return WalkIntoLastSteps(Vector3.zero);
            var target = new Vector3(2f, 0f, 2f);
            Assert.IsTrue(walker.MoveTo(target));
            surface.Rebuild();
            Assert.AreEqual(MoveState.Turning, walker.State);
            yield return Finish();
            Assert.AreEqual(2, results.Count);
            Assert.AreEqual("Replaced", results[0].Reason);
            Assert.AreEqual(MoveState.Arrived, results[1].State);
            Assert.Less(Vector3.Distance(walker.Position, target), 0.035f);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator AnEarlierTurnDoesNotInterruptTheLastSteps()
        {
            yield return null;
            UseLastSteps();
            var turned = walker.Position;
            walker.Turn(90f);
            yield return Finish();
            yield return WalkIntoLastSteps(new Vector3(0f, 0f, 3f));
            walker.MoveTo(new Vector3(3f, 0f, 3f));
            // Between Kei and the place of that turn, but behind the steps still to take.
            block.transform.position = Vector3.Lerp(turned, walker.Position, 0.5f) + Vector3.up * 0.5f;
            surface.Rebuild();
            Assert.AreEqual(MoveState.Turning, walker.State);
            yield return Finish();
            Assert.AreEqual(MoveState.Arrived, walker.State);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator FurnitureAheadInterruptsTheReplacedLastSteps()
        {
            yield return null;
            UseLastSteps();
            yield return WalkIntoLastSteps(Vector3.zero);
            var target = new Vector3(3f, 0f, -1f);
            walker.MoveTo(target);
            // Leaves 10 cm of free floor, less than the steps still cover.
            block.transform.position = walker.Position + new Vector3(0f, 0.5f, 0.98f);
            surface.Rebuild();
            Assert.AreEqual(MoveState.Stopping, walker.State);
            yield return Finish();
            Assert.AreEqual(MoveState.Arrived, walker.State);
            Assert.Less(Vector3.Distance(walker.Position, target), 0.035f);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator FacesTheRequestedHeadingAtTheTarget()
        {
            yield return null;
            var target = new Vector3(1f, 0f, 3f);
            Assert.IsTrue(walker.MoveTo(target, 200f));
            yield return Finish();
            Assert.AreEqual(1, results.Count);
            Assert.AreEqual(MoveState.Arrived, results[0].State);
            Assert.AreEqual(200f, results[0].RequestedHeading);
            Assert.AreEqual(200f, results[0].FinalHeading, 1f);
            Assert.AreEqual(200f, walker.Heading, 1f);
            Assert.Less(Vector3.Distance(walker.Position, target), 0.035f);
            // Without a heading, Kei keeps the heading of the walk.
            walker.MoveTo(new Vector3(1f, 0f, 0f));
            yield return Finish();
            Assert.IsNull(results[1].RequestedHeading);
            Assert.AreEqual(180f, results[1].FinalHeading, 5f);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator TurnsOnTheSpotWhenAsked()
        {
            yield return null;
            var start = walker.Position;
            walker.Turn(90f);
            yield return Finish();
            Assert.AreEqual(90f, results[0].FinalHeading, 1f);
            Assert.Greater(Vector3.Distance(start, walker.Position), 0.3f);
            Assert.AreEqual(start, results[0].RequestedTarget);
            Assert.Less(Vector3.Distance(results[0].ResolvedTarget, results[0].FinalPosition), 0.035f);
            // There is as much room for this one.
            start = walker.Position;
            Assert.IsTrue(walker.Turn(90f, true));
            yield return Finish();
            Assert.AreEqual(MoveState.Arrived, results[1].State);
            Assert.AreEqual(180f, results[1].RequestedHeading.Value, 1f);
            Assert.AreEqual(180f, results[1].FinalHeading, 1f);
            Assert.Less(Vector3.Distance(start, walker.Position), 0.01f);
            Assert.AreEqual(start, results[1].RequestedTarget);
            Assert.AreEqual(start, results[1].ResolvedTarget);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator ATurnPushedOffTheSpotFails()
        {
            yield return null;
            walker.Turn(90f, true);
            yield return Wait(1f);
            walker.transform.parent.position += Vector3.right * 0.1f;
            yield return Finish();
            Assert.AreEqual(MoveState.Failed, results[0].State);
            Assert.AreEqual("OutsideTolerance", results[0].Reason);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator ARefusedCommandHasNoResult()
        {
            yield return null;
            walker.MoveTo(new Vector3(0f, 0f, 4f));
            Assert.IsFalse(walker.Turn(90f));
            Assert.AreEqual(1, walker.CommandId);
            yield return Finish();
            // Taken, although there is no way. The result says so.
            Assert.IsTrue(walker.MoveTo(new Vector3(0f, 0f, 9f)));
            yield return Finish();
            Assert.AreEqual(2, results.Count);
            Assert.AreEqual("Unreachable", results[1].Reason);
            walker.enabled = false;
            Assert.IsFalse(walker.MoveTo(Vector3.zero));
            Assert.AreEqual(2, walker.CommandId);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator FurnitureMayAppearAndDisappear()
        {
            yield return null;
            // One that is destroyed without a word must not break the next rebuild.
            Object.DestroyImmediate(block.gameObject);
            var target = new Vector3(0f, 0f, 3f);
            walker.MoveTo(target);
            yield return Wait(1f);
            var box = Box("New", target + Vector3.up * 0.5f, Vector3.one);
            surface.Add(box);
            yield return Finish();
            Assert.AreEqual("Unreachable", results[0].Reason);
            surface.Remove(box);
            Object.Destroy(box.gameObject);
            walker.MoveTo(target);
            yield return Finish();
            Assert.AreEqual(MoveState.Arrived, results[1].State);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator CancelWhileFacingReportsTheHeadingReached()
        {
            yield return null;
            var target = new Vector3(0f, 0f, -2f);
            walker.MoveTo(target, 90f);
            float end = Time.time + 20f;
            while (walker.State != MoveState.Turning)
            {
                Assert.Less(Time.time, end, "Kei did not turn in time.");
                yield return null;
            }
            yield return Wait(0.8f);
            Assert.IsTrue(walker.Cancel());
            yield return Finish();
            Assert.AreEqual(1, results.Count);
            Assert.AreEqual(MoveState.Cancelled, results[0].State);
            Assert.AreEqual(90f, results[0].RequestedHeading);
            Assert.That(results[0].FinalHeading, Is.InRange(10f, 80f));
            Assert.Less(Vector3.Distance(walker.Position, target), 0.035f);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator CancelledWalkTakesTheShortestLastSteps()
        {
            yield return null;
            UseLastSteps();
            walker.MoveTo(new Vector3(0f, 0f, 4f));
            yield return Wait(2f);
            float phase = walker.GetComponent<Animator>().GetCurrentAnimatorStateInfo(0).normalizedTime % 1f;
            var from = walker.Position;
            walker.Cancel();
            yield return Finish();
            Assert.AreEqual(MoveState.Cancelled, results[0].State);
            float untilStep = (1f - phase) * clips.stride;
            Assert.AreEqual(untilStep + 0.5f, Vector3.Distance(from, walker.Position), 0.08f);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator FailsWhenTheWalkMakesNoProgress()
        {
            yield return null;
            foreach (var state in controller.layers[0].stateMachine.states)
                if (state.state.name == "Casual") state.state.motion = Clip(0f);
            yield return null;
            walker.MoveTo(new Vector3(0f, 0f, 4f));
            yield return Finish(6f);
            Assert.AreEqual(MoveState.Failed, results[0].State);
            Assert.AreEqual("NoProgress", results[0].Reason);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator DisablingCancelsTheCommand()
        {
            yield return null;
            walker.MoveTo(new Vector3(0f, 0f, 4f));
            yield return Wait(1f);
            walker.enabled = false;
            Assert.IsFalse(walker.Active);
            Assert.AreEqual(1, results.Count);
            Assert.AreEqual(MoveState.Cancelled, results[0].State);
            var stopped = walker.Position;
            yield return Wait(0.5f);
            Assert.AreEqual(stopped, walker.Position);
            walker.enabled = true;
            walker.MoveTo(new Vector3(0f, 0f, 0f));
            yield return Finish();
            Assert.AreEqual(MoveState.Arrived, results[1].State);
        }
    }
}
#endif
