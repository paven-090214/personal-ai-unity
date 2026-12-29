#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PersonalAI.Actions;
using PersonalAI.Character;
using PersonalAI.Interactions;
using UnityEngine;
using UnityEngine.TestTools;

namespace PersonalAI.Tests
{
    // Using a computer from a chair that rolls. The chair stands turned beside the desk, as in the office.
    public sealed partial class GrabTests
    {
        // Heights in metres: under the desk, on it, of the seat, and of the armrests above that. They do not fit under the desk.
        private const float Under = 0.62f, OnTop = 0.66f, SeatTop = 0.42f, ArmTop = 0.23f;
        // From the edge of the desk to the seat before she rolls.
        private const float Away = 0.71f;
        private DeskMotion desk;
        private Computer computer;
        private Transform chair;

        // Turn: where the desk faces. Side: to which side of it the chair looks. Everything is seen from the middle of the front edge.
        private void AddWorkplace(float turn = 0f, int side = 1, float legRoom = Under, bool rolls = true, float keysBehind = 0.12f)
        {
            var way = Quaternion.Euler(0f, turn, 0f);
            var middle = new Vector3(0f, 0f, 1f);
            Vector3 At(float x, float y, float z) => middle + way * new Vector3(x, y, z);
            var top = Box("Desk", At(0f, (Under + OnTop) * 0.5f, 0.4f), new Vector3(1.8f, OnTop - Under, 0.8f));
            top.transform.rotation = way;
            surface.Add(top);
            Transform Part(string name, Transform parent, Vector3 place, Quaternion rotation)
            {
                var part = new GameObject(name).transform;
                part.SetPositionAndRotation(place, rotation);
                part.SetParent(parent, true);
                return part;
            }
            var item = new GameObject("Computer");
            item.SetActive(false);
            item.transform.SetPositionAndRotation(At(0f, OnTop, 0.3f), way);
            item.transform.SetParent(top.transform, true);
            var screen = Part("Screen", item.transform, At(0f, 1.0f, 0.45f), way * Quaternion.Euler(0f, 180f, 0f));
            var keys = Part("Keyboard", item.transform, At(0f, OnTop + 0.012f, keysBehind), way);
            var mouse = Part("Mouse", item.transform, At(0.31f, OnTop + 0.01f, keysBehind), way);
            var foot = Part("Foot", mouse, At(0.31f, OnTop, keysBehind), way);
            computer = item.AddComponent<Computer>();
            Fill(computer, fields =>
            {
                fields.FindProperty("id").stringValue = "computer";
                fields.FindProperty("screen").objectReferenceValue = screen;
                fields.FindProperty("keyboard").objectReferenceValue = keys;
                fields.FindProperty("mouse").objectReferenceValue = mouse;
                fields.FindProperty("mouseFoot").objectReferenceValue = foot;
                fields.FindProperty("legRoom").floatValue = legRoom;
            });
            item.SetActive(true);

            var box = Box("Chair", At(0f, SeatTop * 0.5f, -Away), new Vector3(0.5f, SeatTop - 0.02f, 0.46f));
            box.transform.rotation = way * Quaternion.Euler(0f, side * 90f, 0f);
            surface.Add(box);
            chair = box.transform;
            item = new GameObject("Seat");
            item.SetActive(false);
            item.transform.SetPositionAndRotation(At(0f, 0f, -Away), chair.rotation);
            item.transform.SetParent(chair, true);
            var approach = Part("Approach", item.transform, item.transform.position + chair.forward * 0.75f, chair.rotation);
            seat = item.AddComponent<Seat>();
            Fill(seat, fields =>
            {
                fields.FindProperty("id").stringValue = "chair";
                fields.FindProperty("approach").objectReferenceValue = approach;
                fields.FindProperty("height").floatValue = SeatTop;
                fields.FindProperty("rolls").boolValue = rolls;
                var space = fields.FindProperty("space");
                void Set(string name, float value) => space.FindPropertyRelative(name).floatValue = value;
                Set("front", 0.25f);
                Set("back", 0.2f);
                Set("backHeight", 0.5f);
                Set("left", 0.2f);
                Set("right", 0.2f);
                Set("armHeight", ArmTop);
                Set("armFront", 0.18f);
                Set("armBack", 0.07f);
                Set("armWidth", 0.05f);
            });
            item.SetActive(true);
        }

