#if UNITY_EDITOR
using System.Collections;
using NUnit.Framework;
using PersonalAI.Character;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.TestTools;

namespace PersonalAI.Tests
{
    // Setting off, arriving and looking round in one movement. The clips know when their feet stand, so the way may curve.
    public sealed class CurveTests : WalkingRoom
    {
        private const float FirstLength = 1.2f;
        // Degrees turned without going anywhere, and pauses between two movements of one command.
        private float spun, paused, lastHeading;
        private Vector3 last;

        protected override void Prepare(GameObject actor, GameObject model)
        {
            var machine = controller.layers[0].stateMachine;
            machine.AddState("First").motion = Clip(FirstLength / 2f, 0f, 2f, false);
            var few = new BlendTree { blendParameter = "Travel", useAutomaticThresholds = false };
            created.Add(few);
            few.AddChild(Clip(0.1f, 0f, 2f, false), 0.2f);
            few.AddChild(Clip(0.7f, 0f, 2f, false), 1.4f);
            machine.AddState("Few").motion = few;
            clips.steps = new[]
            {
                new WalkTurnSet.Step { state = "First", walkIn = -1f, walkOut = 0f, shortest = FirstLength, natural = FirstLength, longest = FirstLength, contacts = Contacts(FirstLength, FirstLength) },
                new WalkTurnSet.Step { state = "Few", walkIn = -1f, walkOut = -1f, shortest = 0.2f, natural = 0.7f, longest = 1.4f, contacts = Contacts(0.2f, 1.4f) },
                new WalkTurnSet.Step { state = "Last", walkIn = 0f, walkOut = -1f, shortest = 0.5f, natural = 0.9f, longest = 1.5f, contacts = Contacts(0.5f, 1.5f) }
            };
        }

        // Both feet together, left, right, together.
        private static WalkTurnSet.Contact[] Contacts(float shortest, float longest)
        {
            WalkTurnSet.Contact Stand(bool left, float from, float to, float share) => new WalkTurnSet.Contact
            {
                left = left, from = from, low = from, to = to, side = left ? -0.07f : 0.07f,
                bodyShort = share * shortest, bodyLong = share * longest, aheadShort = share * shortest + 0.1f, aheadLong = share * longest + 0.1f,
                landing = new Vector2(shortest, longest) * Mathf.Max(0f, share - 0.2f), leaving = new Vector2(shortest, longest) * Mathf.Min(1f, share + 0.2f)
            };
            return new[] { Stand(true, 0f, 0.3f, 0f), Stand(false, 0f, 0.8f, 0f), Stand(true, 0.7f, 1.3f, 0.5f), Stand(false, 1.2f, 2f, 1f), Stand(true, 1.7f, 2f, 1f) };
        }

        private IEnumerator Watch(float limit = 20f)
        {
            float end = Time.time + limit, still = 0f;
            bool moved = false;
            spun = paused = 0f;
            last = walker.Position;
            lastHeading = walker.Heading;
            while (walker.Active)
            {
                Assert.Less(Time.time, end, "The command did not finish in time.");
                yield return null;
                float speed = Vector3.Distance(walker.Position, last) / Time.deltaTime, turned = Mathf.Abs(Mathf.DeltaAngle(lastHeading, walker.Heading));
                if (speed < 0.05f) spun += turned;
                if (speed > 0.05f)
                {
                    if (moved) paused = Mathf.Max(paused, still);
                    moved = true;
                    still = 0f;
                }
                else still += Time.deltaTime;
                last = walker.Position;
                lastHeading = walker.Heading;
            }
        }

