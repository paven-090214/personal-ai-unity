using System;
using PersonalAI.Interactions;
using UnityEngine;

namespace PersonalAI.Character
{
    public enum DeskStage { Away, Coming, Working, Leaving, Dropping }

    // Using a computer: rolls to the desk on the chair, brings both hands onto the keyboard, types, takes the mouse, and goes back to
    // where she sat down. Runs after GazeMotion, which turns the chest and the arms with it, and before the VRM moves the hair.
    [DefaultExecutionOrder(16)]
    [RequireComponent(typeof(SitMotion), typeof(BodyLean))]
    public sealed class DeskMotion : MonoBehaviour
    {
        // Metres, seen from the keyboard. How far each hand is from the middle between them, how far the palm is above the keys and before
        // the row on which the fingers rest, and by how many degrees the fingers point inwards and down.
        private const float HandAside = 0.084f, PalmAbove = 0.036f, PalmBefore = 0.05f, Inwards = 12f, Down = 2f;
        // The hands stay this far from the ends of the keyboard. The chair stands this share of the way from the keyboard to the mouse.
        private const float KeyEdge = 0.1f, ToMouse = 0.12f;
        // The palm on the mouse: above its foot and behind its middle, and by how many degrees the fingers point down and
        // to the outside, in line with an arm that reaches there.
        private const float MouseAbove = 0.03f, MouseBehind = 0.034f, MouseDown = 8f, MouseOut = 9f;
        // From the hips to the keys: as she likes it, and at most.
        private const float NearKeys = 0.4f, FarKeys = 0.62f;
        // An arm does not have to stretch further than this share of its length, and how she bends for the mouse, in degrees.
        private const float Stretch = 0.95f, LargestLean = 18f, LargestTwist = 14f;
        // Further than this she does not roll.
        private const float FarthestRide = 1.6f;
        // Half the thickness of a thigh, and what it needs above it.
        private const float Thigh = 0.075f;
        // Seconds.
        private const float RaiseTime = 1f, RaiseBefore = 1.25f, DropTime = 0.45f, SwapTime = 0.65f, KeyTime = 0.17f, MouseTime = 0.5f, ClickTime = 0.34f, RestTime = 0.25f;
        // The hands wait above the lap until the chair is this far from the desk, at this share of their way.
        private const float DeskEdge = 0.12f, AboveLap = 0.45f;
        // How far a finger goes up before it hits, and how near its place a hand has to be before it works.
        private const float KeyLift = 0.014f, InPlace = 0.012f;
        // The computer may have been moved by this much before she gives up.
        private const float MovedTolerance = 0.025f, MovedTurn = 4f;

        private sealed class Side
        {
            public Arm arm;
            public Quaternion[] down, up, now = new Quaternion[15];
            // The key at which this hand is, away from where it rests, and how fast it goes there.
            public Vector2 key, wanted, speed;
            // The finger that hits, and how far it is with that. Below zero it rests.
            public int finger;
            public float hit = -1f;
            public bool counted;
        }

        private SitMotion sitting;
        private BodyLean lean;
        private KeiPosture posture;
        private Transform body;
        private Side left, right;
        private ChairRide ride;
        private Seat seat;
        // Who has the seat. Only that one may roll it.
        private object seatedOn;
        private Computer computer;
        // Where the keyboard was when she began, and the furniture before she rolled away.
        private Pose noted, stood;
        private System.Random chance = new System.Random(1);
        // How far the hands are on their way from the lap to the keyboard, and the right one from there to the mouse.
        private float raised, onMouse;
        private bool wantsMouse;
        private Bend mouseBend;
        private Quaternion[] mouseDown, mouseUp;
        // Typing: how long until the next key, how many are left in this word, and the time since the last one.
        private float pause, rest;
        private int wordLeft;
        // Moving the mouse: between which places, how far, how many moves are left, and the click after them.
        private Vector2 mouseFrom, mouseTo, mouseAt;
        private float moving = -1f, clicking = -1f;
        private int movesLeft;
        private bool clicked;
        private Vector3 sight;