        private IEnumerator Do(ActionResult begun, float limit = 25f)
        {
            Assert.AreEqual(ActionStatus.Accepted, begun.Status, begun.Reason);
            yield return Done(limit);
            Ended(begun.ActionId, ActionStatus.Succeeded);
        }

        private IEnumerator SitAtTheDesk()
        {
            yield return Do(executor.Sit("sit", "chair"), 40f);
            yield return Wait(1f);
        }

        // She sits where she sat down, and the chair stands there as before.
        private void BackHome(Pose home)
        {
            Assert.IsFalse(desk.Active);
            Assert.AreEqual(0f, Vector3.Distance(home.position, chair.position), 0.0001f);
            Assert.AreEqual(0f, Quaternion.Angle(home.rotation, chair.rotation), 0.05f);
            Assert.AreEqual(0f, lean.Angle);
            Assert.IsNull(executor.Using);
            Assert.IsFalse(computer && computer.On);
        }

        private Pose ChairNow => new Pose(chair.position, chair.rotation);
        private Vector3 Hand(bool leftSide) => bones[leftSide ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand].position;
        private Vector3 Ankle(bool leftSide) => bones[leftSide ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot].position;

        [UnityTest, Eyes]
        public IEnumerator UsesTheComputer([Values(30, 60, 120)] int rate)
        {
            Time.captureFramerate = rate;
            AddWorkplace();
            yield return null;
            Assert.AreEqual("NotSitting", executor.UseComputer("early", "computer").Reason);
            yield return SitAtTheDesk();
            var home = ChairNow;
            Assert.AreEqual("NotUsing", executor.Type("early", 5).Reason);
            Assert.AreEqual("NotUsing", executor.ClickMouse("early").Reason);
            Assert.AreEqual("NotUsing", executor.LeaveComputer("early").Reason);

            float fastest = 0f, nearest = 1f, chairFastest = 0f, through = 0f, below = 1f;
            var inside = new float[2];
            Vector3 leftWas = Hand(true), rightWas = Hand(false), chairWas = chair.position;
            Create("Look").AddComponent<AfterAll>().Done = () =>
            {
                if (desk.Active)
                {
                    fastest = Mathf.Max(fastest, Vector3.Distance(leftWas, Hand(true)) / Time.deltaTime, Vector3.Distance(rightWas, Hand(false)) / Time.deltaTime);
                    chairFastest = Mathf.Max(chairFastest, Vector3.Distance(chairWas, chair.position) / Time.deltaTime);
                    nearest = Mathf.Min(nearest, Vector3.Dot(Ankle(false) - Ankle(true), chair.right));
                    Assert.AreEqual(0f, Vector3.Distance(seat.Place, new Vector3(motor.transform.position.x, seat.Place.y, motor.transform.position.z)), 0.001f, "She stays on the seat.");
                    // Over the desk a hand is above it.
                    foreach (bool leftSide in new[] { true, false })
                        if (Hand(leftSide).z > 1f) below = Mathf.Min(below, Hand(leftSide).y - OnTop);
                }
                if (desk.Settled)
                    foreach (bool leftSide in new[] { true, false })
                    {
                        var arm = desk.ArmOf(leftSide);
                        float gap = arm.Gap(arm.Beside.Value, arm.Upper.position, arm.Lower.position, arm.Hand.position);
                        // The elbow may brush over it on the way from one side to the other, but it does not stay in there.
                        int index = leftSide ? 0 : 1;
                        inside[index] = gap < -0.012f ? inside[index] + Time.deltaTime : 0f;
                        through = Mathf.Max(through, inside[index]);
                    }
                leftWas = Hand(true);
                rightWas = Hand(false);
                chairWas = chair.position;
            };
            yield return Do(executor.UseComputer("use", "computer"));
            Assert.AreSame(computer, executor.Using);
            Assert.IsTrue(computer.On);
            Assert.IsTrue(desk.Settled);
            Assert.IsTrue(gaze.OnTarget);
            Assert.Less(desk.Missed, 0.012f);
            Assert.AreEqual("AlreadyUsing", executor.UseComputer("again", "computer").Reason);
            Assert.AreEqual("UsingComputer", executor.Stand("stand early").Reason);
            Assert.AreEqual("BadCount", executor.Type("none", 0).Reason);
            Assert.AreEqual("BadCount", executor.Type("many", 100000).Reason);

            yield return Do(executor.Type("type", 40), 40f);
            Assert.AreEqual(40, computer.Keys);
            var mouse = computer.Mouse.position;
            yield return Do(executor.ClickMouse("click"));
            Assert.AreEqual(1, computer.Clicks);
            Assert.Greater(Vector3.Distance(mouse, computer.Mouse.position), 0.005f, "The mouse is moved.");
            Assert.Less(Vector3.Distance(Hand(false), computer.Mouse.position), 0.2f);
            yield return Do(executor.Type("more", 7));
            Assert.AreEqual(47, computer.Keys);
            yield return Do(executor.LeaveComputer("leave"));
            BackHome(home);
            Assert.Less(Vector3.Distance(mouse, computer.Mouse.position), 0.0001f);

            Assert.Less(fastest, 4f, "No hand jumps.");
            Assert.Less(chairFastest, 0.6f);
            Assert.Greater(nearest, 0.1f, "The legs do not cross.");
            Assert.Greater(below, 0f, "No hand comes through the desk.");
            Assert.Less(through, 0.2f, "No sleeve stays in an armrest.");
            // From here on all is as if she had only sat there.
            yield return Do(executor.UseComputer("use again", "computer"));
            yield return Do(executor.LeaveComputer("leave again"));
            BackHome(home);
            yield return Do(executor.Stand("stand"));
            Assert.AreEqual(SeatState.Available, seat.State);
            yield return Do(executor.Sit("once more", "chair"), 40f);
            Assert.IsEmpty(interruptions);
        }

