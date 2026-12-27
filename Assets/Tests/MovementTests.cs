#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using PersonalAI.Character;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.TestTools;

namespace PersonalAI.Tests
{
    // Runs the office movement on a plain floor with boxes, without the purchased model or local clips.
    public sealed class MovementTests
    {
        private readonly List<Object> created = new List<Object>();
        private readonly List<MoveResult> results = new List<MoveResult>();
        private WalkSurface surface;
        private OfficeLocomotion walker;
        private BoxCollider block;
        private AnimatorController controller;
        private WalkTurnSet clips;

        [SetUp]
        public void SetUp()
        {
            Time.captureDeltaTime = 1f / 60f;
            results.Clear();
            var room = Create("Room");
            var floor = Box("Floor", new Vector3(0f, -0.05f, 0f), new Vector3(10f, 0.1f, 10f));
            block = Box("Block", new Vector3(20f, 0.5f, 0f), new Vector3(1f, 1f, 1f));
            room.SetActive(false);
            surface = room.AddComponent<WalkSurface>();
            var fields = new SerializedObject(surface);
            fields.FindProperty("floor").objectReferenceValue = floor;
            var furniture = fields.FindProperty("furniture");
            furniture.arraySize = 1;
            furniture.GetArrayElementAtIndex(0).objectReferenceValue = block;
            fields.ApplyModifiedPropertiesWithoutUndo();
            room.SetActive(true);

            var actor = Create("Actor");
            actor.SetActive(false);
            actor.transform.position = new Vector3(0f, 0f, -4f);
            actor.AddComponent<CharacterMotor>();
            var model = new GameObject("Model");
            model.transform.SetParent(actor.transform, false);
            walker = model.AddComponent<OfficeLocomotion>();
            var settings = new SerializedObject(walker);
            settings.FindProperty("controller").objectReferenceValue = controller = Controller();
            settings.FindProperty("clips").objectReferenceValue = clips = Clips();
            settings.ApplyModifiedPropertiesWithoutUndo();
            walker.Completed += results.Add;
            actor.SetActive(true);
        }

        [TearDown]
        public void TearDown()
        {
            Time.captureDeltaTime = 0f;
            foreach (var item in created) Object.DestroyImmediate(item);
            created.Clear();
        }

        private GameObject Create(string name)
        {
            var item = new GameObject(name);
            created.Add(item);
            return item;
        }

        private BoxCollider Box(string name, Vector3 center, Vector3 size)
        {
            var box = Create(name).AddComponent<BoxCollider>();
            box.transform.position = center;
            box.size = size;
            return box;
        }

        private AnimatorController Controller()
        {
            var controller = new AnimatorController();
            created.Add(controller);
            controller.AddLayer("Base Layer");
            var machine = controller.layers[0].stateMachine;
            machine.AddState("Stand").motion = Clip(0f);
            machine.AddState("Casual").motion = Clip(0.93f);
            machine.AddState("Arc").motion = Clip(0.5f, 90f, 2f);
            // Last steps between half a metre and one and a half.
            controller.AddParameter("Travel", AnimatorControllerParameterType.Float);
            controller.AddParameter("Angle", AnimatorControllerParameterType.Float);
            var last = new BlendTree { blendParameter = "Travel", useAutomaticThresholds = false };
            created.Add(last);
            last.AddChild(Clip(0.25f, 0f, 2f, false), 0.5f);
            last.AddChild(Clip(0.75f, 0f, 2f, false), 1.5f);
            machine.AddState("Last").motion = last;
            // The same quarter turn on the spot or travelling.
            var pivot = new BlendTree { blendParameter = "Travel", useAutomaticThresholds = false };
            created.Add(pivot);
            pivot.AddChild(Clip(0f, 90f, 2f), 0f);
            pivot.AddChild(Clip(0.5f, 90f, 2f), 1f);
            machine.AddState("Pivot").motion = pivot;
            return controller;
        }

        // Walks end with a stop clip only in the tests that ask for it.
        private void UseLastSteps()
        {
            clips.steps = new[] { new WalkTurnSet.Step { state = "Last", walkIn = 0f, shortest = 0.5f, natural = 0.9f, longest = 1.5f } };
        }

