#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NUnit.Framework;
using PersonalAI.Actions;
using PersonalAI.Character;
using PersonalAI.Interactions;
using PersonalAI.World;
using UnityEngine;
using UnityEngine.TestTools;

namespace PersonalAI.Tests
{
    // What can be asked about the room, about Kei and about her actions. It has to agree with what is really there and with what
    // happens to a request.
    public sealed partial class GrabTests
    {
        private WorldObserver world;
        private int asked;

        private SceneObject Sight(string id, string label, Vector3 place)
        {
            var item = Create(id);
            item.SetActive(false);
            item.transform.position = place;
            var sight = item.AddComponent<SceneObject>();
            Fill(sight, fields =>
            {
                fields.FindProperty("id").stringValue = id;
                fields.FindProperty("label").stringValue = label;
            });
            item.SetActive(true);
            return sight;
        }

        private ActionResult Ask(string kind, string target, string id) => kind switch
        {
            "look_at" => executor.LookAt(id, target),
            "look_ahead" => executor.LookAhead(id),
            "sit" => executor.Sit(id, target),
            "stand" => executor.Stand(id),
            "pick_up" => executor.PickUp(id, target),
            "place" => executor.Place(id, target),
            "read" => executor.Read(id),
            "turn_page" => executor.TurnPage(id),
            "close_book" => executor.CloseBook(id),
            "use_computer" => executor.UseComputer(id, target),
            "type" => executor.Type(id, 12),
            "click_mouse" => executor.ClickMouse(id),
            "leave_computer" => executor.LeaveComputer(id),
            _ => throw new ArgumentException(kind)
        };

        private static Affordance Offered(WorldState state, string kind, string target) =>
            (target == null ? state.Character.Affordances : state.Find(target).Affordances).Single(one => one.Type == kind);

        // Everything said about her and the things is so, and whatever is called impossible is turned down for that reason.
        private WorldState Honest()
        {
            var state = world.Look();
            var kei = state.Character;
            Assert.AreEqual(executor.Posture == Posture.Sitting ? "sitting" : "standing", kei.Posture);
            Assert.AreEqual(walker.Position, kei.Position);
            Assert.AreEqual(walker.Active, kei.Moving);
            Assert.AreEqual(executor.Busy, kei.Busy);
            Assert.AreEqual(executor.CurrentAction, kei.Action?.ActionId);
            Assert.AreEqual(executor.Holding ? executor.Holding.Id : null, kei.HoldingId);
            if (kei.ReadingId != null) Assert.IsTrue(state.Find(kei.ReadingId).Open, "She reads an open book.");
            Assert.AreEqual(SceneObject.All.Count, state.Objects.Count);
            foreach (var item in state.Objects)
            {
                var real = SceneObject.Find(item.Id);
                Assert.AreEqual(real is Grabbable thing ? thing.Foot.position : real.transform.position, item.Position, item.Id);
                Assert.AreEqual(item.Id == kei.HoldingId, item.Carried, item.Id);
                if (item.Carried) Assert.IsNull(item.PlaceId);
                foreach (var one in item.Affordances) Refuses(one, item.Id);
            }
            foreach (var one in kei.Affordances) Refuses(one, null);
            return state;
        }

        private void Refuses(Affordance one, string target)
        {
            string reason = executor.Check(one.Type, target);
            if (reason == null) return;
            Assert.AreEqual(reason, one.Reason, one.Type + " " + target);
            string id = "refused " + asked++;
            var answer = Ask(one.Type, target, id);
            Assert.AreEqual(ActionStatus.Rejected, answer.Status, one.Type + " " + target);
            Assert.AreEqual(reason, answer.Reason, one.Type + " " + target);
            Assert.IsFalse(executor.Find(id, out _));
        }

        // Asks for something that is offered, and looks at everything all the time until it has ended.
        private IEnumerator Offers(string kind, string target = null, Action<WorldState> during = null)
        {
            Assert.IsNull(Offered(Honest(), kind, target).Reason, kind + " " + target);
            string id = "do " + asked++;
            var answer = Ask(kind, target, id);
            Assert.AreEqual(ActionStatus.Accepted, answer.Status, kind + " " + answer.Reason);
            Assert.IsTrue(executor.Find(id, out var record));
            Assert.IsTrue(record.Running);
            float end = Time.time + 40f;
            while (executor.Find(id, out record) && record.Running)
            {
                Assert.Less(Time.time, end, kind + " did not end.");
                var state = Honest();
                Assert.AreEqual(id, state.Character.Action?.ActionId ?? state.Character.Look?.ActionId);
                during?.Invoke(state);
                yield return null;
            }
            Assert.AreEqual(ActionStatus.Succeeded, record.Result.Status, kind + " " + record.Result.Reason);
            Assert.AreEqual(id, Honest().Ended.Last().Result.ActionId);
            while (executor.Busy) yield return null;
        }