        [UnityTest, Eyes]
        public IEnumerator ComesToADeskFromEitherSide([Values(0f, 90f, 215f)] float turn, [Values(-1, 1)] int side)
        {
            AddWorkplace(turn, side);
            yield return null;
            yield return SitAtTheDesk();
            var home = ChairNow;
            float nearest = 1f;
            Create("Look").AddComponent<AfterAll>().Done = () =>
            {
                if (desk.Active) nearest = Mathf.Min(nearest, Vector3.Dot(Ankle(false) - Ankle(true), chair.right));
            };
            yield return Do(executor.UseComputer("use", "computer"));
            Assert.Less(Vector3.Angle(chair.forward, computer.Keyboard.rotation * Vector3.forward), 0.5f);
            yield return Do(executor.Type("type", 12));
            yield return Do(executor.LeaveComputer("leave"));
            Assert.Greater(nearest, 0.1f, "The legs do not cross.");
            BackHome(home);
            yield return Do(executor.Stand("stand"));
        }

        // A key counts at the moment in which a tip is on it, and the other tips lie on the keys all the time.
        [UnityTest, Eyes]
        public IEnumerator FingersHitTheKeys()
        {
            AddWorkplace();
            yield return null;
            yield return SitAtTheDesk();
            yield return Do(executor.UseComputer("use", "computer"));
            float lowest = 1f, highest = 0f;
            var counted = new List<float>();
            int keys = 0;
            Create("Look").AddComponent<AfterAll>().Done = () =>
            {
                if (executor.CurrentAction != "type") return;
                float all = 0f;
                foreach (bool leftSide in new[] { true, false })
                    for (int finger = 0; finger < 5; finger++)
                    {
                        float above = desk.ArmOf(leftSide).Fingers.Above(finger, computer.Keyboard).Value;
                        lowest = Mathf.Min(lowest, above);
                        highest = Mathf.Max(highest, above);
                        all = Mathf.Max(all, above);
                    }
                if (computer.Keys != keys) counted.Add(all);
                keys = computer.Keys;
            };
            yield return Do(executor.Type("type", 60), 40f);
            Debug.Log($"tips {lowest * 1000f:F1} to {highest * 1000f:F1} mm");
            Assert.Greater(lowest, -0.004f, "No finger goes into the keyboard.");
            Assert.Greater(highest, 0.008f, "They are lifted.");
            Assert.Less(highest, 0.03f);
            Assert.AreEqual(60, computer.Keys);
            Assert.Greater(counted.Count(gap => gap < 0.006f), counted.Count / 3, "Fingers are on the keys when these count.");
        }

        public enum Unfit { NotAComputer, Unknown, FixedSeat, FullHands, FarAway, NoLegRoom, NoWay, NoMotion, NoEyes }