        public DeskStage Stage { get; private set; }
        public bool Active => Stage != DeskStage.Away;
        public bool Ready => isActiveAndEnabled && ride != null && lean.Ready;
        // Why she stopped by herself, or null.
        public string Failure { get; private set; }
        // Where the seat has to be now.
        public Pose SeatPose => ride.Now;
        // How many keys are still to be hit.
        public int KeysLeft { get; private set; }
        public bool Clicking => movesLeft > 0 || moving >= 0f || clicking >= 0f;
        // At the desk, with both hands in their places.
        public bool Settled => Stage == DeskStage.Working && !ride.Rolling && raised >= 1f && Missed <= InPlace && onMouse == (wantsMouse ? 1f : 0f);
        // What her eyes follow.
        public Vector3? Sight => (Stage == DeskStage.Coming || Stage == DeskStage.Working) && computer ? sight : (Vector3?)null;
        // By how many metres the worse hand is away from its place. For diagnosis.
        public float Missed { get; private set; }
        internal ChairRide Ride => ride;
        internal Arm ArmOf(bool leftSide) => (leftSide ? left : right).arm;

        private void Awake()
        {
            sitting = GetComponent<SitMotion>();
            lean = GetComponent<BodyLean>();
            posture = GetComponent<KeiPosture>();
            body = GetComponentInParent<CharacterMotor>().transform;
            var animator = GetComponent<Animator>();
            // The model still has its rest pose here.
            left = new Side { arm = new Arm(true, animator, transform) };
            right = new Side { arm = new Arm(false, animator, transform) };
            var legs = Array.ConvertAll(new[]
            {
                HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
                HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot
            }, bone => Limb.Find(animator, transform, bone));
            if (left.arm.Ready && right.arm.Ready && Array.TrueForAll(legs, bone => bone)) ride = new ChairRide(legs);
        }

        // Rolls to the computer and puts the hands on the keyboard. Returns why that is not possible, or null.
        public string Begin(Computer target, Seat from, object sitter)
        {
            string problem = Check(target, from, out var here, out var there, out var way);
            if (problem != null) return problem;
            seat = from;
            seatedOn = sitter;
            computer = target;
            noted = target.Keyboard;
            stood = new Pose(seat.Furniture.position, seat.Furniture.rotation);
            Fit();
            ride.Begin(here, there, way, 0.42f);
            chance = new System.Random(1);
            raised = onMouse = 0f;
            wantsMouse = false;
            Quiet();
            mouseAt = mouseTo = mouseFrom = Vector2.zero;
            sight = target.SightPoint;
            Failure = null;
            Stage = DeskStage.Coming;
            return null;
        }

        // The same without doing it.
        public string Cannot(Computer target, Seat from) => Check(target, from, out _, out _, out _);

        private string Check(Computer target, Seat from, out Pose here, out Pose there, out Vector4 way)
        {
            here = there = default;
            way = default;
            if (!Ready) return "MotionMissing";
            if (Active) return "Moving";
            if (sitting.Stage != SitStage.Seated || !from) return "NotSitting";
            if (!from.Rolls) return "SeatFixed";
            // Nothing of this is in use while she is not at the desk.
            foreach (var side in new[] { left, right }) side.key = side.wanted = side.speed = Vector2.zero;
            here = new Pose(from.Place, from.transform.rotation);
            return target.LegRoom < from.Height + Thigh * 2f ? "UnsuitableSeat" : Find(target, from, here, out there, out way);
        }

        // Where the chair has to stand for the keyboard: before it, as near as she likes it and the armrests allow.
        private string Find(Computer target, Seat from, Pose here, out Pose there, out Vector4 way)
        {
            way = default;
            var keys = target.Keyboard;
            var facing = Quaternion.LookRotation(Vector3.ProjectOnPlane(keys.rotation * Vector3.forward, Vector3.up), Vector3.up);
            float aside = Mathf.Clamp(keys.See(target.Mouse).position.x * ToMouse, -Room(target), Room(target));
            there = here;
            bool blocked = false;
            for (float far = NearKeys; far <= FarKeys; far += 0.01f)
            {
                var place = keys.position + facing * new Vector3(aside, 0f, -far);
                there = new Pose(new Vector3(place.x, here.position.y, place.z), facing);
                if (Vector3.Distance(there.position, here.position) > FarthestRide) return "OutOfReach";
                if (!from.ClearAt(there, body)) continue;
                if (!Reaches(there, Palm(target, left, 0f), left, default) || !Reaches(there, Palm(target, right, 0f), right, default)) break;
                blocked = true;
                if (!(ChairRide.Way(from, here, there, body) is Vector4 found)) continue;
                way = found;
                return Bends(target, there) ? null : "OutOfReach";
            }
            return blocked ? "NoWayToDesk" : "OutOfReach";
        }

