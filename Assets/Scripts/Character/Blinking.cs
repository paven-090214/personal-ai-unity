using UniVRM10;
using UnityEngine;

namespace PersonalAI.Character
{
    // Closes the eyes for a moment, at uneven intervals and when the gaze jumps far.
    // Both eyes are closed one by one: the model's own shape for both would push the eyeballs back to the middle.
    [DefaultExecutionOrder(20)]
    public sealed class Blinking : MonoBehaviour
    {
        private const float CloseTime = 0.07f, ShutTime = 0.05f, OpenTime = 0.15f;
        // No second blink for a large movement so soon after the last one.
        private const float LeastPause = 0.6f;
        [SerializeField, Min(0.5f)] private float shortest = 2.2f, longest = 7f;
        [SerializeField, Range(0f, 1f), Tooltip("How often a blink is followed by another at once.")] private float twice = 0.12f;
        private GazeMotion gaze;
        private Vrm10Instance vrm;
        private float next, elapsed;
        private bool blinking;

        // 0 is open and 1 is shut.
        public float Closed { get; private set; }

        private void Awake()
        {
            gaze = GetComponent<GazeMotion>();
            vrm = GetComponent<Vrm10Instance>();
        }

        private void OnEnable()
        {
            next = Time.time + Random.Range(shortest, longest);
            if (gaze) gaze.Shifted += Shifted;
        }

        private void OnDisable()
        {
            if (gaze) gaze.Shifted -= Shifted;
            blinking = false;
            Show(0f);
        }

        private void Shifted()
        {
            if (!blinking && elapsed > LeastPause) next = Time.time;
        }

        private void LateUpdate()
        {
            elapsed += Time.deltaTime;
            if (!blinking)
            {
                if (Time.time < next) return;
                blinking = true;
                elapsed = 0f;
            }
            float open = elapsed - CloseTime - ShutTime;
            Show(open > 0f ? Mathf.SmoothStep(1f, 0f, open / OpenTime) : Mathf.SmoothStep(0f, 1f, elapsed / CloseTime));
            if (open < OpenTime) return;
            blinking = false;
            elapsed = 0f;
            next = Time.time + (Random.value < twice ? 0.12f : Random.Range(shortest, longest));
        }

        private void Show(float closed)
        {
            Closed = closed;
            if (!vrm || !vrm.isActiveAndEnabled || !vrm.Vrm) return;
            var face = vrm.Runtime.Expression;
            face.SetWeight(ExpressionKey.BlinkLeft, closed);
            face.SetWeight(ExpressionKey.BlinkRight, closed);
        }
    }
}
