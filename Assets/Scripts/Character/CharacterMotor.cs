using UnityEngine;

namespace PersonalAI.Character
{
    // The only place that moves Kei. Whichever controller is active passes its position and heading here.
    [DisallowMultipleComponent]
    public sealed class CharacterMotor : MonoBehaviour
    {
        internal void ApplyPose(Vector3 position, Quaternion rotation)
        {
            transform.SetPositionAndRotation(position, rotation);
        }
    }
}