        private static float Room(Computer target) => Mathf.Max(0f, target.KeyboardSize.x * 0.5f - KeyEdge);

        // How she has to bend for the mouse: as little as possible.
        private bool Bends(Computer target, Pose there)
        {
            for (float share = 0f; share <= 1f; share += 0.1f)
            {
                mouseBend = new Bend { forward = LargestLean * share, turn = -LargestTwist * share };
                if (Reaches(there, OnMouse(target), right, mouseBend)) return true;
            }
            return false;
        }

        // Whether the arm gets to a palm in the world from a seat there. The shoulders are where they are now, seen from the seat.
        private bool Reaches(Pose there, Pose palm, Side side, Bend bend)
        {
            var here = new Pose(body.position, body.rotation);
            var shoulder = here.See(new Pose(side.arm.Upper.position, Quaternion.identity)).position;
            var hip = new Vector3(0f, sitting.SeatHeight, 0f);
            shoulder = hip + Quaternion.Euler(0f, bend.turn, 0f) * Quaternion.Euler(bend.forward, 0f, 0f) * (shoulder - hip);
            var place = new Pose(new Vector3(there.position.x, body.position.y, there.position.z), there.rotation);
            return Vector3.Distance(place.position + place.rotation * shoulder, side.arm.Wrist(palm)) <= side.arm.Length * Stretch;
        }

        // The palm of a hand that rests on the keys, in the world.
        private static Pose Palm(Computer target, Side side, float lifted)
        {
            float aside = Mathf.Clamp(target.Keyboard.See(target.Mouse).position.x * ToMouse, -Room(target), Room(target));
            return target.Keyboard.In(new Pose(new Vector3(aside + side.arm.Side * HandAside + side.key.x, PalmAbove + lifted, side.key.y - PalmBefore),
                Quaternion.Euler(Down, -side.arm.Side * Inwards, 0f)));
        }

        private static Pose OnMouse(Computer target) =>
            target.Mouse.In(new Pose(new Vector3(0f, MouseAbove, -MouseBehind), Quaternion.Euler(MouseDown, MouseOut, 0f)));

        // How the fingers lie on the keys and on the mouse.
        private void Fit()
        {
            foreach (var side in new[] { left, right })
            {
                var palm = Palm(computer, side, 0f);
                Quaternion[] Bent(float lifted)
                {
                    var keys = computer.Keyboard;
                    var plane = palm.See(new Pose(keys.position + keys.rotation * Vector3.up * lifted, keys.rotation));
                    // The thumbs lie next to each other before the fingers.
                    var thumb = keys.See(palm).position + new Vector3(-side.arm.Side * 0.036f, 0f, 0.012f);
                    thumb.y = lifted;
                    return side.arm.Fingers.Tap(plane, plane, palm.See(keys.In(new Pose(thumb, Quaternion.identity))), new Vector2(34f, 24f));
                }
                side.down = Bent(0f);
                side.up = Bent(KeyLift);
            }
            {
                var palm = OnMouse(computer);
                var foot = computer.Mouse;
                var size = computer.MouseSize;
                Pose At(float up) => palm.See(new Pose(foot.position + foot.rotation * Vector3.up * up, foot.rotation));
                var thumb = palm.See(foot.In(new Pose(new Vector3(-size.x * 0.5f - 0.002f, size.y * 0.5f, 0.004f), Quaternion.LookRotation(Vector3.forward, Vector3.left))));
                mouseDown = right.arm.Fingers.Tap(At(size.y * 0.85f), At(size.y * 0.4f), thumb, new Vector2(20f, 12f));
                mouseUp = right.arm.Fingers.Tap(At(size.y * 0.85f + 0.01f), At(size.y * 0.4f), thumb, new Vector2(20f, 12f));
            }
        }

