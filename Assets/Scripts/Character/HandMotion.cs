using PersonalAI.Interactions;
using UnityEngine;

namespace PersonalAI.Character
{
    public enum HandStage { Free, Reaching, Grasping, Lifting, Holding, Lowering, Releasing, Withdrawing }

    // Picks things up, carries them and puts them down, on top of what the clips do. It holds the body from the first
    // movement of the hand until Kei stands upright again. While she only carries something, everything else goes on.
    // Runs after GazeMotion, because that turns the chest and the arms with it, and before the VRM moves the hair.
    [DefaultExecutionOrder(15)]
    [RequireComponent(typeof(BodyLean))]
    public sealed class HandMotion : MonoBehaviour
    {
        private const float ReachTime = 1.1f, TouchTime = 0.4f, GraspTime = 0.4f, RaiseTime = 0.4f, CarryTime = 1.1f, LeaveTime = 0.3f;
        // How far from its place the hand waits before it touches the thing, and how high things are lifted.
        private const float Before = 0.06f, Beside = 0.035f, Raise = 0.06f;
        // Between carrying and holding it on the lap.
        private const float LapTime = 1f;
        // From hip to knee.
        private const float LapPlace = 0.6f;
        // The hand keeps this much of its swing while something hangs from it.
        private const float Swing = 0.4f;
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
        private BodyLean lean;
        private Arm left, right, arm, other;
        // Hip and knee, left and right.
        private Transform[] legs;
        private ReachPlanner planner;
        private ReachPlan plan;
        private Grip grip;
        private RestPlace goal;
        // The foot of the item seen from the palm, and the other hand's palm seen from the foot.
        private Pose hold, helping;
        // The hand in the last picture, where a movement began, and by how much the item was off when it began to go down.
        private Hold shown, from;
        private Pose slip, home;
        private float elapsed, leant, lap, closing, tilt, help, share;
        private bool released;
        private Grabbable item;

        public HandStage Stage { get; private set; }
        // What is in her hand.
        public Grabbable Held => (Stage == HandStage.Holding || Stage == HandStage.Lifting || Stage == HandStage.Lowering || Stage == HandStage.Grasping ||
            Stage == HandStage.Releasing || Stage == HandStage.Withdrawing && !released) && item && item.State == GrabState.Held ? item : null;
        // What the eyes should follow meanwhile.
        public SceneObject Focus => Stage == HandStage.Reaching || Stage == HandStage.Grasping || Stage == HandStage.Lifting && elapsed < RaiseTime ? item :
            Stage == HandStage.Lowering || Stage == HandStage.Releasing ? goal : null;
        // Where the foot of the thing is going to stand, or stood.
        public Pose Target => plan.Foot;
        public bool Moving => Stage != HandStage.Free && Stage != HandStage.Holding;
        public bool Ready => isActiveAndEnabled && planner != null && lean.Ready;
        // By how many metres the hand missed its place at worst during the last movement. For diagnosis.
        public float Missed { get; private set; }

        private void Awake()
        {
            motor = GetComponentInParent<CharacterMotor>();
            body = motor.transform;
            posture = GetComponent<KeiPosture>();
            sitting = GetComponent<SitMotion>();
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
            if (left.Ready && right.Ready && legs[0] && legs[1] && legs[2] && legs[3]) planner = new ReachPlanner(lean, left, right);
        }

        private Pose Here => new Pose(body.position, body.rotation);

        // Whether and how Kei could take it, from where she stands or from anywhere. Returns why not.
        public string FindPick(Grabbable thing, bool stay, out ReachPlan found) => planner.Choose(ReachPlanner.Grips(thing), Here, stay, out found);

        public string FindPlace(RestPlace place, bool stay, out ReachPlan found) =>
            planner.Choose(ReachPlanner.Rests(item, place, hold, arm.Left, body), Here, stay, out found);

        public bool PickUp(Grabbable thing, ReachPlan found)
        {
            if (Stage != HandStage.Free || !Ready || !motor.Take(this)) return false;
            item = thing;
            Use(found);
            grip = item.Grips[plan.Grip];
            arm = plan.Left ? left : right;
            other = plan.Left ? right : left;
            // The hand goes to where the grip is, whatever the item did since.
            hold = plan.Palm.See(plan.Foot);
            if (grip.helper) helping = item.Foot.See(new Pose(grip.helper.position, grip.helper.rotation));
            tilt = grip.tilt;
            home = plan.Foot;
            // Both hands are fitted to the same thing.
            arm.Fit(item, hold);
            if (grip.helper) other.Fit(item, helping.See(Pose.identity));
            if (posture) posture.Active &= ~PostureParts.Hands;
            closing = help = lap = share = 0f;
            released = false;
            Begin(HandStage.Reaching);
            return true;
        }

