using UnityEngine;

namespace PersonalAI.Character
{
    public enum SitStage { Standing, SittingDown, Seated, StandingUp, Recovering }

    // Plays sitting down, sitting and getting up. It holds the body from the first step back until Kei stands again.
    // A motion that goes wrong always ends too, with Kei standing and the reason in Failure.
    [RequireComponent(typeof(Animator))]
    public sealed class SitMotion : MonoBehaviour
    {
        // The poses already match where the clips meet. The fades only absorb the slow sway.
        private const float BlendTime = 0.12f, TurnBackTime = 0.25f, RecoveryTime = 0.5f;
        // The clips take less than three seconds.
        private const float TimeLimit = 6f;
        // A clip that covers less of the way than this is not a sitting clip.
        private const float LeastTravel = 0.7f;
        private static readonly int Height = Animator.StringToHash("Height");
        [SerializeField, Tooltip("Uses the local clips when empty.")] private SitClips clips;
        private Animator animator;
        private CharacterMotor motor;
        private KeiPosture posture;
        // Where Kei stands, where she sits, and where the current motion began and ends.
        private Pose stand, seat, from, to;
        private float distance, covered, elapsed;
        private bool leaving;
        public SitStage Stage { get; private set; }
        // Why the last motion was given up. Null when it ended as asked.
        public string Failure { get; private set; }
        // What Kei is sitting on, or getting on or off.
        public Pose SeatPose => seat;
        public float SeatHeight { get; private set; }
        public SeatSpace Space { get; private set; }

        private void Awake()
        {
            animator = GetComponent<Animator>();
            motor = GetComponentInParent<CharacterMotor>();
            posture = GetComponent<KeiPosture>();
            if (!clips) clips = Resources.Load<SitClips>("KeiSit");
        }

        // Whether everything needed to sit down and to get up again is there.
        public bool Ready
        {
            get
            {
                if (!clips || !isActiveAndEnabled || !animator.isActiveAndEnabled || !animator.runtimeAnimatorController) return false;
                foreach (string state in new[] { "Sit", "Seated", "Rise", "Stand" })
                    if (!animator.HasState(0, Animator.StringToHash(state))) return false;
                foreach (var parameter in animator.parameters)
                    if (parameter.nameHash == Height && parameter.type == AnimatorControllerParameterType.Float) return true;
                return false;
            }
        }

        // Whether the clips suit a seat of this height, this far behind Kei.
        public bool Fits(float height, float distance)
        {
            return clips && height >= clips.lowest && height <= clips.highest &&
                Mathf.Abs(distance - clips.travel) <= clips.travelTolerance;
        }

        // Kei stands in front of the seat with her back to it.
        public bool SitDown(Vector3 place, float heading, float height, SeatSpace space = default)
        {
            if (Stage != SitStage.Standing || !Ready || !motor.Take(this)) return false;
            stand = new Pose(motor.transform.position, motor.transform.rotation);
            seat = new Pose(new Vector3(place.x, stand.position.y, place.z), Quaternion.Euler(0f, heading, 0f));
            SeatHeight = height;
            Space = space;
            Failure = null;
            // Lifting the hips to keep the shoes above the floor would lift Kei off the seat.
            if (posture) posture.Active &= ~PostureParts.Ground;
            animator.SetFloat(Height, height);
            Begin(SitStage.SittingDown, clips.travel);
            animator.CrossFadeInFixedTime("Sit", BlendTime, 0, 0f);
            return true;
        }

        // Furniture may have come to stand where Kei gets up.
        public bool RoomToStand => WalkRoute.Contains(stand.position);

        // The seat has rolled with Kei on it. Where she gets up stays the same, so it has to roll back before that.
        internal bool Carry(Pose place)
        {
            if (Stage != SitStage.Seated) return false;
            seat = new Pose(new Vector3(place.position.x, seat.position.y, place.position.z), place.rotation);
            motor.ApplyPose(seat.position, seat.rotation, this);
            return true;
        }

        public bool StandUp()
        {
            if (Stage != SitStage.Seated) return false;
            Failure = null;
            Begin(SitStage.StandingUp, clips.travel);
            animator.CrossFadeInFixedTime("Rise", BlendTime, 0, 0f);
            return true;
        }

