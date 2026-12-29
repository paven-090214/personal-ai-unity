using System.Collections.Generic;
using System.Linq;
using PersonalAI.Interactions;
using UnityEngine;

namespace PersonalAI.Character
{
    public enum HandStage { Free, Reaching, Grasping, Lifting, Holding, Lowering, Releasing, Withdrawing }

    // Picks things up, carries them and puts them down, on top of what the clips do. Reaching, closing the fingers and lifting run
    // into each other. It holds the body from the end of the walk until Kei stands upright again. While she only carries
    // something, everything else goes on.
    // Runs after GazeMotion, because that turns the chest and the arms with it, and before the VRM moves the hair.
    [DefaultExecutionOrder(15)]
    [RequireComponent(typeof(BodyLean))]
    public sealed partial class HandMotion : MonoBehaviour
    {
        // Seconds. A longer way takes longer.
        // By how much what she carries moves to each side and down while she walks, in metres.
        private const float Sways = 0.06f, Sinks = 0.18f;
        private const float ShortReach = 0.7f, ReachPerMetre = 0.6f, LongestReach = 1.15f, ShortReturn = 1.1f;
        // A thing in the hand that has to be turned on the way takes this much longer for every quarter turn.
        private const float TurnTime = 0.45f;
        // After this share of the way out the hand no longer turns back, unless something is wrong.
        private const float DecidedAfter = 0.72f;
        // The body is free again after this share of the way back. The arm finishes while Kei already does something else.
        private const float FreeAfter = 0.72f;
        // The hand sets off during the last step and gets there this many seconds after it, in one movement.
        private const float AfterStep = 0.5f;
        // If the step takes longer than that, the hand does not get further than this share of the time, and slows down for it.
        private const float WalkingShare = 0.75f, SlowTime = 0.25f, PaceTime = 0.25f;
        // The back is where it has to be a little before the hand, and comes up again a little after the hand has set off.
        private const float LeanBy = 0.9f, LeanAfter = 0.1f;
        // How far the palm may be from its place when the fingers close or open.
        private const float ContactTolerance = 0.012f, ContactAngle = 8f;
        // In which a hand that was somewhere else than planned gets back on its line.
        private const float MendTime = 0.35f;
        // Between carrying and holding it on the lap.
        private const float LapTime = 1f;
        // While Kei gets up, things leave the lap when the thighs slope this much (as the sine), and pass in front of the legs.
        private const float SlopingThigh = 0.45f, AroundLegs = 0.14f;
        // From hip to knee.
        private const float LapPlace = 0.6f;
        // The hand keeps this much of its swing while something hangs from it, and while it carries something level.
        private const float Swing = 0.6f, LevelSwing = 0.12f, SwingChange = 3f;
        // The elbow takes up this share of the up and down of the steps, but no more than so many metres, so that a cup stays calm.
        // How quickly that follows when the shoulder stays higher or lower, per second.
        private const float Calm = 0.6f, LargestCalm = 0.025f, CalmChange = 2.5f;
        // Something level stays this much higher than the place where it stood or will stand, until Kei is this far from it, and how
        // fast it then comes down to where she carries it.
        private const float BesidePlace = 0.5f, AwayFromPlace = 0.85f, RaiseChange = 0.3f;
        // The arm that has nothing to do hangs down while the body leans.
        private const float Hanging = 0.75f;
        // Half the thickness of a thigh, over which things are held on the lap.
        [SerializeField, Min(0f)] private float thigh = 0.065f;

        // Where the hand is, where its elbow points, and how much of that is not the clip.
        private struct Hold
        {
            public Pose palm;
            public Vector3 pole;
            public float own;
        }