        public bool Place(RestPlace place, ReachPlan found)
        {
            if (Stage != HandStage.Holding || !Held || !Ready || !motor.Take(this)) return false;
            goal = place;
            Use(found);
            Begin(HandStage.Lowering);
            return true;
        }

        private void Use(ReachPlan found)
        {
            plan = found;
            lean.Goal = plan.Lean;
            // The foot on the other side of the hand, as in walking.
            lean.LeftFoot = !plan.Left;
            Missed = 0f;
        }

        // Gives up before the thing is taken or put down. Once the fingers close or open they finish.
        public bool Withdraw()
        {
            if (Stage != HandStage.Reaching && !(Stage == HandStage.Lowering && elapsed < ReachTime)) return false;
            released = Stage == HandStage.Reaching;
            if (released && item) item.Release(this);
            Leave(released ? LeaveTime : 0f);
            return true;
        }

        private void Begin(HandStage stage)
        {
            Stage = stage;
            elapsed = 0f;
            from = shown;
            leant = lean.Share;
        }

        // Back to the clip, or to carrying the thing.
        private void Leave(float skipped)
        {
            goal = null;
            Begin(HandStage.Withdrawing);
            elapsed = skipped;
        }

        private static float Ease(float time)
        {
            float t = Mathf.Clamp01(time);
            return t * t * t * (t * (6f * t - 15f) + 10f);
        }

        // A little ahead of the body the hand is as high as at its goal, so it passes over the edge of the table.
        // It turns while it is still, or again, near the body.
        private static Hold Pass(Hold near, Hold far, float outward)
        {
            float e = outward, high = Mathf.Max(near.palm.position.y, far.palm.position.y) + 0.05f;
            var over = Vector3.Lerp(near.palm.position, far.palm.position, 0.3f);
            over.y = high;
            var place = Vector3.Lerp(Vector3.Lerp(near.palm.position, over, e), Vector3.Lerp(over, far.palm.position, e), e);
            return new Hold
            {
                palm = new Pose(place, Quaternion.Slerp(near.palm.rotation, far.palm.rotation, Mathf.SmoothStep(0f, 1f, e * 1.7f))),
                pole = Vector3.Slerp(near.pole, far.pole, e),
                own = Mathf.Lerp(near.own, far.own, e)
            };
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

        private Hold Stretched(Pose palm) => new Hold { palm = palm, pole = new Vector3(arm.Side * 0.6f, -0.7f, -0.45f).normalized, own = 1f };

        // The arm as the clip has it.
        private Hold Clip()
        {
            return new Hold { palm = arm.Palm, pole = Quaternion.Inverse(body.rotation) * Limb.Pole(arm.Upper, arm.Lower, arm.Hand).normalized };
        }

        // The near edge is raised by this angle, about the far edge.
        private Pose Tilted(Pose foot, float degrees)
        {
            if (degrees == 0f) return foot;
            var ahead = Vector3.ProjectOnPlane(foot.In(new Pose(Vector3.zero, Quaternion.Inverse(hold.rotation))).rotation * Vector3.forward, Vector3.up).normalized;
            var edge = foot.position + ahead * item.Extent(Quaternion.Inverse(foot.rotation) * ahead);
            var turn = Quaternion.AngleAxis(degrees, Vector3.Cross(Vector3.up, ahead));
            return new Pose(edge + turn * (foot.position - edge), turn * foot.rotation);
        }

        private Pose PalmOn(Pose foot) => foot.In(Inverse(hold));
        private static Pose Inverse(Pose pose) => pose.See(Pose.identity);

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
                var place = shoulder + turn * new Vector3(arm.Side * 0.07f, -arm.Length * 1.06f, 0.02f + swing);
                carried = new Hold
                {
                    palm = new Pose(place, turn * Quaternion.LookRotation(new Vector3(0f, -1f, 0.1f), new Vector3(arm.Side, 0f, 0f))),
                    pole = new Vector3(arm.Side * 0.3f, 0f, -1f).normalized,
                    own = 1f
                };
            }
            else carried = Level(shoulder + turn * new Vector3(arm.Side * -0.01f, -arm.Length * 0.52f, arm.Length * 0.6f), -20f);
            if (lap <= 0f) return carried;
            return Mix(carried, Seated(hanging), Ease(lap));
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
            var seated = Level(place, 0f);
            if (across) seated.palm.rotation = Quaternion.FromToRotation(Vector3.up, up) * seated.palm.rotation;
            // Something level touches a sloping leg with its far edge.
            else place += Vector3.up * (item.Extent(Vector3.forward) * Mathf.Max(0f, along.y) / Mathf.Max(0.3f, up.y));
            seated.palm.position += place - seated.palm.In(hold).position;
            return seated;
        }

