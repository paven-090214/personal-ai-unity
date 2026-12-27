using UnityEngine;

namespace PersonalAI.Character
{
    public enum SitStage { Standing, SittingDown, Seated, StandingUp }

    // Plays sitting down, sitting and getting up. It holds the body from the first step back until Kei stands again.
    [RequireComponent(typeof(Animator))]
    public sealed class SitMotion : MonoBehaviour
    {
        // The poses already match where the clips meet. The fades only absorb the slow sway.
        private const float BlendTime = 0.12f;
        private static readonly int Height = Animator.StringToHash("Height");
        [SerializeField, Tooltip("Uses the local clips when empty.")] private SitClips clips;
        private Animator animator;
        private CharacterMotor motor;
        private KeiPosture posture;
        private Pose stand, seat;
        private float covered;
        private bool leaving;
        public SitStage Stage { get; private set; }

        private void Awake()
        {
            animator = GetComponent<Animator>();
            motor = GetComponentInParent<CharacterMotor>();
            posture = GetComponent<KeiPosture>();
            if (!clips) clips = Resources.Load<SitClips>("KeiSit");
        }

        // Whether the clips suit a seat of this height, this far behind Kei.
        public bool Fits(float height, float distance)
        {
            return clips && animator.HasState(0, Animator.StringToHash("Sit")) &&
                height >= clips.lowest && height <= clips.highest &&
                Mathf.Abs(distance - clips.travel) <= clips.travelTolerance;
        }

        // Kei stands in front of the seat with her back to it.
        public bool SitDown(Vector3 place, float heading, float height)
        {
            if (!clips || Stage != SitStage.Standing || !motor.Take(this)) return false;
            stand = new Pose(motor.transform.position, motor.transform.rotation);
            seat = new Pose(new Vector3(place.x, stand.position.y, place.z), Quaternion.Euler(0f, heading, 0f));
            // Lifting the hips to keep the shoes above the floor would lift Kei off the seat.
            if (posture) posture.Active &= ~PostureParts.Ground;
            animator.SetFloat(Height, height);
            Play("Sit", SitStage.SittingDown);
            return true;
        }

        // Furniture may have come to stand where Kei gets up.
        public bool RoomToStand => WalkRoute.Contains(stand.position);

        public bool StandUp()
        {
            if (Stage != SitStage.Seated) return false;
            Play("Rise", SitStage.StandingUp);
            return true;
        }

        private void Play(string state, SitStage stage)
        {
            covered = 0f;
            leaving = false;
            Stage = stage;
            animator.CrossFadeInFixedTime(state, BlendTime, 0, 0f);
        }

        private void Update()
        {
            if (Stage != SitStage.SittingDown && Stage != SitStage.StandingUp) return;
            bool down = Stage == SitStage.SittingDown;
            var current = animator.GetCurrentAnimatorStateInfo(0);
            if (!leaving)
            {
                if (!current.IsName(down ? "Sit" : "Rise") || current.normalizedTime < 1f) return;
                leaving = true;
                animator.CrossFadeInFixedTime(down ? "Seated" : "Stand", BlendTime);
                return;
            }
            if (animator.IsInTransition(0) || !current.IsName(down ? "Seated" : "Stand")) return;
            var end = down ? seat : stand;
            motor.ApplyPose(end.position, end.rotation, this);
            Stage = down ? SitStage.Seated : SitStage.Standing;
            if (down) return;
            if (posture) posture.Active |= PostureParts.Ground;
            motor.Release(this);
        }

        // The clip decides when Kei moves. The seat decides where to, so a few millimetres off are lost on the way.
        private void OnAnimatorMove()
        {
            if (Stage != SitStage.SittingDown && Stage != SitStage.StandingUp) return;
            covered += Mathf.Abs(Vector3.Dot(animator.deltaPosition, motor.transform.forward));
            float share = Mathf.Clamp01(covered / clips.travel);
            var from = Stage == SitStage.SittingDown ? stand : seat;
            var to = Stage == SitStage.SittingDown ? seat : stand;
            motor.ApplyPose(Vector3.Lerp(from.position, to.position, share), Quaternion.Slerp(from.rotation, to.rotation, share), this);
        }
    }
}
