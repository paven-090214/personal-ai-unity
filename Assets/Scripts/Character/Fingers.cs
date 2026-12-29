using System;
using System.Collections.Generic;
using PersonalAI.Interactions;
using UnityEngine;

namespace PersonalAI.Character
{
    // The fingers of one hand. Works out for every finger by itself how it lies on a thing, and shows them between open and closed.
    // Everything is seen from the palm: Z is the way the fingers point, Y the back of the hand.
    internal sealed class Fingers
    {
        // Half the thickness of the three parts of a finger and of the thumb.
        private static readonly float[] Thick = { 0.0078f, 0.0067f, 0.0055f }, ThumbThick = { 0.009f, 0.008f, 0.0068f };
        // A finger that lies this near counts as touching, in metres.
        private const float Near = 0.0045f;
        // While the hand slides into place the fingers keep this much away.
        private const float Room = 0.002f;
        // The pad of the thumb, as a share of its last part, and how far it stands off before it closes.
        private const float Pad = 0.6f, ThumbOpen = 0.02f;
        // The three joints of a finger in a hand that is about to take something.
        private static readonly Vector3 Relaxed = new Vector3(12f, 22f, 14f), Straight = new Vector3(-10f, 10f, 0f), Stroking = new Vector3(0f, 8f, 8f);
        private const float LargestBase = 90f, LargestMiddle = 110f, LargestLast = 75f;
        private static readonly float[] LastShares = { 0.15f, 0.6f, 1f };

        private readonly Transform[] joints;
        private readonly float side;
        // Every joint, the way from it to the next one, and how it is turned, in the rest pose. What the first joints hang on.
        private readonly Vector3[] at = new Vector3[15], part = new Vector3[15];
        private readonly Quaternion[] turned = new Quaternion[15], root = new Quaternion[5];
        // As they are taken hold with, open before that, and as the thing is carried.
        private readonly Quaternion[] taking = new Quaternion[15], open = new Quaternion[15], carrying = new Quaternion[15], posed = new Quaternion[15];
        private readonly Queue<Action> work = new Queue<Action>();
        // Between open and closed, evenly spread, so that no finger goes through the thing while it closes.
        private readonly Quaternion[][] closing = { new Quaternion[15], new Quaternion[15], new Quaternion[15] };
        private readonly Vector3[] line = new Vector3[4];
        private bool changed;

        // The model has its rest pose.
        public Fingers(Transform[] joints, Pose palm, bool left)
        {
            this.joints = joints;
            side = left ? -1f : 1f;
            for (int i = 0; i < 15; i++)
            {
                if (!joints[i]) continue;
                var seen = palm.See(new Pose(joints[i].position, joints[i].rotation));
                at[i] = seen.position;
                turned[i] = seen.rotation;
                if (i % 3 == 0) root[i / 3] = Quaternion.Inverse(palm.rotation) * joints[i].parent.rotation;
                else if (joints[i - 1]) part[i - 1] = at[i] - at[i - 1];
                // Past its last joint a finger goes on the same way.
                if (i % 3 == 2) part[i] = part[i - 1] * 0.8f;
            }
        }

        private bool Has(int finger) => joints[finger * 3] && joints[finger * 3 + 1] && joints[finger * 3 + 2];

        // How the fingers lie round something that is held with its foot there. The way: feet of the thing, seen from the palm,
        // while the hand comes in, and the same for what it stands on. Without them this is how the thing is carried.
        // It is worked out one finger at a time.
        public void Fit(Grabbable item, Grip grip, Pose foot, Pose[] way = null, Pose[] ground = null)
        {
            Pose? thumb = grip.thumb ? item.Foot.See(new Pose(grip.thumb.position, grip.thumb.rotation)) : (Pose?)null;
            for (int i = 1; i < 5; i++)
            {
                int finger = i;
                if (Has(finger)) work.Enqueue(() => FitFinger(item, grip.kind, foot, way, ground, finger));
            }
            if (Has(0)) work.Enqueue(() => FitThumb(item, thumb, foot, way));
        }

