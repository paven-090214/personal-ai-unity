#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using PersonalAI.Character;
using UnityEngine;

namespace PersonalAI.Tests
{
    // The legs on a curve, without a model: a walk of three steps, with joints that are worked out here.
    public sealed class LegMotionTests
    {
        private const float Length = 1.2f, Seconds = 2.4f, Hip = 0.09f, Height = 0.8f, Shoe = 0.09f;

        private static WalkTurnSet.Contact Stand(bool left, float from, float to, float body, float ball) => new WalkTurnSet.Contact
        {
            // On a narrow line, as many walk. The feet stand further apart at both ends.
            left = left, from = from, low = from - 0.05f, to = to, side = (left ? -1f : 1f) * (body > 0f && body < Length ? 0.02f : 0.05f), bodyShort = body, bodyLong = body, aheadShort = ball, aheadLong = ball,
            landing = Vector2.one * Mathf.Max(0f, body - 0.2f), leaving = Vector2.one * Mathf.Min(Length, body + 0.2f)
        };

        private static readonly WalkTurnSet.Step Walk = new WalkTurnSet.Step
        {
            state = "Walk", walkIn = -1f, walkOut = -1f, shortest = Length, natural = Length, longest = Length,
            contacts = new[] { Stand(true, 0f, 1.1f, 0f, 0.12f), Stand(false, 0f, 0.5f, 0f, 0.12f), Stand(false, 1f, 1.7f, 0.5f, 0.62f), Stand(true, 1.6f, 2.4f, 1.2f, 1.32f), Stand(false, 2.2f, 2.4f, 1.2f, 1.32f) }
        };

        private static float Gone(float time) => Length * Mathf.SmoothStep(0f, 1f, time / Seconds);

        // One foot of the straight walk, seen from where it began.
        private static Vector3 Ankle(int foot, float time)
        {
            WalkTurnSet.Contact? before = null, after = null;
            foreach (var contact in Walk.contacts)
            {
                if (contact.left != (foot == 0)) continue;
                if (contact.from <= time) before = contact;
                else after ??= contact;
            }
            var from = before.Value;
            Vector3 At(WalkTurnSet.Contact c) => new Vector3(c.side, 0.08f, c.aheadLong - 0.12f);
            if (after == null || time <= from.to) return At(from);
            float share = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from.to, after.Value.from, time));
            return Vector3.Lerp(At(from), At(after.Value), share) + Vector3.up * (0.1f * Mathf.Sin(Mathf.PI * share));
        }

        private static List<Leg[]> Go(StepPlan way, float interval, float least)
        {
            var motion = new LegMotion { Least = least };
            motion.Reset();
            motion.Begin(Walk, way, Length);
            var seen = new List<Leg[]>();
            float next = 0f;
            for (int i = 0; i * interval <= Seconds; i++)
            {
                float time = i * interval, gone = Gone(time);
                var body = way.At(gone / Length);
                for (int foot = 0; foot < 2; foot++)
                {
                    Vector3 World(Vector3 place) => body.position + body.rotation * (place - Vector3.forward * gone);
                    var ankle = Ankle(foot, time);
                    var hip = new Vector3(foot == 0 ? -Hip : Hip, 0.08f + Height, gone);
                    motion.Legs[foot] = new Leg { upper = World(hip), lower = World((hip + ankle) * 0.5f + Vector3.forward * 0.08f), foot = World(ankle), toe = World(ankle + new Vector3(0f, -0.05f, 0.12f)) };
                }
                motion.Place(time, gone, body, interval);
                if (time + 1e-4f < next) continue;
                next += 0.1f;
                seen.Add((Leg[])motion.Legs.Clone());
            }
            return seen;
        }

        private static StepPlan Way(float degrees) => StepPlan.Follow(Pose.identity, Quaternion.Euler(0f, degrees * 0.5f, 0f) * Vector3.forward, degrees * 0.3f, degrees, degrees, 0.4f, 0.6f);

        // Otherwise what she rehearsed would not be what she does.
        [Test]
        public void TheLegsGoTheSameWayAtEveryFrameRate([Values(-120f, -60f, 0f, 60f, 120f)] float degrees)
        {
            var way = Way(degrees);
            var slow = Go(way, 1f / 30f, Shoe);
            foreach (float rate in new[] { 60f, 240f, 3000f })
            {
                var fast = Go(way, 1f / rate, Shoe);
                for (int i = 0; i < Mathf.Min(slow.Count, fast.Count); i++)
                    for (int foot = 0; foot < 2; foot++)
                        Assert.Less(Vector3.Distance(slow[i][foot].foot, fast[i][foot].foot), 0.06f, $"foot {foot} after {i / 10f} s at {rate} frames");
            }
        }

        [Test]
        public void TheShoesDoNotTouchWhenOneFootPassesTheOther([Values(-60f, 0f, 60f)] float degrees)
        {
            float Nearest(float least)
            {
                float nearest = float.PositiveInfinity;
                foreach (var legs in Go(Way(degrees), 1f / 60f, least)) nearest = Mathf.Min(nearest, Apart(legs));
                return nearest;
            }
            Assert.Greater(Nearest(Shoe), Shoe * 0.8f);
        }

        // Between the middle lines of both shoes, seen from above.
        private static float Apart(Leg[] legs)
        {
            float nearest = float.PositiveInfinity;
            for (int i = 0; i <= 10; i++)
                for (int j = 0; j <= 10; j++)
                {
                    var between = Vector3.Lerp(legs[0].foot, legs[0].toe, i / 10f) - Vector3.Lerp(legs[1].foot, legs[1].toe, j / 10f);
                    between.y = 0f;
                    nearest = Mathf.Min(nearest, between.magnitude);
                }
            return nearest;
        }
    }
}
#endif
