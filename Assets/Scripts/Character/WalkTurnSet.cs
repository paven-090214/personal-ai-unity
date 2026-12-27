using System;
using UnityEngine;

namespace PersonalAI.Character
{
    // Describes the local turn clips, so a turn can be checked against the room before it plays.
    public sealed class WalkTurnSet : ScriptableObject
    {
        [Serializable]
        public sealed class Turn
        {
            public string state;
            public float angle;
            // Position in the walk cycle where the clip takes over or hands back. Negative means Stand.
            public float walkIn = -1f;
            public float walkOut = -1f;
            // Actor positions at a fixed interval, relative to the start of the clip.
            public Vector3[] path;
        }

        public Turn[] turns;
        // Length of the walk loop in seconds.
        public float cycle;
    }
}