        // How the fingers lie on something flat with its foot there, under it or over it, and the pad of the thumb at a place that is
        // seen from the foot. The answer is filled in finger by finger, as with the others.
        public Quaternion[] Lie(ISolid thing, Pose foot, Pose thumb)
        {
            var result = new Quaternion[15];
            Copy(result);
            for (int i = 1; i < 5; i++)
            {
                int finger = i;
                if (Has(finger)) work.Enqueue(() => Turn(finger, Close(thing, GripKind.Edge, foot, finger), result));
            }
            LieThumb(foot, thumb, result);
            return result;
        }

        // Only the thumb of such an answer, for a thing that has become thicker or thinner meanwhile.
        public void LieThumb(Pose foot, Pose thumb, Quaternion[] result)
        {
            if (Has(0)) work.Enqueue(() =>
            {
                var place = foot.In(thumb);
                var away = place.rotation * Vector3.up;
                Thumb(place.position + away * ThumbThick[2], away, result);
            });
        }

        // Bent fingers whose tips touch a plane: the first two, and the others with another plane. The pad of the thumb goes to a point.
        // Everything is seen from the palm, and a plane is a place on it with Y away from it.
        public Quaternion[] Tap(Pose first, Pose rest, Pose thumb, Vector2 bent)
        {
            var result = new Quaternion[15];
            Copy(result);
            for (int finger = 1; finger < 5; finger++)
            {
                if (!Has(finger)) continue;
                var plane = finger < 3 ? first : rest;
                var up = plane.rotation * Vector3.up;
                float least = -25f, most = LargestBase;
                for (int i = 0; i < 14; i++)
                {
                    float middle = (least + most) * 0.5f;
                    Lay(finger, new Vector3(middle, bent.x, bent.y));
                    if (Vector3.Dot(line[3] - plane.position, up) > Thick[2]) least = middle;
                    else most = middle;
                }
                Turn(finger, new Vector3(least, bent.x, bent.y), result);
            }
            if (Has(0))
            {
                var away = thumb.rotation * Vector3.up;
                Thumb(thumb.position + away * ThumbThick[2], away, result);
            }
            return result;
        }

        // How far the tip of a finger is above a plane in the world now. Null without finger bones.
        public float? Above(int finger, Pose plane)
        {
            if (!Has(finger)) return null;
            int last = finger * 3 + 2;
            var tip = joints[last].position + joints[last].rotation * Quaternion.Inverse(turned[last]) * part[last] * (finger == 0 ? Pad : 1f);
            return Vector3.Dot(tip - plane.position, plane.rotation * Vector3.up) - (finger == 0 ? ThumbThick : Thick)[2];
        }

        // A flat hand that strokes over something, a little bent.
        public Quaternion[] Flat()
        {
            var result = new Quaternion[15];
            Copy(result);
            for (int finger = 1; finger < 5; finger++)
                if (Has(finger)) Turn(finger, Stroking, result);
            if (Has(0)) Thumb(at[3] + new Vector3(-side * 0.022f, -0.012f, 0.004f), new Vector3(-side, 0f, 0f), result);
            return result;
        }

        public bool Working => work.Count > 0;

        // A new thing. What was still to be worked out for another one no longer matters.
        public void Forget() => work.Clear();

        // Does the next part of that work, or all that is left.
        public void Work(bool all)
        {
            while (work.Count > 0)
            {
                work.Dequeue()();
                if (!all) return;
            }
        }

        private void FitFinger(ISolid item, GripKind kind, Pose foot, Pose[] way, Pose[] ground, int finger)
        {
            var bend = Close(item, kind, foot, finger);
            Turn(finger, bend, way == null ? carrying : taking);
            if (way == null) return;
            var opened = Opened(item, way, ground, finger, kind == GripKind.Handle ? Vector3.Lerp(bend, Relaxed, 0.6f) : bend, null);
            Turn(finger, opened, open);
            Pose[] there = { foot }, below = { ground[ground.Length - 1] };
            // From the closed finger outwards, each one so that the finger also gets from it to the next without touching.
            for (int i = closing.Length - 1; i >= 0; i--)
            {
                bend = Opened(item, there, below, finger, Vector3.Lerp(opened, bend, (i + 1f) / (i + 2f)), bend);
                Turn(finger, bend, closing[i]);
            }
        }

