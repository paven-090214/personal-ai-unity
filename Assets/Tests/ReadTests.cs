#if UNITY_EDITOR
using System;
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
using Object = UnityEngine.Object;

namespace PersonalAI.Tests
{
    // Reading the thing in her hands while she sits. It uses the room, the bones and the things of the other tests with the hands.
    public sealed partial class GrabTests
    {
        // A test in which she sees, and sits with bent legs. Without that she could not look at a book on her lap.
        [AttributeUsage(AttributeTargets.Method)]
        private sealed class EyesAttribute : Attribute { }

        // The way up from the thing on her lap, seen from the body.
        private Vector3 onTheLap;
        private GazeMotion gaze;

        private static bool NeedsEyes => typeof(GrabTests).GetMethod(TestContext.CurrentContext.Test.MethodName).IsDefined(typeof(EyesAttribute), false);

        private void AddEyes(GameObject model, StillBody pose, Transform chest, Transform hips)
        {
            Transform Next(HumanBodyBones name, Transform parent, float up)
            {
                var bone = new GameObject(name.ToString()).transform;
                bone.SetParent(parent, false);
                bone.localPosition = Vector3.up * up;
                pose.Keep(bone);
                return bones[name] = bone;
            }
            var neck = Next(HumanBodyBones.Neck, chest, 0.21f);
            var head = Next(HumanBodyBones.Head, neck, 0.08f);
            gaze = model.AddComponent<GazeMotion>();
            Fill(gaze, fields =>
            {
                fields.FindProperty("head").objectReferenceValue = head;
                fields.FindProperty("neck").objectReferenceValue = neck;
                fields.FindProperty("chest").objectReferenceValue = chest;
                fields.FindProperty("spine").objectReferenceValue = chest.parent;
            });
            pose.Sits(hips, new Vector3(0f, 0.45f, 0f), Quaternion.identity);
            foreach (var name in new[] { HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg })
            {
                var knee = bones[name].GetChild(0);
                pose.Sits(bones[name], bones[name].localPosition, Quaternion.Euler(-85f, 0f, 0f));
                pose.Sits(knee, knee.localPosition, Quaternion.Euler(85f, 0f, 0f));
            }
        }

        // Around: how the book is turned on its foot.
        private Book Novel(string id, float around = 180f, int page = 40, int leaves = 120)
        {
            var thing = Thing(id, Shape.Flat, OnDesk(0f));
            var item = thing.gameObject;
            item.SetActive(false);
            var foot = thing.Foot;
            var turned = foot.rotation * Quaternion.Euler(0f, around, 0f);
            var binding = new GameObject("Binding").transform;
            float wide = Mathf.Abs(Mathf.Cos(around * Mathf.Deg2Rad)) > 0.5f ? thing.Size.x : thing.Size.z;
            binding.SetPositionAndRotation(foot.position - turned * Vector3.right * (wide * 0.5f), turned);
            binding.SetParent(item.transform.Find("Foot"), true);
            var cover = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            created.Add(cover);
            item.AddComponent<MeshRenderer>().sharedMaterial = cover;
            var book = item.AddComponent<Book>();
            Fill(book, fields =>
            {
                fields.FindProperty("binding").objectReferenceValue = binding;
                fields.FindProperty("cover").objectReferenceValue = cover;
                fields.FindProperty("page").intValue = page;
                fields.FindProperty("leaves").intValue = leaves;
            });
            item.SetActive(true);
            return book;
        }

        private IEnumerator SitWithIt(string id)
        {
            yield return Take(id);
            Assert.AreEqual(ActionStatus.Accepted, executor.Sit("sit with " + id, "sofa").Status);
            yield return Done();
            Ended("sit with " + id, ActionStatus.Succeeded);
            yield return Wait(1f);
            var held = Grabbable.Find(id);
            onTheLap = Quaternion.Inverse(motor.transform.rotation) * held.Foot.rotation * Vector3.up;
        }

        private IEnumerator OpenIt(string id = "read")
        {
            Assert.AreEqual(ActionStatus.Accepted, executor.Read(id).Status);
            yield return Done();
            Ended(id, ActionStatus.Succeeded);
        }