        private Transform body;
        private CharacterMotor motor;
        private KeiPosture posture;
        private SitMotion sitting;
        private OfficeLocomotion walker;
        private BodyLean lean;
        private Arm left, right, arm, other;
        // Hip and knee, left and right.
        private Transform[] legs;
        private ReachPlanner planner;
        private ReachPlan plan;
        private Grip grip;
        private RestPlace goal;
        private readonly List<RestSpot> spots = new List<RestSpot>();
        // The palm seen from the foot of the item without a slope, and the other hand's palm.
        private Pose flat, helping;
        // The hand in the last picture and where the way back began, seen from the body, and by how much it is off its line.
        private Hold shown, from;
        private Pose off, home;
        // Where the thing is going to stand next.
        private Pose next;
        // The surfaces to which both places belong, or null.
        private RestPlace beside, ahead;
        // How far what is carried gives way to other things, and how fast that changes, in metres per second.
        private Vector3 aside;
        private const float AsideChange = 0.5f;
        private float elapsed, flow, reachTime, returnTime = ShortReturn, leant, lap, lift, closing, slope, help, share, mending, raised, steady;
        // How far the fingers are the hand's own and hold the thing as it is carried, now and when the last movement began.
        private float curled, carried, slopeFrom, curledFrom, carriedFrom;
        // It has let go of the thing, which stands where the hand comes from.
        private bool released, let, mend;
        private Grabbable item;

        public HandStage Stage { get; private set; }
        // What is in her hand.
        public Grabbable Held => (Stage == HandStage.Holding || Stage == HandStage.Lifting || Stage == HandStage.Lowering || Stage == HandStage.Grasping ||
            Stage == HandStage.Releasing || Stage == HandStage.Withdrawing && !released) && item && item.State == GrabState.Held ? item : null;
        // What the eyes should follow meanwhile.
        public SceneObject Focus => Stage == HandStage.Reaching || Stage == HandStage.Grasping || Stage == HandStage.Lifting && elapsed < returnTime * 0.4f ? item :
            Stage == HandStage.Lowering || Stage == HandStage.Releasing ? goal : null;
        internal ReachPlan Uses => plan;
        // Where the foot of the thing is going to stand, or stood.
        public Pose Target => plan.Foot;
        // From the first movement of the hand until the body is free.
        public bool Moving { get; private set; }
        // Neither moving nor still on the way back.
        public bool Idle => !Moving && !Reading && (Stage == HandStage.Free || Stage == HandStage.Holding && elapsed >= returnTime);
        public bool Ready => isActiveAndEnabled && planner != null && lean.Ready;
        // Why the last movement did not do what it should, or null.
        public string Failure { get; private set; }
        // By how many metres the hand missed its place at worst when it took or put down something. For diagnosis.
        public float Missed { get; private set; }

        private void Awake()
        {
            motor = GetComponentInParent<CharacterMotor>();
            body = motor.transform;
            posture = GetComponent<KeiPosture>();
            sitting = GetComponent<SitMotion>();
            walker = GetComponent<OfficeLocomotion>();
            lean = GetComponent<BodyLean>();
            var animator = GetComponent<Animator>();
            // The model still has its rest pose here.
            left = new Arm(true, animator, transform);
            right = new Arm(false, animator, transform);
            legs = new[]
            {
                Limb.Find(animator, transform, HumanBodyBones.LeftUpperLeg), Limb.Find(animator, transform, HumanBodyBones.LeftLowerLeg),
                Limb.Find(animator, transform, HumanBodyBones.RightUpperLeg), Limb.Find(animator, transform, HumanBodyBones.RightLowerLeg)
            };
            if (left.Ready && right.Ready && legs[0] && legs[1] && legs[2] && legs[3])
            {
                planner = new ReachPlanner(lean, left, right, body, walker);
                reader = new BookHands(left, right, body, legs, thigh);
            }
        }

        private Pose Here => new Pose(body.position, body.rotation);

        // Whether and how Kei could take it, from where she stands or from anywhere. Only one search at a time.
        public ReachSearch FindPick(Grabbable thing, From from) => new ReachSearch(search => planner.Choose(search, thing, ReachPlanner.Grips(thing), Here, from));

        // Where on it and how Kei could put down what she holds.
        public ReachSearch FindPlace(RestPlace place, From from) => new ReachSearch(search => Search(search, place, from));

        private IEnumerable<int> Search(ReachSearch search, RestPlace place, From from)
        {
            search.Problem = place.Spots(item, body, spots);
            if (search.Problem != null) yield break;
            yield return 0;
            foreach (int part in planner.Choose(search, item, ReachPlanner.Rests(item, spots, flat, plan.Grip, arm.Left, body.position), Here, from)) yield return part;
        }