        // Goes back the way Kei came, from wherever she is between standing and sitting.
        public bool TurnBack()
        {
            if (Stage != SitStage.SittingDown && Stage != SitStage.StandingUp) return false;
            bool down = Stage == SitStage.SittingDown;
            var current = animator.GetCurrentAnimatorStateInfo(0);
            var next = animator.GetNextAnimatorStateInfo(0);
            string state = down ? "Sit" : "Rise";
            // Both motions pass through the same poses in opposite order.
            float done = leaving ? 1f : current.IsName(state) ? current.normalizedTime : next.IsName(state) ? next.normalizedTime : 0f;
            Begin(down ? SitStage.StandingUp : SitStage.SittingDown, 0f);
            animator.CrossFade(down ? "Rise" : "Sit", TurnBackTime / Mathf.Max(0.1f, current.length), 0, 1f - Mathf.Clamp01(done));
            return true;
        }

        // Gives up and brings Kei back on her feet without a clip, at the nearest place where she can stand.
        public void Recover(string reason)
        {
            if (Stage == SitStage.Standing || Stage == SitStage.Recovering) return;
            Failure = reason;
            Begin(SitStage.Recovering, 0f);
            if (WalkRoute.Nearest(stand.position, out var place)) to.position = new Vector3(place.x, stand.position.y, place.z);
            if (animator.isActiveAndEnabled) animator.CrossFadeInFixedTime("Stand", RecoveryTime * 0.8f);
        }

        private void Begin(SitStage stage, float travel)
        {
            Stage = stage;
            from = new Pose(motor.transform.position, motor.transform.rotation);
            to = stage == SitStage.SittingDown ? seat : stand;
            distance = travel > 0f ? travel : Vector3.Distance(from.position, to.position);
            covered = elapsed = 0f;
            leaving = false;
        }

        private void Update()
        {
            if (Stage == SitStage.Standing || Stage == SitStage.Seated) return;
            elapsed += Time.deltaTime;
            if (Stage == SitStage.Recovering)
            {
                float share = Mathf.SmoothStep(0f, 1f, elapsed / RecoveryTime);
                motor.ApplyPose(Vector3.Lerp(from.position, to.position, share), Quaternion.Slerp(from.rotation, to.rotation, share), this);
                if (elapsed >= RecoveryTime) StandFree();
                return;
            }
            if (elapsed > TimeLimit)
            {
                Recover("MotionTimeout");
                return;
            }
            bool down = Stage == SitStage.SittingDown;
            var current = animator.GetCurrentAnimatorStateInfo(0);
            if (!leaving)
            {
                if (animator.IsInTransition(0) || !current.IsName(down ? "Sit" : "Rise") || current.normalizedTime < 1f) return;
                if (distance >= clips.travel && covered < distance * LeastTravel)
                {
                    Recover("MotionMissing");
                    return;
                }
                leaving = true;
                elapsed = 0f;
                from = new Pose(motor.transform.position, motor.transform.rotation);
                animator.CrossFadeInFixedTime(down ? "Seated" : "Stand", BlendTime);
                return;
            }
            if (animator.IsInTransition(0) || !current.IsName(down ? "Seated" : "Stand")) return;
            motor.ApplyPose(to.position, to.rotation, this);
            if (down) Stage = SitStage.Seated;
            else StandFree();
        }

        private void StandFree()
        {
            Stage = SitStage.Standing;
            if (posture) posture.Active |= PostureParts.Ground;
            motor.Release(this);
        }

        // The clip decides when Kei moves. The seat decides where to, so a few millimetres off are lost on the way.
        private void OnAnimatorMove()
        {
            if (Stage != SitStage.SittingDown && Stage != SitStage.StandingUp) return;
            covered += Mathf.Abs(Vector3.Dot(animator.deltaPosition, motor.transform.forward));
            // What the clip left over is made up for while it fades out.
            float share = leaving ? elapsed / BlendTime : distance > 0.001f ? covered / distance : 1f;
            motor.ApplyPose(Vector3.Lerp(from.position, to.position, share), Quaternion.Slerp(from.rotation, to.rotation, share), this);
        }

        // Switched off halfway. Nothing would ever finish, so Kei is put back on her feet at once.
        private void OnDisable()
        {
            if (Stage == SitStage.Standing || !motor) return;
            Failure = "Disabled";
            motor.ApplyPose(stand.position, stand.rotation, this);
            if (animator && animator.isActiveAndEnabled) animator.Play("Stand");
            StandFree();
        }
    }
}
