using UnityEngine;

namespace PersonalAI.Character
{
    [DisallowMultipleComponent]
    public sealed class CharacterMotor : MonoBehaviour
    {
        [SerializeField] private LocomotionAnimation animationDriver;
        private Vector3 velocity;
        private Quaternion? facing;
        private OfficeLocomotion locomotion;

        internal void Bind(OfficeLocomotion controller)
        {
            locomotion = controller;
            SetVelocity(Vector3.zero);
        }

        internal void ApplyPose(Vector3 position, Quaternion rotation)
        {
            transform.SetPositionAndRotation(position, rotation);
        }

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
            if (locomotion) return;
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
            if (animationDriver) animationDriver.SetSpeed(0f);
        }
    }
}