        private void FitThumb(ISolid item, Pose? thumb, Pose foot, Pose[] way)
        {
            // Where the thumb goes, and away from the thing there.
            Vector3 point, away;
            if (thumb is Pose seen)
            {
                var place = foot.In(seen);
                point = place.position;
                away = place.rotation * Vector3.up;
            }
            else
            {
                // Across from the fingers.
                away = new Vector3(0f, -0.94f, -0.34f);
                point = Surface(item, foot, new Vector3(-side * 0.012f, -0.1f, 0.01f));
            }
            Thumb(point + away * ThumbThick[2], away, way == null ? carrying : taking);
            if (way == null) return;
            // It opens away from the palm, and never back towards the sleeve.
            Thumb(point + away * ThumbThick[2] + new Vector3(away.x, away.y, Mathf.Max(0f, away.z)).normalized * ThumbOpen, away, open);
            for (int joint = 0; joint < 3; joint++)
                for (int i = 0; i < closing.Length; i++) closing[i][joint] = Quaternion.Slerp(open[joint], taking[joint], (i + 1f) / (closing.Length + 1f));
        }

        private static Vector3 Surface(ISolid item, Pose foot, Vector3 from)
        {
            var towards = (foot.In(new Pose(Vector3.up * item.Size.y * 0.5f, Quaternion.identity)).position - from).normalized;
            for (int i = 0; i < 12; i++) from += towards * Distance(item, foot, from);
            return from;
        }

        private static float Distance(ISolid item, Pose foot, Vector3 point) => item.Distance(Quaternion.Inverse(foot.rotation) * (point - foot.position));

        // Degrees at the three joints, one after the other.
        private void Lay(int finger, Vector3 bend)
        {
            int first = finger * 3;
            line[0] = at[first];
            float sum = 0f;
            for (int i = 0; i < 3; i++)
            {
                sum += bend[i];
                line[i + 1] = line[i] + Quaternion.AngleAxis(sum, Vector3.right) * part[first + i];
            }
        }

        private Vector3 Close(ISolid item, GripKind kind, Pose foot, int finger)
        {
            return Search(null, bend =>
            {
                Lay(finger, bend);
                bool through = kind == GripKind.Handle && Through(item, foot);
                float cost = 0f, near = 3f;
                for (int i = 0; i < 3; i++)
                    for (int k = 1; k <= 3; k++)
                    {
                        float gap = Distance(item, foot, Vector3.Lerp(line[i], line[i + 1], k / 3f)) - Thick[i];
                        cost += Inside(gap);
                        if (gap <= 0f || i == 0) continue;
                        // The pads want to touch. Too far away they do not care. Round a handle one place is enough.
                        float far = Mathf.Min(gap / 0.005f, 3f);
                        near = Mathf.Min(near, far);
                        if (k == 2 && kind != GripKind.Handle) cost += far * (i == 2 ? 0.5f : 0.35f);
                    }
                // A finger that does not get through the handle is bent into a loose fist below it.
                if (kind == GripKind.Handle && !through)
                    return cost + 6f + Square((bend.x - 75f) / 30f) + Square((bend.y - 75f) / 30f) + Square((bend.z - 45f) / 30f);
                if (through) return cost + near * 0.6f + Square((bend.x - 45f) / 40f) * 0.5f + Square((bend.y - 65f) / 40f) * 0.5f + Square((bend.z - bend.y * 0.65f) / 30f) * 0.6f;
                // Otherwise as a relaxed hand is bent.
                return cost + Square((bend.x - 35f) / 60f) * 0.15f + Square((bend.y - 45f) / 60f) * 0.15f + Square((bend.z - bend.y * 0.6f) / 40f) * 0.2f;
            });
        }