        // Hits so many keys. What they say does not matter here.
        public bool Type(int keys)
        {
            if (Stage != DeskStage.Working || keys <= 0 || KeysLeft > 0 || Clicking) return false;
            KeysLeft = keys;
            wantsMouse = false;
            pause = 0.1f;
            rest = 0f;
            wordLeft = chance.Next(3, 8);
            return true;
        }

        // Takes the mouse, moves it to somewhere else and clicks once.
        public bool Click()
        {
            if (Stage != DeskStage.Working || KeysLeft > 0 || Clicking) return false;
            wantsMouse = true;
            movesLeft = 2;
            clicked = false;
            return true;
        }

        // Neither typing nor clicking.
        public bool AtRest => KeysLeft == 0 && !Clicking && rest >= RestTime;

        // Ends what the hands do. They stay where they are.
        public void Quiet()
        {
            KeysLeft = movesLeft = 0;
            moving = clicking = -1f;
            rest = RestTime;
        }

        // Hands back, chair back.
        public void Leave()
        {
            if (Stage != DeskStage.Coming && Stage != DeskStage.Working) return;
            Quiet();
            wantsMouse = false;
            Stage = DeskStage.Leaving;
        }

        // She has to get up at once, or no longer sits. The hands come off, and the chair goes back unless something is wrong with it.
        public void Drop(string reason, bool chair)
        {
            if (!Active || Stage == DeskStage.Dropping) return;
            Failure ??= reason;
            Quiet();
            if (chair) PutBack();
            Stage = DeskStage.Dropping;
        }

        private void PutBack()
        {
            if (!seat) return;
            seat.Furniture.SetPositionAndRotation(stood.position, stood.rotation);
        }

        private bool Gone => !computer || !computer.isActiveAndEnabled;
        private bool Moved => Vector3.Distance(computer.Keyboard.position, noted.position) > MovedTolerance || Quaternion.Angle(computer.Keyboard.rotation, noted.rotation) > MovedTurn;

        private void Update()
        {
            left.arm.Fingers?.Restore();
            right.arm.Fingers?.Restore();
            if (!Active) return;
            if (Stage == DeskStage.Coming || Stage == DeskStage.Working)
            {
                string problem = Gone ? "ComputerGone" : Moved ? "ComputerMoved" : null;
                if (problem != null)
                {
                    Failure = problem;
                    Leave();
                }
            }
            if (Stage == DeskStage.Dropping) return;
            // Somebody else ended it: she no longer sits.
            if (sitting.Stage != SitStage.Seated)
            {
                Drop(sitting.Failure ?? "NotSitting", true);
                return;
            }
            bool leaving = Stage == DeskStage.Leaving;
            if (leaving && raised <= 0.85f && onMouse <= 0f) ride.Return();
            if (!ride.Rolling) return;
            var place = ride.Advance();
            if (seat) seat.Roll(place, seatedOn);
            sitting.Carry(place);
            if (!leaving && !ride.Rolling) Stage = DeskStage.Working;
            if (leaving && !ride.Rolling) PutBack();
        }

        private void LateUpdate()
        {
            if (!Active || Time.deltaTime <= 0f) return;
            bool leaving = Stage == DeskStage.Leaving, dropping = Stage == DeskStage.Dropping;
            if (!dropping) ride.Step(body);
            float goal = dropping || leaving && ride.FromDesk > DeskEdge ? 0f : leaving ? AboveLap : ride.Left <= RaiseBefore ? 1f : 0f;
            // From the mouse the hand comes back over the desk before it goes down between the armrests.
            if (leaving && onMouse > 0.35f) goal = raised;
            raised = Mathf.MoveTowards(raised, goal, Time.deltaTime / (dropping ? DropTime : RaiseTime));
            bool mouse = wantsMouse && !leaving && !dropping && raised >= 1f;
            onMouse = Mathf.MoveTowards(onMouse, mouse ? 1f : 0f, Time.deltaTime / (dropping ? DropTime : SwapTime));
            if (!leaving && !dropping && Settled)
            {
                computer.Switch(true);
                if (KeysLeft > 0) Write();
                if (Clicking) UseMouse();
            }
            if (KeysLeft == 0 && !Clicking) rest += Time.deltaTime;
            lean.Goal = mouseBend;
            lean.Share = Mathf.SmoothStep(0f, 1f, onMouse) * Mathf.SmoothStep(0f, 1f, raised);
            if (posture)
            {
                if (raised > 0f) posture.Active &= ~PostureParts.Hands;
                else posture.Active |= PostureParts.Hands;
            }
            Arm.Rests(sitting, left.arm, right.arm);
            Missed = Mathf.Max(Show(left), Show(right));
            if (computer) sight = Vector3.Lerp(sight, onMouse > 0.5f ? computer.Pointed : KeysLeft > 0 ? computer.Written : sight, 1f - Mathf.Exp(-6f * Time.deltaTime));
            if (raised <= 0f && onMouse <= 0f && (dropping || leaving && ride.AtHome && ride.FeetRest)) Finish();
        }

