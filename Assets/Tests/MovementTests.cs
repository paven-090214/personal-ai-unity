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
            settings.FindProperty("controller").objectReferenceValue = Controller();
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
            return controller;
        }

        // Root motion along +z at a constant speed.
        private AnimationClip Clip(float speed)
        {
            var clip = new AnimationClip();
            created.Add(clip);
            clip.SetCurve("", typeof(Animator), "MotionT.z", AnimationCurve.Linear(0f, 0f, 1f, speed));
            clip.SetCurve("", typeof(Animator), "MotionQ.w", AnimationCurve.Constant(0f, 1f, 1f));
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true;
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

        [UnityTest]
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

        [UnityTest]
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
            while (walker.Active)
            {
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

        [UnityTest]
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

        [UnityTest]
        public IEnumerator ReplansWhenFurnitureMovesOntoTheRoute()
        {
            yield return null;
            var target = new Vector3(0f, 0f, 4f);
            walker.MoveTo(target);
            yield return Wait(1f);
            block.transform.position = new Vector3(0f, 0.5f, 0f);
            surface.Rebuild();
            float nearest = float.PositiveInfinity;
            while (walker.Active)
            {
                yield return null;
                var offset = walker.Position - block.transform.position;
                nearest = Mathf.Min(nearest, Mathf.Max(Mathf.Abs(offset.x), Mathf.Abs(offset.z)) - 0.5f);
            }
            Assert.AreEqual(MoveState.Arrived, walker.State);
            Assert.Greater(nearest, 0.3f);
        }

        [UnityTest]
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

        [UnityTest]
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
    }
}
#endif
