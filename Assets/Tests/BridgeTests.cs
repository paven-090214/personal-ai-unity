#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using NUnit.Framework;
using PersonalAI.Actions;
using PersonalAI.Bridge;
using PersonalAI.Character;
using PersonalAI.Interactions;
using UnityEngine;
using UnityEngine.TestTools;

namespace PersonalAI.Tests
{
    // The other end of a connection. It never waits: whoever uses it lets the server pump in between.
    internal sealed class Caller : IDisposable
    {
        private readonly TcpClient client = new TcpClient { NoDelay = true };
        private readonly List<byte> read = new List<byte>();
        public bool Closed { get; private set; }

        public Caller(int port) => client.Connect(IPAddress.Loopback, port);

        public void Send(string text) => Send(Encoding.UTF8.GetBytes(text));
        public void Send(byte[] bytes) => client.GetStream().Write(bytes, 0, bytes.Length);

        // The next whole line, or null.
        public string Line()
        {
            var part = new byte[65536];
            while (!Closed && client.Client.Poll(0, SelectMode.SelectRead))
            {
                int count = client.Client.Receive(part, 0, part.Length, SocketFlags.None, out var error);
                if (count == 0 || error != SocketError.Success) Closed = true;
                else read.AddRange(part.Take(count));
            }
            int end = read.IndexOf((byte)'\n');
            if (end < 0) return null;
            string line = Encoding.UTF8.GetString(read.GetRange(0, end).ToArray());
            read.RemoveRange(0, end + 1);
            return line;
        }

        public void Dispose() => client.Dispose();
    }

    // The lines alone, without Kei.
    public sealed class LineServerTests
    {
        private LineServer server;
        private readonly List<string> heard = new List<string>();
        private readonly List<Caller> callers = new List<Caller>();
        private Func<string, string> answer;

        [SetUp]
        public void SetUp()
        {
            heard.Clear();
            answer = line => "re " + line;
            server = new LineServer(0, line =>
            {
                heard.Add(line);
                return answer(line);
            });
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var caller in callers) caller.Dispose();
            callers.Clear();
            server.Dispose();
        }

        private Caller Call()
        {
            var caller = new Caller(server.Port);
            callers.Add(caller);
            return caller;
        }

        // Lets the server work until it happens. The computer needs a moment to pass things on.
        private bool Comes(Func<bool> done, int tries = 300)
        {
            for (int i = 0; i < tries; i++)
            {
                server.Pump();
                if (done()) return true;
                System.Threading.Thread.Sleep(1);
            }
            return false;
        }

        private string Next(Caller caller)
        {
            string line = null;
            Assert.IsTrue(Comes(() => (line = caller.Line()) != null), "There was no answer.");
            return line;
        }

        [Test]
        public void AnswersEveryLineInOrder()
        {
            var one = Call();
            var other = Call();
            one.Send("컵\nb\nc");
            other.Send("x\n");
            Assert.AreEqual("re 컵", Next(one));
            Assert.AreEqual("re b", Next(one));
            Assert.AreEqual("re x", Next(other));
            Assert.IsFalse(Comes(() => one.Line() != null, 20), "The third line has not ended yet.");
            // Even a letter may come in two pieces.
            var rest = Encoding.UTF8.GetBytes("책\n");
            one.Send(rest.Take(2).ToArray());
            Assert.IsFalse(Comes(() => one.Line() != null, 20));
            one.Send(rest.Skip(2).ToArray());
            Assert.AreEqual("re c책", Next(one));
            // Many at once take more than one pump, and none is lost.
            one.Send(string.Concat(Enumerable.Range(0, 100).Select(i => i + "\n")));
            for (int i = 0; i < 100; i++) Assert.AreEqual("re " + i, Next(one));
            // One goes, the other stays.
            other.Dispose();
            Assert.IsTrue(Comes(() => server.Clients == 1));
            one.Send("d\n");
            Assert.AreEqual("re d", Next(one));
        }