        private static Transform Drawn(Book book) => book.transform.Find("Pages");

        // It lies shut on her lap, in her hand.
        private void OnTheLap(Book book)
        {
            Assert.AreEqual(BookStage.Shut, hands.BookStage);
            Assert.IsNull(executor.Reading);
            Assert.AreEqual(0f, book.Open);
            Assert.AreSame(book.Item, executor.Holding);
            Assert.Less(FromWrist(book.Item), 0.25f, "It stays in the hand.");
            Assert.Less(Vector3.Angle(book.Item.Foot.rotation * Vector3.up, motor.transform.rotation * onTheLap), 5f, "It lies there as before.");
        }

        [UnityTest, Eyes]
        public IEnumerator ReadsWhileSheSits([Values(30, 60, 120)] int rate)
        {
            Time.captureFramerate = rate;
            AddDesk();
            AddSeat();
            yield return null;
            var book = Novel("book");
            Place("place", OnDesk(0.5f));
            Assert.AreEqual("NotSitting", executor.Read("early").Reason);
            yield return SitWithIt("book");
            Assert.AreEqual("NotReading", executor.TurnPage("no").Reason);
            Assert.AreEqual("NotReading", executor.CloseBook("no").Reason);

            Transform left = bones[HumanBodyBones.LeftHand], right = bones[HumanBodyBones.RightHand];
            Vector3 leftWas = left.position, rightWas = right.position, bookWas = book.Item.Foot.position;
            float fastest = 0f, bookFastest = 0f;
            IEnumerator Watch()
            {
                while (executor.Busy)
                {
                    yield return null;
                    fastest = Mathf.Max(fastest, Vector3.Distance(left.position, leftWas) / Time.deltaTime, Vector3.Distance(right.position, rightWas) / Time.deltaTime);
                    bookFastest = Mathf.Max(bookFastest, Vector3.Distance(book.Item.Foot.position, bookWas) / Time.deltaTime);
                    leftWas = left.position;
                    rightWas = right.position;
                    bookWas = book.Item.Foot.position;
                }
            }
            Assert.AreEqual(ActionStatus.Accepted, executor.Read("read").Status);
            Assert.AreEqual(ActionStatus.Rejected, executor.Read("again").Status);
            yield return Watch();
            Ended("read", ActionStatus.Succeeded);
            Assert.AreEqual(1f, book.Open);
            Assert.AreSame(book, executor.Reading);
            var spine = Drawn(book);
            Assert.Greater(Vector3.Dot(spine.forward, motor.transform.forward), 0.3f, "The top of the page points away from her.");
            Assert.Less(Vector3.Dot(spine.up, motor.transform.forward), -0.3f, "The page faces her.");
            Assert.AreEqual(0f, Vector3.Dot(spine.position - motor.transform.position, motor.transform.right), 0.02f, "The spine is before her.");
            foreach (var hand in new[] { left, right })
            {
                var seen = Quaternion.Inverse(spine.rotation) * (hand.position - spine.position);
                Assert.AreEqual(hand == left ? -1f : 1f, Mathf.Sign(seen.x), "One hand on each side.");
                Assert.AreEqual(book.Size.x, Mathf.Abs(seen.x), 0.12f, "It holds the outer edge.");
            }
            yield return Wait(1f);
            Assert.AreEqual("AlreadyReading", executor.Read("again").Reason);
            Assert.AreEqual("Reading", executor.Stand("up").Reason);

            int page = book.Page;
            Assert.AreEqual(ActionStatus.Accepted, executor.TurnPage("leaf").Status);
            Assert.IsFalse(executor.Cancel(), "A leaf on its way is finished.");
            yield return Watch();
            Ended("leaf", ActionStatus.Succeeded);
            Assert.AreEqual(page + 1, book.Page);
            Assert.AreEqual(1f, book.Open);

            Assert.AreEqual(ActionStatus.Accepted, executor.CloseBook("close").Status);
            yield return Watch();
            Ended("close", ActionStatus.Succeeded);
            yield return Settled();
            OnTheLap(book);
            Assert.Less(fastest, 4f, "No hand jumps.");
            Assert.Less(bookFastest, 2f, "The book does not jump.");

            // At the bookmark.
            yield return OpenIt("read 2");
            Assert.AreEqual(page + 1, book.Page);
            executor.CloseBook("close 2");
            yield return Done();
            executor.Stand("stand");
            yield return Done();
            Ended("stand", ActionStatus.Succeeded);
            Assert.AreEqual(ActionStatus.Accepted, executor.Place("put", "place").Status);
            yield return Done();
            Ended("put", ActionStatus.Succeeded);
            Assert.IsEmpty(interruptions);
        }

