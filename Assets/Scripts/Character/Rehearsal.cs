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
        private const float LargestKick = 0.01f, NearEnd = 0.05f;
        // With less of a way than this for every degree she would turn on the spot. Metres.
        private const float WayPerDegree = 0.0019f;
        private readonly LegShape shape;
        private readonly LegMotion motion = new LegMotion();
        // How deep the legs are in each other in the clip itself, for the length that was asked last.
        private readonly Dictionary<WalkTurnSet.Track, float[]> own = new Dictionary<WalkTurnSet.Track, float[]>();

        // The worst of the last way that was gone through. Metres.
        public float Overlap { get; private set; }
        public float Width { get; private set; }
        public float Drop { get; private set; }
        // How far a leg gets into the furniture, more than where she begins and ends.
        public float Kick { get; private set; }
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
            Width = Drop = At = Kick = 0f;
            float stood = -1f;
            if (shape == null || step.tracks.Length == 0) return true;
            Pick(step, length, out var from, out var to, out float blend);
            float[] ownFrom = Own(from), ownTo = Own(to);
            motion.Reset();
            motion.Begin(step, way, length);
            int frames = Mathf.Min(from.gone.Length, to.gone.Length);
            for (int i = 0; i < frames; i += every)
            {
                float gone = Mathf.Min(length, Mathf.Lerp(from.gone[i], to.gone[i], blend));
                var body = way.At(gone / length);
                for (int leg = 0; leg < 2; leg++) motion.Legs[leg] = Seen(from, to, blend, i, leg, body);
                motion.Place(i * WalkTurnSet.Track.Interval, gone, body, WalkTurnSet.Track.Interval * every);
                float overlap = shape.Overlap(motion.Legs[0], motion.Legs[1], Facing(body, 0), Facing(body, 1)) - Mathf.Max(0f, Mathf.Lerp(ownFrom[i], ownTo[i], blend));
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
                if (gone < length - NearEnd) Kick = Mathf.Max(Kick, inside - stood);
                if (!whole && !Fine) return false;
            }
            return Fine;
        }

        private bool Fine => Overlap <= Soft && Width <= Widest && Drop <= shape.Length * DropShare && Kick <= LargestKick;

        private static float Inside(Leg leg) =>
            Mathf.Max(WalkSurface.WayOut(leg.lower).magnitude, WalkSurface.WayOut(leg.foot).magnitude, WalkSurface.WayOut(leg.toe).magnitude);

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
            found = new float[track.gone.Length];
            for (int i = 0; i < found.Length; i++)
                found[i] = shape.Overlap(Seen(track, track, 0f, i, 0, Pose.identity), Seen(track, track, 0f, i, 1, Pose.identity), Vector3.forward, Vector3.forward);
            return own[track] = found;
        }
    }
}