        // The palm there, with the thing upright and the fingers pointing ahead, turned inwards by an angle.
        private Hold Level(Vector3 place, float outwards)
        {
            var palm = Inverse(hold).rotation;
            var ahead = palm * Vector3.forward;
            float yaw = Mathf.Atan2(ahead.x, ahead.z) * Mathf.Rad2Deg;
            return new Hold
            {
                palm = new Pose(place, body.rotation * Quaternion.Euler(0f, arm.Side * outwards - yaw, 0f) * palm),
                pole = new Vector3(arm.Side * 0.35f, -1f, -0.35f).normalized,
                own = 1f
            };
        }

        private void Update()
        {
            left.Restore();
            right.Restore();
            if (Stage == HandStage.Free) return;
            // BodyLean bends the body before the hands are placed, so it has to know this frame's share by then.
            elapsed += Time.deltaTime;
            lean.Share = Stage switch
            {
                HandStage.Reaching or HandStage.Lowering => Ease(elapsed / ReachTime),
                HandStage.Grasping or HandStage.Releasing => 1f,
                HandStage.Lifting => 1f - Ease((elapsed - RaiseTime) / CarryTime),
                HandStage.Withdrawing => leant * (1f - Ease((elapsed - LeaveTime) / CarryTime)),
                _ => 0f
            };
        }