        [UnityTest, Eyes]
        public IEnumerator TurnsTheBookTheRightWayRound([Values(0f, 90f, 180f, 270f)] float around)
        {
            AddDesk();
            AddSeat();
            yield return null;
            var book = Novel("book", around);
            yield return SitWithIt("book");
            yield return OpenIt();
            var spine = Drawn(book);
            Assert.Greater(Vector3.Dot(spine.forward, motor.transform.forward), 0.3f);
            Assert.Greater(Vector3.Dot(spine.right, motor.transform.right), 0.95f);
            executor.CloseBook("close");
            yield return Done();
            yield return Settled();
            OnTheLap(book);
        }

        [UnityTest, Eyes]
        public IEnumerator CanStopWhileSheOpensIt([Values(0.2f, 1.5f, 3f, 4f)] float after)
        {
            AddDesk();
            AddSeat();
            yield return null;
            var book = Novel("book");
            yield return SitWithIt("book");
            executor.Read("read");
            yield return Wait(after);
            Assert.IsTrue(executor.Cancel());
            yield return Done();
            Ended("read", ActionStatus.Cancelled);
            yield return Settled();
            OnTheLap(book);
            Assert.IsEmpty(interruptions);
            yield return OpenIt("read 2");
        }

        [UnityTest, Eyes]
        public IEnumerator RejectsWhatCannotBeRead()
        {
            AddDesk();
            AddSeat();
            yield return null;
            var book = Novel("book", 180f, 119);
            var plain = Thing("plain", Shape.Flat, OnDesk(0.6f));
            executor.Sit("sit first", "sofa");
            yield return Done();
            Assert.AreEqual("NotHolding", executor.Read("a").Reason);
            executor.Stand("stand");
            yield return Done();
            yield return SitWithIt("book");
            yield return OpenIt();
            Assert.AreEqual("LastPage", executor.TurnPage("b").Reason);
            executor.CloseBook("close");
            yield return Done();
            executor.Stand("stand 2");
            yield return Done();
            executor.Place("put", Place("place", OnDesk(0f)).Id);
            yield return Done();
            Ended("put", ActionStatus.Succeeded);
            yield return SitWithIt("plain");
            Assert.AreSame(plain, executor.Holding);
            Assert.AreEqual("NotReadable", executor.Read("c").Reason);
        }

        [UnityTest, Eyes]
        public IEnumerator ReadsOnlyWithHerEyesOnThePage()
        {
            AddDesk();
            AddSeat();
            yield return null;
            var book = Novel("book");
            var clock = new GameObject("clock");
            created.Add(clock);
            clock.SetActive(false);
            Fill(clock.AddComponent<SceneObject>(), fields => fields.FindProperty("id").stringValue = "clock");
            clock.transform.position = new Vector3(-3f, 1.4f, -5f);
            clock.SetActive(true);
            yield return SitWithIt("book");

            gaze.enabled = false;
            Assert.AreEqual("MotionMissing", executor.Read("blind").Reason);
            gaze.enabled = true;
            executor.Read("blinded");
            yield return Wait(2f);
            gaze.enabled = false;
            yield return Done();
            Ended("blinded", ActionStatus.Failed, "MotionMissing");
            OnTheLap(book);
            gaze.enabled = true;
            yield return Settled();

            // Her eyes are on something, but it is not the book.
            executor.Read("elsewhere");
            yield return Wait(2f);
            Assert.AreEqual(ActionStatus.Accepted, executor.LookAt("look", "clock").Status);
            yield return Done();
            Ended("look", ActionStatus.Succeeded);
            Ended("elsewhere", ActionStatus.Failed, "LookingAway");
            OnTheLap(book);
            yield return Settled();

            // She looks back in time.
            executor.Read("back");
            yield return Wait(2f);
            executor.LookAt("look 2", "clock");
            while (hands.BookStage != BookStage.Open) yield return null;
            yield return Wait(1f);
            Assert.IsTrue(executor.Busy);
            executor.LookAhead("ahead");
            yield return Done();
            Ended("back", ActionStatus.Succeeded);
            Assert.IsTrue(gaze.OnTarget);
            // While she reads she may look around.
            executor.LookAt("look 3", "clock");
            yield return Wait(7f);
            Assert.AreSame(book, executor.Reading);
            Assert.IsEmpty(interruptions);
        }