        [Test]
        public void ClosesWhatIsNoProgramOfOurs([Values("junk", "long", "letters")] string what)
        {
            answer = line => line.StartsWith("{") ? "ok" : null;
            var caller = Call();
            // A web page can make the browser send this. What comes after the first line must not be obeyed.
            if (what == "junk") caller.Send("POST / HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n{\"op\":\"act\"}\n");
            if (what == "long") caller.Send(new byte[20000]);
            if (what == "letters") caller.Send(new byte[] { (byte)'{', 0xff, 0xfe, (byte)'\n' });
            Assert.IsTrue(Comes(() => caller.Line() == null && caller.Closed));
            Assert.AreEqual(0, server.Clients);
            Assert.IsFalse(heard.Any(line => line.StartsWith("{")));
            var next = Call();
            next.Send("{}\n");
            Assert.AreEqual("ok", Next(next));
        }

        // Somebody who does not read his answers keeps neither the room nor the others waiting.
        [Test]
        public void DoesNotWaitForSomebodySlow()
        {
            string large = new string('a', 4000000);
            answer = line => line == "large" ? large : "re " + line;
            var slow = Call();
            slow.Send("large\nlarge\nafter\n");
            Assert.IsTrue(Comes(() => heard.Count > 0));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var other = Call();
            other.Send("b\n");
            Assert.AreEqual("re b", Next(other));
            Assert.Less(clock.ElapsedMilliseconds, 250);
            Assert.IsFalse(heard.Contains("after"));
            Assert.AreEqual(large.Length, Next(slow).Length);
            Assert.AreEqual(large.Length, Next(slow).Length);
            Assert.AreEqual("re after", Next(slow));
        }