        // Both begin while Kei takes her last step or once she stands. Arrive has to follow before the fingers close or open.
        public bool PickUp(Grabbable thing, ReachPlan found)
        {
            if (Stage != HandStage.Free || !Ready) return false;
            item = thing;
            Use(found);
            grip = item.Grips[plan.Grip];
            arm = plan.Left ? left : right;
            other = plan.Left ? right : left;
            flat = plan.Flat;
            if (grip.helper) helping = item.Foot.See(new Pose(grip.helper.position, grip.helper.rotation));
            home = plan.Foot;
            arm.Fingers.Forget();
            other.Fingers.Forget();
            Fit();
            arm.Fingers.Fit(item, grip, Foot(ReachPath.CarriedSlope(grip.kind)));
            // Both hands are fitted to the same thing.
            if (grip.helper)
            {
                other.Fingers.Fit(item, default, Inverse(helping), new[] { Inverse(helping) }, new[] { Inverse(helping) });
                other.Fingers.Fit(item, default, Inverse(helping));
            }
            if (posture) posture.Active &= ~PostureParts.Hands;
            closing = help = lap = share = curled = carried = raised = 0f;
            aside = Vector3.zero;
            next = plan.Foot;
            slope = plan.Slope;
            released = let = false;
            Set(HandStage.Reaching);
            return true;
        }

        // Kei sets off to put it down there.
        public void Head(ReachPlan found)
        {
            next = found.Foot;
            ahead = RestPlace.Under(next.position);
        }

        public bool Place(RestPlace place, ReachPlan found)
        {
            if (Stage != HandStage.Holding || !Held || !Ready) return false;
            goal = place;
            Use(found);
            Fit();
            Set(HandStage.Lowering);
            return true;
        }

        // Kei stands. From here on the body belongs to the hands. Returns why it cannot go on.
        public string Arrive()
        {
            if (!Moving || Stage != HandStage.Reaching && Stage != HandStage.Lowering) return "BodyInUse";
            var found = plan;
            if (goal && Stage == HandStage.Lowering && !goal.Clear(item, plan.Foot, body) || !planner.Again(ref found, Here, item))
            {
                // The hand is on its way already, so another one cannot help.
                var other = Stage == HandStage.Reaching ?
                    new ReachSearch(search => planner.Choose(search, item, ReachPlanner.Grips(item).Where(way => way.Left == arm.Left && way.Grip == plan.Grip), Here, From.Here)) :
                    FindPlace(goal, From.Here);
                if (other.Finish().Problem != null) return other.Problem;
                found = other.Plan;
            }
            if (!motor.Take(this)) return "BodyInUse";
            bool same = found.Flat == plan.Flat && found.Foot == plan.Foot;
            plan = found;
            lean.Goal = plan.Bend;
            if (lift != plan.Lift) mend = true;
            lift = plan.Lift;
            if (same) return null;
            if (Stage == HandStage.Reaching && flat != plan.Flat)
            {
                flat = plan.Flat;
                arm.Fingers.Fit(item, grip, Foot(ReachPath.CarriedSlope(grip.kind)));
            }
            Fit();
            mend = true;
            return null;
        }

        private void Use(ReachPlan found)
        {
            plan = found;
            next = plan.Foot;
            beside = ahead = RestPlace.Under(next.position);
            lean.Goal = plan.Bend;
            Missed = 0f;
            Failure = null;
            Moving = true;
            flow = 1f;
            reachTime = Needed(plan, body.position, body.rotation);
            if (walker) reachTime = Mathf.Max(reachTime, walker.ArrivesIn + AfterStep);
        }

        // How long the hand takes when she stands there.
        private float Needed(ReachPlan way, Vector3 stand, Quaternion turn)
        {
            bool free = Stage == HandStage.Free;
            var start = stand + turn * (Quaternion.Inverse(body.rotation) * ((way.Left ? left : right).Palm.position - body.position));
            float time = Mathf.Min(LongestReach, ShortReach + ReachPerMetre * Vector3.Distance(start, (free ? way.First : way.Palm).position));
            return free ? time : time + TurnTime * Quaternion.Angle(turn * Quaternion.Inverse(body.rotation) * Carried, way.Palm.rotation) / 90f;
        }

        // Whether the hand should set off now, so many seconds before she stands. Too early it would creep.
        public bool Due(ReachPlan way, float left1) => left1 <= Needed(way, way.Stand, Quaternion.Euler(0f, way.Heading, 0f)) - AfterStep;

