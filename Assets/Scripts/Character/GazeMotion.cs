using System;
using UniVRM10;
using UnityEngine;

namespace PersonalAI.Character
{
    // Turns the eyes, the head and the upper body towards a point, on top of what the body is doing.
    // It never moves the feet or the hips, so it works while Kei walks and sits. Without a point it changes nothing.
    // Runs after KeiPosture has corrected the clip, and before the VRM moves the eyes and the hair.
    [DefaultExecutionOrder(10)]
    public sealed class GazeMotion : MonoBehaviour
    {
        // Degrees. The upper body may help less while the legs walk or the hands rest on the lap.
        [Serializable]
        public struct Range
        {
            public float head, torso;
        }

        // The eyes take the first few degrees alone and then stay a little ahead of the head.
        private const float EyeRange = 12f, TorsoFrom = 30f, TorsoShare = 0.4f;
        private const float HeadUp = 30f, HeadDown = 40f, TorsoDown = 15f;
        // Past its range a point is dropped. It has to come back this much further before Kei looks again.
        private const float Slack = 6f;
        // Straight behind her, both ways are equally far. Keep to the one already taken.
        private const float KeepSide = 150f;
        private const float EyeTime = 0.04f, HeadTime = 0.2f, TorsoTime = 0.3f, HeadSpeed = 190f, TorsoSpeed = 100f;
        private const float Tolerance = 4f, Still = 0.02f;
        private static readonly Vector3 EyeOffset = new Vector3(0f, 0.06f, 0f);

        [SerializeField] private Range standing = new Range { head = 60f, torso = 25f };
        [SerializeField] private Range walking = new Range { head = 52f, torso = 8f };
        [SerializeField] private Range seated = new Range { head = 58f, torso = 12f };
        [SerializeField, Tooltip("The avatar's bones are used when empty.")] private Transform head, neck, chest, spine;
        private Transform body;
        private OfficeLocomotion walker;
        private SitMotion sitting;
        private Vrm10Instance vrm;
        // The way the head faces in its own space, and where the eyes were last seen from the body.
        private Quaternion facing;
        private Vector3 eyes;
        // Yaw and pitch added to the pose of the clip. The head's include those of the upper body.
        private Vector2 torsoTurn, headTurn, eyeTurn, torsoSpeed, headSpeed, eyeSpeed;
        private bool following;
        private float side;

        // The point to look at, in world space. Null lets Kei look where the body faces.
        public Vector3? Target { get; private set; }
        // The body is turning towards the point, so the head already goes as far as it can.
        public bool Leading { get; set; }
        public bool Ready => isActiveAndEnabled && head;
        // Degrees from where the body faces to the point, clockwise.
        public float Yaw { get; private set; }
        public bool InReach { get; private set; }
        // Whether eyes and head together point at it.
        public bool OnTarget { get; private set; }
        // Whether nothing is added to the pose any more.
        public bool AtRest { get; private set; } = true;
        // How far this has raised or lowered the head, in world space. Long hair keeps hanging down meanwhile.
        public Quaternion Nod { get; private set; } = Quaternion.identity;

        private void Awake()
        {
            body = GetComponentInParent<CharacterMotor>().transform;
            walker = GetComponent<OfficeLocomotion>();
            sitting = GetComponent<SitMotion>();
            vrm = GetComponent<Vrm10Instance>();
            var animator = GetComponent<Animator>();
            if (!head && animator && animator.isHuman)
            {
                head = animator.GetBoneTransform(HumanBodyBones.Head);
                neck = animator.GetBoneTransform(HumanBodyBones.Neck);
                chest = animator.GetBoneTransform(HumanBodyBones.Chest);
                spine = animator.GetBoneTransform(HumanBodyBones.Spine);
            }
            if (!head) return;
            // The model still has its rest pose here.
            facing = Quaternion.Inverse(head.rotation) * body.rotation;
            eyes = body.InverseTransformPoint(Eyes);
        }

        private void OnDisable()
        {
            torsoTurn = headTurn = eyeTurn = torsoSpeed = headSpeed = eyeSpeed = Vector2.zero;
            following = OnTarget = false;
            AtRest = true;
            Nod = Quaternion.identity;
            Look(Vector2.zero);
        }

        private Vector3 Eyes => head.position + head.rotation * facing * EyeOffset;

        private Range Limit => sitting && sitting.Stage != SitStage.Standing ? seated : walker && walker.Active && !Leading ? walking : standing;

        public void LookAt(Vector3? point)
        {
            Target = point;
            // What the eyes were on before does not count.
            OnTarget = false;
        }

        // The same thing has moved.
        public void Follow(Vector3 point) => Target = point;

        // Whether Kei could look at the point without moving her feet.
        public bool CanReach(Vector3 point) => head && Within(Aim(point), 0f);

        private bool Within(Vector2 angles, float slack)
        {
            var limit = Limit;
            return Mathf.Abs(angles.x) <= EyeRange + limit.head + limit.torso + slack &&
                angles.y <= EyeRange + HeadUp + slack && -angles.y <= EyeRange + HeadDown + TorsoDown + slack;
        }

        // Yaw and pitch from where the body faces. Up and clockwise are positive.
        private Vector2 Aim(Vector3 point) => Angles(body.InverseTransformPoint(point) - eyes);

