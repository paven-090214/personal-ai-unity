using UnityEngine;

namespace PersonalAI.Character
{
    // Reads where the eyes point once the model has moved them, and tells GazeMotion. It changes nothing.
    // Added by GazeMotion, which runs too early to see this itself.
    [DefaultExecutionOrder(11005)]
    public sealed class SightLine : MonoBehaviour
    {
        private GazeMotion gaze;
        private Transform[] bones;
        private Quaternion[] facing;

        // The model still has its rest pose here. Without eyes the head tells where Kei looks.
        internal void Begin(GazeMotion owner, Transform body, Transform head, Transform left, Transform right)
        {
            gaze = owner;
            bones = left && right ? new[] { left, right } : new[] { left ? left : right ? right : head };
            facing = new Quaternion[bones.Length];
            for (int i = 0; i < bones.Length; i++) facing[i] = Quaternion.Inverse(bones[i].rotation) * body.rotation;
        }

        private void LateUpdate()
        {
            if (!gaze)
            {
                Destroy(this);
                return;
            }
            if (Time.deltaTime <= 0f) return;
            var direction = Vector3.zero;
            for (int i = 0; i < bones.Length; i++) direction += bones[i].rotation * facing[i] * Vector3.forward;
            gaze.Judge(direction.normalized);
        }
    }
}