        // As it is wanted, and more open where that is needed to come in without touching anything on the way.
        private Vector3 Opened(ISolid item, Pose[] way, Pose[] ground, int finger, Vector3 wanted, Vector3? next)
        {
            float Touching(Vector3 bend, float room)
            {
                Lay(finger, bend);
                float cost = 0f;
                for (int step = 0; step < way.Length; step++)
                {
                    var up = ground[step].rotation * Vector3.up;
                    for (int i = 0; i < 3 && cost < 60f; i++)
                        for (int k = 1; k <= 2; k++)
                        {
                            var point = Vector3.Lerp(line[i], line[i + 1], k / 2f);
                            cost += Inside(Mathf.Min(Distance(item, way[step], point) - room, Vector3.Dot(point - ground[step].position, up)) - Thick[i]);
                        }
                }
                return cost;
            }
            return Search(wanted, bend =>
            {
                float cost = Square((bend.x - wanted.x) / 30f) + Square((bend.y - wanted.y) / 40f) + Square((bend.z - wanted.z) / 40f);
                return cost + (next is Vector3 closed ? Touching(bend, 0f) + Touching((bend + closed) * 0.5f, 0f) : Touching(bend, Room));
            });
        }

        private static float Inside(float gap) => gap >= 0f ? 0f : Square(gap / 0.0015f);
        private static float Square(float value) => value * value;

        // Whether the finger goes through the opening of a handle.
        private bool Through(ISolid item, Pose foot)
        {
            var back = Quaternion.Inverse(foot.rotation);
            for (int i = 1; i < 3; i++)
                if (item.Opening(back * (line[i] - foot.position), back * (line[i + 1] - foot.position))) return true;
            return false;
        }

        // The easiest pose: near one that is known, or anywhere.
        private static Vector3 Search(Vector3? around, Func<Vector3, float> cost)
        {
            Vector3 best = default;
            float least = float.PositiveInfinity;
            void Try(Vector3 bend)
            {
                bend = new Vector3(Mathf.Clamp(bend.x, -20f, LargestBase), Mathf.Clamp(bend.y, 0f, LargestMiddle), Mathf.Clamp(bend.z, 0f, LargestLast));
                float now = cost(bend);
                if (now >= least) return;
                least = now;
                best = bend;
            }
            if (around is Vector3 start)
            {
                Try(start);
                Try(Straight);
            }
            else
                for (float a = -20f; a <= LargestBase; a += 15f)
                    for (float b = 0f; b <= LargestMiddle; b += 15f)
                        foreach (float share in LastShares) Try(new Vector3(a, b, b * share));
            for (float step = around.HasValue ? 14f : 8f; step > 1f; step *= 0.6f)
                for (int again = 0; again < 3; again++)
                {
                    var from = best;
                    for (int axis = 0; axis < 3; axis++)
                    {
                        var move = Vector3.zero;
                        move[axis] = step;
                        Try(best + move);
                        Try(best - move);
                    }
                    if (best == from) break;
                }
            return best;
        }

        private void Turn(int finger, Vector3 bend, Quaternion[] result)
        {
            int first = finger * 3;
            var parent = root[finger];
            float sum = 0f;
            for (int i = 0; i < 3; i++)
            {
                sum += bend[i];
                var now = Quaternion.AngleAxis(sum, Vector3.right) * turned[first + i];
                result[first + i] = Quaternion.Inverse(parent) * now;
                parent = now;
            }
        }

        // Brings the pad of the thumb to a point, with the pad towards the thing. It bends as much as the distance asks for.
        private void Thumb(Vector3 goal, Vector3 away, Quaternion[] result)
        {
            // Its pad looks towards the fingers in the rest pose, and it bends that way.
            var along = (part[0] + part[1]).normalized;
            var pad = Vector3.ProjectOnPlane(new Vector3(side * 0.75f, -0.65f, 0f), along).normalized;
            var hinge = Vector3.Cross(along, pad).normalized;
            Vector3 Reached(float bend) => part[0] + Quaternion.AngleAxis(bend, hinge) * part[1] + Quaternion.AngleAxis(bend * 1.7f, hinge) * part[2] * Pad;
            float far = Vector3.Distance(goal, at[0]), least = -12f, most = 60f;
            for (int i = 0; i < 12; i++)
            {
                float middle = (least + most) * 0.5f;
                if (Reached(middle).magnitude > far) least = middle;
                else most = middle;
            }
            float bent = (least + most) * 0.5f;
            var shape = Reached(bent);
            var way = (goal - at[0]).normalized;
            var swing = Quaternion.FromToRotation(shape, way);
            float twist = Vector3.SignedAngle(Vector3.ProjectOnPlane(swing * pad, way), Vector3.ProjectOnPlane(-away, way), way);
            swing = Quaternion.AngleAxis(Mathf.Clamp(twist, -60f, 60f), way) * swing;
            var parent = root[0];
            for (int i = 0; i < 3; i++)
            {
                var now = swing * Quaternion.AngleAxis(i == 0 ? 0f : i == 1 ? bent : bent * 1.7f, hinge) * turned[i];
                result[i] = Quaternion.Inverse(parent) * now;
                parent = now;
            }
        }

