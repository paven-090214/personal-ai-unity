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

        // The eyes take the first few degrees alone and then stay a little ahead of the head, at this share of their range.
        private const float EyeRest = 0.75f, TorsoFrom = 30f, TorsoShare = 0.4f;
        private const float HeadUp = 36f, HeadDown = 46f, TorsoDown = 15f;
        // Past its range a point is dropped. It has to come back this much further before Kei looks again.
        private const float Slack = 6f;
        // Straight behind her, both ways are equally far. Keep to the one already taken.
        private const float KeepSide = 150f;
        private const float EyeTime = 0.04f, HeadTime = 0.2f, TorsoTime = 0.3f, HeadSpeed = 190f, TorsoSpeed = 100f;
        // Degrees between the eyes and the point. Once on it they may drift a little, so the answer does not flicker.
        private const float Tolerance = 4f, Drift = 6f, Still = 0.02f;
        // A jump of the eyes that people usually hide behind a blink.
        private const float LargeShift = 20f;
        private static readonly Vector3 EyeOffset = new Vector3(0f, 0.06f, 0f);

        [SerializeField] private Range standing = new Range { head = 66f, torso = 25f };
        [SerializeField] private Range walking = new Range { head = 58f, torso = 8f };
        [SerializeField] private Range seated = new Range { head = 64f, torso = 12f };
        [SerializeField, Tooltip("The avatar's bones are used when empty.")] private Transform head, neck, chest, spine, leftEye, rightEye;
        // How far the eyeballs really turn sideways, up and down. The model decides, and the head does the rest.
        [SerializeField, Tooltip("Sideways, up and down in degrees. Only used without a VRM.")] private Vector3 eyeRange = new Vector3(4f, 3f, 3f);
        private Vector3 eyeInput;
        private Transform body;
        private OfficeLocomotion walker;
        private SitMotion sitting;
        private BodyLean lean;
        private Vrm10Instance vrm;
        // The way the head faces in its own space, and where the eyes were last seen from the body.
        private Quaternion facing;
        private Vector3 eyes;
        // Yaw and pitch added to the pose of the clip. The head's include those of the upper body.
        private Vector2 torsoTurn, headTurn, eyeTurn, torsoSpeed, headSpeed, eyeSpeed;
        private bool following, aimed;
        // Where the eyes looked in the last finished picture.
        private Vector3 sight;
        private float side;

        // The point to look at, in world space. Null lets Kei look where the body faces.
        public Vector3? Target { get; private set; }
        // The body is turning towards the point, so the head already goes as far as it can.
        public bool Leading { get; set; }
        public bool Ready => isActiveAndEnabled && head;
        // Degrees from where the body faces to the point, clockwise.
        public float Yaw { get; private set; }
        public bool InReach { get; private set; }
        // Whether the eyes of the finished picture point at it, and by how many degrees they miss it.
        public bool OnTarget { get; private set; }
        public float Miss { get; private set; }
        // How far the eyes are asked to turn in the head.
        public Vector2 EyeTurn => eyeTurn;
        // The eyes begin a large jump to something else.
        public event Action Shifted;
        // Whether nothing is added to the pose any more.
        public bool AtRest { get; private set; } = true;
        // How far this has raised or lowered the head, in world space. Long hair keeps hanging down meanwhile.
        public Quaternion Nod { get; private set; } = Quaternion.identity;

        private void Awake()
        {
            body = GetComponentInParent<CharacterMotor>().transform;
            walker = GetComponent<OfficeLocomotion>();
            sitting = GetComponent<SitMotion>();
            lean = GetComponent<BodyLean>();
            vrm = GetComponent<Vrm10Instance>();
            var animator = GetComponent<Animator>();
            if (!head && animator && animator.isHuman)
            {
                head = animator.GetBoneTransform(HumanBodyBones.Head);
                neck = animator.GetBoneTransform(HumanBodyBones.Neck);
                chest = animator.GetBoneTransform(HumanBodyBones.Chest);
                spine = animator.GetBoneTransform(HumanBodyBones.Spine);
                leftEye = animator.GetBoneTransform(HumanBodyBones.LeftEye);
                rightEye = animator.GetBoneTransform(HumanBodyBones.RightEye);
            }
            if (!head) return;
            FindEyeRange();
            gameObject.AddComponent<SightLine>().Begin(this, body, head, leftEye, rightEye);
            // The model still has its rest pose here.
            facing = Quaternion.Inverse(head.rotation) * body.rotation;
            eyes = body.InverseTransformPoint(Eyes);
        }

        private void FindEyeRange()
        {
            if (!leftEye && !rightEye) eyeRange = Vector3.zero;
            else if (vrm && vrm.Vrm)
            {
                var look = vrm.Vrm.LookAt;
                eyeInput = new Vector3(look.HorizontalOuter.CurveXRangeDegree, look.VerticalUp.CurveXRangeDegree, look.VerticalDown.CurveXRangeDegree);
                // A model that looks around with face shapes has no eyeballs that turn.
                eyeRange = look.LookAtType != UniGLTF.Extensions.VRMC_vrm.LookAtType.bone ? Vector3.zero :
                    new Vector3(Mathf.Min(look.HorizontalOuter.CurveYRangeDegree, look.HorizontalInner.CurveYRangeDegree),
                        look.VerticalUp.CurveYRangeDegree, look.VerticalDown.CurveYRangeDegree);
            }
        }

        private void OnDisable()
        {
            torsoTurn = headTurn = eyeTurn = torsoSpeed = headSpeed = eyeSpeed = Vector2.zero;
            following = aimed = OnTarget = false;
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
            aimed = OnTarget = false;
        }

        // The same thing has moved.
        public void Follow(Vector3 point) => Target = point;

        // Whether Kei could look at the point without moving her feet.
        public bool CanReach(Vector3 point) => head && Within(Aim(point), 0f);

        private bool Within(Vector2 angles, float slack)
        {
            var limit = Limit;
            return Mathf.Abs(angles.x) <= eyeRange.x + limit.head + limit.torso + slack &&
                angles.y <= eyeRange.y + HeadUp + slack && -angles.y <= eyeRange.z + HeadDown + TorsoDown + slack;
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
        private static void Share(float angle, float eyeLimit, float headLimit, float torsoLimit, out float headShare, out float torsoShare)
        {
            float size = Mathf.Abs(angle), alone = eyeLimit * EyeRest;
            if (alone > 0f) size -= alone * (1f - Mathf.Exp(-size / alone));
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
                bool lost = following && !InReach && !Leading;
                following = InReach || Leading;
                if (lost) Shift(body.forward);
                // The first frame in which Kei turns to it. That may be long after she was asked to.
                else if (following && !aimed) Shift(Target.Value - Eyes);
                aimed = following;
            }
            else
            {
                if (following) Shift(body.forward);
                InReach = following = aimed = false;
            }
            Yaw = aim.x;
            if (!following && AtRest)
            {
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
                Share(aim.x, eyeRange.x, limit.head, limit.torso, out headGoal.x, out torsoGoal.x);
                bool down = aim.y < 0f;
                Share(aim.y, down ? eyeRange.z : eyeRange.y, down ? HeadDown : HeadUp, down ? TorsoDown : 0f, out headGoal.y, out torsoGoal.y);
                headGoal -= pose;
                // What already bends the back towards something low counts as well.
                if (lean) torsoGoal.y = Mathf.Min(0f, torsoGoal.y + lean.Angle);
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
                left = new Vector2(Mathf.Clamp(left.x, -eyeRange.x, eyeRange.x), Mathf.Clamp(left.y, -eyeRange.z, eyeRange.y));
            }
            eyeTurn = Damp(eyeTurn, left, ref eyeSpeed, EyeTime, 600f);
            AtRest = !following && Mathf.Max(torsoTurn.magnitude, headTurn.magnitude, eyeTurn.magnitude) < Still;
            if (AtRest)
            {
                torsoTurn = headTurn = eyeTurn = torsoSpeed = headSpeed = eyeSpeed = Vector2.zero;
                Nod = Quaternion.identity;
            }
            Look(eyeTurn);
        }

        private void Shift(Vector3 towards)
        {
            if (Vector3.Angle(sight, towards) > LargeShift) Shifted?.Invoke();
        }

        // What counts is where the eyes point after the model has moved them, not what was asked of them.
        internal void Judge(Vector3 direction)
        {
            sight = direction;
            Miss = Target.HasValue && head ? Vector3.Angle(direction, Target.Value - Eyes) : 0f;
            OnTarget = isActiveAndEnabled && following && Miss < (OnTarget ? Drift : Tolerance);
        }

        // The eyeballs reach the end of their range where the model's own setting ends.
        private void Look(Vector2 angles)
        {
            if (!vrm || !vrm.isActiveAndEnabled || !vrm.Vrm || eyeRange.x <= 0f) return;
            float up = angles.y > 0f ? angles.y / eyeRange.y * eyeInput.y : angles.y / eyeRange.z * eyeInput.z;
            vrm.Runtime.LookAt.SetYawPitchManually(angles.x / eyeRange.x * eyeInput.x, up);
        }
    }
}
