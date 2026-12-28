using System;
using UnityEngine;

namespace PersonalAI.Character
{
    // Describes the local turn, start and stop clips, so they can be checked against the room before they play.
    public sealed class WalkTurnSet : ScriptableObject
    {
        [Serializable]
        public class Turn
        {
            public string state;
            public float angle;
            // Position in the walk cycle where the clip takes over or hands back. Negative means Stand.
            public float walkIn = -1f;
            public float walkOut = -1f;
            // Actor positions at a fixed interval, relative to the start of the clip.
            public Vector3[] path;
        }

        // A straight walk that starts or ends in Stand. Its steps shorten or lengthen to cover the distance.
        [Serializable]
        public sealed class Step : Turn
        {
            public float shortest;
            public float natural;
            public float longest;
            // In the order of time, both feet together. Empty in sets that only walk straight.
            public Contact[] contacts = Array.Empty<Contact>();
            // The legs in each of the clips between which the length blends, from the shortest to the longest.
            public Track[] tracks = Array.Empty<Track>();
        }

        // The joints of both legs at a fixed interval, seen from the body.
        [Serializable]
        public sealed class Track
        {
            public const float Interval = 1f / 30f;
            // Hip, knee, ankle and ball of the left leg, then of the right one.
            public const int Joints = 8;
            // The travel for which this clip plays alone.
            public float travel;
            public Vector3[] joints = Array.Empty<Vector3>();
            // How far the body has come.
            public float[] gone = Array.Empty<float>();
        }

        // While a foot stands on the floor. Places are metres along the clip, for its shortest and its longest walk.
        [Serializable]
        public struct Contact
        {
            public bool left;
            // Seconds.
            public float from, to;
            // When the foot has come down so far that it may only roll, before that.
            public float low;
            // How far the body has come when the foot carries it.
            public float bodyShort, bodyLong;
            // How far it has come when the foot lands and when it leaves the floor.
            public Vector2 landing, leaving;
            // The ball of the foot: to the right, and ahead.
            public float side, aheadShort, aheadLong;
        }

        // A small curved turn of two or three steps. It covers every angle in its range, and can shrink to the spot.
        [Serializable]
        public sealed class Pivot
        {
            public string state;
            // Positive to the right.
            public float smallest, largest;
            public Arc[] arcs;
        }

        [Serializable]
        public sealed class Arc
        {
            public float angle;
            public Vector3[] path;
        }

        public Turn[] turns;
        public Pivot[] pivots = Array.Empty<Pivot>();
        public Step[] steps = Array.Empty<Step>();
        // Length of the walk loop in seconds.
        public float cycle;
        // Distance covered by one walk loop in metres.
        public float stride;
    }
}
