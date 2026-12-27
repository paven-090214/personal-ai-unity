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