        // The part that turns her eyes is taken away altogether, while she opens the book or while she reads.
        [UnityTest, Eyes]
        public IEnumerator EndsWhenHerEyesAreTakenAway([Values] bool whileOpening)
        {
            AddDesk();
            AddSeat();
            yield return null;
            var book = Novel("book");
            yield return SitWithIt("book");
            executor.Read("read");
            if (whileOpening) yield return Wait(2f);
            else yield return Done();
            Object.Destroy(gaze);
            yield return Done();
            if (whileOpening) Ended("read", ActionStatus.Failed, "MotionMissing");
            else
            {
                yield return Wait(1f);
                Assert.AreSame(book, executor.Reading, "The book stays open.");
                Assert.AreEqual(ActionStatus.Accepted, executor.TurnPage("leaf").Status);
                yield return Done();
                executor.CloseBook("close");
                yield return Done();
                Ended("close", ActionStatus.Succeeded);
            }
            OnTheLap(book);
            Assert.AreEqual("MotionMissing", executor.Read("blind").Reason);
            Assert.AreEqual(LookState.Ahead, executor.LookState);
            executor.Stand("stand");
            yield return Done();
            Ended("stand", ActionStatus.Succeeded);
            Assert.IsEmpty(interruptions);
        }

        public enum Moment { Opening, Reading, Turning, Closing }
        public enum Trouble { SeatGone, SeatMoved, Disabled }