        private void Finish()
        {
            Stage = DeskStage.Away;
            if (computer) computer.Switch(false);
            lean.Share = 0f;
            if (posture) posture.Active |= PostureParts.Hands;
            seat = null;
            computer = null;
        }

        // The places of the hands, seen from the body. When the computer is gone they stay there until the hands are back.
        private readonly Pose[] last = new Pose[2];

        private Pose Wanted(Side side)
        {
            int index = side == left ? 0 : 1;
            var here = new Pose(body.position, body.rotation);
            if (Gone) return here.In(last[index]);
            var palm = Palm(computer, side, 0f);
            float swap = side == right ? Mathf.SmoothStep(0f, 1f, onMouse) : 0f;
            if (swap > 0f)
            {
                var other = OnMouse(computer);
                palm = new Pose(Vector3.Lerp(palm.position, other.position, swap) + Vector3.up * (0.045f * Mathf.Sin(Mathf.PI * swap)), Quaternion.Slerp(palm.rotation, other.rotation, swap));
            }
            last[index] = here.See(palm);
            return palm;
        }

        private float Show(Side side)
        {
            var arm = side.arm;
            float share = Mathf.SmoothStep(0f, 1f, raised);
            if (share <= 0f) return 0f;
            var here = new Pose(body.position, body.rotation);
            // From the lap up between the armrests and then forward, so that the hand comes over the edge of the desk from above.
            Pose clip = arm.Palm, goal = Wanted(side);
            Vector3 a = here.See(clip).position, d = here.See(goal).position;
            Vector3 b = new Vector3(arm.Side * 0.1f, d.y + 0.1f, Mathf.Min(a.z, 0.12f) - 0.03f), c = new Vector3(d.x, d.y + 0.07f, Mathf.Lerp(b.z, d.z, 0.55f));
            float t = share, u = 1f - t;
            var point = u * u * u * a + 3f * u * u * t * b + 3f * u * t * t * c + t * t * t * d;
            var palm = new Pose(here.position + here.rotation * point, Quaternion.Slerp(clip.rotation, goal.rotation, Mathf.SmoothStep(0f, 1f, t * 1.4f)));
            // Reaching for the mouse, the elbow comes out over the armrest.
            var elbow = Vector3.Slerp(new Vector3(arm.Side * 0.3f, -1f, -0.35f).normalized, new Vector3(arm.Side, -0.45f, -0.2f).normalized, side == right ? Mathf.SmoothStep(0f, 1f, onMouse * 1.3f) : 0f);
            var pole = Vector3.Slerp(Limb.Pole(arm.Upper, arm.Lower, arm.Hand).normalized, body.rotation * elbow, Mathf.SmoothStep(0f, 1f, t * 2f));
            float missing = arm.Reach(palm, pole, Mathf.Min(1f, share * 4f));
            Fingers(side, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.15f, 0.7f, raised)));
            return raised >= 1f ? Mathf.Max(missing, Vector3.Distance(arm.Palm.position, goal.position)) : 0f;
        }

        private void Fingers(Side side, float share)
        {
            if (side.down == null) return;
            float swap = side == right ? Mathf.SmoothStep(0f, 1f, onMouse) : 0f;
            side.arm.Fingers.Copy(side.now);
            for (int i = 0; i < 15; i++)
            {
                int finger = i / 3;
                // Up quickly, down more quickly, and a moment on the key.
                float lifted = finger == side.finger && side.hit >= 0f ? Lifted(side.hit) : 0f;
                var bent = Quaternion.Slerp(side.down[i], side.up[i], lifted);
                if (swap > 0f) bent = Quaternion.Slerp(bent, Quaternion.Slerp(mouseDown[i], mouseUp[i], finger == 1 && clicking >= 0f ? Lifted(clicking) : 0f), swap);
                side.now[i] = Quaternion.Slerp(side.now[i], bent, share);
            }
            side.arm.Fingers.Set(side.now);
        }

        // How high a finger is, from the beginning of a hit to its end. It is on the key at the share HitAt.
        private const float HitAt = 0.62f;
        private static float Lifted(float share) => share < 0.4f ? Mathf.SmoothStep(0f, 1f, share / 0.4f) : share < HitAt ? 1f - Mathf.SmoothStep(0f, 1f, (share - 0.4f) / (HitAt - 0.4f)) : 0f;

        private void Write()
        {
            foreach (var side in new[] { left, right })
            {
                side.key = Vector2.SmoothDamp(side.key, side.wanted, ref side.speed, 0.05f);
                if (side.hit < 0f) continue;
                side.hit += Time.deltaTime / KeyTime;
                if (side.hit >= HitAt && !side.counted)
                {
                    side.counted = true;
                    computer.Hit(side.finger == 0);
                    KeysLeft--;
                    if (KeysLeft == 0) rest = 0f;
                }
                if (side.hit >= 1f) side.hit = -1f;
            }
            pause -= Time.deltaTime;
            int begun = (left.hit >= 0f && !left.counted ? 1 : 0) + (right.hit >= 0f && !right.counted ? 1 : 0);
            if (pause > 0f || KeysLeft <= begun) return;
            // One hand after the other more often than the same again.
            var next = chance.NextDouble() < 0.5 ? left : right;
            if (next.hit >= 0f) next = next == left ? right : left;
            if (next.hit >= 0f) return;
            bool space = wordLeft-- <= 0;
            next.finger = space ? 0 : 1 + Mathf.Min(3, (int)(Mathf.Pow((float)chance.NextDouble(), 1.4f) * 4f));
            next.hit = 0f;
            next.counted = false;
            // The rows above and below, and the columns beside.
            if (!space) next.wanted = new Vector2(((float)chance.NextDouble() - 0.5f) * 0.022f, (chance.Next(3) - 1) * 0.016f);
            pause = 0.1f + 0.09f * (float)chance.NextDouble();
            if (!space) return;
            wordLeft = chance.Next(3, 9);
            pause += chance.NextDouble() < 0.2 ? 0.55f : 0.12f;
        }

        private void UseMouse()
        {
            if (clicking >= 0f)
            {
                clicking += Time.deltaTime / ClickTime;
                if (clicking >= HitAt && !clicked)
                {
                    clicked = true;
                    computer.Click();
                }
                if (clicking < 1f) return;
                clicking = -1f;
                rest = 0f;
                return;
            }
            if (moving < 0f)
            {
                mouseFrom = mouseAt;
                // Somewhere else, and far enough to be seen.
                do mouseTo = new Vector2(((float)chance.NextDouble() - 0.5f) * 2f, ((float)chance.NextDouble() - 0.5f) * 1.4f) * computer.MouseRoom;
                while (Vector2.Distance(mouseTo, mouseFrom) < computer.MouseRoom * 0.6f);
                moving = 0f;
                movesLeft--;
            }
            moving += Time.deltaTime / MouseTime;
            float t = Mathf.Clamp01(moving);
            mouseAt = Vector2.Lerp(mouseFrom, mouseTo, t * t * t * (t * (6f * t - 15f) + 10f));
            computer.MoveMouse(mouseAt);
            if (moving < 1f) return;
            moving = -1f;
            if (movesLeft == 0) clicking = 0f;
        }

        // Switched off half way: everything is put back at once.
        private void OnDisable()
        {
            if (!Active) return;
            Failure = "Disabled";
            left.arm.Fingers?.Restore();
            right.arm.Fingers?.Restore();
            PutBack();
            if (sitting) sitting.Carry(ride.Home);
            Finish();
        }
    }
}