        [Test]
        public void TakesOnlyAFewAndKeepsThePort()
        {
            for (int i = 0; i < 4; i++) Call();
            Assert.IsTrue(Comes(() => server.Clients == 4));
            var more = Call();
            Assert.IsTrue(Comes(() => more.Line() == null && more.Closed));
            callers[0].Send("still\n");
            Assert.AreEqual("re still", Next(callers[0]));
            Assert.Throws<SocketException>(() => new LineServer(server.Port, line => line));
            int port = server.Port;
            server.Dispose();
            server = new LineServer(port, line => line);
            Assert.AreEqual(port, server.Port);
        }
    }

    // Asking Kei by lines of JSON.
    public sealed partial class GrabTests
    {
        [Serializable]
        private sealed class Reply
        {
            [Serializable] public sealed class Deed { public string action_id, type, target_id, status, reason, over; }
            [Serializable] public sealed class Room { public int revision; public Told.Thing[] objects; }
            public string request_id, session_id, error;
            public bool ok, cancelling;
            public Deed action;
            public Room state;
        }

        private static string Json(string op, string session, string id = null, string type = null, string target = null, int keys = 0, int version = 1) =>
            $"{{\"schema_version\":{version},\"request_id\":\"q\",\"op\":\"{op}\",\"session_id\":\"{session}\",\"action_id\":\"{id}\",\"type\":\"{type}\",\"target_id\":{(target == null ? "null" : $"\"{target}\"")},\"parameters\":{{\"keys\":{keys}}}}}";

        private static Reply Read(string answer) => JsonUtility.FromJson<Reply>(answer);

        [UnityTest]
        public IEnumerator DoesWhatALineAsksFor()
        {
            AddDesk();
            AddSeat();
            yield return null;
            Top();
            Thing("cup", Shape.Cup, OnDesk(0.25f));
            var reader = new RequestReader(executor);
            Reply Say(string op, string session, string id = null, string type = null, string target = null) => Read(reader.Answer(Json(op, session, id, type, target)));
            var first = Read(reader.Answer(Json("state", null)));
            string here = first.session_id;
            Assert.IsTrue(first.ok);
            Assert.AreEqual("q", first.request_id);
            Assert.AreEqual(3, first.state.objects.Length);
            // What is no question at all has no answer.
            foreach (string junk in new[] { "", "null", "[]", "3", "POST / HTTP/1.1", "{\"op\":" }) Assert.IsNull(reader.Answer(junk), junk);
            Assert.AreEqual("UnsupportedVersion", Read(reader.Answer(Json("state", here, version: 2))).error);
            Assert.AreEqual("UnsupportedVersion", Read(reader.Answer("{}")).error);
            Assert.AreEqual("UnknownOperation", Say("sing", here).error);
            Assert.AreEqual("WrongSession", Say("act", "yesterday", "a", "pick_up", "cup").error);
            Assert.AreEqual("WrongSession", Say("result", null, "a").error);
            Assert.AreEqual("UnknownActionId", Say("result", here, "a").error);
            Assert.AreEqual("UnknownActionId", Say("cancel", here, "a").error);
            Assert.IsFalse(executor.Busy);
            // Turned down, for the same reasons as ever.
            foreach (var (id, type, target, reason) in new[]
                {
                    (null, "pick_up", "cup", "NoActionId"), ("a", "dance", null, "UnknownAction"), ("a", null, null, "UnknownAction"),
                    ("a", "pick_up", "spoon", "UnknownObject"), ("a", "stand", null, "NotSitting"), ("a", "approach", null, "UnknownObject")
                })
            {
                var no = Say("act", here, id, type, target);
                Assert.IsTrue(no.ok);
                Assert.AreEqual("rejected", no.action.status);
                Assert.AreEqual(reason, no.action.reason);
            }
            var begun = Say("act", here, "a", "pick_up", "cup");
            Assert.AreEqual("running", begun.action.status);
            Assert.AreEqual("cup", begun.action.target_id);
            // The answer was lost, so it is asked for again. Something else with the same ID is not.
            Assert.AreEqual("running", Say("act", here, "a", "pick_up", "cup").action.status);
            Assert.AreEqual("RepeatedAction", Say("act", here, "a", "sit", "sofa").action.reason);
            Assert.AreEqual("Busy", Say("act", here, "b", "sit", "sofa").action.reason);
            yield return Done();
            Assert.AreEqual(1, outcomes.Count);
            Assert.AreEqual("succeeded", Say("result", here, "a").action.status);
            Assert.AreEqual("succeeded", Say("act", here, "a", "pick_up", "cup").action.status);
            Assert.AreEqual("cup", executor.Holding.Id);
            yield return Settled();
            // An ID that was turned down is free.
            Assert.AreEqual("running", Say("act", here, "b", "sit", "sofa").action.status);
            Assert.IsTrue(Say("cancel", here, "b").cancelling);
            yield return Done();
            Assert.AreEqual("cancelled", Say("result", here, "b").action.status);
            var late = Say("cancel", here, "b");
            Assert.IsFalse(late.cancelling);
            Assert.AreEqual("cancelled", late.action.status);
            // Its target is not named in the request.
            Assert.AreEqual("running", Say("act", here, "c", "sit", "sofa").action.status);
            yield return Done();
            Assert.AreEqual("running", Say("act", here, "d", "stand").action.status);
            Assert.AreEqual("running", Say("act", here, "d", "stand").action.status);
            Assert.IsFalse(Say("cancel", here, "d").cancelling, "She always finishes getting up.");
            yield return Done();
            Assert.AreEqual("succeeded", Say("result", here, "d").action.status);
            Assert.AreEqual("WrongSession", Read(new RequestReader(executor).Answer(Json("result", here, "d"))).error);
        }

        [UnityTest, Eyes, Timeout(300000)]
        public IEnumerator TypesAsManyKeysAsALineSays()
        {
            AddWorkplace();
            yield return null;
            yield return SitAtTheDesk();
            var reader = new RequestReader(executor);
            string here = Read(reader.Answer(Json("state", null))).session_id;
            Reply Act(string id, string type, string target, int keys = 0) => Read(reader.Answer(Json("act", here, id, type, target, keys)));
            Assert.AreEqual("running", Act("use", "use_computer", "computer").action.status);
            yield return Done();
            Assert.AreEqual("BadCount", Act("none", "type", "computer").action.reason);
            Assert.AreEqual("NotUsing", Act("other", "type", "chair", 7).action.reason);
            Assert.AreEqual("running", Act("type", "type", "computer", 7).action.status);
            Assert.AreEqual("RepeatedAction", Act("type", "type", "computer", 8).action.reason);
            yield return Done();
            Assert.AreEqual(7, Computer.Find("computer").Keys);
        }

        // Over a real connection that breaks while she is on her way.
        [UnityTest]
        public IEnumerator GoesOnWhenTheConnectionBreaks()
        {
            AddDesk();
            AddSeat();
            yield return null;
            Thing("cup", Shape.Cup, OnDesk(0.25f));
            bool before = Application.runInBackground;
            Application.runInBackground = false;
            var link = executor.gameObject.AddComponent<AgentLink>();
            link.enabled = false;
            Fill(link, fields => fields.FindProperty("port").intValue = 0);
            link.enabled = true;
            Assert.IsTrue(Application.runInBackground, "She would stand still while another window is in front.");
            string answer = null;
            IEnumerator Ask(Caller caller, string line)
            {
                caller.Send(line + "\n");
                float end = Time.realtimeSinceStartup + 5f;
                while ((answer = caller.Line()) == null)
                {
                    Assert.Less(Time.realtimeSinceStartup, end, "There was no answer.");
                    yield return null;
                }
            }
            var first = new Caller(link.Port);
            yield return Ask(first, Json("state", null));
            string here = Read(answer).session_id;
            yield return Ask(first, Json("act", here, "a", "pick_up", "cup"));
            Assert.AreEqual("running", Read(answer).action.status);
            // The request arrives, but nobody is there any more for the answer.
            first.Send(Json("result", here, "a") + "\n");
            first.Dispose();
            yield return Wait(0.5f);
            Assert.AreEqual(0, link.Clients);
            Assert.IsTrue(executor.Busy);
            yield return Done();
            using (var second = new Caller(link.Port))
            {
                yield return Ask(second, Json("act", here, "a", "pick_up", "cup"));
                Assert.AreEqual("succeeded", Read(answer).action.status);
                Assert.AreEqual(1, outcomes.Count);
                // Switched off nobody is let in, and what was open is shut.
                int port = link.Port;
                link.enabled = false;
                Assert.IsFalse(Application.runInBackground);
                Assert.AreEqual(0, link.Port);
                yield return null;
                Assert.IsNull(second.Line());
                Assert.IsTrue(second.Closed);
                Assert.Catch<SocketException>(() => new Caller(port).Dispose());
                link.enabled = true;
            }
            using (var third = new Caller(link.Port))
            {
                yield return Ask(third, Json("result", here, "a"));
                Assert.AreEqual("succeeded", Read(answer).action.status, "It is still the same room.");
            }
            // Another Unity has the port already. As soon as that one is gone it is opened.
            var other = new LineServer(0, line => line);
            link.enabled = false;
            Fill(link, fields => fields.FindProperty("port").intValue = other.Port);
            int wanted = other.Port;
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex($"port {wanted} is not free"));
            link.enabled = true;
            Assert.IsNotNull(link.Problem);
            yield return new WaitForSecondsRealtime(6f);
            Assert.AreEqual(0, link.Port);
            other.Dispose();
            yield return new WaitForSecondsRealtime(6f);
            Assert.AreEqual(wanted, link.Port);
            Assert.IsNull(link.Problem);
            link.enabled = false;
            Application.runInBackground = before;
        }

        private void Beside(string id, Vector3 thing)
        {
            var way = Vector3.ProjectOnPlane(thing - walker.Position, Vector3.up);
            Assert.Less(way.magnitude, 1.75f, id);
            Assert.Greater(way.magnitude, 0.4f, id);
            Assert.Less(Vector3.Angle(walker.transform.forward, way), 25f, id + " is not before her.");
        }

        // From one thing to the next, on a table, a seat, something free in the room and on the wall.
        [UnityTest, Timeout(300000)]
        public IEnumerator WalksUpToAnythingAndFacesIt()
        {
            AddDesk();
            AddSeat();
            yield return null;
            Thing("cup", Shape.Cup, OnDesk(0.6f));
            Place("place", OnDesk(-0.6f));
            Sight("window", "창문", new Vector3(5f, 1.5f, -1f));
            Sight("lamp", "등", new Vector3(3f, 1.4f, -3f));
            int asked = 0;
            foreach (string id in new[] { "place", "sofa", "cup", "window", "lamp", "sofa", "lamp", "place", "window", "cup" })
            {
                string name = "go " + asked++;
                Assert.IsNull(executor.Check("approach", id));
                Assert.AreEqual(ActionStatus.Accepted, executor.Request(name, "approach", id).Status, id);
                Assert.IsTrue(executor.Busy);
                yield return Done();
                Ended(name, ActionStatus.Succeeded);
                Beside(id, SceneObject.Find(id).transform.position);
                if (id == "sofa") Assert.Less(Vector3.Angle(seat.transform.forward, walker.Position - seat.Place), 61f, "She comes to its front.");
                // Then she is there already.
                var stands = walker.Position;
                executor.Approach(name + " again", id);
                yield return null;
                yield return null;
                var way = Vector3.ProjectOnPlane(SceneObject.Find(id).transform.position - stands, Vector3.up);
                Assert.IsFalse(executor.Busy, $"She is with {id} already: {way.magnitude:F2} m away, {Vector3.Angle(walker.transform.forward, way):F0} degrees aside.");
                Ended(name + " again", ActionStatus.Succeeded);
                Assert.AreEqual(stands, walker.Position);
            }
            // What she can do from there works as from anywhere else.
            executor.PickUp("take", "cup");
            yield return Done();
            Ended("take", ActionStatus.Succeeded);
            yield return Settled();
            Assert.AreEqual("InHand", executor.Approach("own", "cup").Reason);
            executor.Approach("carry", "sofa");
            yield return Done();
            Ended("carry", ActionStatus.Succeeded);
            executor.Sit("sit", "sofa");
            yield return Done();
            Ended("sit", ActionStatus.Succeeded);
            Assert.AreEqual("NotStanding", executor.Approach("seated", "window").Reason);
        }

        [UnityTest]
        public IEnumerator SaysWhyItDidNotWalkThere([Values("thinking", "walking", "gone", "moved", "disabled", "replaced", "unreachable")] string what)
        {
            yield return null;
            var lamp = Sight("lamp", "등", new Vector3(3f, 1.4f, what == "unreachable" ? 30f : 2f));
            Assert.AreEqual(ActionStatus.Accepted, executor.Approach("go", "lamp").Status);
            Assert.AreEqual("Busy", executor.Approach("second", "lamp").Reason);
            if (what == "thinking")
            {
                Assert.IsTrue(executor.Cancel());
                Assert.IsFalse(executor.Cancel());
            }
            else if (what != "unreachable")
            {
                yield return Until(() => walker.Active);
                yield return Wait(1f);
                if (what == "walking") Assert.IsTrue(executor.Cancel());
                if (what == "gone") lamp.gameObject.SetActive(false);
                if (what == "moved") lamp.transform.position += Vector3.right;
                if (what == "disabled") executor.enabled = false;
                if (what == "replaced") walker.MoveTo(Vector3.zero);
            }
            yield return Done();
            bool failed = what == "gone" || what == "moved" || what == "unreachable";
            Ended("go", failed ? ActionStatus.Failed : ActionStatus.Cancelled, what switch
            {
                "gone" => "ObjectGone", "moved" => "ObjectMoved", "disabled" => "Disabled", "replaced" => "Replaced", "unreachable" => "Unreachable", _ => null
            });
            executor.enabled = true;
            yield return Finish();
            if (failed) yield break;
            Assert.AreEqual(ActionStatus.Accepted, executor.Approach("next", "lamp").Status);
            yield return Done();
            Ended("next", ActionStatus.Succeeded);
        }
    }
}
#endif
