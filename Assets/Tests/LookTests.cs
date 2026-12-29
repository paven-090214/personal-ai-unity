#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PersonalAI.Actions;
using PersonalAI.Character;
using PersonalAI.Interactions;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace PersonalAI.Tests
{
    // Looking at things, with a few bare bones instead of a model. How natural it looks is checked separately.
    public sealed class LookTests : WalkingRoom
    {
        private readonly List<ActionResult> outcomes = new List<ActionResult>();
        private readonly List<ActionResult> interruptions = new List<ActionResult>();
        private ActionExecutor executor;
        private GazeMotion gaze;
        private ShownPose shown;
        private Eyeballs eyes;
        private Blinking blinking;

        protected override void Prepare(GameObject actor, GameObject model)
        {
            var machine = controller.layers[0].stateMachine;
            machine.AddState("Sit").motion = Clip(-0.375f, 0f, 2f, false);
            machine.AddState("Seated").motion = Clip(0f);
            machine.AddState("Rise").motion = Clip(0.375f, 0f, 2f, false);
            controller.AddParameter("Height", AnimatorControllerParameterType.Float);
            var made = ScriptableObject.CreateInstance<SitClips>();
            created.Add(made);
            made.lowest = 0.3f;
            made.highest = 0.5f;
            made.travel = 0.75f;
            var motion = new SerializedObject(model.AddComponent<SitMotion>());
            motion.FindProperty("clips").objectReferenceValue = made;
            motion.ApplyModifiedPropertiesWithoutUndo();

            var pose = model.AddComponent<RestingPose>();
            var parent = model.transform;
            var fields = new SerializedObject(gaze = model.AddComponent<GazeMotion>());
            foreach (var (name, height) in new[] { ("spine", 1f), ("chest", 0.1f), ("neck", 0.2f), ("head", 0.1f) })
            {
                var bone = new GameObject(name).transform;
                bone.SetParent(parent, false);
                bone.localPosition = Vector3.up * height;
                fields.FindProperty(name).objectReferenceValue = bone;
                pose.bones.Add(bone);
                parent = bone;
            }
            eyes = model.AddComponent<Eyeballs>();
            eyes.gaze = gaze;
            foreach (string name in new[] { "leftEye", "rightEye" })
            {
                var bone = new GameObject(name).transform;
                bone.SetParent(parent, false);
                bone.localPosition = new Vector3(name == "leftEye" ? -0.03f : 0.03f, 0.06f, 0.05f);
                fields.FindProperty(name).objectReferenceValue = bone;
                eyes.bones.Add(bone);
            }
            blinking = model.AddComponent<Blinking>();
            shown = model.AddComponent<ShownPose>();
            shown.bone = parent;
            fields.ApplyModifiedPropertiesWithoutUndo();
            outcomes.Clear();
            interruptions.Clear();
            executor = actor.AddComponent<ActionExecutor>();
            executor.Completed += outcomes.Add;
            executor.Interrupted += interruptions.Add;
        }

        private SceneObject Thing(string id, Vector3 position)
        {
            var item = Create(id);
            item.SetActive(false);
            item.transform.position = position;
            var thing = item.AddComponent<SceneObject>();
            var fields = new SerializedObject(thing);
            fields.FindProperty("id").stringValue = id;
            fields.ApplyModifiedPropertiesWithoutUndo();
            item.SetActive(true);
            return thing;
        }

        // Two metres away at eye level, so many degrees clockwise from where the body faces.
        private SceneObject Around(string id, float degrees, float up = 0f)
        {
            var direction = walker.transform.parent.rotation * Quaternion.Euler(-up, degrees, 0f) * Vector3.forward;
            return Thing(id, walker.Position + Vector3.up * 1.46f + direction * 2f);
        }

        private Seat AddSeat()
        {
            var sofa = Box("Sofa", new Vector3(0f, 0.3f, 3f), new Vector3(1.8f, 0.6f, 0.8f));
            surface.Add(sofa);
            var place = new GameObject("Seat");
            place.SetActive(false);
            place.transform.SetParent(sofa.transform, false);
            place.transform.localPosition = new Vector3(0f, -0.3f, -0.1f);
            place.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            var approach = new GameObject("Approach").transform;
            approach.SetParent(place.transform, false);
            approach.localPosition = new Vector3(0f, 0f, 0.75f);
            var seat = place.AddComponent<Seat>();
            var fields = new SerializedObject(seat);
            fields.FindProperty("id").stringValue = "sofa";
            fields.FindProperty("approach").objectReferenceValue = approach;
            fields.FindProperty("height").floatValue = 0.32f;
            fields.ApplyModifiedPropertiesWithoutUndo();
            place.SetActive(true);
            return seat;
        }

        private IEnumerator Wait(float seconds)
        {
            float end = Time.time + seconds;
            while (Time.time < end) yield return null;
        }

        private IEnumerator Looked(float limit = 25f)
        {
            float end = Time.time + limit;
            while (executor.CurrentLook != null && Time.time < end) yield return null;
            Assert.IsNull(executor.CurrentLook, "The look did not finish in time.");
        }

        private float HeadYaw => Mathf.DeltaAngle(0f, shown.head.eulerAngles.y);

        [UnityTest]
        public IEnumerator LooksAsideWithoutMovingTheBody()
        {
            yield return null;
            float heading = walker.Heading;
            var place = walker.Position;
            Around("near", 3f);
            Around("side", 90f);
            Around("low", 0f, -55f);
            executor.LookAt("a", "near");
            yield return Looked();
            yield return Wait(1f);
            Assert.Less(Mathf.Abs(HeadYaw), 1.5f, "The eyes do most of it.");
            executor.LookAt("b", "side");
            yield return Looked();
            yield return Wait(1f);
            // The eyeballs turn by four degrees at most, so the head has to do the rest.
            Assert.That(HeadYaw, Is.InRange(86f, 90f));
            Assert.IsTrue(gaze.OnTarget);
            Assert.Less(gaze.Miss, 0.5f);
            executor.LookAt("c", "low");
            yield return Looked();
            Assert.IsTrue(outcomes.All(o => o.Status == ActionStatus.Succeeded && o.Type == "look_at"));
            Assert.AreEqual(3, outcomes.Count);
            Assert.AreEqual(heading, walker.Heading);
            Assert.AreEqual(place, walker.Position);
        }

        [UnityTest]
        public IEnumerator TurnsTheBodyToSomethingBehind()
        {
            yield return null;
            Around("back", 170f);
            executor.LookAt("a", "back");
            Assert.IsEmpty(outcomes);
            yield return Looked();
            Assert.AreEqual(ActionStatus.Succeeded, outcomes.Single().Status);
            Assert.Less(Mathf.Abs(Mathf.DeltaAngle(walker.Heading, 170f)), 5f);
            Assert.IsTrue(gaze.OnTarget);
        }

        [UnityTest]
        public IEnumerator LookingAheadRestoresThePose()
        {
            yield return null;
            Around("side", -60f, 20f);
            executor.LookAt("a", "side");
            yield return Looked();
            float turned = Quaternion.Angle(Quaternion.identity, shown.head);
            Assert.AreEqual(ActionStatus.Accepted, executor.LookAhead("b").Status);
            yield return Looked();
            yield return null;
            Assert.IsTrue(gaze.AtRest);
            Assert.Greater(turned, 40f);
            Assert.Less(Quaternion.Angle(Quaternion.identity, shown.head), 0.05f);
            Assert.AreEqual("look_ahead", outcomes.Last().Type);
            Assert.AreEqual(ActionStatus.Succeeded, outcomes.Last().Status);
            Assert.AreEqual("NotLooking", executor.LookAhead("c").Reason);
        }

        // Kei walks past it. The walk is the same as without looking.
        [UnityTest, Timeout(30000)]
        public IEnumerator LooksWhileWalkingAndLetsGoBehind()
        {
            yield return null;
            var post = Thing("post", new Vector3(1.5f, 1.4f, 0f));
            walker.MoveTo(new Vector3(0f, 0f, 4f));
            executor.LookAt("a", "post");
            yield return Looked();
            Assert.AreEqual(MoveState.Moving, walker.State);
            Assert.AreEqual(ActionStatus.Succeeded, outcomes.Single().Status);
            float aside = 0f, end = Time.time + 20f;
            while (walker.Active && Time.time < end)
            {
                aside = Mathf.Max(aside, Mathf.Abs(walker.Position.x));
                yield return null;
            }
            Assert.AreEqual(MoveState.Arrived, walker.State);
            Assert.Less(aside, 0.02f);
            yield return Wait(1f);
            // It stays what she looks at, but it does not turn her round by itself.
            Assert.AreSame(post, executor.LookTarget);
            Assert.IsNull(executor.LookingAt, "She looks ahead now.");
            Assert.AreEqual(LookState.OutOfReach, executor.LookState);
            Assert.IsFalse(gaze.InReach);
            Assert.Less(Mathf.Abs(HeadYaw), 0.1f);
            Assert.AreEqual(1, outcomes.Count);
            walker.Turn(180f, true);
            yield return Wait(4f);
            Assert.AreSame(post, executor.LookingAt);
            Assert.AreEqual(LookState.OnTarget, executor.LookState);
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator LooksWhileSitting()
        {
            AddSeat();
            yield return null;
            var side = Thing("side", new Vector3(1.5f, 1.2f, 1f));
            Thing("back", new Vector3(0f, 1.4f, 5f));
            executor.LookAt("a", "side");
            Assert.AreEqual(ActionStatus.Accepted, executor.Sit("b", "sofa").Status, "Looking must not stand in the way.");
            float end = Time.time + 25f;
            while (executor.Busy && Time.time < end) yield return null;
            Assert.AreEqual(Posture.Sitting, executor.Posture);
            Assert.AreSame(side, executor.LookTarget);
            yield return Wait(1.5f);
            Assert.IsTrue(gaze.OnTarget);
            var place = walker.Position;
            var answer = executor.LookAt("c", "back");
            Assert.AreEqual(ActionStatus.Rejected, answer.Status);
            Assert.AreEqual("OutOfReach", answer.Reason);
            Assert.AreSame(side, executor.LookingAt);
            Assert.AreSame(side, executor.LookTarget);
            Assert.AreEqual(place, walker.Position);
            Assert.AreEqual(ActionStatus.Accepted, executor.Stand("e").Status);
        }

        [UnityTest]
        public IEnumerator TheTurnGivesWayToOtherActions()
        {
            AddSeat();
            yield return null;
            Around("back", 175f);
            executor.LookAt("a", "back");
            yield return Wait(0.5f);
            Assert.AreEqual(MoveState.Turning, walker.State);
            Assert.AreEqual(ActionStatus.Accepted, executor.Sit("b", "sofa").Status);
            Assert.AreEqual("a", executor.CurrentLook, "It waits until the thing comes into reach.");
            executor.Cancel();
            yield return Looked();
            var look = outcomes.Single(o => o.Type == "look_at");
            Assert.AreEqual(ActionStatus.Succeeded, look.Status);
        }

        [UnityTest]
        public IEnumerator StoppingTheTurnCancelsTheLook()
        {
            yield return null;
            Around("back", 175f);
            executor.LookAt("a", "back");
            yield return Wait(0.5f);
            walker.Cancel();
            yield return Looked();
            Assert.AreEqual(ActionStatus.Cancelled, outcomes.Single().Status);
            Assert.IsNull(executor.LookTarget);
            Assert.AreEqual(LookState.Ahead, executor.LookState);
        }

        // The head gets as close as it can, but the eyes stay behind.
        [UnityTest]
        public IEnumerator DoesNotSucceedWhenTheEyesMiss()
        {
            yield return null;
            eyes.offset = 8f;
            Around("side", 60f);
            executor.LookAt("a", "side");
            yield return Wait(3f);
            Assert.IsEmpty(outcomes);
            Assert.AreEqual(LookState.Moving, executor.LookState);
            Assert.IsNull(executor.LookingAt);
            Assert.Greater(gaze.Miss, 6f);
            yield return Looked();
            Assert.AreEqual(ActionStatus.Failed, outcomes.Single().Status);
            Assert.AreEqual("LookTimeout", outcomes.Single().Reason);
        }

        // One walk after the other, and the thing always stays right above her.
        [UnityTest, Timeout(90000)]
        public IEnumerator EndsAlthoughOtherActionsGoOn()
        {
            yield return null;
            Around("above", 0f, 80f).transform.SetParent(walker.transform, true);
            float begun = Time.time;
            executor.LookAt("a", "above");
            for (int i = 0; executor.CurrentLook != null && Time.time < begun + 45f; i++)
            {
                if (!walker.Active) walker.MoveTo(new Vector3(0f, 0f, i % 2 == 0 ? 4f : -4f));
                yield return null;
            }
            Assert.AreEqual(ActionStatus.Failed, outcomes.Single().Status);
            Assert.AreEqual("WaitTimeout", outcomes.Single().Reason);
            Assert.That(Time.time - begun, Is.InRange(29f, 31f));
            Assert.IsNull(executor.LookTarget);
            Assert.IsTrue(walker.Active, "The walk goes on.");
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator BlinksNowAndThenAndWhenLookingElsewhere()
        {
            yield return null;
            float shut = Time.time, last = 0f, end = Time.time + 20f;
            var pauses = new List<float>();
            while (Time.time < end)
            {
                yield return null;
                if (blinking.Closed > 0.9f && Time.time - shut > 0.1f) pauses.Add(Time.time - shut);
                if (blinking.Closed > 0.9f) shut = Time.time;
                Assert.Less(Mathf.Abs(blinking.Closed - last), 0.5f, "The lids do not jump.");
                last = blinking.Closed;
            }
            Assert.That(pauses.Count, Is.InRange(3, 25));
            Assert.Less(pauses.Max(), 7.5f);
            // Not in the middle of a blink or right after one.
            while (Time.time - shut < 1f || blinking.Closed > 0f) yield return null;
            Around("side", 70f);
            executor.LookAt("a", "side");
            float asked = Time.time;
            while (blinking.Closed < 0.9f && Time.time < asked + 1f) yield return null;
            Assert.Less(Time.time - asked, 0.2f);
        }

        [UnityTest]
        public IEnumerator ANewLookReplacesTheOldOne()
        {
            yield return null;
            Around("left", -60f);
            Around("right", 60f);
            executor.LookAt("a", "left");
            yield return null;
            executor.LookAt("b", "right");
            Assert.AreEqual(ActionStatus.Cancelled, outcomes.Single().Status);
            Assert.AreEqual("Replaced", outcomes.Single().Reason);
            yield return Looked();
            Assert.AreEqual("right", outcomes.Last().TargetId);
            // The eyes are still on the old target when the next request comes.
            executor.LookAt("c", "left");
            yield return null;
            Assert.AreEqual("c", executor.CurrentLook);
            Assert.IsTrue(executor.CancelLook());
            Assert.AreEqual(ActionStatus.Cancelled, outcomes.Last().Status);
        }

        [UnityTest]
        public IEnumerator TellsWhenHerEyesAreTakenAway([Values] bool onTarget)
        {
            yield return null;
            Around("side", 40f);
            executor.LookAt("a", "side");
            if (onTarget) yield return Looked();
            Object.Destroy(gaze);
            yield return Wait(0.3f);
            var told = onTarget ? interruptions : outcomes;
            Assert.AreEqual("MotionMissing", told.Single().Reason);
            Assert.AreEqual(ActionStatus.Failed, told.Single().Status);
            Assert.IsNull(executor.LookTarget);
            Assert.IsNull(executor.LookingAt);
            Assert.AreEqual(LookState.Ahead, executor.LookState);
            Assert.AreEqual("MotionMissing", executor.LookAt("b", "side").Reason);
        }

        [UnityTest]
        public IEnumerator TellsWhenTheObjectIsGone()
        {
            yield return null;
            var first = Around("first", 60f);
            var second = Around("second", 60f);
            executor.LookAt("a", "first");
            yield return null;
            Object.DestroyImmediate(first.gameObject);
            yield return null;
            Assert.AreEqual("ObjectGone", outcomes.Single().Reason);
            Assert.AreEqual(ActionStatus.Failed, outcomes.Single().Status);
            executor.LookAt("b", "second");
            yield return Looked();
            second.gameObject.SetActive(false);
            yield return Wait(2f);
            Assert.AreEqual(2, outcomes.Count);
            Assert.AreEqual("b", interruptions.Single().ActionId);
            Assert.AreEqual("ObjectGone", interruptions.Single().Reason);
            Assert.IsTrue(gaze.AtRest);
        }

        [UnityTest]
        public IEnumerator RefusesWhatItCannotDo()
        {
            yield return null;
            Around("side", 40f);
            Assert.AreEqual("UnknownObject", executor.LookAt("a", "nothing").Reason);
            Assert.AreEqual("NoActionId", executor.LookAt("", "side").Reason);
            Assert.AreEqual(ActionStatus.Accepted, executor.LookAt("b", "side").Status);
            Assert.AreEqual("RepeatedAction", executor.LookAt("b", "side").Reason);
            gaze.enabled = false;
            yield return null;
            Assert.AreEqual("MotionMissing", outcomes.Single().Reason);
            Assert.AreEqual("MotionMissing", executor.LookAt("c", "side").Reason);
        }

        [UnityTest]
        public IEnumerator FailsWhenTurningDoesNotHelp()
        {
            yield return null;
            Around("above", 0f, 80f);
            executor.LookAt("a", "above");
            yield return Looked();
            Assert.AreEqual(ActionStatus.Failed, outcomes.Single().Status);
            Assert.AreEqual("OutOfReach", outcomes.Single().Reason);
            Assert.AreEqual(0f, walker.Heading);
        }

        [Test]
        public void ASeatIsAnObjectToo()
        {
            var seat = AddSeat();
            Assert.AreSame(seat, SceneObject.Find("sofa"));
            Assert.AreEqual(seat.Place.y + 0.32f, seat.SightPoint.y, 1e-4f);
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("already has the ID sofa"));
            Thing("sofa", Vector3.zero);
            Thing("lamp", Vector3.zero);
            Assert.IsNull(Seat.Find("lamp"));
        }
    }

    // Stands in for the clips, which pose every bone anew in each frame.
    public sealed class RestingPose : MonoBehaviour
    {
        public List<Transform> bones = new List<Transform>();
        private void Update()
        {
            foreach (var bone in bones) bone.localRotation = Quaternion.identity;
        }
    }

    // Stands in for the VRM, which turns the eyeballs after the head and no further than the model allows.
    [DefaultExecutionOrder(11000)]
    public sealed class Eyeballs : MonoBehaviour
    {
        public GazeMotion gaze;
        public List<Transform> bones = new List<Transform>();
        public float offset;
        private void LateUpdate()
        {
            var turn = gaze.EyeTurn;
            foreach (var bone in bones)
                bone.localRotation = Quaternion.Euler(-Mathf.Clamp(turn.y, -3f, 3f), Mathf.Clamp(turn.x, -4f, 4f) - offset, 0f);
        }
    }

    // Tests run before the gaze is added. This keeps what was on the screen in the last frame.
    [DefaultExecutionOrder(100)]
    public sealed class ShownPose : MonoBehaviour
    {
        public Transform bone;
        public Quaternion head = Quaternion.identity;
        private void LateUpdate() => head = Quaternion.Inverse(transform.rotation) * bone.rotation;
    }
}
#endif
