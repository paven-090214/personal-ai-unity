using UnityEngine;

namespace PersonalAI.Character
{
    // What the local sitting clips were made for. Clips for several heights are blended to suit the seat.
    public sealed class SitClips : ScriptableObject
    {
        public float lowest, highest;
        // From where Kei stands to where her hips come to rest.
        public float travel;
        public float travelTolerance = 0.05f;
    }
}
