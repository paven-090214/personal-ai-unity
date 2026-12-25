using PersonalAI.Character;
using UnityEngine;

namespace PersonalAI.Diagnostics
{
    [RequireComponent(typeof(CharacterMotor))]
    public sealed class ManualMovement : MonoBehaviour
    {
        [SerializeField, Min(0f)] private float walkingSpeed = 1.02f;
        private CharacterMotor motor;

        private void Awake()
        {
            motor = GetComponent<CharacterMotor>();
        }

        private void Update()
        {
            var direction = new Vector3(Input.GetAxisRaw("Horizontal"), 0f, Input.GetAxisRaw("Vertical"));
            motor.SetVelocity(Vector3.ClampMagnitude(direction, 1f) * walkingSpeed);
        }

        private void OnDisable()
        {
            motor.SetVelocity(Vector3.zero);
        }
    }
}