        private static Vector2 Angles(Vector3 direction)
        {
            return new Vector2(Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg,
                Mathf.Atan2(direction.y, new Vector2(direction.x, direction.z).magnitude) * Mathf.Rad2Deg);
        }

        private static Quaternion Turned(Vector2 angles) => Quaternion.Euler(-angles.y, angles.x, 0f);

        // Splits an angle. The head's share includes that of the upper body.
        private static void Share(float angle, float headLimit, float torsoLimit, out float headShare, out float torsoShare)
        {
            float size = Mathf.Abs(angle);
            size -= EyeRange * (1f - Mathf.Exp(-size / EyeRange));
            float torso = Mathf.Clamp((size - TorsoFrom) * TorsoShare, 0f, torsoLimit);
            // Near its limit the head leaves the rest to the upper body.
            torso = Mathf.Clamp(size - headLimit, torso, torsoLimit);
            headShare = Mathf.Sign(angle) * (torso + Mathf.Min(size - torso, headLimit));
            torsoShare = Mathf.Sign(angle) * torso;
        }

        private static Vector2 Damp(Vector2 from, Vector2 to, ref Vector2 speed, float time, float fastest)
        {
            return new Vector2(Mathf.SmoothDamp(from.x, to.x, ref speed.x, time, fastest),
                Mathf.SmoothDamp(from.y, to.y, ref speed.y, time, fastest));
        }

        private void LateUpdate()
        {
            if (!head || Time.deltaTime <= 0f) return;
            var aim = Vector2.zero;
            if (Target.HasValue)
            {
                aim = Aim(Target.Value);
                if (Mathf.Abs(aim.x) > KeepSide && side * aim.x < 0f) aim.x += side * 360f;
                else side = Mathf.Sign(aim.x);
                InReach = Within(aim, following ? Slack : 0f);
                following = InReach || Leading;
            }
            else InReach = following = false;
            Yaw = aim.x;
            if (!following && AtRest)
            {
                OnTarget = false;
                eyes = body.InverseTransformPoint(Eyes);
                return;
            }

            var limit = Limit;
            // The clip already turns the head a little. Only what is missing is added.
            var posed = Quaternion.Inverse(body.rotation) * head.rotation * facing;
            var pose = Angles(posed * Vector3.forward);
            Vector2 torsoGoal = Vector2.zero, headGoal = Vector2.zero;
            if (following)
            {
                Share(aim.x, limit.head, limit.torso, out headGoal.x, out torsoGoal.x);
                bool down = aim.y < 0f;
                Share(aim.y, down ? HeadDown : HeadUp, down ? TorsoDown : 0f, out headGoal.y, out torsoGoal.y);
                headGoal -= pose;
            }
            torsoTurn = Damp(torsoTurn, torsoGoal, ref torsoSpeed, TorsoTime, TorsoSpeed);
            headTurn = Damp(headTurn, headGoal, ref headSpeed, HeadTime, HeadSpeed);

            var frame = body.rotation;
            var back = Quaternion.Inverse(frame);
            var torsoRotation = frame * Turned(torsoTurn) * back;
            var headRotation = frame * Turned(pose + headTurn) * Quaternion.Inverse(Turned(pose)) * back;
            Nod = frame * Turned(pose + headTurn) * Quaternion.Inverse(Turned(new Vector2(pose.x + headTurn.x, pose.y))) * back;
            var headPose = head.rotation;
            var neckPose = neck ? neck.rotation : Quaternion.identity;
            if (spine) spine.rotation = Quaternion.Slerp(Quaternion.identity, torsoRotation, chest ? 0.4f : 1f) * spine.rotation;
            if (chest) chest.rotation = Quaternion.Slerp(Quaternion.identity, torsoRotation, spine ? 0.6f : 1f) * chest.rotation;
            if (neck) neck.rotation = Quaternion.Slerp(torsoRotation, headRotation, 0.4f) * neckPose;
            head.rotation = headRotation * headPose;
            eyes = body.InverseTransformPoint(Eyes);

            // What the head has not reached yet is left to the eyes. They are much faster, so they get there first.
            var faced = head.rotation * facing;
            var left = Vector2.zero;
            if (following)
            {
                left = Angles(Quaternion.Inverse(faced) * (Target.Value - Eyes));
                left = new Vector2(Mathf.Clamp(left.x, -EyeRange, EyeRange), Mathf.Clamp(left.y, -EyeRange, EyeRange));
            }
            eyeTurn = Damp(eyeTurn, left, ref eyeSpeed, EyeTime, 600f);
            OnTarget = following && Vector3.Angle(faced * Turned(eyeTurn) * Vector3.forward, Target.Value - Eyes) < Tolerance;
            AtRest = !following && Mathf.Max(torsoTurn.magnitude, headTurn.magnitude, eyeTurn.magnitude) < Still;
            if (AtRest)
            {
                torsoTurn = headTurn = eyeTurn = torsoSpeed = headSpeed = eyeSpeed = Vector2.zero;
                Nod = Quaternion.identity;
            }
            Look(eyeTurn);
        }

        // The model's own setting decides how far the eyeballs turn at the end of their range.
        private void Look(Vector2 angles)
        {
            if (vrm && vrm.isActiveAndEnabled && vrm.Vrm) vrm.Runtime.LookAt.SetYawPitchManually(angles.x / EyeRange * 90f, angles.y / EyeRange * 90f);
        }
    }
}