        private void Fit()
        {
            // The thing as the hand sees it while it comes in.
            Pose[] way = new Pose[6], ground = new Pose[6];
            for (int i = 0; i < way.Length; i++)
            {
                var palm = ReachPath.Grasp(item, grip, plan.Foot, flat, plan.Slope, i / (way.Length - 1f), out var lying);
                way[i] = palm.See(lying);
                ground[i] = palm.See(plan.Foot);
            }
            arm.Fingers.Fit(item, grip, Foot(plan.Slope), way, ground);
        }

        // Gives up before the thing is taken or put down. Once the fingers begin to close or open they finish, unless something is
        // wrong with the thing or its place.
        public bool Withdraw(bool wrong = false)
        {
            if (Stage != HandStage.Reaching && Stage != HandStage.Lowering || !wrong && elapsed >= reachTime * DecidedAfter) return false;
            released = Stage == HandStage.Reaching;
            if (released && item) item.Release(this);
            Leave();
            return true;
        }

        // How much longer it takes because the thing has to be turned between its place and the way it is carried.
        private float Turning() => TurnTime * Quaternion.Angle(Carried, plan.Palm.rotation) / 90f;
        private Quaternion Carried => Carry(new Hold { palm = new Pose(arm.Upper.position, body.rotation) }).palm.rotation;

        private void Set(HandStage stage)
        {
            if (stage == HandStage.Lifting) returnTime = ShortReturn + Turning();
            else if (stage == HandStage.Withdrawing) returnTime = ShortReturn;
            // Given up on the way out, the hand goes back the way it came.
            lift = stage == HandStage.Lifting && !goal || stage == HandStage.Withdrawing && Stage == HandStage.Releasing ? plan.LiftBack : plan.Lift;
            Stage = stage;
            elapsed = 0f;
            from = shown;
            leant = lean.Share;
            slopeFrom = slope;
            curledFrom = curled;
            carriedFrom = carried;
        }

        // Back to the clip, or to carrying the thing.
        private void Leave()
        {
            goal = null;
            Set(HandStage.Withdrawing);
        }

        private static float Ease(float time)
        {
            float t = Mathf.Clamp01(time);
            return t * t * t * (t * (6f * t - 15f) + 10f);
        }

        // The same from one movement into the next: it begins and ends with these speeds, as multiples of the mean speed.
        private static float Ease(float time, float begin, float end)
        {
            float t = Mathf.Clamp01(time), cube = t * t * t;
            return Ease(t) + begin * (t + cube * (-6f + t * (8f - 3f * t))) + end * cube * (-4f + t * (7f - 3f * t));
        }

        // The hand arrives and leaves at the speed with which it slides into place.
        private float Sliding(Vector3 near, float time)
        {
            float speed = grip.slide * ReachPath.Entering(grip.kind) / ReachPath.GraspTime(grip.kind);
            return Mathf.Min(1.5f, speed * time / Mathf.Max(0.05f, ReachPath.Length(near, plan.First, grip.kind, lift)));
        }

        private static Hold Mix(Hold a, Hold b, float t)
        {
            return new Hold
            {
                palm = new Pose(Vector3.Lerp(a.palm.position, b.palm.position, t), Quaternion.Slerp(a.palm.rotation, b.palm.rotation, t)),
                pole = Vector3.Slerp(a.pole, b.pole, t),
                own = Mathf.Lerp(a.own, b.own, t)
            };
        }

        // Between the hand beside the body and the hand at its place.
        private Hold Pass(Hold near, Hold far, float outward, bool full)
        {
            var hand = Mix(near, far, outward);
            hand.palm = full ? ReachPath.Over(near.palm, far.palm, outward, item.Carry == CarryStyle.Hanging ? item.Hang(flat) : 0f, lift) :
                ReachPath.To(near.palm, far.palm, outward, grip.kind, lift);
            return hand;
        }

        private Hold Stretched(Pose palm) => new Hold { palm = palm, pole = plan.Pole, own = 1f };

        // The arm as the clip has it.
        private Hold Clip()
        {
            return new Hold { palm = arm.Palm, pole = Quaternion.Inverse(body.rotation) * Limb.Pole(arm.Upper, arm.Lower, arm.Hand).normalized };
        }

        // Seen from the body, so it goes along when Kei does.
        private Hold Seen(Hold hand)
        {
            hand.palm = Here.See(hand.palm);
            return hand;
        }

        private Hold There(Hold hand)
        {
            hand.palm = Here.In(hand.palm);
            return hand;
        }