        [UnityTest, Eyes]
        public IEnumerator RefusesAComputerThatSheCannotUse([Values] Unfit what)
        {
            AddWorkplace(0f, 1, what == Unfit.NoLegRoom ? 0.5f : Under, what != Unfit.FixedSeat, what == Unfit.FarAway ? 0.6f : 0.12f);
            yield return null;
            if (what == Unfit.FullHands)
            {
                // Beside the desk, where it is not in the way of the chair.
                Thing("cup", Shape.Cup, new Vector3(-0.75f, OnTop, 1.13f));
                yield return Take("cup");
            }
            yield return SitAtTheDesk();
            if (what == Unfit.NoWay) // Just behind her. Where she wants to go it is free, but the chair cannot turn.
                Box("Pole", new Vector3(-0.225f, 0.7f, 1f - Away), new Vector3(0.03f, 0.5f, 0.38f));
            if (what == Unfit.NoMotion) desk.enabled = false;
            if (what == Unfit.NoEyes) Object.Destroy(gaze);
            yield return null;
            var home = ChairNow;
            string reason = what switch
            {
                Unfit.NotAComputer => "NotAComputer", Unfit.Unknown => "UnknownObject", Unfit.FixedSeat => "SeatFixed", Unfit.FullHands => "HandsFull",
                Unfit.FarAway => "OutOfReach", Unfit.NoLegRoom => "UnsuitableSeat", Unfit.NoWay => "NoWayToDesk", _ => "MotionMissing"
            };
            var answer = executor.UseComputer("use", what == Unfit.NotAComputer ? "chair" : what == Unfit.Unknown ? "nothing" : "computer");
            Assert.AreEqual(ActionStatus.Rejected, answer.Status);
            Assert.AreEqual(reason, answer.Reason);
            yield return Wait(0.5f);
            BackHome(home);
            yield return Do(executor.Stand("stand"));
        }

        public enum Work { Coming, Typing, Clicking, Leaving }

        [UnityTest, Eyes]
        public IEnumerator StopsWhenToldTo([Values] Work during)
        {
            AddWorkplace();
            yield return null;
            yield return SitAtTheDesk();
            var home = ChairNow;
            var use = executor.UseComputer("use", "computer");
            if (during == Work.Coming)
            {
                yield return Wait(1.2f);
                Assert.IsTrue(executor.Cancel());
                Assert.IsFalse(executor.Cancel());
                yield return Done();
                Ended("use", ActionStatus.Cancelled);
            }
            else
            {
                yield return Do(use);
                string id = "work";
                var begun = during == Work.Typing ? executor.Type(id, 500) : during == Work.Clicking ? executor.ClickMouse(id) : executor.LeaveComputer(id);
                Assert.AreEqual(ActionStatus.Accepted, begun.Status, begun.Reason);
                yield return Wait(during == Work.Typing ? 2f : 0.4f);
                Assert.AreEqual(during != Work.Leaving, executor.Cancel(), "On the way back there is nothing to cancel.");
                yield return Done();
                Ended(id, during == Work.Leaving ? ActionStatus.Succeeded : ActionStatus.Cancelled);
                if (during != Work.Leaving)
                {
                    Assert.AreSame(computer, executor.Using, "She stays at the desk.");
                    Assert.Less(computer.Keys, 500);
                    Assert.AreEqual(0, computer.Clicks);
                    yield return Do(executor.Type("after", 5));
                    yield return Do(executor.LeaveComputer("leave"));
                }
            }
            BackHome(home);
            Assert.IsEmpty(interruptions);
            yield return Do(executor.Stand("stand"));
        }

        public enum Mishap { ComputerGone, ComputerMoved, MotionOff, EyesGone, SeatGone, SeatMoved, SitOff }
        public enum AtWork { Coming, Waiting, Typing, Leaving }