        private void MovedInOnePiece()
        {
            Assert.Less(spun, 3f, "Turned on the spot.");
            Assert.Less(paused, 0.1f, "Stood still on the way.");
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator SetsOffWhileTurning([Values(60f, 120f, 180f, -90f, -150f)] float angle)
        {
            yield return null;
            walker.MoveTo(Vector3.zero);
            yield return Watch();
            var target = walker.Position + Quaternion.Euler(0f, walker.Heading + angle, 0f) * Vector3.forward * 3.5f;
            Assert.IsTrue(walker.MoveTo(target));
            yield return Watch();
            Assert.AreEqual(MoveState.Arrived, walker.State);
            Assert.Less(Vector3.Distance(walker.Position, target), 0.035f);
            MovedInOnePiece();
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator TurnsToTheHeadingInTheLastSteps([Values(90f, -60f)] float heading)
        {
            yield return null;
            var target = new Vector3(0f, 0f, 0.5f);
            Assert.IsTrue(walker.MoveTo(target, heading));
            yield return Watch();
            Assert.AreEqual(MoveState.Arrived, walker.State);
            Assert.Less(Vector3.Distance(walker.Position, target), 0.035f);
            Assert.AreEqual(0f, Mathf.DeltaAngle(heading, walker.Heading), 1f);
            MovedInOnePiece();
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator StepsAsideWithoutTurning()
        {
            yield return null;
            var target = walker.Position + Vector3.right * 0.35f;
            Assert.IsTrue(walker.MoveTo(target, 0f));
            float most = 0f;
            while (walker.Active)
            {
                most = Mathf.Max(most, Mathf.Abs(Mathf.DeltaAngle(0f, walker.Heading)));
                yield return null;
            }
            Assert.AreEqual(MoveState.Arrived, walker.State);
            Assert.Less(Vector3.Distance(walker.Position, target), 0.035f);
            Assert.Less(most, 10f);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator LooksRoundWithAFewSteps([Values(45f, -90f, 180f)] float angle)
        {
            yield return null;
            walker.MoveTo(Vector3.zero);
            yield return Watch();
            var start = walker.Position;
            float before = walker.Heading;
            Assert.IsTrue(walker.Turn(angle));
            yield return Watch();
            Assert.AreEqual(MoveState.Arrived, walker.State);
            Assert.AreEqual(0f, Mathf.DeltaAngle(before + angle, walker.Heading), 1f);
            float moved = Vector3.Distance(start, walker.Position);
            Assert.Greater(moved, 0.1f);
            Assert.Less(moved, 0.6f);
            MovedInOnePiece();
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator TurnsWhereSheStandsOnlyOnACurve([Values(100f, -170f)] float angle)
        {
            yield return null;
            walker.MoveTo(Vector3.zero);
            yield return Watch();
            var target = walker.Position;
            float heading = walker.Heading + angle;
            Assert.IsTrue(walker.MoveTo(target, heading));
            yield return Watch();
            Assert.AreEqual(MoveState.Arrived, walker.State);
            Assert.Less(Vector3.Distance(walker.Position, target), 0.035f);
            Assert.AreEqual(0f, Mathf.DeltaAngle(heading, walker.Heading), 3f);
            Assert.Less(spun, 3f, "Turned on the spot.");
        }

        // She may come to stand a hair outside the walkable area.
        [UnityTest, Timeout(30000)]
        public IEnumerator SheLeavesAPlaceOnTheEdge([Values(0f, 90f, 180f)] float heading)
        {
            yield return null;
            block.transform.position = new Vector3(0f, 0.5f, 0f);
            surface.Rebuild();
            // The nearest place to the furniture.
            Assert.IsTrue(WalkRoute.Nearest(new Vector3(0f, 0f, -0.6f), out var edge));
            walker.MoveTo(edge, heading);
            yield return Watch();
            Assert.AreEqual(MoveState.Arrived, walker.State);
            walker.GetComponentInParent<CharacterMotor>().transform.position += Vector3.forward * 0.01f;
            Assert.IsFalse(UnityEngine.AI.NavMesh.SamplePosition(walker.Position, out var hit, 0.004f, UnityEngine.AI.NavMesh.AllAreas) && Mathf.Abs(hit.position.z - walker.Position.z) < 0.001f, "Not outside.");
            var target = new Vector3(0.5f, 0f, -3.5f);
            Assert.IsTrue(walker.MoveTo(target));
            yield return Watch();
            Assert.AreEqual(MoveState.Arrived, walker.State);
            Assert.Less(Vector3.Distance(walker.Position, target), 0.035f);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator WithoutRoomSheDoesNotTurn()
        {
            yield return null;
            walker.MoveTo(Vector3.zero);
            yield return Watch();
            // Furniture on all sides, close enough that she can only stand there.
            for (int i = 0; i < 4; i++)
                surface.Add(Box("Wall", walker.Position + Quaternion.Euler(0f, i * 90f, 0f) * new Vector3(0f, 0.5f, 0.85f), i % 2 == 0 ? new Vector3(2.7f, 1f, 1f) : new Vector3(1f, 1f, 2.7f)));
            surface.Rebuild();
            float before = walker.Heading;
            Assert.IsFalse(walker.Turn(150f));
            results.Clear();
            // Here she would only have to turn.
            if (walker.MoveTo(walker.Position, before + 150f)) yield return Watch();
            Assert.AreEqual(MoveState.Failed, walker.State);
            Assert.AreEqual(1, results.Count);
            Assert.AreEqual(0f, Mathf.DeltaAngle(before, walker.Heading), 3f);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator TheCurveStaysClearOfFurniture()
        {
            yield return null;
            walker.MoveTo(Vector3.zero);
            yield return Watch();
            // Close on the side to which she would rather turn.
            block.transform.position = walker.Position + new Vector3(1.05f, 0.5f, -0.3f);
            surface.Rebuild();
            var target = new Vector3(0.6f, 0f, -3f);
            Assert.IsTrue(walker.MoveTo(target));
            float nearest = float.PositiveInfinity;
            while (walker.Active)
            {
                var place = walker.Position + Vector3.up * 0.5f;
                nearest = Mathf.Min(nearest, Vector3.Distance(place, block.ClosestPoint(place)));
                yield return null;
            }
            Assert.AreEqual(MoveState.Arrived, walker.State);
            Assert.Greater(nearest, 0.33f);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator FurnitureOnTheCurveStopsHerAndSheFindsAnotherWay()
        {
            yield return null;
            walker.MoveTo(Vector3.zero);
            yield return Watch();
            var target = new Vector3(0f, 0f, -3.5f);
            walker.MoveTo(target);
            yield return Wait(0.8f);
            Assert.AreEqual(MoveState.Moving, walker.State);
            block.transform.position = new Vector3(0f, 0.5f, -1.6f);
            surface.Rebuild();
            yield return Finish();
            Assert.AreEqual(MoveState.Arrived, walker.State);
            Assert.Less(Vector3.Distance(walker.Position, target), 0.035f);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator ACommandDuringTheCurveIsFollowed()
        {
            yield return null;
            walker.MoveTo(Vector3.zero);
            yield return Watch();
            results.Clear();
            walker.MoveTo(new Vector3(0f, 0f, -3f));
            yield return Wait(1f);
            var target = new Vector3(3f, 0f, 0f);
            walker.MoveTo(target);
            yield return Finish();
            Assert.AreEqual(2, results.Count);
            Assert.AreEqual("Replaced", results[0].Reason);
            Assert.AreEqual(MoveState.Arrived, results[1].State);
            Assert.Less(Vector3.Distance(walker.Position, target), 0.035f);
        }
    }
}
#endif