        // She has to get up. The book is shut by then or a little later, and only after that she does something else.
        [UnityTest, Eyes]
        public IEnumerator EndsInOrderWhenSheLosesHerSeat([Values] Moment moment, [Values] Trouble trouble)
        {
            AddDesk();
            AddSeat();
            yield return null;
            var book = Novel("book");
            Place("place", OnDesk(0.5f));
            yield return SitWithIt("book");
            var order = new List<string>();
            executor.Completed += o => order.Add(o.ActionId + " " + o.Status);
            executor.Interrupted += o => order.Add(o.ActionId + " over");
            executor.Read("read");
            if (moment == Moment.Opening) yield return Wait(3f);
            else yield return Done();
            int page = book.Page;
            if (moment == Moment.Turning) executor.TurnPage("leaf");
            if (moment == Moment.Closing) executor.CloseBook("close");
            if (moment != Moment.Opening) yield return Wait(0.6f);

            if (trouble == Trouble.SeatGone) seat.gameObject.SetActive(false);
            else if (trouble == Trouble.SeatMoved) seat.transform.position += Vector3.right * 0.2f;
            else motor.GetComponentInChildren<SitMotion>().enabled = false;
            float end = Time.time + 20f, farthest = 0f, apart = 0f;
            Create("Look").AddComponent<AfterAll>().Done = () =>
            {
                if (!hands.Reading) return;
                farthest = Mathf.Max(farthest, FromWrist(book.Item));
                // Until she begins to shut it, or turns a leaf, each hand has its own half of the open book.
                if (book.Open < 1f || hands.BookStage != BookStage.Open && hands.BookStage != BookStage.Shutting) return;
                foreach (bool leftSide in new[] { true, false })
                {
                    var half = book.Half(leftSide, 1f);
                    var wrist = Drawn(book).position + Drawn(book).rotation * (half.position + half.rotation * new Vector3((leftSide ? -1f : 1f) * book.Size.x, 0f, 0f));
                    apart = Mathf.Max(apart, Vector3.Distance(wrist, bones[leftSide ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand].position));
                }
            };
            yield return null;
            yield return null;
            while (hands.Reading && Time.time < end)
            {
                Assert.IsTrue(executor.Busy, "She is not done before the book is shut.");
                Assert.AreEqual("Busy", executor.Place("too early", "place").Reason);
                yield return null;
            }
            yield return Done();
            Assert.Less(farthest, 0.25f, "It does not hang in the air.");
            Assert.Less(apart, 0.15f, "Both hands have hold of the open book.");
            Assert.AreEqual(Posture.Standing, executor.Posture);
            Assert.AreEqual(SeatState.Available, seat.State);
            Assert.AreEqual(0f, book.Open);
            Assert.AreSame(book.Item, executor.Holding);
            string reason = trouble.ToString();
            var sat = interruptions.Where(o => o.ActionId == "sit with book").ToList();
            Assert.AreEqual(1, sat.Count, "She is told once that she no longer sits.");
            Assert.AreEqual(reason, sat[0].Reason);
            Assert.AreEqual(Posture.Standing, sat[0].Posture);
            var read = interruptions.Where(o => o.ActionId == "read").Select(o => o.Reason).ToList();
            if (moment == Moment.Opening)
            {
                Ended("read", ActionStatus.Failed, reason);
                Assert.IsEmpty(read);
            }
            else
            {
                Ended("read", ActionStatus.Succeeded);
                // She shut it as she was told to.
                CollectionAssert.AreEqual(moment == Moment.Closing ? new string[0] : new[] { reason }, read);
            }
            if (moment == Moment.Turning)
            {
                Ended("leaf", ActionStatus.Succeeded);
                Assert.AreEqual(page + 1, book.Page);
                Assert.Less(order.IndexOf("leaf Succeeded"), order.IndexOf("read over"));
            }
            if (moment == Moment.Closing) Ended("close", ActionStatus.Succeeded);
            Assert.AreEqual(order.Count, order.Distinct().Count(), "Nothing is told twice.");

            // What comes next begins from a clean state.
            Assert.AreEqual(ActionStatus.Accepted, executor.Place("put", "place").Status);
            yield return Done();
            Ended("put", ActionStatus.Succeeded);
            yield return Settled();
            HandsFree();
        }

        // Only what makes it a book that opens is gone, not the thing in her hands.
        [UnityTest, Eyes]
        public IEnumerator StopsReadingWhenItNoLongerOpens([Values] Moment moment, [Values] bool destroyed)
        {
            AddDesk();
            AddSeat();
            yield return null;
            var book = Novel("book");
            var item = book.Item;
            var solid = item.GetComponent<MeshRenderer>();
            Assert.IsFalse(solid.enabled);
            yield return SitWithIt("book");
            executor.Read("read");
            if (moment == Moment.Opening) yield return Wait(3f);
            else yield return Done();
            string asked = moment == Moment.Opening ? "read" : moment == Moment.Turning ? "leaf" : moment == Moment.Closing ? "close" : null;
            if (moment == Moment.Turning) executor.TurnPage("leaf");
            if (moment == Moment.Closing) executor.CloseBook("close");
            if (moment != Moment.Opening) yield return Wait(0.6f);
            if (destroyed) Object.Destroy(book);
            else book.enabled = false;
            yield return Wait(0.2f);
            Assert.IsFalse(hands.Reading);
            Assert.IsNull(executor.Reading);
            Assert.IsFalse(executor.Busy);
            if (asked != null) Ended(asked, ActionStatus.Failed, "NotReadable");
            Assert.AreEqual(moment == Moment.Opening ? 0 : 1, interruptions.Count(o => o.ActionId == "read" && o.Reason == "NotReadable"));
            Assert.AreSame(item, executor.Holding);
            Assert.IsTrue(solid.enabled, "The closed model is seen again.");
            var pages = item.transform.Find("Pages");
            Assert.IsTrue(!pages || !pages.gameObject.activeInHierarchy);
            yield return Wait(1f);
            Assert.Less(FromWrist(item), 0.25f, "It stays in the hand.");
            Assert.AreEqual("NotReadable", executor.Read("again").Reason);
            if (!destroyed)
            {
                book.enabled = true;
                Assert.IsFalse(solid.enabled);
                Assert.IsTrue(pages.gameObject.activeInHierarchy);
                Assert.AreEqual(0f, book.Open);
                yield return OpenIt("read 2");
                executor.CloseBook("close 2");
                yield return Done();
            }
            executor.Stand("stand");
            yield return Done();
            Ended("stand", ActionStatus.Succeeded);
        }

