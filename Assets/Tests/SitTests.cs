#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using PersonalAI.Actions;
using PersonalAI.Character;
using PersonalAI.Interactions;
using UniVRM10;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace PersonalAI.Tests
{
    public sealed class SitTests : WalkingRoom
    {
        private readonly List<ActionResult> outcomes = new List<ActionResult>();
        private ActionExecutor executor;
        private BoxCollider sofa;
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
            outcomes.Clear();
            executor = actor.AddComponent<ActionExecutor>();
            executor.Completed += outcomes.Add;
            // Its front edge is at z 2.6. Kei stands 45 cm before it and faces away.
            sofa = Box("Sofa", new Vector3(0f, 0.3f, 3f), new Vector3(1.8f, 0.6f, 0.8f));
            surface.Add(sofa);
            seat = AddSeat("sofa", sofa.transform, 0.32f);
        }

        private Seat AddSeat(string id, Transform parent, float height, float aside = 0f)
        {
            var place = new GameObject("Seat " + id);
            place.SetActive(false);
            place.transform.SetParent(parent, false);
            place.transform.localPosition = new Vector3(0f, -0.3f, -0.1f);
            place.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            var approach = new GameObject("Approach").transform;
            approach.SetParent(place.transform, false);
            approach.localPosition = new Vector3(aside, 0f, 0.75f);
            var added = place.AddComponent<Seat>();
            var fields = new SerializedObject(added);
            fields.FindProperty("id").stringValue = id;
            fields.FindProperty("approach").objectReferenceValue = approach;
            fields.FindProperty("height").floatValue = height;
            fields.ApplyModifiedPropertiesWithoutUndo();
            place.SetActive(true);
            return added;
        }

        private IEnumerator Done(float limit = 25f)
        {
            float end = Time.time + limit;
            while (executor.Busy && Time.time < end) yield return null;
            Assert.IsFalse(executor.Busy, "The action did not finish in time.");
        }

        private IEnumerator Until(SitStage stage)
        {
            var motion = walker.GetComponent<SitMotion>();
            float end = Time.time + 25f;
            while (motion.Stage != stage)
            {
                Assert.Less(Time.time, end, "Kei did not get to " + stage);
                yield return null;
            }
        }

        private IEnumerator SitDown(string id = "sit")
        {
            Assert.AreEqual(ActionStatus.Accepted, executor.Sit(id, "sofa").Status);
            yield return Done();
            Assert.AreEqual(ActionStatus.Succeeded, outcomes[outcomes.Count - 1].Status, outcomes[outcomes.Count - 1].Reason);
        }

        private void Refused(ActionResult answer, string reason)
        {
            Assert.AreEqual(ActionStatus.Rejected, answer.Status);
            Assert.AreEqual(reason, answer.Reason);
        }

        private static float Off(Vector3 a, Vector3 b) => Vector3.ProjectOnPlane(a - b, Vector3.up).magnitude;

        [UnityTest, Timeout(30000)]
        public IEnumerator SittingEndsButKeiStaysSeated()
        {
            yield return null;
            Assert.AreEqual(ActionStatus.Accepted, executor.Sit("a", "sofa").Status);
            Assert.AreEqual(SeatState.Reserved, seat.State);
            yield return Until(SitStage.SittingDown);
            Assert.AreEqual(SeatState.Reserved, seat.State);
            Assert.AreEqual(Posture.Standing, executor.Posture);
            yield return Done();
            Assert.AreEqual(1, outcomes.Count);
            Assert.AreEqual("a", outcomes[0].ActionId);
            Assert.AreEqual(ActionStatus.Succeeded, outcomes[0].Status);
            Assert.AreEqual(Posture.Sitting, outcomes[0].Posture);
            Assert.AreEqual(SeatState.Occupied, seat.State);
            Assert.Less(Off(walker.Position, seat.Place), 0.001f);
            Assert.AreEqual(180f, walker.Heading, 0.1f);
            yield return Wait(3f);
            Assert.AreEqual(Posture.Sitting, executor.Posture);
            Assert.Less(Off(walker.Position, seat.Place), 0.001f);
            // The body belongs to sitting. Walking has to wait until Kei stands.
            int before = walker.CommandId;
            Assert.IsFalse(walker.MoveTo(Vector3.zero));
            Assert.IsFalse(walker.Turn(90f));
            Assert.AreEqual(before, walker.CommandId);
            Assert.AreEqual(1, outcomes.Count);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator GetsUpAndWalksOn()
        {
            yield return null;
            yield return SitDown();
            Assert.AreEqual(ActionStatus.Accepted, executor.Stand("up").Status);
            Assert.AreEqual(SeatState.Occupied, seat.State);
            yield return Done();
            Assert.AreEqual(2, outcomes.Count);
            Assert.AreEqual(ActionStatus.Succeeded, outcomes[1].Status);
            Assert.AreEqual(Posture.Standing, outcomes[1].Posture);
            Assert.AreEqual(SeatState.Available, seat.State);
            Assert.Less(Off(walker.Position, seat.Approach), 0.035f);
            Assert.IsTrue(walker.MoveTo(Vector3.zero));
            yield return Finish();
            Assert.AreEqual(MoveState.Arrived, walker.State);
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator SitsOnSeatsOfDifferentHeights()
        {
            yield return null;
            var animator = walker.GetComponent<Animator>();
            foreach (float height in new[] { 0.3f, 0.42f, 0.5f })
            {
                string id = "seat" + height;
                AddSeat(id, sofa.transform, height);
                Assert.AreEqual(ActionStatus.Accepted, executor.Sit("sit" + height, id).Status);
                yield return Done();
                Assert.AreEqual(Posture.Sitting, executor.Posture);
                Assert.AreEqual(height, animator.GetFloat("Height"), 0.0001f);
                executor.Stand("up" + height);
                yield return Done();
                Assert.AreEqual(Posture.Standing, executor.Posture);
            }
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator TenTimesWithoutDrifting()
        {
            yield return null;
            for (int i = 0; i < 10; i++)
            {
                yield return SitDown("sit" + i);
                Assert.Less(Off(walker.Position, seat.Place), 0.001f);
                executor.Stand("up" + i);
                yield return Done();
                Assert.Less(Off(walker.Position, seat.Approach), 0.035f);
            }
            Assert.AreEqual(20, outcomes.Count);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator RefusesWhatCannotStart()
        {
            yield return null;
            AddSeat("stool", sofa.transform, 0.6f);
            Refused(executor.Sit("a", "nowhere"), "UnknownSeat");
            Refused(executor.Sit("b", "stool"), "UnsuitableSeat");
            Refused(executor.Stand("c"), "NotSitting");
            Refused(executor.Sit(null, "sofa"), "NoActionId");
            var other = new object();
            seat.Reserve(other);
            Refused(executor.Sit("d", "sofa"), "SeatTaken");
            seat.Release(other);
            walker.MoveTo(new Vector3(0f, 0f, -2f));
            Refused(executor.Sit("e", "sofa"), "Moving");
            yield return Finish();
            // A refused request may be sent again.
            Assert.AreEqual(ActionStatus.Accepted, executor.Sit("d", "sofa").Status);
            Refused(executor.Sit("f", "sofa"), "Busy");
            yield return Done();
            Refused(executor.Sit("d", "sofa"), "RepeatedAction");
            Refused(executor.Sit("g", "sofa"), "NotStanding");
            Assert.AreEqual(1, outcomes.Count);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator CancelOnTheWayFreesTheSeat()
        {
            yield return null;
            executor.Sit("a", "sofa");
            yield return Wait(2f);
            Assert.IsTrue(executor.Cancel());
            yield return Done();
            Assert.AreEqual(1, outcomes.Count);
            Assert.AreEqual(ActionStatus.Cancelled, outcomes[0].Status);
            Assert.AreEqual(Posture.Standing, outcomes[0].Posture);
            Assert.AreEqual(SeatState.Available, seat.State);
            yield return SitDown("b");
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator SittingDownIsFinished()
        {
            yield return null;
            executor.Sit("a", "sofa");
            yield return Until(SitStage.SittingDown);
            yield return Wait(0.5f);
            Assert.IsFalse(executor.Cancel());
            Assert.IsFalse(walker.MoveTo(Vector3.zero));
            Refused(executor.Stand("b"), "Busy");
            yield return Done();
            Assert.AreEqual(1, outcomes.Count);
            Assert.AreEqual(ActionStatus.Succeeded, outcomes[0].Status);
            Assert.IsFalse(executor.Cancel());
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator AnotherWalkReplacesTheWayToTheSeat()
        {
            yield return null;
            executor.Sit("a", "sofa");
            yield return Wait(1f);
            var target = new Vector3(2f, 0f, 0f);
            Assert.IsTrue(walker.MoveTo(target));
            Assert.AreEqual(ActionStatus.Cancelled, outcomes[0].Status);
            Assert.AreEqual("Replaced", outcomes[0].Reason);
            Assert.AreEqual(SeatState.Available, seat.State);
            yield return Finish();
            Assert.Less(Off(walker.Position, target), 0.035f);
            Assert.AreEqual(1, outcomes.Count);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator FailsWhenTheSofaIsTakenAway()
        {
            yield return null;
            executor.Sit("a", "sofa");
            yield return Wait(1f);
            surface.Remove(sofa);
            Object.Destroy(sofa.gameObject);
            yield return Done();
            Assert.AreEqual(1, outcomes.Count);
            Assert.AreEqual(ActionStatus.Failed, outcomes[0].Status);
            Assert.AreEqual("SeatGone", outcomes[0].Reason);
            Assert.AreEqual(Posture.Standing, executor.Posture);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator FailsWhenTheSofaMovesOnTheWay()
        {
            yield return null;
            executor.Sit("a", "sofa");
            yield return Wait(1f);
            sofa.transform.position += Vector3.right * 0.1f;
            surface.Rebuild();
            yield return Done();
            Assert.AreEqual(ActionStatus.Failed, outcomes[0].Status);
            Assert.AreEqual("NotAtSeat", outcomes[0].Reason);
            Assert.AreEqual(SeatState.Available, seat.State);
            // The seat has moved with the sofa.
            yield return SitDown("b");
            Assert.Less(Off(walker.Position, seat.Place), 0.001f);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator FailsWithoutRoomInFrontOfTheSeat()
        {
            yield return null;
            // Kei could stand 7 cm beside the place, which is not close enough.
            var start = walker.Position;
            block.transform.position = seat.Approach + new Vector3(0.87f, 0.5f, 0f);
            surface.Rebuild();
            executor.Sit("a", "sofa");
            yield return Done();
            Assert.AreEqual("NoRoomAtSeat", outcomes[0].Reason);
            Assert.Less(Off(walker.Position, start), 0.1f);
            // Kei is walled off and cannot get there at all.
            block.size = new Vector3(10f, 1f, 0.3f);
            block.transform.position = new Vector3(0f, 0.5f, -1f);
            surface.Rebuild();
            executor.Sit("b", "sofa");
            yield return Done();
            Assert.AreEqual("Unreachable", outcomes[1].Reason);
            Assert.AreEqual(2, outcomes.Count);
            Assert.AreEqual(SeatState.Available, seat.State);
            // Something small on the way back to the seat, where nobody would walk anyway.
            block.transform.position = Vector3.right * 20f;
            surface.Rebuild();
            Box("Bag", seat.Place + new Vector3(0f, 0.5f, -0.35f), Vector3.one * 0.1f);
            Refused(executor.Sit("c", "sofa"), "SeatBlocked");
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator GetsUpAgainWhenTheSofaChangesWhileSittingDown()
        {
            yield return null;
            foreach (bool gone in new[] { false, true })
            {
                executor.Sit("a" + gone, "sofa");
                yield return Until(SitStage.SittingDown);
                yield return Wait(1.2f);
                var stood = seat.Approach;
                if (gone) Object.Destroy(sofa.gameObject);
                else sofa.transform.position += Vector3.right * 0.1f;
                yield return Done();
                var last = outcomes[outcomes.Count - 1];
                Assert.AreEqual(ActionStatus.Failed, last.Status);
                Assert.AreEqual(gone ? "SeatGone" : "SeatMoved", last.Reason);
                Assert.AreEqual(Posture.Standing, executor.Posture);
                Assert.AreEqual(SitStage.Standing, walker.GetComponent<SitMotion>().Stage);
                Assert.Less(Off(walker.Position, stood), 0.035f);
                if (!gone) Assert.AreEqual(SeatState.Available, seat.State);
            }
            Assert.AreEqual(2, outcomes.Count);
            Assert.IsTrue(walker.MoveTo(Vector3.zero));
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator LeavesASeatThatMovesAway()
        {
            yield return null;
            var interrupted = new List<ActionResult>();
            executor.Interrupted += interrupted.Add;
            yield return SitDown("a");
            sofa.transform.position += Vector3.right * 0.1f;
            yield return null;
            Refused(executor.Stand("b"), "Busy");
            yield return Done();
            Assert.AreEqual(1, interrupted.Count);
            Assert.AreEqual("a", interrupted[0].ActionId);
            Assert.AreEqual(ActionStatus.Failed, interrupted[0].Status);
            Assert.AreEqual("SeatMoved", interrupted[0].Reason);
            Assert.AreEqual(Posture.Standing, interrupted[0].Posture);
            Assert.AreEqual(SeatState.Available, seat.State);
            // The earlier success is not reported again.
            Assert.AreEqual(1, outcomes.Count);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator SitsBackWhenTheWayUpIsBlocked()
        {
            yield return null;
            yield return SitDown();
            executor.Stand("a");
            yield return Wait(0.5f);
            block.transform.position = seat.Approach + Vector3.up * 0.5f;
            surface.Rebuild();
            yield return Done();
            Assert.AreEqual(ActionStatus.Failed, outcomes[1].Status);
            Assert.AreEqual("NoRoomToStand", outcomes[1].Reason);
            Assert.AreEqual(Posture.Sitting, outcomes[1].Posture);
            Assert.AreEqual(SeatState.Occupied, seat.State);
            Assert.Less(Off(walker.Position, seat.Place), 0.001f);
            block.transform.position += Vector3.right * 20f;
            surface.Rebuild();
            // A thing that is not registered as furniture is noticed as well.
            executor.Stand("b");
            yield return Wait(0.5f);
            block.transform.position = seat.Approach + Vector3.up * 0.5f;
            yield return Done();
            Assert.AreEqual("NoRoomToStand", outcomes[2].Reason);
            Assert.AreEqual(Posture.Sitting, outcomes[2].Posture);
            block.transform.position += Vector3.right * 20f;
            executor.Stand("c");
            yield return Done();
            Assert.AreEqual(ActionStatus.Succeeded, outcomes[3].Status);
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator AStuckMotionEndsStanding()
        {
            yield return null;
            var animator = walker.GetComponent<Animator>();
            foreach (string kind in new[] { "sit", "stand" })
            {
                if (kind == "stand") yield return SitDown("before");
                if (kind == "sit") executor.Sit(kind, "sofa");
                else executor.Stand(kind);
                yield return Until(kind == "sit" ? SitStage.SittingDown : SitStage.StandingUp);
                yield return Wait(1f);
                float end = Time.time + 10f;
                while (executor.Busy && Time.time < end)
                {
                    animator.speed = 0f;
                    yield return null;
                }
                animator.speed = 1f;
                var last = outcomes[outcomes.Count - 1];
                Assert.AreEqual(kind, last.ActionId);
                Assert.AreEqual(ActionStatus.Failed, last.Status);
                Assert.AreEqual("MotionTimeout", last.Reason);
                Assert.AreEqual(Posture.Standing, executor.Posture);
                Assert.AreEqual(SeatState.Available, seat.State);
                Assert.Less(Off(walker.Position, seat.Approach), 0.035f);
                yield return Wait(1f);
            }
            // Nothing is left behind.
            yield return SitDown("again");
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator SwitchingTheMotionOffEndsTheAction()
        {
            yield return null;
            var motion = walker.GetComponent<SitMotion>();
            executor.Sit("a", "sofa");
            yield return Until(SitStage.SittingDown);
            yield return Wait(1f);
            motion.enabled = false;
            yield return Done();
            Assert.AreEqual("Disabled", outcomes[0].Reason);
            Assert.AreEqual(SeatState.Available, seat.State);
            Assert.IsTrue(walker.Available);
            Refused(executor.Sit("b", "sofa"), "MotionMissing");
            motion.enabled = true;
            yield return SitDown("c");
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator RefusesWithoutTheMotions()
        {
            yield return null;
            // Walking only, without a way to sit or to get up.
            walker.GetComponent<Animator>().runtimeAnimatorController = Controller();
            Refused(executor.Sit("a", "sofa"), "MotionMissing");
            Assert.AreEqual(SeatState.Available, seat.State);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator WrongSeatsAreNotRegistered()
        {
            yield return null;
            int before = Seat.All.Count;
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("already has the ID sofa"));
            AddSeat("sofa", sofa.transform, 0.32f);
            Assert.AreSame(seat, Seat.Find("sofa"));
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("has no ID"));
            AddSeat("", sofa.transform, 0.32f);
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("not straight in front"));
            AddSeat("aside", sofa.transform, 0.32f, 0.3f);
            Assert.AreEqual(before, Seat.All.Count);
            Refused(executor.Sit("a", "aside"), "UnknownSeat");
        }

        // Twelve joints under another name, as a new hairstyle may have.
        [UnityTest, Timeout(30000)]
        public IEnumerator LongStrandsOfAnyNameRestOnTheSeat()
        {
            var space = new SerializedObject(seat);
            foreach (var (name, value) in new[] { ("front", 0.3f), ("back", 0.35f), ("backHeight", 0.3f), ("left", 0.7f), ("right", 0.7f) })
                space.FindProperty("space." + name).floatValue = value;
            space.ApplyModifiedPropertiesWithoutUndo();
            var model = walker.gameObject;
            var vrm = model.AddComponent<Vrm10Instance>();
            // Only the list of springs is needed, not a complete avatar.
            vrm.enabled = false;
            var braid = new Vrm10InstanceSpringBone.Spring("braid_01");
            var single = new Vrm10InstanceSpringBone.Spring("braid_02");
            vrm.SpringBone.Springs.Add(braid);
            vrm.SpringBone.Springs.Add(single);
            var hanging = model.AddComponent<HangingStrand>();
            var parent = model.transform;
            for (int i = 0; i < 12; i++)
            {
                var joint = new GameObject("Braid " + i).transform;
                joint.SetParent(parent, false);
                joint.localPosition = i == 0 ? new Vector3(0f, 1.2f, -0.1f) : Vector3.down * 0.1f;
                braid.Joints.Add(joint.gameObject.AddComponent<VRM10SpringBoneJoint>());
                hanging.joints.Add(joint);
                parent = joint;
            }
            single.Joints.Add(braid.Joints[0]);
            var rest = model.AddComponent<HairRest>();
            var fields = new SerializedObject(rest);
            var strands = fields.FindProperty("strands");
            strands.arraySize = 1;
            strands.GetArrayElementAtIndex(0).FindPropertyRelative("prefix").stringValue = "braid";
            strands.GetArrayElementAtIndex(0).FindPropertyRelative("thickness").floatValue = 0.03f;
            fields.ApplyModifiedPropertiesWithoutUndo();
            yield return null;
            yield return SitDown();
            yield return Wait(2f);
            foreach (var joint in hanging.joints) Assert.Greater(joint.position.y, seat.Place.y + 0.32f, joint.name + " is in the seat");
            executor.Stand("up");
            yield return Done();
            yield return Wait(2f);
            for (int i = 1; i < 12; i++) Assert.Less((hanging.joints[i].localPosition - Vector3.down * 0.1f).magnitude, 1e-5f);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator StaysSeatedWithoutRoomToStand()
        {
            yield return null;
            yield return SitDown();
            block.transform.position = seat.Approach + Vector3.up * 0.5f;
            surface.Rebuild();
            Refused(executor.Stand("a"), "NoRoomToStand");
            Assert.AreEqual(Posture.Sitting, executor.Posture);
            block.transform.position += Vector3.right * 20f;
            surface.Rebuild();
            Assert.AreEqual(ActionStatus.Accepted, executor.Stand("a").Status);
            yield return Done();
            Assert.AreEqual(Posture.Standing, executor.Posture);
        }
    }
}
#endif
