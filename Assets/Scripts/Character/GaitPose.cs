using UniVRM10;
using UnityEngine;

namespace PersonalAI.Character
{
    [RequireComponent(typeof(Animator), typeof(Vrm10Instance))]
    public sealed class GaitPose : MonoBehaviour
    {
        private Animator animator;
        private Vrm10Instance vrm;
        private Pose leftFoot, rightFoot;
        private float gait, swing, sway;
        private float nextBlink;
        private float lastBlink;

        private void Awake()
        {
            animator = GetComponent<Animator>();
            vrm = GetComponent<Vrm10Instance>();
            nextBlink = Time.time + 2.8f;
        }

        public void SetPose(Pose left, Pose right, float movement, float armSwing, float weightShift)
        {
            leftFoot = left;
            rightFoot = right;
            gait = movement;
            swing = armSwing;
            sway = weightShift;
        }

        private void OnAnimatorIK(int layerIndex)
        {
            float breath = Mathf.Sin(Time.time * 1.7f);
            Vector3 body = transform.position + transform.right * sway;
            body.y += 0.948f + 0.003f * breath - 0.012f * gait;
            animator.bodyPosition = body;
            SetFoot(AvatarIKGoal.LeftFoot, leftFoot);
            SetFoot(AvatarIKGoal.RightFoot, rightFoot);
            SetHand(AvatarIKGoal.LeftHand, -1f, breath);
            SetHand(AvatarIKGoal.RightHand, 1f, breath);
        }

        private void SetFoot(AvatarIKGoal foot, Pose target)
        {
            animator.SetIKPositionWeight(foot, 1f);
            animator.SetIKRotationWeight(foot, 1f);
            animator.SetIKPosition(foot, target.position);
            animator.SetIKRotation(foot, target.rotation);
        }

        private void SetHand(AvatarIKGoal hand, float side, float breath)
        {
            Vector3 local = new Vector3(side * 0.201f, 0.839f + 0.005f * breath,
                0.023f + side * (swing + 0.012f));
            animator.SetIKPositionWeight(hand, 0.95f);
            animator.SetIKPosition(hand, transform.TransformPoint(local));
        }

        private void LateUpdate()
        {
            if (Time.time >= nextBlink)
            {
                lastBlink = Time.time;
                nextBlink = Time.time + Random.Range(3.1f, 5.4f);
            }
            float t = (Time.time - lastBlink) / 0.16f;
            vrm.Runtime.Expression.SetWeight(ExpressionKey.Blink, t >= 0f && t <= 1f ? Mathf.Sin(t * Mathf.PI) : 0f);
        }

        private void OnDisable()
        {
            if (Application.isPlaying && vrm && vrm.isActiveAndEnabled)
                vrm.Runtime.Expression.SetWeight(ExpressionKey.Blink, 0f);
        }
    }
}
