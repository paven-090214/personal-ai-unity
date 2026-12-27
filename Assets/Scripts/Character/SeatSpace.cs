using UnityEngine;

namespace PersonalAI.Character
{
    // The room around the hips on a seat, in metres. Long hair and the hem of the jacket are kept inside it.
    [System.Serializable]
    public struct SeatSpace
    {
        [Tooltip("From the hips to the front edge.")] public float front;
        [Tooltip("From the hips to the backrest. Zero without one.")] public float back;
        [Tooltip("Top of the backrest above the seat.")] public float backHeight;
        [Tooltip("How far the backrest leans back, in degrees.")] public float backLean;
        [Tooltip("Free seat to Kei's left and right.")] public float left, right;
        [Tooltip("Hair beside a narrow seat may hang down to the floor.")] public bool openSides;

        // Zero means that nothing was measured.
        public bool Known => left > 0f && right > 0f;
    }
}
