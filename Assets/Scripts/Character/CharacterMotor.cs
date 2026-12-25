using UnityEngine;

namespace PersonalAI.Character
{
    [DisallowMultipleComponent]
    public sealed class CharacterMotor : MonoBehaviour
    {
        [SerializeField] private LocomotionAnimation animationDriver;
        private Vector3 velocity;
        private Quaternion? facing;

        public void SetVelocity(Vector3 worldVelocity)
        {
            velocity = Vector3.ProjectOnPlane(worldVelocity, Vector3.up);
            facing = null;
        }

        public void SetMotion(Vector3 worldVelocity, Quaternion orientation)
        {
            SetVelocity(worldVelocity);
            facing = orientation;
        }

        private void Update()
        {
            if (facing.HasValue)
                transform.rotation = facing.Value;
            else if (velocity.sqrMagnitude > 0f)
                transform.rotation = Quaternion.LookRotation(velocity);
            transform.position += velocity * Time.deltaTime;
            animationDriver.SetSpeed(velocity.magnitude);
        }

        private void OnDisable()
        {
            SetVelocity(Vector3.zero);
            animationDriver.SetSpeed(0f);
        }
    }
}
