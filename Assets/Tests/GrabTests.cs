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
    // Picking things up and putting them down, with bare bones instead of a model. Contact and looks are checked separately.
    public sealed class GrabTests : WalkingRoom
    {
        public enum Shape { Book, Cup }
        // The desk stands ahead of Kei. Its front edge is at z = 0.
        private const float DeskHeight = 0.74f;
        private readonly List<ActionResult> outcomes = new List<ActionResult>();
        private readonly List<ActionResult> interruptions = new List<ActionResult>();
        private readonly Dictionary<HumanBodyBones, Transform> bones = new Dictionary<HumanBodyBones, Transform>();
        private ActionExecutor executor;
        private HandMotion hands;
        private BodyLean lean;
        private CharacterMotor motor;
        private Seat seat;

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

            bones.Clear();
            var pose = model.AddComponent<StillBody>();
            Transform Bone(HumanBodyBones name, Transform parent, float x, float y, float z = 0f)
            {
                var bone = new GameObject(name.ToString()).transform;
                bone.SetParent(parent, false);
                bone.localPosition = new Vector3(x, y, z);
                pose.Keep(bone);
                return bones[name] = bone;
            }
            var hips = Bone(HumanBodyBones.Hips, model.transform, 0f, 0.95f);
            var spine = Bone(HumanBodyBones.Spine, hips, 0f, 0.06f);
            var chest = Bone(HumanBodyBones.Chest, spine, 0f, 0.1f);
            for (int side = -1; side <= 1; side += 2)
            {
                bool left = side < 0;
                var leg = Bone(left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg, hips, side * 0.08f, -0.04f);
                leg = Bone(left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg, leg, 0f, -0.42f, 0.01f);
                Bone(left ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot, leg, 0f, -0.41f, -0.01f);
                var arm = Bone(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm, chest, side * 0.125f, 0.18f);
                arm = Bone(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm, arm, side * 0.2f, 0f, -0.002f);
                Bone(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand, arm, side * 0.25f, 0f, 0.002f);
            }
            hands = model.AddComponent<HandMotion>();
            lean = model.GetComponent<BodyLean>();
            motor = actor.GetComponent<CharacterMotor>();
            outcomes.Clear();
            interruptions.Clear();
            executor = actor.AddComponent<ActionExecutor>();
            executor.Completed += outcomes.Add;
            executor.Interrupted += interruptions.Add;
        }

        private void AddDesk() => surface.Add(Box("Desk", new Vector3(0f, DeskHeight * 0.5f, 1f), new Vector3(2.4f, DeskHeight, 2f)));

        private static void Fill(Object target, System.Action<SerializedObject> change)
        {
            var fields = new SerializedObject(target);
            change(fields);
            fields.ApplyModifiedPropertiesWithoutUndo();
        }

        // The pivot is off the middle and turned, as in many models.
        private Grabbable Thing(string id, Shape shape, Vector3 position, float heading = 0f)
        {
            var item = Create(id);
            item.SetActive(false);
            var foot = new GameObject("Foot").transform;
            var size = shape == Shape.Book ? new Vector3(0.2f, 0.03f, 0.22f) : new Vector3(0.1f, 0.11f, 0.1f);
            item.transform.SetPositionAndRotation(position + new Vector3(0.05f, 0.02f, 0.03f), Quaternion.Euler(90f, heading, 20f));
            foot.SetPositionAndRotation(position, Quaternion.Euler(0f, heading, 0f));
            foot.SetParent(item.transform, true);
            Transform Palm(Vector3 place, Vector3 fingers, Vector3 back)
            {
                var palm = new GameObject("Palm").transform;
                palm.SetPositionAndRotation(foot.position + foot.rotation * place, foot.rotation * Quaternion.LookRotation(fingers, back));
                palm.SetParent(foot, true);
                return palm;
            }
            var grips = shape == Shape.Book
                ? Enumerable.Range(0, 4).Select(i => Quaternion.Euler(0f, i * 90f, 0f) * Vector3.forward)
                    .Select(way => (Palm(way * -0.09f + Vector3.up * size.y, way, Vector3.up), GripHand.Either, 0f, 5f)).ToArray()
                : new[]
                {
                    (Palm(new Vector3(-0.03f, 0.05f, -0.052f), Vector3.right, Vector3.back), GripHand.Right, 180f, 0f),
                    (Palm(new Vector3(0.03f, 0.05f, -0.052f), Vector3.left, Vector3.back), GripHand.Left, 180f, 0f)
                };
            var thing = item.AddComponent<Grabbable>();
            Fill(thing, fields =>
            {
                fields.FindProperty("id").stringValue = id;
                fields.FindProperty("foot").objectReferenceValue = foot;
                fields.FindProperty("size").vector3Value = size;
                fields.FindProperty("round").boolValue = shape == Shape.Cup;
                fields.FindProperty("carry").enumValueIndex = (int)(shape == Shape.Cup ? CarryStyle.Upright : CarryStyle.Hanging);
                var list = fields.FindProperty("grips");
                list.arraySize = grips.Length;
                for (int i = 0; i < grips.Length; i++)
                {
                    var grip = list.GetArrayElementAtIndex(i);
                    grip.FindPropertyRelative("palm").objectReferenceValue = grips[i].Item1;
                    grip.FindPropertyRelative("hand").intValue = (int)grips[i].Item2;
                    grip.FindPropertyRelative("spread").floatValue = grips[i].Item3;
                    grip.FindPropertyRelative("tilt").floatValue = grips[i].Item4;
                }
            });
            item.SetActive(true);
            return thing;
        }

        private RestPlace Place(string id, Vector3 position, float width = 0.3f)
        {
            var item = Create(id);
            item.SetActive(false);
            item.transform.position = position;
            var place = item.AddComponent<RestPlace>();
            Fill(place, fields =>
            {
                fields.FindProperty("id").stringValue = id;
                fields.FindProperty("size").vector2Value = new Vector2(width, width);
            });
            item.SetActive(true);
            return place;
        }

        private void AddSeat()
        {
            var sofa = Box("Sofa", new Vector3(-3f, 0.3f, -1f), new Vector3(1.8f, 0.6f, 0.8f));
            surface.Add(sofa);
            var item = new GameObject("Seat");
            item.SetActive(false);
            item.transform.SetParent(sofa.transform, false);
            item.transform.localPosition = new Vector3(0f, -0.3f, -0.1f);
            item.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            var approach = new GameObject("Approach").transform;
            approach.SetParent(item.transform, false);
            approach.localPosition = new Vector3(0f, 0f, 0.75f);
            seat = item.AddComponent<Seat>();
            Fill(seat, fields =>
            {
                fields.FindProperty("id").stringValue = "sofa";
                fields.FindProperty("approach").objectReferenceValue = approach;
                fields.FindProperty("height").floatValue = 0.32f;
            });
            item.SetActive(true);
        }

        private static Vector3 OnDesk(float x, float z = 0.13f) => new Vector3(x, DeskHeight, z);

        private IEnumerator Done(float limit = 25f)
        {
            float end = Time.time + limit;
            while (executor.Busy && Time.time < end) yield return null;
            Assert.IsFalse(executor.Busy, "The action did not finish in time.");
        }

        private IEnumerator Until(HandStage stage, float limit = 25f)
        {
            float end = Time.time + limit;
            while (hands.Stage != stage && Time.time < end) yield return null;
            Assert.AreEqual(stage, hands.Stage);
        }

        private void Ended(string id, ActionStatus status, string reason = null)
        {
            Assert.AreEqual(1, outcomes.Count(o => o.ActionId == id), "Each action has one outcome.");
            var outcome = outcomes.Last(o => o.ActionId == id);
            Assert.AreEqual(status, outcome.Status, outcome.Reason);
            Assert.AreEqual(reason, outcome.Reason);
        }

        private void HandsFree()
        {
            Assert.IsNull(executor.Holding);
            Assert.AreEqual(HandStage.Free, hands.Stage);
            Assert.AreEqual(0f, lean.Angle);
            Assert.IsFalse(motor.Held);
        }

        private IEnumerator Take(string id)
        {
            Assert.AreEqual(ActionStatus.Accepted, executor.PickUp("take " + id, id).Status);
            yield return Done();
            Ended("take " + id, ActionStatus.Succeeded);
        }

        private float FromWrist(Grabbable thing) =>
            Mathf.Min(Vector3.Distance(bones[HumanBodyBones.LeftHand].position, thing.SightPoint), Vector3.Distance(bones[HumanBodyBones.RightHand].position, thing.SightPoint));

        [UnityTest]
        public IEnumerator MovesThingsFromOnePlaceToAnother([Values] Shape shape, [Values(30, 60, 120)] int rate)
        {
            Time.captureDeltaTime = 1f / rate;
            AddDesk();
            yield return null;
            var thing = Thing("thing", shape, OnDesk(-0.5f), 40f);
            var place = Place("place", OnDesk(0.5f));
            var start = thing.Foot;
            var last = start.position;
            float fastest = 0f, sharpest = 0f, before = 0f;
            Assert.AreEqual(ActionStatus.Accepted, executor.PickUp("a", "thing").Status);
            Assert.AreEqual(GrabState.Reserved, thing.State);
            for (int round = 0; round < 2; round++)
            {
                while (executor.Busy)
                {
                    yield return null;
                    if (hands.Stage == HandStage.Reaching) Assert.AreEqual(start.position, thing.Foot.position, "It lies still until it is grasped.");
                    if (!hands.Moving) { last = thing.Foot.position; before = 0f; continue; }
                    float speed = Vector3.Distance(last, thing.Foot.position) * rate;
                    last = thing.Foot.position;
                    fastest = Mathf.Max(fastest, speed);
                    sharpest = Mathf.Max(sharpest, Mathf.Abs(speed - before));
                    before = speed;
                }
                if (round > 0) break;
                Ended("a", ActionStatus.Succeeded);
                Assert.AreSame(thing, executor.Holding);
                Assert.AreEqual(GrabState.Held, thing.State);
                Assert.IsFalse(motor.Held, "Carrying leaves the body to other actions.");
                Assert.AreEqual(0f, lean.Angle);
                Assert.Less(hands.Missed, 0.003f);
                Assert.Greater(thing.Foot.position.y, 0.2f);
                Assert.AreEqual(ActionStatus.Accepted, executor.Place("b", "place").Status);
            }
            Ended("b", ActionStatus.Succeeded);
            Assert.AreEqual(0f, Vector3.Distance(place.Place, thing.Foot.position), 0.0005f);
            Assert.AreEqual(0f, Vector3.Angle(Vector3.up, thing.Foot.rotation * Vector3.up), 0.1f);
            Assert.AreEqual(GrabState.Available, thing.State);
            Assert.Less(fastest, 2.5f);
            Assert.Less(sharpest, 0.006f * rate + 0.35f, "It does not jump into the hand or out of it.");
            HandsFree();
            Assert.IsEmpty(interruptions);
        }

        [UnityTest]
        public IEnumerator RejectsWhatCannotBeTaken()
        {
            AddDesk();
            yield return null;
            var place = walker.Position;
            Thing("near", Shape.Book, OnDesk(0f));
            Thing("far", Shape.Book, OnDesk(0f, 1f));
            Thing("high", Shape.Cup, new Vector3(1f, 2.2f, 0.1f));
            Thing("low", Shape.Book, new Vector3(3f, 0f, -2f));
            var taken = Thing("taken", Shape.Cup, OnDesk(0.6f));
            taken.Reserve(this);
            var picture = Create("picture");
            picture.SetActive(false);
            Fill(picture.AddComponent<SceneObject>(), fields => fields.FindProperty("id").stringValue = "picture");
            picture.SetActive(true);
            foreach (var (id, reason) in new[]
            {
                ("nothing", "UnknownObject"), ("picture", "NotGrabbable"), ("taken", "ObjectTaken"), ("far", "OutOfReach"), ("high", "OutOfReach"), ("low", "OutOfReach")
            })
            {
                var answer = executor.PickUp("a " + id, id);
                Assert.AreEqual(ActionStatus.Rejected, answer.Status, id);
                Assert.AreEqual(reason, answer.Reason, id);
            }
            Assert.AreEqual("NotHolding", executor.Place("b", "near").Reason);
            yield return Wait(0.5f);
            Assert.AreEqual(place, walker.Position);
            Assert.IsEmpty(outcomes);

            walker.MoveTo(new Vector3(2f, 0f, -3f));
            Assert.AreEqual("Moving", executor.PickUp("c", "near").Reason);
            walker.Cancel();
            yield return Finish();
            hands.enabled = false;
            Assert.AreEqual("MotionMissing", executor.PickUp("d", "near").Reason);
            hands.enabled = true;
            yield return Take("near");
            Assert.AreEqual("HandsFull", executor.PickUp("e", "far").Reason);
        }

        [UnityTest]
        public IEnumerator RejectsPlacesWhereItCannotStand()
        {
            AddDesk();
            yield return null;
            Thing("book", Shape.Book, OnDesk(0f));
            Thing("cup", Shape.Cup, OnDesk(0.62f));
            yield return Take("book");
            Place("occupied", OnDesk(0.6f));
            Place("small", OnDesk(-0.6f), 0.15f);
            Place("tilted", OnDesk(-0.6f)).transform.rotation = Quaternion.Euler(20f, 0f, 0f);
            Place("far", OnDesk(-0.6f, 1f));
            Place("walled", OnDesk(-1f));
            Box("Wall", OnDesk(-1f) + Vector3.up * 0.05f, Vector3.one * 0.1f);
            foreach (var (id, reason) in new[]
            {
                ("nowhere", "UnknownPlace"), ("occupied", "PlaceBlocked"), ("walled", "PlaceBlocked"), ("small", "UnsuitablePlace"), ("tilted", "UnsuitablePlace"), ("far", "OutOfReach")
            })
            {
                var answer = executor.Place("a " + id, id);
                Assert.AreEqual(ActionStatus.Rejected, answer.Status, id);
                Assert.AreEqual(reason, answer.Reason, id);
            }
            Assert.IsNotNull(executor.Holding);
        }

        [UnityTest]
        public IEnumerator GivesUpWhenItMovesOrVanishesOnTheWay([Values] bool vanishes)
        {
            AddDesk();
            yield return null;
            var thing = Thing("thing", Shape.Book, OnDesk(0f));
            executor.PickUp("a", "thing");
            yield return Wait(1f);
            Assert.IsTrue(walker.Active);
            if (vanishes) thing.gameObject.SetActive(false);
            else thing.transform.position += Vector3.right * 0.2f;
            yield return Done(3f);
            Ended("a", ActionStatus.Failed, vanishes ? "ObjectGone" : "ObjectMoved");
            Assert.AreEqual(GrabState.Available, thing.State);
            yield return Finish();
            HandsFree();
        }

        [UnityTest]
        public IEnumerator PullsTheHandBackWhenItMoves()
        {
            AddDesk();
            yield return null;
            var thing = Thing("thing", Shape.Cup, OnDesk(0f));
            executor.PickUp("a", "thing");
            yield return Until(HandStage.Reaching);
            yield return Wait(0.8f);
            Assert.Greater(lean.Angle, 0f);
            thing.transform.position += Vector3.right * 0.1f;
            var moved = thing.Foot.position;
            yield return Done(4f);
            Ended("a", ActionStatus.Failed, "ObjectMoved");
            Assert.AreEqual(moved, thing.Foot.position);
            HandsFree();
            // The next try goes to where it is now.
            yield return Take("thing");
        }

        [UnityTest]
        public IEnumerator CanBeCancelledUntilTheFingersClose()
        {
            AddDesk();
            yield return null;
            var thing = Thing("thing", Shape.Book, OnDesk(0f));
            var start = thing.Foot.position;
            executor.PickUp("a", "thing");
            yield return Wait(1f);
            Assert.IsTrue(executor.Cancel());
            yield return Done();
            Ended("a", ActionStatus.Cancelled);
            yield return Finish();

            executor.PickUp("b", "thing");
            yield return Until(HandStage.Reaching);
            yield return Wait(0.7f);
            Assert.IsTrue(executor.Cancel());
            Assert.IsFalse(executor.Cancel());
            yield return Done();
            Ended("b", ActionStatus.Cancelled);
            Assert.AreEqual(start, thing.Foot.position);
            Assert.AreEqual(GrabState.Available, thing.State);
            HandsFree();

            executor.PickUp("c", "thing");
            yield return Until(HandStage.Lifting);
            Assert.IsFalse(executor.Cancel());
            yield return Done();
            Ended("c", ActionStatus.Succeeded);
        }

        [UnityTest]
        public IEnumerator KeepsTheThingWhenThePlaceIsTaken([Values] bool onTheWay)
        {
            AddDesk();
            yield return null;
            var thing = Thing("thing", Shape.Book, OnDesk(-0.5f));
            var place = Place("place", OnDesk(0.5f));
            yield return Take("thing");
            executor.Place("a", "place");
            if (onTheWay) yield return Wait(0.5f);
            else
            {
                yield return Until(HandStage.Lowering);
                yield return Wait(0.6f);
            }
            var other = Thing("other", Shape.Cup, place.Place);
            yield return Done();
            Ended("a", ActionStatus.Failed, "PlaceBlocked");
            Assert.AreSame(thing, executor.Holding);
            Assert.AreEqual(HandStage.Holding, hands.Stage);
            Assert.AreEqual(0f, lean.Angle);
            Assert.IsFalse(motor.Held);
            other.gameObject.SetActive(false);
            Assert.AreEqual(ActionStatus.Accepted, executor.Place("b", "place").Status);
            yield return Done();
            Ended("b", ActionStatus.Succeeded);
            Assert.IsEmpty(interruptions);
        }

        [UnityTest]
        public IEnumerator CarriesItThroughOtherActions([Values] Shape shape)
        {
            AddDesk();
            AddSeat();
            yield return null;
            var thing = Thing("thing", shape, OnDesk(0f));
            Place("place", OnDesk(0.5f));
            yield return Take("thing");
            Assert.AreEqual(ActionStatus.Accepted, executor.Sit("sit", "sofa").Status);
            while (executor.Busy)
            {
                yield return null;
                Assert.Less(FromWrist(thing), 0.2f, "It stays in the hand.");
            }
            Ended("sit", ActionStatus.Succeeded);
            yield return Wait(1.5f);
            Assert.AreSame(thing, executor.Holding);
            Assert.AreEqual("NotStanding", executor.Place("a", "place").Reason);
            executor.Stand("stand");
            yield return Done();
            Ended("stand", ActionStatus.Succeeded);
            Assert.AreEqual(ActionStatus.Accepted, executor.Place("b", "place").Status);
            yield return Done();
            Ended("b", ActionStatus.Succeeded);
            Assert.IsEmpty(interruptions);
        }

        [UnityTest]
        public IEnumerator ReportsWhenTheThingInHerHandIsGone([Values] bool destroyed)
        {
            AddDesk();
            yield return null;
            var thing = Thing("thing", Shape.Cup, OnDesk(0f));
            Thing("next", Shape.Book, OnDesk(0.5f));
            yield return Take("thing");
            if (destroyed) Object.DestroyImmediate(thing.gameObject);
            else thing.gameObject.SetActive(false);
            yield return Wait(2f);
            Assert.AreEqual(1, interruptions.Count);
            Assert.AreEqual("take thing", interruptions[0].ActionId);
            Assert.AreEqual("ObjectGone", interruptions[0].Reason);
            HandsFree();
            yield return Take("next");
        }

        [UnityTest]
        public IEnumerator SwitchingOffLeavesNothingInTheAir()
        {
            AddDesk();
            yield return null;
            var thing = Thing("thing", Shape.Book, OnDesk(0f));
            var start = thing.Foot.position;
            executor.PickUp("a", "thing");
            yield return Until(HandStage.Reaching);
            executor.enabled = false;
            yield return Wait(2f);
            HandsFree();
            executor.enabled = true;
            yield return null;
            Ended("a", ActionStatus.Cancelled);
            yield return Take("thing");
            hands.enabled = false;
            yield return null;
            Assert.AreEqual(0f, Vector3.Distance(start, thing.Foot.position), 0.001f, "It goes back to where it was taken.");
            Assert.AreEqual(GrabState.Available, thing.State);
            Assert.AreEqual("Disabled", interruptions.Single().Reason);
            HandsFree();
        }

        [UnityTest]
        public IEnumerator HoldsWideThingsWithBothHands()
        {
            AddDesk();
            yield return null;
            var thing = Thing("thing", Shape.Cup, OnDesk(0f));
            thing.gameObject.SetActive(false);
            var helper = new GameObject("Helper").transform;
            helper.SetPositionAndRotation(thing.Foot.position + new Vector3(-0.052f, 0.05f, 0f), Quaternion.LookRotation(Vector3.forward, Vector3.left));
            helper.SetParent(thing.transform, true);
            Fill(thing, fields =>
            {
                var list = fields.FindProperty("grips");
                list.arraySize = 1;
                var palm = (Transform)list.GetArrayElementAtIndex(0).FindPropertyRelative("palm").objectReferenceValue;
                palm.SetPositionAndRotation(thing.Foot.position + new Vector3(0.052f, 0.05f, 0f), Quaternion.LookRotation(Vector3.forward, Vector3.right));
                list.GetArrayElementAtIndex(0).FindPropertyRelative("spread").floatValue = 0f;
                list.GetArrayElementAtIndex(0).FindPropertyRelative("helper").objectReferenceValue = helper;
            });
            thing.gameObject.SetActive(true);
            yield return Take("thing");
            yield return null;
            Assert.Less(Vector3.Distance(bones[HumanBodyBones.LeftHand].position, helper.position), 0.07f);
            Assert.Less(Vector3.Distance(bones[HumanBodyBones.RightHand].position, thing.Grips[0].palm.position), 0.07f);
        }
    }

    // Puts the bones back before each frame, as a clip does.
    [DefaultExecutionOrder(-100)]
    public sealed class StillBody : MonoBehaviour
    {
        private readonly List<(Transform bone, Vector3 place, Quaternion turn)> bones = new List<(Transform, Vector3, Quaternion)>();
        public void Keep(Transform bone) => bones.Add((bone, bone.localPosition, bone.localRotation));

        private void LateUpdate()
        {
            foreach (var (bone, place, turn) in bones)
            {
                bone.localPosition = place;
                bone.localRotation = turn;
            }
        }
    }
}
#endif