        [UnityTest, Eyes]
        public IEnumerator EndsInOrderWhenSomethingIsMissing([Values] AtWork moment, [Values] Mishap mishap)
        {
            AddWorkplace();
            yield return null;
            yield return SitAtTheDesk();
            var home = ChairNow;
            var order = new List<string>();
            executor.Completed += o => order.Add(o.ActionId + " " + o.Status);
            executor.Interrupted += o => order.Add(o.ActionId + " over");
            var use = executor.UseComputer("use", "computer");
            if (moment == AtWork.Coming) yield return Wait(1.5f);
            else yield return Do(use);
            if (moment == AtWork.Typing) executor.Type("work", 60);
            if (moment == AtWork.Leaving) executor.LeaveComputer("work");
            if (moment != AtWork.Coming) yield return Wait(1.6f);

            bool seatLost = mishap >= Mishap.SeatGone;
            if (mishap == Mishap.ComputerGone) computer.gameObject.SetActive(false);
            else if (mishap == Mishap.ComputerMoved) computer.transform.position += Vector3.right * 0.2f;
            else if (mishap == Mishap.MotionOff) desk.enabled = false;
            else if (mishap == Mishap.EyesGone) Object.Destroy(gaze);
            else if (mishap == Mishap.SeatGone) seat.gameObject.SetActive(false);
            else if (mishap == Mishap.SeatMoved) chair.position += Vector3.right * 0.3f;
            else motor.GetComponentInChildren<SitMotion>().enabled = false;
            yield return null;
            yield return null;
            float end = Time.time + 25f;
            while (desk.Active && executor.Using == null && Time.time < end)
            {
                Assert.IsTrue(executor.Busy, "She is not done before she is back.");
                yield return null;
            }
            yield return Done();
            Assert.AreEqual(order.Count, order.Distinct().Count(), "Nothing is told twice.");
            string reason = mishap == Mishap.MotionOff || mishap == Mishap.SitOff ? "Disabled" : mishap == Mishap.EyesGone ? "MotionMissing" : mishap.ToString();
            var over = interruptions.Where(o => o.ActionId == "use").Select(o => o.Reason).ToList();

            if (mishap == Mishap.EyesGone && moment != AtWork.Coming)
            {
                // The hands go on without them.
                if (moment == AtWork.Typing) Ended("work", ActionStatus.Succeeded);
                Assert.IsEmpty(over);
                if (moment != AtWork.Leaving) yield return Do(executor.LeaveComputer("leave"));
            }
            else if (moment == AtWork.Coming)
            {
                Ended("use", ActionStatus.Failed, reason);
                Assert.IsEmpty(over);
            }
            else if (moment == AtWork.Leaving && !seatLost && mishap != Mishap.MotionOff)
            {
                Ended("work", ActionStatus.Succeeded);
                Assert.IsEmpty(over);
            }
            else
            {
                if (moment != AtWork.Waiting) Ended("work", ActionStatus.Failed, reason);
                CollectionAssert.AreEqual(new[] { reason }, over, "She is told once that she no longer uses it.");
            }
            var sat = interruptions.Where(o => o.ActionId == "sit").Select(o => o.Reason).ToList();
            if (seatLost)
            {
                Assert.AreEqual(Posture.Standing, executor.Posture);
                CollectionAssert.AreEqual(new[] { reason }, sat);
                Assert.IsFalse(desk.Active);
                Assert.IsFalse(computer.On);
                Assert.AreEqual(SeatState.Available, seat.State);
                Assert.IsFalse(motor.Held);
                yield break;
            }
            Assert.IsEmpty(sat);
            BackHome(home);
            Assert.AreEqual(Posture.Sitting, executor.Posture);
            yield return Do(executor.Stand("stand"));
        }

        // Switched off, the part that runs the actions lets go of everything, and she comes back by herself.
        [UnityTest, Eyes]
        public IEnumerator ComesBackWhenTheActionsAreSwitchedOff()
        {
            AddWorkplace();
            yield return null;
            yield return SitAtTheDesk();
            var home = ChairNow;
            yield return Do(executor.UseComputer("use", "computer"));
            executor.Type("type", 300);
            yield return Wait(1f);
            executor.enabled = false;
            Ended("type", ActionStatus.Cancelled, "Disabled");
            yield return Wait(8f);
            BackHome(home);
            executor.enabled = true;
            yield return null;
            yield return Do(executor.Stand("stand"));
        }

        // Told to look at something else, she does so, and then her eyes come back to the display.
        [UnityTest, Eyes]
        public IEnumerator LooksElsewhereAtTheDesk()
        {
            AddWorkplace();
            yield return null;
            Thing("cup", Shape.Cup, new Vector3(-0.6f, OnTop, 1.4f));
            yield return SitAtTheDesk();
            yield return Do(executor.UseComputer("use", "computer"));
            executor.LookAt("look", "cup");
            yield return Wait(2f);
            Ended("look", ActionStatus.Succeeded);
            Assert.AreEqual("cup", executor.LookingAt.Id);
            yield return Do(executor.Type("blind", 10));
            executor.LookAhead("ahead");
            yield return Wait(2f);
            Ended("ahead", ActionStatus.Succeeded);
            Assert.IsTrue(gaze.OnTarget);
            yield return Do(executor.LeaveComputer("leave"));
        }
    }
}
#endif
