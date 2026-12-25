using PersonalAI.Character;
using UnityEngine;

namespace PersonalAI.Diagnostics
{
    [DefaultExecutionOrder(-10)]
    [DisallowMultipleComponent, RequireComponent(typeof(CharacterMotor))]
    public sealed class FixedWalkDemo : MonoBehaviour
    {
        [SerializeField, Min(0.1f)] private float distance = 1.7f;
        [SerializeField, Min(0.1f)] private float walkingSpeed = 1.02f;
        [SerializeField, Min(0.1f)] private float idleSeconds = 2f;

        private CharacterMotor motor;
        private Vector3 start;
        private Vector3 destination;
        private float resumeAt;

        private void Awake()
        {
            motor = GetComponent<CharacterMotor>();
            start = transform.position;
            Restart();
        }

        public void Restart()
        {
            destination = start + Vector3.forward * distance;
            resumeAt = Time.time + idleSeconds;
        }

        private void Update()
        {
            if (Time.time < resumeAt || Time.deltaTime <= 0f)
                return;

            Vector3 remaining = destination - transform.position;
            if (remaining.sqrMagnitude < 0.000001f)
            {
                motor.SetVelocity(Vector3.zero);
                destination = destination == start ? start + Vector3.forward * distance : start;
                resumeAt = Time.time + idleSeconds;
                return;
            }

            // Limit the last step so the endpoints stay fixed at any frame rate.
            motor.SetVelocity(Vector3.ClampMagnitude(remaining / Time.deltaTime, walkingSpeed));
        }

        private void OnDisable()
        {
            motor.SetVelocity(Vector3.zero);
        }
    }
}
