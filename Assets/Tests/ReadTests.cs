#if UNITY_EDITOR
using System.Collections;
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
    // Reading the thing in her hands while she sits. It uses the room, the bones and the things of the other tests with the hands.
    public sealed partial class GrabTests
    {
        // The way up from the thing on her lap, seen from the body.
        private Vector3 onTheLap;

        // Around: how the book is turned on its foot.
        private Book Novel(string id, float around = 180f, int page = 40)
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
            var book = item.AddComponent<Book>();
            Fill(book, fields =>
            {
                fields.FindProperty("binding").objectReferenceValue = binding;
                fields.FindProperty("cover").objectReferenceValue = cover;
                fields.FindProperty("page").intValue = page;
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

        [UnityTest]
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

        [UnityTest]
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

        [UnityTest]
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

        [UnityTest]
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

        [UnityTest]
        public IEnumerator StopsReadingWhenTheSeatIsGone([Values] bool whileOpening)
        {
            AddDesk();
            AddSeat();
            yield return null;
            var book = Novel("book");
            yield return SitWithIt("book");
            executor.Read("read");
            if (whileOpening) yield return Wait(3f);
            else yield return Done();
            seat.gameObject.SetActive(false);
            yield return Wait(8f);
            if (whileOpening) Ended("read", ActionStatus.Failed, outcomes.Last(o => o.ActionId == "read").Reason);
            else Assert.AreEqual(1, interruptions.Count(o => o.ActionId == "read"));
            Assert.IsFalse(hands.Reading);
            Assert.AreEqual(0f, book.Open);
            Assert.AreSame(book.Item, executor.Holding);
        }

        [UnityTest]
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

        [UnityTest]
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
