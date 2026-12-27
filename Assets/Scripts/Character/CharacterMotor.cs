using UnityEngine;

namespace PersonalAI.Character
{
    // The only place that moves Kei. Whichever controller is active passes its position and heading here.
    [DisallowMultipleComponent]
    public sealed class CharacterMotor : MonoBehaviour
    {
        // Walking and turning move Kei while nobody holds the body. An action such as sitting takes it for itself.
        private object holder;
        public bool Held => holder != null;

        internal bool Take(object action)
        {
            if (Held && holder != action) return false;
            holder = action;
            return true;
        }

        internal void Release(object action)
        {
            if (holder == action) holder = null;
        }

        internal void ApplyPose(Vector3 position, Quaternion rotation, object action = null)
        {
            if (holder != action)
            {
                Debug.LogError("Kei is held by another action.", this);
                return;
            }
            transform.SetPositionAndRotation(position, rotation);
        }
    }
}