        // The foot of the item seen from the palm. The hand slopes to take something, and less while it carries it.
        private Pose Foot(float sloping) => Inverse(ReachPath.Sloped(flat, sloping, grip.kind));
        private static Pose Inverse(Pose pose) => pose.See(Pose.identity);
        private Pose Loaded(Pose palm) => ReachPath.Loaded(palm, flat, grip.kind);

        // Upright things stay upright in front of the body and hanging ones hang beside the leg. On the lap an upright one
        // stands on one thigh, and another lies across both.
        private Hold Carry(Hold clip)
        {
            var turn = body.rotation;
            var shoulder = arm.Upper.position;
            bool hanging = item.Carry == CarryStyle.Hanging;
            Hold carried;
            if (hanging)
            {
                float swing = Vector3.Dot(clip.palm.position - shoulder, body.forward) * Swing;
                // The planner has to know how it hangs while she stands.
                if (lean.Settled) planner.Swing = Mathf.Lerp(planner.Swing, swing, SwingChange * Time.deltaTime);
                carried = new Hold
                {
                    palm = Loaded(ReachPath.Hanging(shoulder, turn, arm.Side, arm.Length, swing)),
                    pole = new Vector3(arm.Side * 0.3f, 0f, -1f).normalized,
                    own = 1f
                };
            }
            else
            {
                float swing = Vector3.Dot(clip.palm.position - shoulder, body.forward) * LevelSwing, high = shoulder.y - body.position.y;
                steady = Mathf.Clamp(Mathf.Lerp(steady, high, CalmChange * Time.deltaTime), high - LargestCalm, high + LargestCalm);
                shoulder.y += (steady - high) * Calm;
                carried = Level(shoulder + turn * (ReachPath.Upright(arm.Side, arm.Length) + Vector3.forward * swing), ReachPath.UprightTurn);
                float height = carried.palm.In(Foot(ReachPath.CarriedSlope(grip.kind))).position.y;
                raised = Mathf.MoveTowards(raised, Mathf.Max(Above(plan.Foot.position, beside, height), Above(next.position, ahead, height)), RaiseChange * Time.deltaTime);
                carried.palm.position += Vector3.up * raised;
            }
            if (lap <= 0f) return carried;
            float there = Ease(lap);
            var mixed = Mix(carried, Seated(hanging), there);
            if (sitting && sitting.Stage != SitStage.SittingDown && sitting.Stage != SitStage.Seated)
                mixed.palm.position += body.rotation * new Vector3(arm.Side * 0.4f, 0f, 1f) * (AroundLegs * 4f * there * (1f - there));
            return mixed;
        }