        // From the first leaf to the last one the pages move from one hand to the other.
        [UnityTest, Eyes]
        public IEnumerator FingersStayOnThePagesUntilTheLastLeaf()
        {
            Time.captureFramerate = 30;
            AddDesk();
            AddSeat();
            yield return null;
            var book = Novel("book", 180f, 1, 40);
            yield return SitWithIt("book");
            yield return OpenIt();
            var spine = Drawn(book);
            var gaps = new List<string>();
            float least = 1f, most = 0f, leftGap = 0f, rightGap = 0f;
            float Gap(bool leftSide)
            {
                Vector3 last = bones[leftSide ? HumanBodyBones.LeftThumbDistal : HumanBodyBones.RightThumbDistal].position;
                var pad = last + (last - bones[leftSide ? HumanBodyBones.LeftThumbIntermediate : HumanBodyBones.RightThumbIntermediate].position) * 0.48f;
                var half = book.Half(leftSide, 1f);
                return (Quaternion.Inverse(half.rotation) * (Quaternion.Inverse(spine.rotation) * (pad - spine.position) - half.position)).y - book.Thickness(leftSide);
            }
            // The fingers are only in place once the frame is done.
            Create("Look").AddComponent<AfterAll>().Done = () =>
            {
                leftGap = Gap(true);
                rightGap = Gap(false);
            };
            while (true)
            {
                yield return Wait(0.4f);
                least = Mathf.Min(least, leftGap, rightGap);
                most = Mathf.Max(most, leftGap, rightGap);
                if (book.Page % 10 == 1 || !book.HasNext) gaps.Add($"{book.Page}: {leftGap * 1000f:F1} {rightGap * 1000f:F1}");
                if (!book.HasNext) break;
                string id = "leaf " + book.Page;
                Assert.AreEqual(ActionStatus.Accepted, executor.TurnPage(id).Status);
                yield return Done();
                Ended(id, ActionStatus.Succeeded);
            }
            Debug.Log("Thumbs over the pages in mm: " + string.Join(", ", gaps));
            Assert.AreEqual(39, book.Page);
            Assert.AreEqual("LastPage", executor.TurnPage("none").Reason);
            // The bone lies in the middle of the thumb.
            Assert.Greater(least, 0.002f, "No thumb sinks into the pages.");
            Assert.Less(most, 0.014f, "No thumb hangs over them.");
        }

        [UnityTest, Eyes]
        public IEnumerator StopsReadingWhenTheBookIsGone([Values] bool destroyed)
        {
            AddDesk();
            AddSeat();
            yield return null;
            var book = Novel("book");
            yield return SitWithIt("book");
            yield return OpenIt();
            if (destroyed) Object.DestroyImmediate(book.gameObject);
            else book.gameObject.SetActive(false);
            yield return Wait(2f);
            Assert.AreEqual(1, interruptions.Count(o => o.ActionId == "read" && o.Reason == "ObjectGone"));
            Assert.IsFalse(hands.Reading);
            Assert.AreEqual(HandStage.Free, hands.Stage);
            executor.Stand("stand");
            yield return Done();
            Ended("stand", ActionStatus.Succeeded);
        }

        [UnityTest, Eyes]
        public IEnumerator SwitchingOffShutsTheBook()
        {
            AddDesk();
            AddSeat();
            yield return null;
            var book = Novel("book");
            yield return SitWithIt("book");
            yield return OpenIt();
            hands.enabled = false;
            yield return Wait(0.5f);
            Assert.AreEqual(0f, book.Open);
            Assert.AreEqual(1, interruptions.Count(o => o.ActionId == "read" && o.Reason == "Disabled"));
            Assert.AreEqual(GrabState.Available, book.Item.State);
        }
    }
}
#endif
