using System.Collections.Generic;
using UnityEngine;

namespace PersonalAI.Character
{
    // Goes through a planned way in the mind, with the legs of the clip and the real thickness of her own, before she takes the
    // first step. What it finds is not weighed against anything: a way on which she would kick herself is no way.
    internal sealed class Rehearsal
    {
        // Skin and stockings give way a little, in metres.
        private const float Soft = 0.004f;
        // How far the feet may stand apart to the sides, and how much lower than in the clip the hips may go, in lengths of the leg.
        private const float WideShare = 0.45f, DropShare = 0.06f;
        // An ankle lower than this belongs to a foot on the floor or close to it.
        private const float LowShare = 0.2f;
        // A foot swings several centimetres from one picture of the clip to the next. While the legs are closer than this, in metres,
        // so many moments are looked at for each picture.
        private const float CloseBy = 0.03f;
        private const int Moments = 4;
        private const float LargestKick = 0.01f, NearEnd = 0.05f;
        // Half the thickness of a leg there, in metres.
        private const float Knee = 0.045f, Ankle = 0.035f, Toe = 0.03f;
        // With less of a way than this for every degree she would turn on the spot. Metres.
        private const float WayPerDegree = 0.0019f;
        // Slower than this and turning faster than this she turns on the spot, or so nearly that she may in the end. Metres and degrees
        // per second.
        private const float Standing = 0.18f, Turning = 20f;
        private readonly LegShape shape;
        private readonly LegMotion motion = new LegMotion();
        // How deep the legs are in each other in the clip itself, at every moment.
        private readonly Dictionary<WalkTurnSet.Track, float[]> own = new Dictionary<WalkTurnSet.Track, float[]>();

        // The worst of the last way that was gone through. Metres.
        public float Overlap { get; private set; }
        public float Width { get; private set; }
        public float Drop { get; private set; }
        // How far a leg or what she carries gets into the furniture, more than where she begins and ends.
        public float Kick { get; private set; }
        // By how many degrees she turns while she hardly gets on.
        public float Spin { get; private set; }
        // The corners of what she carries, seen from her body.
        public readonly List<Vector3> Load = new List<Vector3>();
        // Seconds into the clip.
        public float At { get; private set; }

        // How far apart the feet may stand.
        public float Widest => shape == null ? float.PositiveInfinity : shape.Length * WideShare;

        public Rehearsal(LegShape shape)
        {
            this.shape = shape;
            motion.Least = Passing;
        }

        // How far apart the feet have to pass each other.
        public float Passing => shape == null ? 0f : shape.Foot;

        // Whether the legs can go this way with this clip. Always true for what cannot be gone through. A quick look finds most of
        // what is wrong.
        public bool Allows(WalkTurnSet.Step step, StepPlan way, float length, bool whole = false) =>
            way.Length >= Mathf.Abs(way.Turned) * WayPerDegree && (whole || Goes(step, way, length, false, 3)) && Goes(step, way, length, whole, 1);