        private IEnumerator WalkIntoLastSteps(Vector3 target)
        {
            Assert.IsTrue(walker.MoveTo(target));
            float end = Time.time + 20f;
            var animator = walker.GetComponent<Animator>();
            while (!animator.GetCurrentAnimatorStateInfo(0).IsName("Last"))
            {
                Assert.Less(Time.time, end, "The last steps did not begin in time.");
                yield return null;
            }
            yield return Wait(0.4f);
            Assert.AreEqual(MoveState.Moving, walker.State);
        }

        // One quarter turn that travels forwards. Starts and stops use the plain fades.
        private WalkTurnSet Clips()
        {
            var set = ScriptableObject.CreateInstance<WalkTurnSet>();
            created.Add(set);
            set.cycle = 1f;
            set.stride = 0.93f;
            var path = new Vector3[21];
            for (int i = 1; i < path.Length; i++)
                path[i] = path[i - 1] + Quaternion.Euler(0f, (i - 0.5f) * 4.5f, 0f) * Vector3.forward * 0.05f;
            set.turns = new[] { new WalkTurnSet.Turn { state = "Arc", angle = 90f, path = path } };
            // A commanded quarter turn follows the same path. Other angles turn without clips.
            var arc = new WalkTurnSet.Arc { angle = 90f, path = path };
            set.pivots = new[] { new WalkTurnSet.Pivot { state = "Pivot", smallest = 89f, largest = 91f, arcs = new[] { arc, arc } } };
            return set;
        }

        // Root motion at a constant speed, curving when an angle is given.
        private AnimationClip Clip(float speed, float angle = 0f, float length = 1f, bool loop = true)
        {
            var clip = new AnimationClip();
            created.Add(clip);
            AnimationCurve x = new AnimationCurve(), z = new AnimationCurve(), y = new AnimationCurve(), w = new AnimationCurve();
            var position = Vector3.zero;
            int steps = angle == 0f ? 1 : 40;
            for (int i = 0; i <= steps; i++)
            {
                float time = length * i / steps, yaw = angle * i / steps;
                if (i > 0) position += Quaternion.Euler(0f, yaw - angle * 0.5f / steps, 0f) * Vector3.forward * speed * length / steps;
                x.AddKey(new Keyframe(time, position.x));
                z.AddKey(new Keyframe(time, position.z));
                y.AddKey(new Keyframe(time, Mathf.Sin(yaw * 0.5f * Mathf.Deg2Rad)));
                w.AddKey(new Keyframe(time, Mathf.Cos(yaw * 0.5f * Mathf.Deg2Rad)));
            }
            foreach (var curve in new[] { x, y, z, w })
                for (int i = 0; i < curve.length; i++)
                {
                    AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
                    AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
                }
            clip.SetCurve("", typeof(Animator), "MotionT.x", x);
            clip.SetCurve("", typeof(Animator), "MotionT.z", z);
            clip.SetCurve("", typeof(Animator), "MotionQ.y", y);
            clip.SetCurve("", typeof(Animator), "MotionQ.w", w);
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = loop && angle == 0f;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            return clip;
        }

        private IEnumerator Finish(float limit = 20f)
        {
            float end = Time.time + limit;
            while (walker.Active && Time.time < end) yield return null;
            Assert.IsFalse(walker.Active, "The command did not finish in time.");
        }

        private static IEnumerator Wait(float seconds)
        {
            float end = Time.time + seconds;
            while (Time.time < end) yield return null;
        }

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
            // There is as much room for this one.
            start = walker.Position;
            Assert.IsTrue(walker.Turn(90f, true));
            yield return Finish();
            Assert.AreEqual(MoveState.Arrived, results[1].State);
            Assert.AreEqual(180f, results[1].RequestedHeading.Value, 1f);
            Assert.AreEqual(180f, results[1].FinalHeading, 1f);
            Assert.Less(Vector3.Distance(start, walker.Position), 0.01f);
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