        // How much higher something at this height has to be while Kei is beside that place, or beside the edge of its surface.
        private float Above(Vector3 place, RestPlace surface, float height)
        {
            float far = Vector3.ProjectOnPlane((surface ? surface.Nearest(body.position) : place) - body.position, Vector3.up).magnitude;
            return Mathf.Max(0f, place.y + ReachPath.OverPlace - height) * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(BesidePlace, AwayFromPlace, far)));
        }

        private Hold Seated(bool across)
        {
            Vector3 hip = legs[arm.Left ? 0 : 2].position, knee = legs[arm.Left ? 1 : 3].position;
            if (across)
            {
                hip = (legs[0].position + legs[2].position) * 0.5f;
                knee = (legs[1].position + legs[3].position) * 0.5f;
            }
            var along = (knee - hip).normalized;
            var up = Vector3.Cross(along, body.right).normalized;
            var place = Vector3.Lerp(hip, knee, LapPlace) + up * thigh;
            // Held by its edge, it lies there with the hand at its side.
            var seated = Level(place, across && grip.kind == GripKind.Edge ? -90f : 0f);
            if (across) seated.palm.rotation = Quaternion.FromToRotation(Vector3.up, up) * seated.palm.rotation;
            // Something level touches a sloping leg with its far edge.
            else place += Vector3.up * (item.Extent(Vector3.forward) * Mathf.Max(0f, along.y) / Mathf.Max(0.3f, up.y));
            seated.palm.position += place - seated.palm.In(Foot(ReachPath.CarriedSlope(grip.kind))).position;
            return seated;
        }

        // The palm there, with the thing upright and the fingers pointing ahead, turned inwards by an angle.
        private Hold Level(Vector3 place, float outwards)
        {
            return new Hold
            {
                palm = Loaded(new Pose(place, body.rotation * ReachPath.Ahead(flat.rotation, arm.Side * outwards))),
                pole = new Vector3(arm.Side * 0.35f, -1f, -0.35f).normalized,
                own = 1f
            };
        }

        private void Update()
        {
            left.Fingers?.Restore();
            right.Fingers?.Restore();
            if (Stage == HandStage.Free) return;
            // BodyLean bends the body before the hands are placed, so it has to know this frame's share by then.
            bool out1 = Stage == HandStage.Reaching || Stage == HandStage.Lowering;
            // While the feet still move the hand takes its time instead of waiting for them half way.
            float pace = !out1 || motor.Held ? 1f : Mathf.Clamp01((reachTime * WalkingShare - elapsed) / SlowTime);
            flow = out1 ? Mathf.MoveTowards(flow, pace, Time.deltaTime / PaceTime) : 1f;
            elapsed += Time.deltaTime * flow;
            lean.Share = out1 ? Ease(elapsed / (reachTime * LeanBy)) : Stage == HandStage.Grasping || Stage == HandStage.Releasing ? 1f :
                leant * (1f - Ease((elapsed - LeanAfter) / (returnTime - LeanAfter)));
        }

        private void LateUpdate()
        {
            if (Stage == HandStage.Free || Time.deltaTime <= 0f) return;
            if (!released && Stage != HandStage.Reaching && !(item && item.isActiveAndEnabled)) Lose();
            Arm.Rests(sitting, left, right);
            GoOnReading();
            var clip = Clip();
            bool seated = sitting && (sitting.Stage == SitStage.SittingDown || sitting.Stage == SitStage.Seated ||
                sitting.Stage == SitStage.StandingUp && (legs[0].position - legs[1].position).normalized.y < SlopingThigh);
            lap = Mathf.MoveTowards(lap, seated ? 1f : 0f, Time.deltaTime / LapTime);
            float outward = Ease(elapsed / reachTime), returned = Ease(elapsed / returnTime);
            // The item follows the hand, except while it touches what it lies on. Then the hand moves along the item.
            Pose? lying = null;
            Hold hand;
            float helper = 1f;
            curled = 1f;
            bool hanging = item && item.Carry == CarryStyle.Hanging;
            switch (Stage)
            {
                case HandStage.Reaching:
                    hand = Pass(clip, Stretched(plan.First), Ease(elapsed / reachTime, 0f, Sliding(clip.palm.position, reachTime)), false);
                    curled = Mathf.SmoothStep(0f, 1f, elapsed / (reachTime * 0.6f));
                    helper = outward;
                    closing = 0f;
                    break;
                case HandStage.Grasping:
                {
                    float share1 = elapsed / ReachPath.GraspTime(grip.kind);
                    closing = ReachPath.Closing(grip.kind, share1);
                    hand = Stretched(ReachPath.Grasp(item, grip, plan.Foot, flat, plan.Slope, Mathf.Clamp01(share1), out var foot));
                    lying = foot;
                    break;
                }
                case HandStage.Lowering:
                {
                    slope = Mathf.Lerp(slopeFrom, plan.Slope, Mathf.SmoothStep(0f, 1f, outward * ReachPath.SlopedBy));
                    carried = Mathf.Lerp(carriedFrom, 0f, Mathf.SmoothStep(0f, 1f, outward * ReachPath.SlopedBy));
                    hand = Pass(Carry(clip), Stretched(plan.Palm), outward, true);
                    helper = hanging ? outward : 1f;
                    break;
                }
                case HandStage.Releasing:
                {
                    float share1 = 1f - elapsed / ReachPath.GraspTime(grip.kind);
                    closing = Mathf.Min(closing, ReachPath.Closing(grip.kind, share1));
                    hand = Stretched(ReachPath.Grasp(item, grip, plan.Foot, flat, plan.Slope, Mathf.Clamp01(share1), out var foot));
                    lying = foot;
                    break;
                }
                // Lifting, holding and withdrawing are one movement back. At its end the hand only follows the body.
                default:
                    if (!released)
                    {
                        float settled = Mathf.SmoothStep(0f, 1f, returned * ReachPath.SlopedBy);
                        slope = Mathf.Lerp(slopeFrom, ReachPath.CarriedSlope(grip.kind), settled);
                        carried = Mathf.Lerp(carriedFrom, 1f, settled);
                    }
                    if (released && let) returned = Ease(elapsed / returnTime, Sliding(clip.palm.position, returnTime), 0f);
                    hand = returned >= 1f ? released ? clip : Carry(clip) : Pass(released ? clip : Carry(clip), There(from), 1f - returned, !released);
                    if (released)
                    {
                        curled = curledFrom * (1f - returned);
                        helper = Mathf.Min(help, 1f - returned);
                        closing = 0f;
                    }
                    else if (hanging) helper = Mathf.Max(Ease(lap), 1f - returned * 2.5f);
                    break;
            }
            hand = Mend(hand);
            if (Reading)
            {
                ShowReading(hand);
                return;
            }
            PassBy(lying.HasValue || !Held || hanging || lap > 0f ? null : hand.palm.In(Foot(slope)));
            hand.palm.position += aside;
            share = hand.own;
            float missing = arm.Reach(hand.palm, body.rotation * hand.pole, share);
            shown = Seen(new Hold { palm = new Pose(arm.Palm.position - aside, arm.Palm.rotation), pole = hand.pole, own = share });
            if (lying.HasValue) Missed = Mathf.Max(Missed, missing);
            else if (Held && !hanging) KeepUpright();
            // The fingers have to be ready when they begin to close.
            arm.Fingers.Work(Stage == HandStage.Grasping || Stage == HandStage.Releasing);
            if (grip.helper) other.Fingers.Work(Stage == HandStage.Grasping || Stage == HandStage.Releasing);
            arm.Fingers.Curl(curled, closing, carried);
            if (lying.HasValue) item.MoveTo(lying.Value);
            else if (Held) item.MoveTo(arm.Palm.In(Foot(slope)));
            Show();
            Help(helper);
            if (help <= 0f && lean.Angle > 0f)
                other.Upper.rotation = Quaternion.AngleAxis(-lean.Angle * Hanging, body.right) * other.Upper.rotation;
            Finish();
        }

        // Lets the walk know what she carries and where. While she walks it sways to all sides and sinks a little, so it takes more room
        // than now that she stands.
        private void Show()
        {
            if (!walker || walker.Active && Held) return;
            walker.Load.Clear();
            if (Stage != HandStage.Holding || !Held) return;
            var foot = item.Foot;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) - 0.5f, i >> 1 & 1, (i >> 2) - 0.5f);
                var at = Quaternion.Inverse(body.rotation) * (foot.position + foot.rotation * Vector3.Scale(corner, item.Size + new Vector3(Sways, 0f, Sways) * 2f) - body.position);
                walker.Load.Add(at + Vector3.down * Sinks);
            }
        }

        // What is carried upright does not go through other things on the way.
        private void PassBy(Pose? foot)
        {
            var wanted = foot.HasValue ? item.Aside(foot.Value, plan.Foot, next) : Vector3.zero;
            aside = Vector3.MoveTowards(aside, wanted, AsideChange * Time.deltaTime);
        }

        // The hand slopes more or less on the way, and something level stays upright in it. The fingers go along.
        private void KeepUpright()
        {
            float down = Mathf.Asin(Mathf.Clamp(-(arm.Palm.rotation * Vector3.forward).y, -1f, 1f)), before = Mathf.Asin(Mathf.Clamp(-(flat.rotation * Vector3.forward).y, -1f, 1f));
            // A hand that points straight down does not slope.
            if (Mathf.Abs(before) > 1.2f) return;
            slope = Mathf.Max(0f, (down - before) * Mathf.Rad2Deg);
            carried = plan.Slope > 0f ? 1f - Mathf.Clamp01(slope / plan.Slope) : 1f;
        }

        // After a change of the plan the hand goes on from where it is and gets back on its line.
        private Hold Mend(Hold hand)
        {
            if (mend)
            {
                mend = false;
                mending = 1f;
                off = hand.palm.See(There(shown).palm);
            }
            if (mending <= 0f) return hand;
            mending = Mathf.Max(0f, mending - Time.deltaTime / MendTime);
            float left1 = Ease(mending);
            hand.palm = hand.palm.In(new Pose(off.position * left1, Quaternion.Slerp(Quaternion.identity, off.rotation, left1)));
            return hand;
        }

        // The other hand goes along on the item itself.
        private void Help(float weight)
        {
            if (!grip.helper && help <= 0f) return;
            help = grip.helper ? weight : 0f;
            if (help <= 0f || !item) return;
            var clip = other.Palm;
            var goal = (Stage == HandStage.Reaching ? plan.Foot : item.Foot).In(helping);
            var pole = Vector3.Slerp(Limb.Pole(other.Upper, other.Lower, other.Hand).normalized,
                body.rotation * new Vector3(other.Side * 0.6f, -0.7f, -0.45f).normalized, help);
            other.Reach(new Pose(Vector3.Lerp(clip.position, goal.position, help), Quaternion.Slerp(clip.rotation, goal.rotation, help)), pole, help);
            other.Fingers.Curl(help, closing, carried);
        }

        // Whether the real hand is where the fingers are to close or open.
        private bool Touches(Pose place)
        {
            var palm = arm.Palm;
            return Vector3.Distance(palm.position, place.position) <= ContactTolerance && Quaternion.Angle(palm.rotation, place.rotation) <= ContactAngle;
        }

        // Changes that need the finished pose of this frame.
        private void Finish()
        {
            if (Stage == HandStage.Reaching && elapsed >= reachTime)
            {
                // Where the thing is now, not where it was.
                if (Touches(ReachPath.Grasp(item, grip, item.Foot, flat, plan.Slope, 0f, out _)))
                {
                    item.Hold(this);
                    Set(HandStage.Grasping);
                    return;
                }
                Failure = "NotReached";
                released = true;
                item.Release(this);
                Leave();
            }
            else if (Stage == HandStage.Grasping && elapsed >= ReachPath.GraspTime(grip.kind))
            {
                closing = 1f;
                slope = plan.Slope;
                // The palm is where it should be, but only the fingers can hold something. Otherwise it is put down again at once.
                if (arm.Fingers.Holds(item, grip.kind))
                {
                    Set(HandStage.Lifting);
                    goal = null;
                }
                else
                {
                    Failure = "NotHeld";
                    Set(HandStage.Releasing);
                }
            }
            else if (Stage == HandStage.Lowering && elapsed >= reachTime)
            {
                if (Touches(plan.Palm))
                {
                    Set(HandStage.Releasing);
                    return;
                }
                Failure = "NotReached";
                Leave();
            }
            // Something came to stand there while the fingers opened. They close again, and she keeps what she holds.
            else if (Stage == HandStage.Releasing && goal && Failure == null && !goal.Clear(item, plan.Foot, body))
            {
                Failure = "PlaceBlocked";
                float opened = elapsed;
                Set(HandStage.Grasping);
                elapsed = Mathf.Max(0f, ReachPath.GraspTime(grip.kind) - opened);
            }
            else if (Stage == HandStage.Releasing && elapsed >= ReachPath.GraspTime(grip.kind))
            {
                item.MoveTo(plan.Foot);
                item.Release(this);
                released = let = true;
                Leave();
            }
            else if (Stage == HandStage.Lifting || Stage == HandStage.Withdrawing || Stage == HandStage.Holding)
            {
                if (Moving && elapsed >= returnTime * FreeAfter)
                {
                    Moving = false;
                    motor.Release(this);
                    if (!released) Stage = HandStage.Holding;
                }
                if (elapsed < returnTime) return;
                lean.Share = 0f;
                if (released) Rest();
            }
        }

        // The hands are empty and the clip has them again.
        private void Rest()
        {
            Stage = HandStage.Free;
            if (walker) walker.Load.Clear();
            Moving = mend = false;
            lean.Share = mending = 0f;
            motor.Release(this);
            item = null;
            grip = default;
            share = help = 0f;
            if (posture) posture.Active |= PostureParts.Hands;
        }

        // The thing in the hand no longer exists. The hand goes back empty.
        private void Lose()
        {
            reader.Drop();
            released = true;
            grip = default;
            Leave();
        }

        // Switched off with something in the hand. It goes back to where it was taken, not into the air.
        private void OnDisable()
        {
            if (Stage == HandStage.Free) return;
            reader.Drop();
            if (item)
            {
                if (item.State == GrabState.Held) item.MoveTo(home);
                item.Release(this);
            }
            left.Fingers?.Restore();
            right.Fingers?.Restore();
            Rest();
        }
    }
}