        private void LateUpdate()
        {
            if (Stage == HandStage.Free || Time.deltaTime <= 0f) return;
            if (!released && Stage != HandStage.Reaching && !(item && item.isActiveAndEnabled)) Lose();
            var clip = Clip();
            bool seated = sitting && sitting.Stage != SitStage.Standing;
            lap = Mathf.MoveTowards(lap, seated ? 1f : 0f, Time.deltaTime / LapTime);
            Hold hand = clip;
            // The item follows the hand, except while it touches what it lies on. Then the hand follows the item.
            Pose? lying = null;
            float fingers = 1f, helper = 1f;
            switch (Stage)
            {
                case HandStage.Reaching:
                {
                    float out1 = Ease(elapsed / ReachTime), touch = Ease((elapsed - ReachTime) / TouchTime);
                    var there = plan.Palm;
                    var before = new Pose(there.position + there.rotation * new Vector3(0f, Beside, -Before) + Vector3.up * 0.02f, there.rotation);
                    hand = Mix(Pass(clip, Stretched(before), out1), Stretched(there), touch);
                    fingers = helper = out1;
                    closing = 0f;
                    if (elapsed < ReachTime + TouchTime) break;
                    item.Hold(this);
                    Begin(HandStage.Grasping);
                    lying = plan.Foot;
                    break;
                }
                case HandStage.Grasping:
                {
                    closing = Ease(elapsed / GraspTime);
                    lying = Tilted(plan.Foot, tilt * closing);
                    hand = Stretched(PalmOn(lying.Value));
                    break;
                }
                case HandStage.Lifting:
                {
                    float up = Ease(elapsed / RaiseTime), back = Ease((elapsed - RaiseTime) / CarryTime);
                    var raised = from;
                    raised.palm.position += Vector3.up * (Raise * up);
                    hand = Pass(Carry(clip), raised, 1f - back);
                    if (item.Carry == CarryStyle.Hanging) helper = 1f - Ease((elapsed - RaiseTime) / (CarryTime * 0.4f));
                    if (elapsed >= RaiseTime + CarryTime) Rest(HandStage.Holding);
                    break;
                }
                case HandStage.Holding:
                    hand = Carry(clip);
                    helper = item.Carry == CarryStyle.Hanging ? Ease(lap) : 1f;
                    break;
                case HandStage.Lowering:
                {
                    float out1 = Ease(elapsed / ReachTime), touch = Ease((elapsed - ReachTime) / TouchTime);
                    var above = Tilted(plan.Foot, tilt);
                    var end = above;
                    above.position += Vector3.up * Raise;
                    if (elapsed < ReachTime) hand = Pass(Carry(clip), Stretched(PalmOn(above)), out1);
                    else
                    {
                        // Whatever the hand was off by fades out on the way down.
                        lying = new Pose(Vector3.Lerp(above.position, end.position, touch) + slip.position * (1f - touch),
                            Quaternion.Slerp(slip.rotation, Quaternion.identity, touch) * end.rotation);
                        hand = Stretched(PalmOn(lying.Value));
                    }
                    helper = item.Carry == CarryStyle.Hanging ? out1 : 1f;
                    if (elapsed >= ReachTime + TouchTime) Begin(HandStage.Releasing);
                    break;
                }
                case HandStage.Releasing:
                {
                    float opened = Ease(elapsed / GraspTime);
                    closing = 1f - opened;
                    lying = Tilted(plan.Foot, tilt * closing);
                    hand = Stretched(PalmOn(lying.Value));
                    hand.palm.position -= hand.palm.rotation * Vector3.forward * (Before * 0.6f * opened);
                    break;
                }
                case HandStage.Withdrawing:
                {
                    float away = Ease(elapsed / LeaveTime), back = Ease((elapsed - LeaveTime) / CarryTime);
                    var start = from;
                    if (released) start.palm.position += from.palm.rotation * new Vector3(0f, Beside, -Before) * away;
                    hand = Pass(released ? clip : Carry(clip), start, 1f - back);
                    fingers = helper = released ? Mathf.Min(share, 1f - back) : 1f;
                    if (released) closing = Mathf.Min(closing, 1f - away);
                    if (elapsed >= LeaveTime + CarryTime) Rest(released ? HandStage.Free : HandStage.Holding);
                    break;
                }
            }
            if (Stage == HandStage.Free) return;
            share = hand.own;
            float missing = arm.Reach(hand.palm, body.rotation * hand.pole, share);
            shown = new Hold { palm = arm.Palm, pole = hand.pole, own = share };
            if (Stage != HandStage.Holding && hand.own >= 1f) Missed = Mathf.Max(Missed, missing);
            arm.Curl(fingers, closing);
            if (lying.HasValue) item.MoveTo(lying.Value);
            else if (Held) item.MoveTo(arm.Palm.In(hold));
            Help(helper);
            Finish(lying);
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
            other.Curl(help, closing);
        }

        // Changes that need the finished pose of this frame.
        private void Finish(Pose? lying)
        {
            if (Stage == HandStage.Grasping && elapsed >= GraspTime)
            {
                // From here the item keeps its place in the hand as it really is, so it does not jump.
                hold = arm.Palm.See(lying.Value);
                closing = 1f;
                Begin(HandStage.Lifting);
            }
            else if (Stage == HandStage.Lowering && elapsed < ReachTime)
            {
                var above = Tilted(plan.Foot, tilt);
                above.position += Vector3.up * Raise;
                var foot = item.Foot;
                slip = new Pose(foot.position - above.position, foot.rotation * Quaternion.Inverse(above.rotation));
            }
            else if (Stage == HandStage.Releasing && elapsed >= GraspTime)
            {
                item.MoveTo(plan.Foot);
                item.Release(this);
                released = true;
                Leave(0f);
            }
        }

        // The body is free again. Kei may still carry something.
        private void Rest(HandStage stage)
        {
            Stage = stage;
            lean.Share = 0f;
            motor.Release(this);
            if (stage != HandStage.Free) return;
            item = null;
            grip = default;
            share = help = 0f;
            if (posture) posture.Active |= PostureParts.Hands;
        }

        // The thing in the hand no longer exists. The hand goes back empty.
        private void Lose()
        {
            released = true;
            grip = default;
            Leave(0f);
        }

        // Switched off with something in the hand. It goes back to where it was taken, not into the air.
        private void OnDisable()
        {
            if (Stage == HandStage.Free) return;
            if (item)
            {
                if (item.State == GrabState.Held) item.MoveTo(home);
                item.Release(this);
            }
            left.Restore();
            right.Restore();
            Rest(HandStage.Free);
        }
    }
}
