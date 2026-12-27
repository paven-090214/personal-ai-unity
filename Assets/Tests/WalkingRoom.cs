#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using PersonalAI.Character;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace PersonalAI.Tests
{
    // The office movement on a plain floor with boxes, without the purchased model or local clips.
    public abstract class WalkingRoom
    {
        protected readonly List<Object> created = new List<Object>();
        protected readonly List<MoveResult> results = new List<MoveResult>();
        protected WalkSurface surface;
        protected OfficeLocomotion walker;
        protected BoxCollider block;
        protected AnimatorController controller;
        protected WalkTurnSet clips;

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
            Prepare(actor, model);
            walker.Completed += results.Add;
            actor.SetActive(true);
        }

        // Adds what a test needs before the actor wakes up.
        protected virtual void Prepare(GameObject actor, GameObject model)
        {
        }

        [TearDown]
        public void TearDown()
        {
            Time.captureDeltaTime = 0f;
            foreach (var item in created) Object.DestroyImmediate(item);
            created.Clear();
        }

        protected GameObject Create(string name)
        {
            var item = new GameObject(name);
            created.Add(item);
            return item;
        }

        protected BoxCollider Box(string name, Vector3 center, Vector3 size)
        {
            var box = Create(name).AddComponent<BoxCollider>();
            box.transform.position = center;
            box.size = size;
            return box;
        }

        protected AnimatorController Controller()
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
        protected void UseLastSteps()
        {
            clips.steps = new[] { new WalkTurnSet.Step { state = "Last", walkIn = 0f, shortest = 0.5f, natural = 0.9f, longest = 1.5f } };
        }

        protected IEnumerator WalkIntoLastSteps(Vector3 target)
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
        protected WalkTurnSet Clips()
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
        protected AnimationClip Clip(float speed, float angle = 0f, float length = 1f, bool loop = true)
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

        protected IEnumerator Finish(float limit = 20f)
        {
            float end = Time.time + limit;
            while (walker.Active && Time.time < end) yield return null;
            Assert.IsFalse(walker.Active, "The command did not finish in time.");
        }

        protected static IEnumerator Wait(float seconds)
        {
            float end = Time.time + seconds;
            while (Time.time < end) yield return null;
        }
    }
}
#endif
