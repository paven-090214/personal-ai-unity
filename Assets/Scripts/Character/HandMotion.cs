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
    public sealed class HandMotion : MonoBehaviour
    {
        // Seconds. A longer way takes longer.
        private const float ShortReach = 0.7f, ReachPerMetre = 0.6f, LongestReach = 1.15f, GraspTime = 0.16f, ReleaseTime = 0.22f, ReturnTime = 1.1f;
        // The fingers begin to close after this share of the way out.
        private const float ClosingFrom = 0.72f;
        // The body is free again after this share of the way back. The arm finishes while Kei already does something else.
        private const float FreeAfter = 0.72f;
        // While Kei still takes her last step, the hand does not get further than this.
        private const float WalkingShare = 0.7f, LoweringShare = 0.6f;
        // Meanwhile it moves at this share of its speed at most, and slows down over this time. Seconds to change the speed.
        private const float WalkingPace = 0.62f, SlowTime = 0.25f, PaceTime = 0.25f;
        // How far the palm may be from its place when the fingers close or open.
        private const float ContactTolerance = 0.012f, ContactAngle = 8f;
        // In which a hand that was somewhere else than planned gets back on its line.
        private const float MendTime = 0.35f;
        // Between carrying and holding it on the lap.
        private const float LapTime = 1f;
        // From hip to knee.
        private const float LapPlace = 0.6f;
        // The hand keeps this much of its swing while something hangs from it, and while it carries something level.
        private const float Swing = 0.4f, LevelSwing = 0.12f;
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
        private BodyLean lean;
        private Arm left, right, arm, other;
        // Hip and knee, left and right.
        private Transform[] legs;
        private ReachPlanner planner;
        private ReachPlan plan;
        private Grip grip;
        private RestPlace goal;
        // The palm seen from the foot of the item without a slope, and the other hand's palm.
        private Pose flat, helping;
        // The hand in the last picture and where the way back began, seen from the body, and by how much it is off its line.
        private Hold shown, from;
        private Pose off, home;
        private float elapsed, flow, reachTime, leant, lap, closing, slope, help, share, mending;
        // How far the fingers are the hand's own and hold the thing as it is carried, now and when the last movement began.
        private float curled, carried, slopeFrom, curledFrom, carriedFrom;
        private bool released, mend;
        private Grabbable item;

        public HandStage Stage { get; private set; }
        // What is in her hand.
        public Grabbable Held => (Stage == HandStage.Holding || Stage == HandStage.Lifting || Stage == HandStage.Lowering || Stage == HandStage.Grasping ||
            Stage == HandStage.Releasing || Stage == HandStage.Withdrawing && !released) && item && item.State == GrabState.Held ? item : null;
        // What the eyes should follow meanwhile.
        public SceneObject Focus => Stage == HandStage.Reaching || Stage == HandStage.Grasping || Stage == HandStage.Lifting && elapsed < ReturnTime * 0.4f ? item :
            Stage == HandStage.Lowering || Stage == HandStage.Releasing ? goal : null;
        // Where the foot of the thing is going to stand, or stood.
        public Pose Target => plan.Foot;
        // From the first movement of the hand until the body is free.
        public bool Moving { get; private set; }
        // Neither moving nor still on the way back.
        public bool Idle => !Moving && (Stage == HandStage.Free || Stage == HandStage.Holding && elapsed >= ReturnTime);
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
            if (left.Ready && right.Ready && legs[0] && legs[1] && legs[2] && legs[3]) planner = new ReachPlanner(lean, left, right, body);
        }

        private Pose Here => new Pose(body.position, body.rotation);

        // Whether and how Kei could take it, from where she stands or from anywhere. Returns why not.
        public string FindPick(Grabbable thing, bool stay, out ReachPlan found) => planner.Choose(thing, ReachPlanner.Grips(thing), Here, stay, out found);

        public string FindPlace(RestPlace place, bool stay, out ReachPlan found) =>
            planner.Choose(item, ReachPlanner.Rests(item, place, flat, plan.Grip, arm.Left, body), Here, stay, out found);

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
            Fit();
            // Both hands are fitted to the same thing.
            if (grip.helper)
            {
                other.Fit(item, Inverse(helping), true);
                other.Fit(item, Inverse(helping), false);
            }
            if (posture) posture.Active &= ~PostureParts.Hands;
            closing = help = lap = share = curled = carried = 0f;
            slope = plan.Slope;
            released = false;
            Set(HandStage.Reaching);
            return true;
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
            if (!planner.Again(ref found, Here))
            {
                string problem = Stage == HandStage.Reaching ? FindPick(item, true, out found) : FindPlace(goal, true, out found);
                if (problem != null) return problem;
                if (found.Left != arm.Left || found.Grip != plan.Grip) return "OutOfReach";
            }
            if (!motor.Take(this)) return "BodyInUse";
            bool same = found.Flat == plan.Flat && found.Foot == plan.Foot;
            plan = found;
            lean.Goal = plan.Bend;
            if (same) return null;
            if (Stage == HandStage.Reaching) flat = plan.Flat;
            Fit();
            mend = true;
            return null;
        }

        private void Use(ReachPlan found)
        {
            plan = found;
            lean.Goal = plan.Bend;
            Missed = 0f;
            Failure = null;
            Moving = true;
            flow = motor.Held ? 1f : 0f;
            var start = (plan.Left ? left : right).Palm.position;
            reachTime = Mathf.Min(LongestReach, ShortReach + ReachPerMetre * Vector3.Distance(start, plan.Palm.position));
        }

        private void Fit()
        {
            arm.Fit(item, Foot(plan.Slope), true);
            arm.Fit(item, Foot(0f), false);
        }

        // Gives up before the thing is taken or put down. Once the fingers begin to close or open they finish, unless something is
        // wrong with the thing or its place.
        public bool Withdraw(bool wrong = false)
        {
            if (Stage != HandStage.Reaching && Stage != HandStage.Lowering || !wrong && elapsed >= reachTime * ClosingFrom) return false;
            released = Stage == HandStage.Reaching;
            if (released && item) item.Release(this);
            Leave();
            return true;
        }

        private void Set(HandStage stage)
        {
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
            hand.palm = full ? ReachPath.Over(near.palm, far.palm, outward, item.Carry == CarryStyle.Hanging ? item.Hang(flat) : 0f) :
                ReachPath.To(near.palm, far.palm, outward);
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

        // The near edge is raised by this angle, about the far edge.
        private Pose Tilted(Pose foot, float degrees)
        {
            if (degrees == 0f) return foot;
            var ahead = Vector3.ProjectOnPlane(foot.In(flat).rotation * Vector3.forward, Vector3.up).normalized;
            var edge = foot.position + ahead * item.Extent(Quaternion.Inverse(foot.rotation) * ahead);
            var turn = Quaternion.AngleAxis(degrees, Vector3.Cross(Vector3.up, ahead));
            return new Pose(edge + turn * (foot.position - edge), turn * foot.rotation);
        }

        // The foot of the item seen from the palm, and the palm for a foot. The hand slopes to take something and lies flat on it
        // while it carries it.
        private Pose Foot(float sloping) => Inverse(ReachPlanner.Sloped(flat, sloping));
        private Pose PalmOn(Pose foot) => foot.In(ReachPlanner.Sloped(flat, slope));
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
                var place = shoulder + turn * new Vector3(arm.Side * 0.1f, -arm.Length * 1.05f, swing);
                carried = new Hold
                {
                    palm = new Pose(place, turn * ReachPath.Down(arm.Side)),
                    pole = new Vector3(arm.Side * 0.3f, 0f, -1f).normalized,
                    own = 1f
                };
            }
            else
            {
                float swing = Vector3.Dot(clip.palm.position - shoulder, body.forward) * LevelSwing;
                carried = Level(shoulder + turn * new Vector3(arm.Side * -0.01f, -arm.Length * 0.52f, arm.Length * 0.6f + swing), -20f);
            }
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
            seated.palm.position += place - seated.palm.In(Foot(0f)).position;
            return seated;
        }

        // The palm there, with the thing upright and the fingers pointing ahead, turned inwards by an angle.
        private Hold Level(Vector3 place, float outwards)
        {
            var palm = flat.rotation;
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
            bool out1 = Stage == HandStage.Reaching || Stage == HandStage.Lowering;
            // While the feet still move the hand takes its time instead of waiting for them half way.
            float latest = reachTime * (Stage == HandStage.Lowering ? LoweringShare : WalkingShare);
            float pace = !out1 || motor.Held ? 1f : Mathf.Clamp((latest - elapsed) / SlowTime, 0f, WalkingPace);
            flow = out1 ? Mathf.MoveTowards(flow, pace, Time.deltaTime / PaceTime) : 1f;
            elapsed += Time.deltaTime * flow;
            lean.Share = out1 ? Ease(elapsed / reachTime) : Stage == HandStage.Grasping || Stage == HandStage.Releasing ? 1f :
                leant * (1f - Ease(elapsed / (ReturnTime * 0.9f)));
        }

        private void LateUpdate()
        {
            if (Stage == HandStage.Free || Time.deltaTime <= 0f) return;
            if (!released && Stage != HandStage.Reaching && !(item && item.isActiveAndEnabled)) Lose();
            var clip = Clip();
            bool seated = sitting && sitting.Stage != SitStage.Standing;
            lap = Mathf.MoveTowards(lap, seated ? 1f : 0f, Time.deltaTime / LapTime);
            float outward = Ease(elapsed / reachTime), returned = Ease(elapsed / ReturnTime);
            // The item follows the hand, except while it touches what it lies on. Then the hand follows the item.
            Pose? lying = null;
            Hold hand;
            float helper = 1f;
            curled = 1f;
            bool hanging = item && item.Carry == CarryStyle.Hanging;
            switch (Stage)
            {
                case HandStage.Reaching:
                    hand = Pass(clip, Stretched(plan.Palm), outward, false);
                    curled = Mathf.SmoothStep(0f, 1f, elapsed / (reachTime * 0.6f));
                    helper = outward;
                    closing = 0.5f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(ClosingFrom, 1f, elapsed / reachTime));
                    break;
                case HandStage.Grasping:
                    closing = 0.5f + 0.5f * Mathf.SmoothStep(0f, 1f, elapsed / GraspTime);
                    lying = Tilted(plan.Foot, grip.tilt * Mathf.SmoothStep(0f, 1f, elapsed / GraspTime));
                    hand = Stretched(PalmOn(lying.Value));
                    break;
                case HandStage.Lowering:
                {
                    slope = Mathf.Lerp(slopeFrom, plan.Slope, Mathf.SmoothStep(0f, 1f, outward * 1.4f));
                    carried = Mathf.Lerp(carriedFrom, 0f, Mathf.SmoothStep(0f, 1f, outward * 1.4f));
                    hand = Pass(Carry(clip), Stretched(PalmOn(Tilted(plan.Foot, grip.tilt))), outward, true);
                    helper = hanging ? outward : 1f;
                    break;
                }
                case HandStage.Releasing:
                {
                    float opened = Mathf.SmoothStep(0f, 1f, elapsed / ReleaseTime);
                    closing = 1f - opened;
                    lying = Tilted(plan.Foot, grip.tilt * closing);
                    hand = Stretched(PalmOn(lying.Value));
                    break;
                }
                // Lifting, holding and withdrawing are one movement back. At its end the hand only follows the body.
                default:
                    if (!released)
                    {
                        float settled = Mathf.SmoothStep(0f, 1f, returned * 1.4f);
                        slope = slopeFrom * (1f - settled);
                        carried = Mathf.Lerp(carriedFrom, 1f, settled);
                    }
                    hand = returned >= 1f ? released ? clip : Carry(clip) : Pass(released ? clip : Carry(clip), There(from), 1f - returned, !released);
                    if (released)
                    {
                        curled = curledFrom * (1f - returned);
                        helper = Mathf.Min(help, 1f - returned);
                        closing = Mathf.Min(closing, 0.3f * (1f - returned));
                    }
                    else if (hanging) helper = Mathf.Max(Ease(lap), 1f - returned * 2.5f);
                    break;
            }
            hand = Mend(hand);
            share = hand.own;
            float missing = arm.Reach(hand.palm, body.rotation * hand.pole, share);
            shown = Seen(new Hold { palm = arm.Palm, pole = hand.pole, own = share });
            if (lying.HasValue) Missed = Mathf.Max(Missed, missing);
            arm.Curl(curled, closing, carried);
            if (lying.HasValue) item.MoveTo(lying.Value);
            else if (Held) item.MoveTo(arm.Palm.In(Foot(slope)));
            Help(helper);
            if (help <= 0f && lean.Angle > 0f)
                other.Upper.rotation = Quaternion.AngleAxis(-lean.Angle * Hanging, body.right) * other.Upper.rotation;
            Finish();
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
            other.Curl(help, closing, carried);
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
                if (Touches(item.Foot.In(ReachPlanner.Sloped(flat, plan.Slope))))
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
            else if (Stage == HandStage.Grasping && elapsed >= GraspTime)
            {
                closing = 1f;
                Set(HandStage.Lifting);
            }
            else if (Stage == HandStage.Lowering && elapsed >= reachTime)
            {
                if (Touches(PalmOn(Tilted(plan.Foot, grip.tilt))))
                {
                    Set(HandStage.Releasing);
                    return;
                }
                Failure = "NotReached";
                Leave();
            }
            else if (Stage == HandStage.Releasing && elapsed >= ReleaseTime)
            {
                item.MoveTo(plan.Foot);
                item.Release(this);
                released = true;
                Leave();
            }
            else if (Stage == HandStage.Lifting || Stage == HandStage.Withdrawing || Stage == HandStage.Holding)
            {
                if (Moving && elapsed >= ReturnTime * FreeAfter)
                {
                    Moving = false;
                    motor.Release(this);
                    if (!released) Stage = HandStage.Holding;
                }
                if (elapsed < ReturnTime) return;
                lean.Share = 0f;
                if (released) Rest();
            }
        }

        // The hands are empty and the clip has them again.
        private void Rest()
        {
            Stage = HandStage.Free;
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
            released = true;
            grip = default;
            Leave();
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
            Rest();
        }
    }
}