        [UnityTest, Eyes, Timeout(300000)]
        public IEnumerator SaysWhatCanBeDoneWhileSheReads()
        {
            AddDesk();
            AddSeat();
            yield return null;
            Novel("book");
            Thing("cup", Shape.Cup, OnDesk(0.6f));
            Place("place", OnDesk(-0.5f));
            Sight("window", "창문", new Vector3(0f, 1.5f, 4f));
            world = new WorldObserver(executor);
            var state = Honest();
            Assert.AreEqual("book", state.Find("book").Kind);
            Assert.AreEqual(40, state.Find("book").Page);
            Assert.AreEqual("item", state.Find("cup").Kind);
            Assert.AreEqual("NotHolding", Offered(state, "place", "place").Reason);
            Assert.AreEqual("NotSitting", Offered(state, "stand", null).Reason);
            yield return Offers("look_at", "window");
            Assert.AreEqual("window", Honest().Character.LookTargetId);
            yield return Offers("look_ahead");
            yield return Offers("pick_up", "book", now => Assert.AreEqual("Busy", Offered(now, "sit", "sofa").Reason));
            yield return Settled();
            Assert.AreEqual("HandsFull", Offered(Honest(), "pick_up", "cup").Reason);
            yield return Offers("sit", "sofa", now => Assert.AreNotEqual("occupied", now.Find("sofa").State));
            yield return Wait(1f);
            state = Honest();
            Assert.AreEqual("occupied", state.Find("sofa").State);
            Assert.AreEqual("sofa", state.Character.SeatId);
            Assert.AreEqual("NotReading", Offered(state, "turn_page", "book").Reason);
            yield return Offers("read", "book");
            state = Honest();
            Assert.AreEqual("book", state.Character.ReadingId);
            Assert.IsTrue(state.Find("book").Open);
            Assert.AreEqual("Reading", Offered(state, "stand", null).Reason);
            yield return Offers("turn_page", "book");
            Assert.AreEqual(41, Honest().Find("book").Page);
            yield return Offers("close_book", "book");
            Assert.IsFalse(Honest().Find("book").Open);
            yield return Offers("stand");
            Assert.AreEqual("available", Honest().Find("sofa").State);
            yield return Offers("place", "place");
            state = Honest();
            Assert.AreEqual("place", state.Find("book").PlaceId);
            CollectionAssert.AreEqual(new[] { "book" }, state.Find("place").Items);
            Assert.IsEmpty(interruptions);
        }

        [UnityTest, Eyes, Timeout(300000)]
        public IEnumerator SaysWhatCanBeDoneAtTheDesk()
        {
            AddWorkplace();
            yield return null;
            world = new WorldObserver(executor);
            var home = new Pose(chair.position, chair.rotation);
            Assert.AreEqual("NotSitting", Offered(Honest(), "use_computer", "computer").Reason);
            yield return Offers("sit", "chair");
            yield return Wait(1f);
            int first = 0, last = 0;
            yield return Offers("use_computer", "computer", now =>
            {
                Assert.IsNull(now.Character.UsingId);
                if (first == 0) first = now.Revision;
                last = now.Revision;
            });
            // That the computer goes on, and what comes into sight.
            Assert.LessOrEqual(last - first, 3, "Rolling there is not news.");
            var state = Honest();
            Assert.AreEqual("computer", state.Character.UsingId);
            Assert.IsTrue(state.Find("computer").On);
            Assert.AreEqual("UsingComputer", Offered(state, "stand", null).Reason);
            yield return Offers("type", "computer");
            yield return Offers("click_mouse", "computer");
            yield return Offers("leave_computer", "computer");
            Assert.IsFalse(Honest().Find("computer").On);
            // Looking at it all the time has changed nothing.
            BackHome(home);
            yield return Offers("stand");
            Assert.IsEmpty(interruptions);
        }

