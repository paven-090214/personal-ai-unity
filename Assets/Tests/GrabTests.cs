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
    public sealed partial class GrabTests : WalkingRoom
    {
        // The last two are held as in the office: under an edge, and by a handle.
        public enum Shape { Book, Cup, Flat, Mug }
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
                var arm = Bone(left ? HumanBodyBones.LeftShoulder : HumanBodyBones.RightShoulder, chest, side * 0.03f, 0.18f);
                arm = Bone(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm, arm, side * 0.095f, 0f);
                arm = Bone(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm, arm, side * 0.2f, 0f, -0.002f);
                var hand = Bone(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand, arm, side * 0.25f, 0f, 0.002f);
                if (!TestContext.CurrentContext.Test.Name.StartsWith("Fingers")) continue;
                // The fingers of Kei in millimetres: ahead of the wrist, up, and towards the thumb.
                for (int finger = 0; finger < 5; finger++)
                {
                    var parent = hand;
                    var before = Vector3.zero;
                    for (int joint = 0; joint < 3; joint++)
                    {
                        var at = Joints[finger * 3 + joint] * 0.001f;
                        var name = (left ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal) + finger * 3 + joint;
                        parent = Bone(name, parent, side * (at.x - before.x), at.y - before.y, at.z - before.z);
                        before = at;
                    }
                }
            }
            if (NeedsEyes) AddEyes(model, pose, chest, hips);
            hands = model.AddComponent<HandMotion>();
            desk = NeedsEyes ? model.AddComponent<DeskMotion>() : null;
            lean = model.GetComponent<BodyLean>();
            motor = actor.GetComponent<CharacterMotor>();
            outcomes.Clear();
            interruptions.Clear();
            executor = actor.AddComponent<ActionExecutor>();
            executor.Completed += outcomes.Add;
            executor.Interrupted += interruptions.Add;
        }

        private static readonly Vector3[] Joints =
        {
            new Vector3(5f, 0f, 12f), new Vector3(29f, -12f, 35f), new Vector3(51f, -23f, 54f),
            new Vector3(59f, -1f, 14f), new Vector3(87f, 0f, 15f), new Vector3(108f, 0f, 16f),
            new Vector3(62f, 0f, 0f), new Vector3(94f, 1f, 0f), new Vector3(119f, 1f, -1f),
            new Vector3(57f, 0f, -15f), new Vector3(88f, 0f, -16f), new Vector3(110f, 1f, -18f),
            new Vector3(54f, -1f, -28f), new Vector3(80f, 0f, -30f), new Vector3(97f, 1f, -32f)
        };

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
            bool flat = shape == Shape.Book || shape == Shape.Flat;
            // Its handle points towards Kei.
            if (shape == Shape.Mug) heading += 180f;
            var size = flat ? new Vector3(0.2f, 0.03f, 0.22f) : new Vector3(0.104f, 0.109f, 0.104f);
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
            Grip[] Edges() => Enumerable.Range(0, 4).Select(i =>
            {
                var way = Quaternion.Euler(0f, i * 90f, 0f) * Vector3.forward;
                float half = i % 2 == 0 ? size.z * 0.5f : size.x * 0.5f;
                return shape == Shape.Book ? new Grip { palm = Palm(way * -0.09f + Vector3.up * size.y, way, Vector3.up), hand = GripHand.Either, slope = 45f, tilt = 5f } :
                    new Grip
                    {
                        kind = GripKind.Edge, palm = Palm(way * (-half - 0.04f) + Vector3.up * 0.0045f, way, Vector3.down),
                        thumb = Palm(way * (-half + 0.014f) + Vector3.up * size.y, way, Vector3.up), hand = GripHand.Either, slope = 45f, tilt = 8f, slide = 0.063f
                    };
            }).ToArray();
            var handle = new GameObject("Handle").transform;
            handle.position = foot.position + foot.rotation * new Vector3(0f, 0.062f, 0.0755f);
            handle.SetParent(foot, true);
            Grip Round(float side) => shape == Shape.Cup
                ? new Grip { palm = Palm(new Vector3(-side * 0.03f, 0.05f, -0.052f), Vector3.right * side, Vector3.back), spread = 180f, slope = 30f }
                : new Grip
                {
                    kind = GripKind.Handle, palm = Palm(new Vector3(-side * 0.021f, 0.0575f, 0.096f), Vector3.back, Vector3.left * side),
                    thumb = Palm(new Vector3(-side * 0.002f, 0.0905f, 0.0695f), Vector3.back, new Vector3(0f, 0.85f, 0.5f)), middle = handle, spread = 15f, slope = 30f, slide = 0.05f
                };
            var grips = flat ? Edges() : new[] { Round(1f), Round(-1f) };
            if (!flat)
            {
                grips[0].hand = GripHand.Right;
                grips[1].hand = GripHand.Left;
            }
            var thing = item.AddComponent<Grabbable>();
            Fill(thing, fields =>
            {
                fields.FindProperty("id").stringValue = id;
                fields.FindProperty("foot").objectReferenceValue = foot;
                fields.FindProperty("size").vector3Value = size;
                fields.FindProperty("round").boolValue = !flat;
                fields.FindProperty("carry").enumValueIndex = (int)(flat ? CarryStyle.Hanging : CarryStyle.Upright);
                var list = fields.FindProperty("grips");
                list.arraySize = grips.Length;
                for (int i = 0; i < grips.Length; i++)
                {
                    var grip = list.GetArrayElementAtIndex(i);
                    grip.FindPropertyRelative("kind").enumValueIndex = (int)grips[i].kind;
                    grip.FindPropertyRelative("palm").objectReferenceValue = grips[i].palm;
                    grip.FindPropertyRelative("thumb").objectReferenceValue = grips[i].thumb;
                    grip.FindPropertyRelative("middle").objectReferenceValue = grips[i].middle;
                    grip.FindPropertyRelative("hand").intValue = (int)grips[i].hand;
                    grip.FindPropertyRelative("spread").floatValue = grips[i].spread;
                    grip.FindPropertyRelative("slope").floatValue = grips[i].slope;
                    grip.FindPropertyRelative("tilt").floatValue = grips[i].tilt;
                    grip.FindPropertyRelative("slide").floatValue = grips[i].slide;
                }
                if (shape != Shape.Mug) return;
                list = fields.FindProperty("bars");
                list.arraySize = 1;
                list.GetArrayElementAtIndex(0).FindPropertyRelative("radius").floatValue = 0.0058f;
                var points = list.GetArrayElementAtIndex(0).FindPropertyRelative("points");
                var bar = new[] { new Vector2(0.088f, 0.053f), new Vector2(0.0855f, 0.064f), new Vector2(0.0785f, 0.0725f), new Vector2(0.062f, 0.0755f), new Vector2(0.049f, 0.072f), new Vector2(0.034f, 0.052f) };
                points.arraySize = bar.Length;
                for (int i = 0; i < bar.Length; i++) points.GetArrayElementAtIndex(i).vector3Value = new Vector3(0f, bar[i].x, bar[i].y);
            });
            item.SetActive(true);
            return thing;
        }

        private RestPlace Place(string id, Vector3 position, float width = 0.23f, float depth = 0f)
        {
            var item = Create(id);
            item.SetActive(false);
            item.transform.position = position;
            var place = item.AddComponent<RestPlace>();
            Fill(place, fields =>
            {
                fields.FindProperty("id").stringValue = id;
                fields.FindProperty("size").vector2Value = new Vector2(width, depth > 0f ? depth : width);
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

        // The arm comes back a little later than the outcome.
        private IEnumerator Settled()
        {
            float end = Time.time + 1f;
            while (!hands.Idle && Time.time < end) yield return null;
            yield return null;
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
                    float speed = Vector3.Distance(last, thing.Foot.position) * rate;
                    last = thing.Foot.position;
                    // Until the hand sets off, it goes as fast as she walks.
                    if (!hands.Moving) { before = speed; continue; }
                    fastest = Mathf.Max(fastest, speed);
                    sharpest = Mathf.Max(sharpest, Mathf.Abs(speed - before));
                    before = speed;
                }
                if (round > 0) break;
                Ended("a", ActionStatus.Succeeded);
                Assert.AreSame(thing, executor.Holding);
                Assert.AreEqual(GrabState.Held, thing.State);
                Assert.IsFalse(motor.Held, "Carrying leaves the body to other actions.");
                yield return Settled();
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
            yield return Settled();
            HandsFree();
            Assert.IsEmpty(interruptions);
        }

        // From the side, from the front and from behind: she faces the desk while she still walks, and the hand sets off before
        // she stands.
        [UnityTest]
        public IEnumerator FacesTheThingBeforeSheStands([Values(-2f, 0f, 2f)] float from, [Values(0f, 90f, 180f)] float heading)
        {
            AddDesk();
            yield return null;
            walker.MoveTo(new Vector3(from, 0f, -2.2f), heading);
            yield return Finish();
            Thing("thing", Shape.Cup, OnDesk(0f));
            executor.PickUp("a", "thing");
            float still = 0f, turned = 0f, last = walker.Heading;
            bool early = false;
            while (hands.Stage != HandStage.Grasping && executor.Busy)
            {
                yield return null;
                bool close = Mathf.Abs(walker.Position.x) < 0.6f && walker.Position.z > -0.6f;
                if (close && walker.Speed < 0.02f)
                {
                    still += Time.deltaTime;
                    turned += Mathf.Abs(Mathf.DeltaAngle(last, walker.Heading));
                }
                last = walker.Heading;
                early |= hands.Stage == HandStage.Reaching && walker.Active;
            }
            yield return Done();
            Ended("a", ActionStatus.Succeeded);
            Assert.Less(turned, 5f, "She turns while she walks, not after she has arrived.");
            Assert.Less(still, 1.6f, "She does not stop before the hand sets off.");
            Assert.IsTrue(early, "The hand sets off during the last step.");
        }

        // Frames of very different length, and every place from which she may come.
        [UnityTest]
        public IEnumerator GetsThereFromEverywhereWithUnevenFrames([Values(1, 2, 3, 4)] int seed)
        {
            var random = new System.Random(seed);
            AddDesk();
            yield return null;
            Thing("thing", Shape.Book, OnDesk(-0.4f), 15f);
            Place("place", OnDesk(-0.4f));
            for (int round = 0; round < 3; round++)
            {
                walker.MoveTo(new Vector3((float)random.NextDouble() * 4f - 2f, 0f, -0.6f - (float)random.NextDouble() * 2f), (float)random.NextDouble() * 360f);
                while (walker.Active) yield return Uneven(random);
                foreach (bool pick in new[] { true, false })
                {
                    string id = (pick ? "pick" : "place") + round;
                    var answer = pick ? executor.PickUp(id, "thing") : executor.Place(id, "place");
                    Assert.AreEqual(ActionStatus.Accepted, answer.Status, answer.Reason);
                    while (executor.Busy) yield return Uneven(random);
                    Ended(id, ActionStatus.Succeeded);
                }
            }
        }

        private static object Uneven(System.Random random)
        {
            Time.captureDeltaTime = 0.002f + (float)random.NextDouble() * 0.03f;
            return null;
        }

        // The thumb and the fingers have hold of it from both sides, a cup stays upright, and nothing is turned with a jerk.
        [UnityTest]
        public IEnumerator FingersHoldIt([Values(Shape.Flat, Shape.Mug)] Shape shape)
        {
            AddDesk();
            yield return null;
            var thing = Thing("thing", shape, OnDesk(-0.4f));
            var place = Place("place", OnDesk(0.4f));
            float tipped = 0f, turned = 0f;
            var last = thing.Foot.rotation;
            for (int round = 0; round < 2; round++)
            {
                if (round == 0) executor.PickUp("a", "thing");
                else executor.Place("b", "place");
                bool raised = false;
                while (executor.Busy)
                {
                    yield return null;
                    var foot = thing.Foot;
                    tipped = Mathf.Max(tipped, Vector3.Angle(Vector3.up, foot.rotation * Vector3.up));
                    turned = Mathf.Max(turned, Quaternion.Angle(last, foot.rotation) / Time.deltaTime);
                    last = foot.rotation;
                    if (hands.Stage == HandStage.Releasing) raised |= Vector3.Angle(Vector3.up, foot.rotation * Vector3.up) > 3f;
                }
                Ended(round == 0 ? "a" : "b", ActionStatus.Succeeded);
                if (round == 1)
                {
                    Assert.AreEqual(shape == Shape.Flat, raised, "The far edge comes down first.");
                    break;
                }
                yield return Settled();
                bool left = Vector3.Distance(bones[HumanBodyBones.LeftHand].position, thing.SightPoint) < Vector3.Distance(bones[HumanBodyBones.RightHand].position, thing.SightPoint);
                // Where the last two parts are nearest to it, seen from the foot. The fingers are only in place once the frame is done.
                Vector3 Pad(HumanBodyBones bone)
                {
                    Vector3 last = bones[bone].position, before = bones[bone - 1].position;
                    return Enumerable.Range(0, 11).Select(i => Quaternion.Inverse(thing.Foot.rotation) * (Vector3.LerpUnclamped(before, last, i * 0.15f) - thing.Foot.position))
                        .OrderBy(thing.Distance).First();
                }
                Vector3 thumb = Vector3.zero, finger = Vector3.zero;
                var look = Create("Look").AddComponent<AfterAll>();
                look.Done = () =>
                {
                    thumb = Pad(left ? HumanBodyBones.LeftThumbDistal : HumanBodyBones.RightThumbDistal);
                    finger = Pad(left ? HumanBodyBones.LeftMiddleDistal : HumanBodyBones.RightMiddleDistal);
                };
                yield return null;
                yield return null;
                look.Done = null;
                // The bones run through the middle of the fingers, which are about 14 mm thick.
                Assert.That(thing.Distance(thumb), Is.InRange(0.002f, 0.013f));
                Assert.That(thing.Distance(finger), Is.InRange(0.002f, 0.013f));
                Assert.Greater(thumb.y, shape == Shape.Flat ? thing.Size.y : 0.08f, "The thumb is on top.");
                Assert.Less(finger.y, shape == Shape.Flat ? 0f : 0.08f);
                Assert.Less(turned, 330f);
            }
            if (shape == Shape.Mug) Assert.Less(tipped, 2f);
            Assert.AreEqual(0f, Vector3.Distance(place.Place, thing.Foot.position), 0.0005f);
        }

        // Another cup stands between the one she holds and its new place.
        [UnityTest]
        public IEnumerator CarriesItPastOtherThings([Values(-0.25f, -0.2f, 0.2f, 0.25f)] float to)
        {
            AddDesk();
            yield return null;
            var thing = Thing("thing", Shape.Mug, OnDesk(0f));
            var other = Thing("other", Shape.Mug, OnDesk(to));
            Place("place", OnDesk(to * 2.1f));
            var rest = other.Foot;
            yield return Take("thing");
            yield return Settled();
            float least = 1f;
            Assert.AreEqual(ActionStatus.Accepted, executor.Place("b", "place").Status);
            while (executor.Busy)
            {
                yield return null;
                least = Mathf.Min(least, thing.Gap(other, thing.Foot, out _));
            }
            Ended("b", ActionStatus.Succeeded);
            Assert.Greater(least, 0.003f);
            Assert.AreEqual(0f, Vector3.Distance(rest.position, other.Foot.position));
        }

        // The palm is where it should be, but nothing is between the fingers.
        [UnityTest]
        public IEnumerator FingersThatMissItLeaveItThere()
        {
            AddDesk();
            yield return null;
            var thing = Thing("thing", Shape.Flat, OnDesk(0f));
            foreach (var grip in thing.Grips) grip.palm.position += Vector3.up * 0.12f;
            var before = thing.Foot;
            Assert.AreEqual(ActionStatus.Accepted, executor.PickUp("a", "thing").Status);
            yield return Done();
            Ended("a", ActionStatus.Failed, "NotHeld");
            Assert.AreEqual(0f, Vector3.Distance(before.position, thing.Foot.position), 0.0005f);
            Assert.AreEqual(GrabState.Available, thing.State);
            yield return Settled();
            HandsFree();
        }

        // A higher thing needs less of the back, and nothing on a desk needs a deep bow. The knees only give way a little.
        [UnityTest]
        public IEnumerator BendsOnlyAsFarAsNeeded()
        {
            AddDesk();
            yield return null;
            Thing("low", Shape.Cup, OnDesk(-0.5f));
            surface.Add(Box("Shelf", new Vector3(0.6f, 0.95f, 0.3f), new Vector3(0.6f, 0.02f, 0.5f)));
            Thing("high", Shape.Cup, new Vector3(0.6f, 0.96f, 0.13f));
            var largest = new Dictionary<string, float>();
            float tall = bones[HumanBodyBones.Hips].position.y, lowest = tall;
            foreach (string id in new[] { "high", "low" })
            {
                executor.PickUp(id, id);
                largest[id] = 0f;
                while (executor.Busy)
                {
                    yield return null;
                    largest[id] = Mathf.Max(largest[id], lean.Angle);
                    lowest = Mathf.Min(lowest, bones[HumanBodyBones.Hips].position.y);
                }
                Ended(id, ActionStatus.Succeeded);
                if (id == "low") break;
                yield return Settled();
                Place("back", new Vector3(0.6f, 0.96f, 0.13f));
                executor.Place("back", "back");
                yield return Done();
                Ended("back", ActionStatus.Succeeded);
                yield return Settled();
            }
            Assert.Less(largest["high"], largest["low"] + 0.1f);
            Assert.Less(largest["high"], 12f);
            Assert.Less(largest["low"], 32f);
            Assert.Less(tall - lowest, 0.1f);
        }

        // The hand only goes up as far as something in its way needs.
        [UnityTest]
        public IEnumerator TheHandGoesUpOnlyWhereSomethingIsInItsWay()
        {
            AddDesk();
            yield return null;
            Thing("cup", Shape.Cup, OnDesk(0f));
            var before = walker.Position;
            executor.PickUp("free", "cup");
            while (executor.Busy && hands.Stage != HandStage.Grasping) yield return null;
            float free = hands.Uses.Lift;
            yield return Done();
            Ended("free", ActionStatus.Succeeded);
            yield return Settled();
            Place("back", OnDesk(0f));
            executor.Place("back", "back");
            yield return Done();
            Ended("back", ActionStatus.Succeeded);
            walker.MoveTo(before);
            while (walker.Active) yield return null;
            Box("Rim", new Vector3(0f, DeskHeight + 0.05f, 0.03f), new Vector3(1.6f, 0.1f, 0.01f));
            Physics.SyncTransforms();
            executor.PickUp("behind", "cup");
            while (executor.Busy && hands.Stage != HandStage.Grasping) yield return null;
            float behind = hands.Uses.Lift;
            yield return Done();
            Ended("behind", ActionStatus.Succeeded);
            Assert.Less(free, 0.6f);
            Assert.Greater(behind, free + 0.2f);
        }

        // A hand may well get in where it does not come out again with the thing.
        [UnityTest]
        public IEnumerator LeavesAThingThatCannotBeLiftedOut()
        {
            AddDesk();
            yield return null;
            Thing("book", Shape.Flat, OnDesk(0f, 0.2f));
            // A board as low as a flat hand needs it, and wider than she can reach round.
            Box("Board", new Vector3(0f, DeskHeight + 0.075f, 0.65f), new Vector3(2.4f, 0.01f, 1.1f));
            Physics.SyncTransforms();
            executor.PickUp("under", "book");
            yield return Done();
            Ended("under", ActionStatus.Failed, "PathBlocked");
            Assert.AreEqual(GrabState.Available, Grabbable.Find("book").State);
        }

        // Something stands in her way when she gets there, but not from everywhere. She takes the hand back and uses the
        // other one, or goes round it.
        [UnityTest]
        public IEnumerator TriesAnotherWayWhenItIsBlockedThere([Values(false, true)] bool cancelled)
        {
            AddDesk();
            yield return null;
            var cup = Thing("cup", Shape.Cup, OnDesk(0f));
            Assert.AreEqual(ActionStatus.Accepted, executor.PickUp("a", "cup").Status);
            yield return Until(HandStage.Reaching);
            var way = Quaternion.Euler(0f, executor.transform.eulerAngles.y, 0f);
            var post = Box("Post", cup.Foot.position + way * new Vector3(0f, 0.3f, -0.14f), new Vector3(0.12f, 0.6f, 0.01f));
            post.transform.rotation = way;
            Physics.SyncTransforms();
            yield return Until(HandStage.Withdrawing);
            var before = executor.transform.position;
            bool left = hands.Uses.Left;
            Assert.IsTrue(executor.Busy);
            if (cancelled)
            {
                Assert.IsTrue(executor.Cancel());
                yield return Done();
                Ended("a", ActionStatus.Cancelled);
                yield return Settled();
                HandsFree();
                Assert.AreEqual(GrabState.Available, cup.State);
                yield break;
            }
            yield return Done();
            Ended("a", ActionStatus.Succeeded);
            Assert.AreSame(cup, executor.Holding);
            Assert.IsTrue(hands.Uses.Left != left || Vector3.Distance(before, executor.transform.position) > 0.1f, "The other hand, or another place.");
        }

        // The way was free when she set off. She looks at it again where she stands.
        [UnityTest]
        public IEnumerator LooksAtTheWayAgainOnceSheStands([Values(false, true)] bool closed)
        {
            AddDesk();
            yield return null;
            Thing("cup", Shape.Cup, OnDesk(0f));
            Assert.AreEqual(ActionStatus.Accepted, executor.PickUp("a", "cup").Status);
            yield return Until(HandStage.Reaching);
            float before = hands.Uses.Lift;
            Assert.IsFalse(motor.Held, "She still takes her last step.");
            Box("Rim", new Vector3(0f, DeskHeight + 0.025f, 0.03f), new Vector3(2.4f, 0.05f, 0.01f));
            if (closed) Box("Lid", new Vector3(0f, DeskHeight + 0.15f, 0.13f), new Vector3(2.4f, 0.01f, 0.3f));
            Physics.SyncTransforms();
            while (!motor.Held && executor.Busy) yield return null;
            float after = hands.Uses.Lift;
            yield return Done();
            if (closed)
            {
                Ended("a", ActionStatus.Failed, "PathBlocked");
                yield return Settled();
                HandsFree();
                Assert.AreEqual(GrabState.Available, Grabbable.Find("cup").State);
                yield break;
            }
            Ended("a", ActionStatus.Succeeded);
            Assert.Less(before, 0.6f);
            Assert.Greater(after, before);
        }

        // Whatever the line looks like, the hand is never faster on one part of it than on another.
        [Test]
        public void TheHandGoesEvenlyAlongItsWay([Values(0f, 0.5f, 1f)] float lift, [Values(GripKind.Edge, GripKind.Handle, GripKind.Round)] GripKind kind, [Values(0.7f, 0.9f, 1.2f)] float height)
        {
            var near = new Vector3(0.17f, 0.8f, 0.04f);
            var far = new Pose(new Vector3(0.1f, height, 0.4f), Quaternion.Euler(20f, -10f, 0f));
            const int parts = 20, fine = 50;
            float length = ReachPath.Length(near, far, kind, lift);
            Assert.GreaterOrEqual(length, Vector3.Distance(near, far.position) - 0.001f);
            var last = ReachPath.At(near, far, 0f, kind, lift);
            Assert.Less(Vector3.Distance(near, last), 0.0001f);
            for (int i = 1; i <= parts; i++)
            {
                float gone = 0f;
                for (int j = 1; j <= fine; j++)
                {
                    var next = ReachPath.At(near, far, (i - 1f + j / (float)fine) / parts, kind, lift);
                    gone += Vector3.Distance(last, next);
                    last = next;
                }
                Assert.AreEqual(length / parts, gone, length / parts * 0.15f, $"part {i}");
            }
            Assert.Less(Vector3.Distance(far.position, last), 0.0001f);
        }

        // She may stand closer to a desk than she walks past it, but only to use something there.
        [UnityTest]
        public IEnumerator StandsCloseOnlyToUseSomething()
        {
            AddDesk();
            yield return null;
            Thing("thing", Shape.Book, OnDesk(0f));
            yield return Take("thing");
            Assert.Greater(walker.Position.z, -0.36f, "Close enough not to bow.");
            Assert.Less(walker.Position.z, -0.19f);
            walker.MoveTo(new Vector3(1.6f, 0f, -0.45f));
            float closest = -10f;
            while (walker.Active)
            {
                yield return null;
                if (walker.Position.x > 0.7f) closest = Mathf.Max(closest, walker.Position.z);
            }
            Assert.AreEqual(MoveState.Arrived, walker.LastResult);
            Assert.Less(closest, -0.36f, "Then she keeps her usual distance.");
            // The same place is out of reach for an ordinary walk.
            walker.MoveTo(new Vector3(0f, 0f, -0.25f));
            yield return Finish();
            Assert.Less(walker.Position.z, -0.36f);
        }

        // From a place next to it she steps to the side instead of walking a round.
        [UnityTest]
        public IEnumerator StepsAsideForAFewCentimetres()
        {
            AddDesk();
            yield return null;
            Thing("thing", Shape.Book, OnDesk(0f));
            Place("beside", OnDesk(0.4f));
            yield return Take("thing");
            yield return Settled();
            float heading = walker.Heading, away = 0f, began = Time.time;
            executor.Place("b", "beside");
            while (executor.Busy)
            {
                yield return null;
                away = Mathf.Max(away, Mathf.Abs(Mathf.DeltaAngle(heading, walker.Heading)));
            }
            Ended("b", ActionStatus.Succeeded);
            Assert.Less(away, 60f);
            Assert.Less(Time.time - began, 5f);
        }

        // Something above the thing leaves no way for the arm.
        [UnityTest]
        public IEnumerator FindsNoWayThroughFurniture()
        {
            AddDesk();
            yield return null;
            Thing("thing", Shape.Book, OnDesk(0f));
            Box("Lid", OnDesk(0f, 0.2f) + Vector3.up * 0.075f, new Vector3(0.8f, 0.03f, 0.4f));
            yield return null;
            var before = walker.Position;
            executor.PickUp("a", "thing");
            yield return Done();
            Ended("a", ActionStatus.Failed, "PathBlocked");
            Assert.AreEqual(before, walker.Position, "She finds out before she sets off.");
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
                ("nothing", "UnknownObject"), ("picture", "NotGrabbable"), ("taken", "ObjectTaken")
            })
            {
                var answer = executor.PickUp("a " + id, id);
                Assert.AreEqual(ActionStatus.Rejected, answer.Status, id);
                Assert.AreEqual(reason, answer.Reason, id);
            }
            Assert.AreEqual("NotHolding", executor.Place("b", "near").Reason);
            yield return Wait(0.5f);
            Assert.IsEmpty(outcomes);
            // Whether her hands get there takes a moment to find out.
            foreach (string id in new[] { "far", "high", "low" })
            {
                Assert.AreEqual(ActionStatus.Accepted, executor.PickUp("a " + id, id).Status);
                yield return Done();
                Ended("a " + id, ActionStatus.Failed, "OutOfReach");
                Assert.AreEqual(GrabState.Available, Grabbable.Find(id).State);
            }
            Assert.AreEqual(place, walker.Position);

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
                ("occupied", "PlaceBlocked"), ("walled", "PlaceBlocked"), ("small", "UnsuitablePlace"), ("tilted", "UnsuitablePlace"), ("far", "OutOfReach")
            })
            {
                executor.Place("a " + id, id);
                yield return Done();
                Ended("a " + id, ActionStatus.Failed, reason);
            }
            Assert.AreEqual("UnknownPlace", executor.Place("b", "nowhere").Reason);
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
            yield return Settled();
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
            yield return Settled();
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
            yield return Settled();
            HandsFree();

            executor.PickUp("c", "thing");
            yield return Until(HandStage.Lifting);
            Assert.IsFalse(executor.Cancel());
            yield return Done();
            Ended("c", ActionStatus.Succeeded);
        }

        // The whole front of the desk is one place.
        private RestPlace Top() => Place("top", OnDesk(0f, 0.3f), 2.4f, 0.6f);

        private static bool On(RestPlace place, Grabbable thing)
        {
            var at = place.transform.InverseTransformPoint(thing.Foot.position);
            return Mathf.Abs(at.y) < 0.003f && Mathf.Abs(at.x) + thing.Size.x * 0.5f <= place.Size.x * 0.5f && Mathf.Abs(at.z) + thing.Size.z * 0.5f <= place.Size.y * 0.5f;
        }

        // On a table there is room everywhere, so nobody walks along it to put something down.
        [UnityTest]
        public IEnumerator PutsItDownWhereSheStands([Values(-0.7f, 0f, 0.7f)] float where, [Values(false, true)] bool cup)
        {
            AddDesk();
            yield return null;
            var top = Top();
            var thing = Thing("thing", cup ? Shape.Cup : Shape.Book, OnDesk(where));
            yield return Take("thing");
            yield return Settled();
            var before = walker.Position;
            Assert.AreEqual(ActionStatus.Accepted, executor.Place("b", "top").Status);
            yield return Done();
            Ended("b", ActionStatus.Succeeded);
            Assert.Less(Vector3.Distance(before, walker.Position), 0.05f, "She walked although there was room in front of her.");
            Assert.IsTrue(On(top, thing), "It stands on the surface.");
            Assert.Less(Mathf.Abs(thing.Foot.position.x - where), 0.5f);
        }

        // Other things on the table are left alone, whoever put them there, and a hand has room beside them.
        [UnityTest]
        public IEnumerator FindsRoomBetweenOtherThings()
        {
            AddDesk();
            yield return null;
            var top = Top();
            var thing = Thing("thing", Shape.Cup, OnDesk(0f));
            yield return Take("thing");
            yield return Settled();
            var others = new List<Grabbable>();
            for (int i = 0; i < 6; i++) others.Add(Thing("other " + i, Shape.Cup, OnDesk(-0.6f + i * 0.24f, 0.13f + i % 2 * 0.12f)));
            Assert.AreEqual(ActionStatus.Accepted, executor.Place("b", "top").Status);
            yield return Done();
            Ended("b", ActionStatus.Succeeded);
            Assert.IsTrue(On(top, thing));
            foreach (var other in others)
            {
                Assert.Greater(thing.Gap(other, thing.Foot, out _), 0.01f, other.Id);
                Assert.AreEqual(DeskHeight, other.Foot.position.y, 0.001f);
            }
        }

        // Something is put just where she wanted to put hers. She takes another spot and goes on.
        [UnityTest]
        public IEnumerator TakesAnotherSpotWhenHersIsTaken([Values] bool onTheWay)
        {
            AddDesk();
            yield return null;
            var top = Top();
            var thing = Thing("thing", Shape.Cup, OnDesk(-0.5f));
            yield return Take("thing");
            yield return Settled();
            // She comes back to the desk.
            walker.MoveTo(new Vector3(0.6f, 0f, -1.5f));
            yield return null;
            while (walker.Active) yield return null;
            Assert.AreEqual(ActionStatus.Accepted, executor.Place("b", "top").Status);
            while (!walker.Active && executor.Busy) yield return null;
            if (onTheWay) yield return Wait(0.5f);
            else yield return Until(HandStage.Lowering);
            Assert.IsFalse(motor.Held);
            var spot = executor.Aim.Value;
            var other = Thing("other", Shape.Cup, spot.position);
            yield return Done();
            Ended("b", ActionStatus.Succeeded);
            Assert.IsTrue(On(top, thing));
            Assert.Greater(thing.Gap(other, thing.Foot, out _), 0.005f);
        }

        // Something is pushed under her hand while the fingers open already. They close again.
        [UnityTest]
        public IEnumerator KeepsItWhenTheSpotIsTakenWhileTheFingersOpen()
        {
            AddDesk();
            yield return null;
            var top = Top();
            var thing = Thing("thing", Shape.Cup, OnDesk(0f));
            yield return Take("thing");
            yield return Settled();
            executor.Place("b", "top");
            yield return Until(HandStage.Releasing);
            yield return Wait(0.1f);
            Assert.AreEqual(HandStage.Releasing, hands.Stage);
            var other = Thing("other", Shape.Cup, executor.Aim.Value.position + new Vector3(0.06f, 0f, 0f));
            yield return Done();
            Ended("b", ActionStatus.Failed, "PlaceBlocked");
            Assert.AreSame(thing, executor.Holding);
            yield return Settled();
            Assert.AreEqual(HandStage.Holding, hands.Stage);
            Assert.IsFalse(motor.Held);
            Whereabouts.Find("thing", out var now);
            Assert.AreEqual(GrabState.Held, now.State);
            Assert.IsNull(now.PlaceId);
            // There is room elsewhere.
            executor.Place("c", "top");
            yield return Done();
            Ended("c", ActionStatus.Succeeded);
            Assert.IsTrue(On(top, thing));
            Assert.Greater(thing.Gap(other, thing.Foot, out _), 0.005f);
        }

        // Several things end up on the same table, each where there is room, and she gets at each of them again.
        [UnityTest, Timeout(300000)]
        public IEnumerator PutsSeveralThingsOnOneTableAndTakesThemAgain()
        {
            AddDesk();
            yield return null;
            var top = Top();
            var stand = Box("Shelf", new Vector3(-3f, 0.35f, -2f), new Vector3(0.4f, 0.7f, 1.6f));
            surface.Add(stand);
            yield return null;
            var things = new List<Grabbable>();
            foreach (var shape in new[] { Shape.Cup, Shape.Book, Shape.Mug })
                things.Add(Thing("thing " + things.Count, shape, new Vector3(-2.9f, 0.7f, -2.5f + things.Count * 0.5f), -90f));
            foreach (var thing in things)
            {
                yield return Take(thing.Id);
                yield return Settled();
                executor.Place("place " + thing.Id, "top");
                yield return Done();
                Ended("place " + thing.Id, ActionStatus.Succeeded);
                yield return Settled();
                Assert.IsTrue(On(top, thing), thing.Id);
                Whereabouts.Find(thing.Id, out var now);
                Assert.AreEqual("top", now.PlaceId);
            }
            Assert.AreEqual(things.Count, Whereabouts.All("top").Count);
            foreach (var thing in things)
                foreach (var other in things)
                    if (thing != other) Assert.Greater(thing.Gap(other, thing.Foot, out _), 0.005f, thing.Id + " and " + other.Id);
            for (int i = 0; i < things.Count; i++)
            {
                executor.PickUp("again " + i, things[i].Id);
                yield return Done();
                Ended("again " + i, ActionStatus.Succeeded);
                yield return Settled();
                executor.Place("back " + i, "top");
                yield return Done();
                Ended("back " + i, ActionStatus.Succeeded);
                yield return Settled();
            }
        }

        // A handle needs room beside other things and beside a wall.
        [UnityTest]
        public IEnumerator AHandleNeedsRoomToo()
        {
            AddDesk();
            yield return null;
            var mug = Thing("mug", Shape.Mug, OnDesk(0.8f));
            var place = Place("place", OnDesk(0f, 0.3f), 0.3f, 0.3f);
            var wall = Box("Wall", new Vector3(0f, DeskHeight + 0.1f, 0.3f + 0.052f + 0.02f), new Vector3(0.3f, 0.2f, 0.01f));
            Physics.SyncTransforms();
            var spots = new List<RestSpot>();
            place.Spots(mug, null, spots);
            Assert.Greater(spots.Count, 0);
            foreach (var spot in spots)
            {
                Vector3 far = Vector3.zero;
                foreach (float turn in new[] { 0f, 90f, 180f, 270f })
                {
                    var ahead = Quaternion.Euler(0f, turn, 0f) * Vector3.forward;
                    if (mug.Reach(ahead) > mug.Extent(ahead) + 0.02f) far = ahead * mug.Reach(ahead);
                }
                Assert.AreNotEqual(Vector3.zero, far, "The mug has a handle.");
                Assert.Less((spot.Foot.position + spot.Foot.rotation * far).z, wall.transform.position.z);
            }
        }

        // Where to go is found out before she sets off, and until then nothing has happened.
        [UnityTest]
        public IEnumerator CanBeCancelledWhileSheThinks()
        {
            AddDesk();
            yield return null;
            Top();
            var thing = Thing("thing", Shape.Book, OnDesk(0f));
            var before = walker.Position;
            Assert.AreEqual(ActionStatus.Accepted, executor.PickUp("a", "thing").Status);
            Assert.IsTrue(executor.Busy);
            Assert.AreEqual(GrabState.Reserved, thing.State);
            Assert.IsTrue(executor.Cancel());
            Assert.IsFalse(executor.Cancel());
            yield return Done(1f);
            Ended("a", ActionStatus.Cancelled);
            Assert.AreEqual(before, walker.Position);
            Whereabouts.Find("thing", out var now);
            Assert.AreEqual(GrabState.Available, now.State);
            Assert.AreEqual("top", now.PlaceId);
            // The table was moved with everything on it.
            executor.PickUp("b", "thing");
            thing.transform.position += Vector3.right * 0.3f;
            yield return Done(1f);
            Ended("b", ActionStatus.Failed, "ObjectMoved");
            Assert.AreEqual(GrabState.Available, thing.State);
            yield return Take("thing");
        }

        // Where something is follows from the room itself, whoever moved it.
        [UnityTest]
        public IEnumerator KnowsWhereThingsAre()
        {
            AddDesk();
            yield return null;
            Top();
            var thing = Thing("thing", Shape.Cup, OnDesk(0f));
            Thing("other", Shape.Book, new Vector3(-2f, 0f, -2f));
            Assert.IsFalse(Whereabouts.Find("nothing", out _));
            Assert.IsTrue(Whereabouts.Find("other", out var other));
            Assert.IsNull(other.PlaceId, "The floor is not a registered place.");
            Assert.IsTrue(Whereabouts.Find("thing", out var before));
            Assert.AreEqual("top", before.PlaceId);
            Assert.AreEqual(GrabState.Available, before.State);
            yield return Take("thing");
            Whereabouts.Find("thing", out var carried);
            Assert.AreEqual(GrabState.Held, carried.State);
            Assert.IsNull(carried.PlaceId);
            Assert.IsEmpty(Whereabouts.All("top"));
            yield return Settled();
            executor.Place("b", "top");
            yield return Done();
            Ended("b", ActionStatus.Succeeded);
            Whereabouts.Find("thing", out var after);
            Assert.AreEqual("top", after.PlaceId);
            Assert.AreEqual(thing.Foot.position, after.Position);
            Assert.AreEqual(GrabState.Available, after.State);
            thing.MoveTo(new Pose(new Vector3(-2f, 0f, -1f), Quaternion.identity));
            Whereabouts.Find("thing", out after);
            Assert.IsNull(after.PlaceId);
            Assert.AreEqual(2, Whereabouts.All().Count);
        }

        // It is worked out from where things are now. Nothing has to be told that the furniture moved, or that an action ended early.
        [UnityTest]
        public IEnumerator KnowsWhereThingsAreAfterChanges()
        {
            AddDesk();
            yield return null;
            var top = Top();
            var thing = Thing("thing", Shape.Cup, OnDesk(0f));
            string PlaceNow(out GrabState state)
            {
                Assert.IsTrue(Whereabouts.Find("thing", out var found));
                state = found.State;
                Assert.AreEqual(thing.Foot.position, found.Position);
                return found.PlaceId;
            }
            // The table is pushed away with what stands on it.
            var moved = new Vector3(0.2f, 0.05f, 0.1f);
            top.transform.position += moved;
            Assert.IsNull(PlaceNow(out _), "The table went without it.");
            thing.MoveTo(new Pose(thing.Foot.position + moved, thing.Foot.rotation));
            Assert.AreEqual("top", PlaceNow(out var state));
            Assert.AreEqual(GrabState.Available, state);
            top.transform.position -= moved;
            thing.MoveTo(new Pose(thing.Foot.position - moved, thing.Foot.rotation));
            Assert.AreEqual("top", PlaceNow(out _));
            // Cancelled before she has it.
            executor.PickUp("a", "thing");
            yield return Until(HandStage.Reaching);
            Assert.IsTrue(executor.Cancel());
            yield return Done();
            Ended("a", ActionStatus.Cancelled);
            Assert.AreEqual("top", PlaceNow(out state));
            Assert.AreEqual(GrabState.Available, state);
            // She keeps it when there is no room.
            yield return Settled();
            yield return Take("thing");
            yield return Settled();
            Place("small", new Vector3(-2f, 0.7f, 0f), 0.02f, 0.02f);
            executor.Place("b", "small");
            yield return Done();
            Assert.IsNull(PlaceNow(out state));
            Assert.AreEqual(GrabState.Held, state);
        }

        // The same surface and the same things always lead to the same spot.
        [UnityTest]
        public IEnumerator SpotsAreNotLeftToChance()
        {
            AddDesk();
            yield return null;
            var top = Top();
            var thing = Thing("thing", Shape.Book, OnDesk(0f));
            Thing("other", Shape.Cup, OnDesk(0.4f, 0.3f));
            yield return Take("thing");
            yield return Settled();
            ReachSearch first = hands.FindPlace(top, From.Anywhere).Finish(), second = hands.FindPlace(top, From.Anywhere);
            // It makes no difference in how many pieces it is worked out.
            while (!second.Step(0.0001f)) { }
            Assert.IsNull(first.Problem);
            Assert.IsNull(second.Problem);
            Assert.AreEqual(first.Plan.Foot, second.Plan.Foot);
            Assert.AreEqual(first.Plan.Stand, second.Plan.Stand);
            var spots = new List<RestSpot>();
            Assert.IsNull(top.Spots(thing, null, spots));
            Assert.Greater(spots.Count, 50);
            // Nothing sticks out over the edge, and nothing is askew.
            foreach (var spot in spots)
            {
                var at = top.transform.InverseTransformPoint(spot.Foot.position);
                Assert.Less(Mathf.Abs(at.x), 1.2f - 0.1f);
                Assert.Less(Mathf.Abs(at.z), 0.3f - 0.1f);
            }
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
                yield return Wait(0.3f);
            }
            var other = Thing("other", Shape.Cup, place.Place);
            yield return Done();
            Ended("a", ActionStatus.Failed, "PlaceBlocked");
            Assert.AreSame(thing, executor.Holding);
            yield return Settled();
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
            yield return Settled();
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
            yield return Settled();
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
            yield return Settled();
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

    // Runs when everything else has moved in this frame.
    [DefaultExecutionOrder(5000)]
    public sealed class AfterAll : MonoBehaviour
    {
        public System.Action Done;
        private void LateUpdate() => Done?.Invoke();
    }

    // Puts the bones back before each frame, as a clip does.
    [DefaultExecutionOrder(-100)]
    public sealed class StillBody : MonoBehaviour
    {
        private readonly List<(Transform bone, Vector3 place, Quaternion turn)> bones = new List<(Transform, Vector3, Quaternion)>();
        // Bones with another pose on a seat, and how much of that she has now.
        private readonly List<(Transform bone, Vector3 place, Quaternion turn)> seated = new List<(Transform, Vector3, Quaternion)>();
        private float share;
        public void Keep(Transform bone) => bones.Add((bone, bone.localPosition, bone.localRotation));
        public void Sits(Transform bone, Vector3 place, Quaternion turn) => seated.Add((bone, place, turn));

        private void LateUpdate()
        {
            foreach (var (bone, place, turn) in bones)
            {
                bone.localPosition = place;
                bone.localRotation = turn;
            }
            if (seated.Count == 0) return;
            var stage = GetComponent<SitMotion>().Stage;
            share = Mathf.MoveTowards(share, stage == SitStage.SittingDown || stage == SitStage.Seated ? 1f : 0f, Time.deltaTime);
            foreach (var (bone, place, turn) in seated)
            {
                bone.localPosition = Vector3.Lerp(bone.localPosition, place, share);
                bone.localRotation = Quaternion.Slerp(bone.localRotation, turn, share);
            }
        }
    }
}
#endif