        // Whether the real fingers hold it now: the thumb and the others touch it, from different sides or through its handle.
        // A hand without finger bones cannot tell, so there the place of the palm has to do.
        public bool Holds(Grabbable item, GripKind kind)
        {
            if (!Has(0)) return true;
            var foot = item.Foot;
            if (!Touch(item, foot, 0, out var thumb)) return false;
            for (int finger = 1; finger < 5; finger++)
            {
                if (!Has(finger) || !Touch(item, foot, finger, out var other)) continue;
                if (kind == GripKind.Handle ? Through(item, foot) : Vector3.Dot(thumb, other) < -0.2f) return true;
            }
            return false;
        }

        // Which way the surface looks where the finger touches it, seen from the foot. Leaves the finger in the line, in the world.
        private bool Touch(Grabbable item, Pose foot, int finger, out Vector3 surface)
        {
            int first = finger * 3;
            for (int i = 0; i < 3; i++) line[i] = joints[first + i].position;
            line[3] = line[2] + joints[first + 2].rotation * Quaternion.Inverse(turned[first + 2]) * part[first + 2];
            float least = float.PositiveInfinity;
            surface = Vector3.up;
            for (int i = 1; i < 3; i++)
                for (int k = 1; k <= 4; k++)
                {
                    var point = Quaternion.Inverse(foot.rotation) * (Vector3.Lerp(line[i], line[i + 1], k / 4f) - foot.position);
                    float gap = item.Distance(point) - (finger == 0 ? ThumbThick : Thick)[i];
                    if (gap >= least) continue;
                    least = gap;
                    const float d = 0.001f;
                    surface = new Vector3(item.Distance(point + Vector3.right * d), item.Distance(point + Vector3.up * d), item.Distance(point + Vector3.forward * d)) -
                        new Vector3(item.Distance(point - Vector3.right * d), item.Distance(point - Vector3.up * d), item.Distance(point - Vector3.forward * d));
                }
            surface.Normalize();
            return least < Near;
        }

        // Shows them between the clip, open and closed. Carried: how much the thing already lies as it is carried.
        public void Curl(float share, float closed, float carried)
        {
            float step = Mathf.Clamp01(closed) * (closing.Length + 1f);
            int before = Mathf.Min((int)step, closing.Length);
            Quaternion[] near = before == 0 ? open : closing[before - 1], next = before == closing.Length ? null : closing[before];
            Keep();
            for (int i = 0; i < joints.Length; i++)
                if (joints[i] && Has(i / 3))
                    joints[i].localRotation = Quaternion.Slerp(joints[i].localRotation,
                        Quaternion.Slerp(near[i], next == null ? Quaternion.Slerp(taking[i], carrying[i], carried) : next[i], step - before), share);
        }

        // Shows them the same way, given for every joint. The first call keeps what the clip had.
        public void Set(Quaternion[] now)
        {
            Keep();
            for (int i = 0; i < joints.Length; i++)
                if (joints[i] && Has(i / 3)) joints[i].localRotation = now[i];
        }

        // As they are now, as the clip has them, or as they hold what is carried.
        public void Copy(Quaternion[] into)
        {
            for (int i = 0; i < joints.Length; i++)
                if (joints[i]) into[i] = joints[i].localRotation;
        }

        public Quaternion[] Carrying => carrying;

        private void Keep()
        {
            if (changed) return;
            changed = true;
            for (int i = 0; i < joints.Length; i++)
                if (joints[i]) posed[i] = joints[i].localRotation;
        }

        // Puts back what the clip had, before it moves the fingers again.
        public void Restore()
        {
            if (!changed) return;
            changed = false;
            for (int i = 0; i < joints.Length; i++)
                if (joints[i]) joints[i].localRotation = posed[i];
        }
    }
}