        // Why the chair does not get there is said before she is asked to go.
        [UnityTest, Eyes]
        public IEnumerator SaysWhyTheComputerIsOutOfReach([Values("rolls", "legs", "blocked")] string what)
        {
            AddWorkplace(rolls: what != "rolls", legRoom: what == "legs" ? 0.5f : Under);
            yield return null;
            world = new WorldObserver(executor);
            yield return SitAtTheDesk();
            // The chair cannot turn there.
            if (what == "blocked") Box("Pole", new Vector3(-0.225f, 0.7f, 1f - Away), new Vector3(0.03f, 0.5f, 0.38f));
            Assert.AreEqual(what == "rolls" ? "SeatFixed" : what == "legs" ? "UnsuitableSeat" : "NoWayToDesk", Offered(Honest(), "use_computer", "computer").Reason);
        }

        // The number tells whether it is worth thinking again.
        [UnityTest]
        public IEnumerator CountsWhatChangesInTheRoom()
        {
            AddDesk();
            yield return null;
            var top = Top();
            var cup = Thing("cup", Shape.Cup, OnDesk(0f));
            var camera = Sight("camera", "카메라", new Vector3(0f, 2f, -3f));
            world = new WorldObserver(executor);
            var state = world.Look();
            Assert.AreEqual(1, state.Revision);
            Assert.AreEqual("top", state.Find("cup").PlaceId);
            int Changes()
            {
                int before = state.Revision;
                state = world.Look();
                return state.Revision - before;
            }
            yield return Wait(0.5f);
            Assert.AreEqual(0, Changes());
            camera.transform.position += Vector3.right * 2f;
            Assert.AreEqual(0, Changes(), "Kei only looks at it.");
            // A little is not worth it, but little by little it is.
            cup.transform.position += Vector3.right * 0.02f;
            Assert.AreEqual(0, Changes());
            cup.transform.position += Vector3.right * 0.02f;
            Assert.AreEqual(1, Changes());
            Assert.AreEqual(cup.Foot.position, state.Find("cup").Position);
            cup.MoveTo(new Pose(new Vector3(-2f, 0f, -1f), Quaternion.identity));
            Assert.AreEqual(1, Changes());
            Assert.IsNull(state.Find("cup").PlaceId);
            Assert.IsEmpty(state.Find("top").Items);
            // Things come and go while the room is in use.
            Thing("mug", Shape.Mug, OnDesk(0.5f));
            Assert.AreEqual(1, Changes());
            Assert.AreEqual("top", state.Find("mug").PlaceId);
            cup.gameObject.SetActive(false);
            Assert.AreEqual(1, Changes());
            Assert.IsNull(state.Find("cup"));
            top.gameObject.SetActive(false);
            Assert.AreEqual(1, Changes());
            Assert.IsNull(state.Find("mug").PlaceId);
            // On her way only setting off and arriving count.
            Assert.IsTrue(walker.MoveTo(new Vector3(-1.5f, 0f, -4f)));
            Assert.AreEqual(1, Changes());
            yield return null;
            int onTheWay = 0;
            while (walker.Active)
            {
                onTheWay += Changes();
                yield return null;
            }
            Assert.AreEqual(0, onTheWay);
            Assert.AreEqual(1, Changes());
            Assert.AreEqual(walker.Position, state.Character.Position);
            executor.enabled = false;
            Assert.AreEqual(1, Changes());
            Assert.AreEqual("Disabled", Offered(state, "pick_up", "mug").Reason);
            Assert.AreNotEqual(world.Look().SessionId, new WorldObserver(executor).Look().SessionId);
        }