        // Every: how many pictures of the clip are left out.
        private bool Goes(WalkTurnSet.Step step, StepPlan way, float length, bool whole, int every)
        {
            Overlap = float.NegativeInfinity;
            Width = Drop = At = Kick = Spin = 0f;
            float stood = -1f;
            var last = way.At(0f);
            if (shape == null || step.tracks.Length == 0) return true;
            Pick(step, length, out var from, out var to, out float blend);
            float[] ownFrom = Own(from), ownTo = Own(to);
            motion.Reset();
            motion.Begin(step, way, length);
            Leg left = default, right = default;
            float before = float.NegativeInfinity;
            int frames = Mathf.Min(from.gone.Length, to.gone.Length);
            // Where she comes from or goes to put it down, it is over the furniture anyway.
            float carried = Mathf.Max(Loaded(way.At(0f)), Loaded(way.At(1f)));
            for (int i = 0; i < frames; i += every)
            {
                float gone = Mathf.Min(length, Mathf.Lerp(from.gone[i], to.gone[i], blend));
                var body = way.At(gone / length);
                float passed = WalkTurnSet.Track.Interval * every, turned = Quaternion.Angle(last.rotation, body.rotation);
                if (turned > Turning * passed && Vector3.Distance(last.position, body.position) < Standing * passed) Spin += turned;
                last = body;
                for (int leg = 0; leg < 2; leg++) motion.Legs[leg] = Seen(from, to, blend, i, leg, body);
                motion.Place(i * WalkTurnSet.Track.Interval, gone, body, WalkTurnSet.Track.Interval * every);
                float Meets(Leg one, Leg other, int moment) =>
                    shape.Overlap(one, other, Facing(body, 0), Facing(body, 1)) - Mathf.Max(0f, Mathf.Lerp(ownFrom[moment], ownTo[moment], blend));
                float overlap = Meets(motion.Legs[0], motion.Legs[1], i * Moments), now = overlap;
                if (every == 1 && Mathf.Max(before, now) > -CloseBy)
                    for (int part = 1; part < Moments && i > 0; part++)
                    {
                        float share = (float)part / Moments;
                        overlap = Mathf.Max(overlap, Meets(Leg.Between(left, motion.Legs[0], share), Leg.Between(right, motion.Legs[1], share), (i - 1) * Moments + part));
                    }
                before = now;
                left = motion.Legs[0];
                right = motion.Legs[1];
                if (overlap > Overlap)
                {
                    Overlap = overlap;
                    At = i * WalkTurnSet.Track.Interval;
                }
                // Also shortly before a foot lands and after it is lifted.
                if (Mathf.Max(motion.Legs[0].foot.y, motion.Legs[1].foot.y) - body.position.y < shape.Length * LowShare)
                    Width = Mathf.Max(Width, Mathf.Abs((Quaternion.Inverse(body.rotation) * (motion.Legs[1].foot - motion.Legs[0].foot)).x));
                Drop = Mathf.Max(Drop, motion.Drop);
                float inside = Mathf.Max(Inside(motion.Legs[0]), Inside(motion.Legs[1]));
                if (stood < 0f) stood = inside;
                // Close to where she will stand it is the place that counts, and that was chosen before.
                if (gone < length - NearEnd) Kick = Mathf.Max(Kick, inside - stood, Loaded(body) - carried);
                if (!whole && !Fine) return false;
            }
            return Fine;
        }

        private bool Fine => Overlap <= Soft && Width <= Widest && Drop <= shape.Length * DropShare && Kick <= LargestKick;

        private static float Inside(Leg leg) =>
            Mathf.Max(WalkSurface.WayOut(leg.lower, Knee).magnitude, WalkSurface.WayOut(leg.foot, Ankle).magnitude, WalkSurface.WayOut(leg.toe, Toe).magnitude);

        private float Loaded(Pose body)
        {
            float most = 0f;
            foreach (var corner in Load)
            {
                var at = body.position + body.rotation * corner;
                most = Mathf.Max(most, WalkSurface.WayOut(at, 0f, at.y).magnitude);
            }
            return most;
        }

        private Vector3 Facing(Pose body, int leg) => body.rotation * Quaternion.AngleAxis(motion.Turned[leg] * 0.55f, Vector3.up) * Vector3.forward;

        private static void Pick(WalkTurnSet.Step step, float length, out WalkTurnSet.Track from, out WalkTurnSet.Track to, out float blend)
        {
            int next = Mathf.Min(1, step.tracks.Length - 1);
            while (next < step.tracks.Length - 1 && length > step.tracks[next].travel) next++;
            to = step.tracks[next];
            from = step.tracks[Mathf.Max(0, next - 1)];
            blend = from == to ? 0f : Mathf.InverseLerp(from.travel, to.travel, length);
        }

        private static Leg Seen(WalkTurnSet.Track from, WalkTurnSet.Track to, float blend, int frame, int leg, Pose body)
        {
            int first = frame * WalkTurnSet.Track.Joints + leg * 4;
            Vector3 At(int joint) => body.position + body.rotation * Vector3.Lerp(from.joints[first + joint], to.joints[first + joint], blend);
            return new Leg { upper = At(0), lower = At(1), foot = At(2), toe = At(3) };
        }

        private float[] Own(WalkTurnSet.Track track)
        {
            if (own.TryGetValue(track, out var found)) return found;
            found = new float[(track.gone.Length - 1) * Moments + 1];
            for (int i = 0; i < found.Length; i++)
            {
                int frame = i / Moments, next = Mathf.Min(frame + 1, track.gone.Length - 1);
                Leg At(int leg) => Leg.Between(Seen(track, track, 0f, frame, leg, Pose.identity), Seen(track, track, 0f, next, leg, Pose.identity), (float)(i % Moments) / Moments);
                found[i] = shape.Overlap(At(0), At(1), Vector3.forward, Vector3.forward);
            }
            return own[track] = found;
        }
    }
}