        // Whoever lost the connection can ask what became of an action.
        [UnityTest]
        public IEnumerator RemembersWhatBecameOfActions()
        {
            AddDesk();
            AddSeat();
            yield return null;
            var top = Top();
            Thing("cup", Shape.Cup, OnDesk(0f));
            world = new WorldObserver(executor);
            ActionRecord Of(string id)
            {
                Assert.IsTrue(executor.Find(id, out var found), id);
                return found;
            }
            Assert.IsFalse(executor.Find("a", out _));
            Assert.IsFalse(executor.Find(null, out _));
            Assert.AreEqual(ActionStatus.Rejected, executor.Place("a", "top").Status);
            Assert.IsFalse(executor.Find("a", out _), "Nothing was begun.");
            // It is written down before anybody is told.
            bool told = false;
            executor.Completed += result => told = Of(result.ActionId).Result.Status == result.Status;
            executor.PickUp("a", "cup");
            Assert.IsTrue(Of("a").Running);
            executor.Cancel();
            yield return Done();
            Assert.IsTrue(told);
            Assert.AreEqual(ActionStatus.Cancelled, Of("a").Result.Status);
            executor.PickUp("b", "cup");
            yield return Done();
            Assert.AreEqual(ActionStatus.Succeeded, Of("b").Result.Status);
            Assert.IsNull(Of("b").Over);
            yield return Settled();
            executor.Place("c", "top");
            top.gameObject.SetActive(false);
            yield return Done();
            Assert.AreEqual(ActionStatus.Failed, Of("c").Result.Status);
            Assert.AreEqual("PlaceGone", Of("c").Result.Reason);
            executor.Sit("d", "sofa");
            yield return Done();
            yield return Wait(0.5f);
            // She did sit down. That it is over is another matter.
            seat.gameObject.SetActive(false);
            yield return Until(() => interruptions.Count > 0);
            Assert.AreEqual(ActionStatus.Succeeded, Of("d").Result.Status);
            Assert.AreEqual("SeatGone", Of("d").Over?.Reason);
            var state = world.Look();
            CollectionAssert.AreEqual(new[] { "a", "b", "c", "d" }, state.Ended.Select(one => one.Result.ActionId));
            StringAssert.Contains("\"over\":\"SeatGone\"", state.ToJson());
            // Only the last ones are listed, but all of them can be asked for.
            while (executor.Busy) yield return null;
            Place("other", OnDesk(0.5f));
            for (int i = 0; i < 7; i++)
            {
                Assert.AreEqual(ActionStatus.Accepted, executor.Place("more " + i, "other").Status);
                executor.Cancel();
                yield return Done(1f);
            }
            state = world.Look();
            Assert.AreEqual(8, state.Ended.Count);
            Assert.AreEqual("d", state.Ended[0].Result.ActionId);
            Assert.AreEqual(ActionStatus.Cancelled, Of("a").Result.Status);
        }

        private static IEnumerator Until(Func<bool> done, float limit = 10f)
        {
            float end = Time.time + limit;
            while (!done())
            {
                Assert.Less(Time.time, end);
                yield return null;
            }
        }

        [Serializable]
        private sealed class Told
        {
            [Serializable] public sealed class Can { public string type, reason; public bool possible; }
            [Serializable] public sealed class Thing { public string object_id, label, kind, state, place_id; public float[] position; public float distance; public string[] items; public Can[] affordances; }
            [Serializable] public sealed class Someone { public float[] position; public string posture, holding_id; public Can[] affordances; }
            public int schema_version, revision;
            public string session_id;
            public Someone character;
            public Thing[] objects;
        }

        // Whatever a label contains and however numbers are written on this computer.
        [UnityTest]
        public IEnumerator WritesJsonThatCanBeRead()
        {
            AddDesk();
            yield return null;
            Top();
            var cup = Thing("cup", Shape.Cup, OnDesk(0.25f));
            const string Label = "그 \"큰\" 창\\문\n옆\t1";
            Sight("window", Label, new Vector3(-1.234f, 1.5f, 0f));
            Sight("nameless", null, Vector3.forward);
            Assert.AreEqual("[null,null,0.1,-2]", JsonText.Write(new[] { float.NaN, float.NegativeInfinity, 0.1f, -2f }));
            var culture = CultureInfo.CurrentCulture;
            string json;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                json = new WorldObserver(executor).Look().ToJson();
            }
            finally
            {
                CultureInfo.CurrentCulture = culture;
            }
            StringAssert.Contains("\"position\":[-1.23,1.5,0", json);
            StringAssert.Contains("\"holding_id\":null", json);
            var read = JsonUtility.FromJson<Told>(json);
            Assert.AreEqual(WorldState.SchemaVersion, read.schema_version);
            Assert.AreEqual(1, read.revision);
            Assert.IsNotEmpty(read.session_id);
            Assert.AreEqual("standing", read.character.posture);
            Assert.AreEqual(Label, read.objects.Single(one => one.object_id == "window").label);
            var told = read.objects.Single(one => one.object_id == "cup");
            Assert.AreEqual("top", told.place_id);
            Assert.AreEqual("available", told.state);
            Assert.AreEqual(cup.Foot.position.x, told.position[0], 0.006f);
            Assert.IsTrue(told.affordances.Single(one => one.type == "pick_up").possible);
            CollectionAssert.AreEqual(new[] { "cup" }, read.objects.Single(one => one.object_id == "top").items);
        }
    }
}
#endif
