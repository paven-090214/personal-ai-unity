using System;
using System.Collections.Generic;
using PersonalAI.Interactions;
using UnityEngine;

namespace PersonalAI.Character
{
    public enum BookStage { Shut, Opening, Open, Turning, Shutting }

    // Both hands and the book on the lap while Kei reads. The book is moved, and the hands follow the part of it that they hold:
    // an edge, a cover that swings over, or the tip of a leaf. HandMotion lends the arms for that and gets them back with the shut
    // book lying as it is carried on the lap.
    // It is one story told frame by frame. When she has to stop, the story goes on with shutting the book from wherever it is.
    internal sealed class BookHands
    {
        // The lower edge of the open book is just above the thighs, this far from hip to knee, and the book is raised towards her face by
        // this angle. Lower or nearer she has to bow her head so far that her hair hides her face.
        private const float RestAt = 1f, OffLap = 0.015f, Raised = 55f;
        // Seconds.
        private const float JoinTime = 0.7f, StrokeTime = 0.45f, RegripTime = 0.45f, TakeTime = 0.5f, OpenTime = 2f, HoldTime = 0.8f, LeafTime = 1f, ShutTime = 1.8f, LeaveTime = 0.7f;
        // Metres. How far the hand is outside the edge that it holds, on a closed book and on an open one, how far below the middle
        // of the page, and by how many degrees the fingers point up the page.
        private const float Outside = 0.04f, OutsideOpen = 0.02f, Below = -0.035f, Upwards = 45f, OutsideCover = 0.026f, OutsideLeaf = 0.048f, BelowLeaf = -0.045f;
        // The pad of the thumb lies this far inside the edge.
        private const float ThumbInside = 0.018f;
        // The palm lies this far above the plane below the thing, so that the fingers have room under it.
        private const float Under = 0.0045f;
        // The hand is bent at the knuckles by so many degrees: more round the side of an open book, with the wrist towards her.
        // Stroking over a page it lies on it from the other side, with the wrist a little off the paper.
        private const float Slope = 25f, SlopeOpen = 50f, SlopeLeaf = 40f, SlopeFlat = -6f, UnderFlat = -0.014f;
        private const float Reading = 9f;
        // How far the cover opens for the fingers.
        private const float Ajar = 0.07f;
        // A hand that brings a cover or a leaf over to the other side turns on it, until its fingers point up the page and at last away
        // from the spine, as far as an arm that reaches across can do that. It ends this far in from the edge.
        private const float Over = 125f, OverCover = 0.1f, OverLeaf = 0.085f;
        // How far a hand draws back from what it held, and how far off it comes in to take something, in metres.
        private const float Clear = 0.05f;
        // Shut, the book is turned and opened further towards the knees, so that its corners have this much room before the hips, but its
        // middle stays on this share of the thighs.
        private const float Room = 0.1f, Furthest = 0.82f;

        // One movement of a hand into the next. The place is asked for in every frame, because the book moves as well.
        private sealed class Way
        {
            public Way before;
            public Func<Held> to;
            public Quaternion[] fingers;
            // In which it gets there, and how far it goes round on the way, seen from the body.
            public float time, gone;
            public Vector3 round;
            // Whether it lets go of something first, and whether it takes something at the end.
            public bool frees, takes;
            // Whether the palm turns from one side of the pages to the other. It does that with the thumb up.
            public bool turns;
        }

        // The palm in the world, which way the elbow points, seen from the body, and how much of it is not the clip.
        public struct Held
        {
            public Pose palm;
            public Vector3 pole;
            public float own;
            // The way on which the hand comes off what it holds.
            public Vector3 off;
        }

        private sealed class Side
        {
            public Arm arm;
            public Way way;
            // As the clip has the arm in this frame.
            public Held clip;
            public readonly Quaternion[] resting = new Quaternion[15], shown = new Quaternion[15];
            // The hand on the edge of the shut book, on its half of the open one, on the front cover, on a leaf, and flat.
            public Quaternion[] edge, half, front, leaf, flat;
        }

        // A flat thing that reaches from its foot to one side.
        private sealed class Slab : ISolid
        {
            private readonly float from, to, height;
            public Vector3 Size { get; }
            public Slab(float from, float to, float thick, float height)
            {
                this.from = Mathf.Min(from, to);
                this.to = Mathf.Max(from, to);
                this.height = height;
                Size = new Vector3(this.to - this.from, thick, height);
            }
            public float Distance(Vector3 point)
            {
                var away = new Vector3(Mathf.Max(from - point.x, point.x - to), Mathf.Max(-point.y, point.y - Size.y), Mathf.Abs(point.z) - height * 0.5f);
                return Mathf.Min(Mathf.Max(away.x, away.y, away.z), 0f) + Vector3.Max(away, Vector3.zero).magnitude;
            }
            public bool Opening(Vector3 a, Vector3 b) => false;
        }

        private readonly Side left, right;
        private readonly Transform body;
        private readonly Transform[] legs;
        private readonly float thigh;
        private Side main, other;
        private Book book;
        private IEnumerator<float> story;
        private bool shut, leafAsked;
        // By how many degrees the shut book is still turned on the lap, and the hands at its sides with it.
        private float turn, stroke, apart;
        // How far the book is open, how far it is lifted off the lap and then raised towards her face, and the leaf.
        private float open, lift, raise, turning;
        // How far the shut book has been pushed towards the knees, as a share, and by what, seen from the body.
        private float pushed;
        private Vector3 push;
        private float readFor;
        // The open book as it was held last while she sat, seen from the body, and the book in this frame.
        private Pose raised, flat, spine, low;
        // The hips and a shoulder at that time, seen from the body.
        private Vector3 satHip, satShoulder;
        // The shut book in this frame, and the hand that carries it.
        private Pose foot;
        private Held carried;

        public BookStage Stage { get; private set; }
        public bool Active => Stage != BookStage.Shut;
        // The book has been turned on the lap. From now on it is held by the edge that lies at her side then.
        public bool Turned { get; private set; }
        public bool LeafAsked => leafAsked;
        // The thing is still a book that opens.
        public bool Lasts => book && book.Ready;

        public BookHands(Arm left, Arm right, Transform body, Transform[] legs, float thigh)
        {
            this.left = new Side { arm = left };
            this.right = new Side { arm = right };
            this.body = body;
            this.legs = legs;
            this.thigh = thigh;
        }

        // Turned: by how many degrees the shut book has to be turned until she can read it.
        public void Begin(Book what, bool leftHand, float turned)
        {
            book = what;
            main = leftHand ? left : right;
            other = leftHand ? right : left;
            shut = leafAsked = Turned = false;
            turn = 0f;
            stroke = apart = open = lift = raise = pushed = 0f;
            turning = -1f;
            raised = flat = default;
            Stage = BookStage.Opening;
            Fit(left);
            Fit(right);
            main.way = new Way { to = () => SideOf(main), fingers = main.edge, gone = 1f, time = 1f };
            // Until its fingers are worked out it is the carrying hand.
            main.arm.Fingers.Copy(main.shown);
            main.way.fingers = main.arm.Fingers.Carrying;
            other.way = new Way { to = () => other.clip, gone = 1f, time = 1f };
            story = Tell(turned);
        }

        public bool TurnLeaf()
        {
            if (Stage != BookStage.Open || leafAsked || !book.HasNext) return false;
            leafAsked = true;
            return true;
        }

        public void Shut() => shut = true;

        // It is held that way now.
        public void Settle()
        {
            Turned = false;
            turn = 0f;
        }

        // Lets go of everything at once.
        public void Drop()
        {
            story = null;
            Stage = BookStage.Shut;
            if (book) book.Shut();
        }

        private void Fit(Side side)
        {
            float w = book.Size.x, h = book.Size.z, sign = side.arm.Side;
            bool leftSide = side.arm.Left;
            var fingers = side.arm.Fingers;
            Quaternion[] On(ISolid thing, float edge, float thick, float outside, float z, float upwards, float slope) =>
                fingers.Lie(thing, Palm(sign, edge, outside, z, upwards, slope).See(Pose.identity), Thumb(sign, edge, thick, outside, z, upwards));
            side.edge = On(new Slab(-w * 0.5f, w * 0.5f, book.Size.y, h), w * 0.5f, book.Size.y, Outside, 0f, 0f, Slope);
            side.half = On(new Slab(0f, sign * w, book.Thickness(leftSide), h), w, book.Thickness(leftSide), OutsideOpen, Below, Upwards, SlopeOpen);
            side.flat = fingers.Flat();
            if (leftSide) return;
            side.front = On(new Slab(0f, sign * w, book.Thickness(true), h), w, book.Thickness(true), OutsideCover, BelowLeaf, Upwards, SlopeLeaf);
            side.leaf = On(new Slab(0f, -sign * w, 0.0006f, h), 0f, 0.0006f, OutsideLeaf, BelowLeaf, Upwards, SlopeLeaf);
        }

        // After a leaf there are more pages under one thumb and fewer under the other. The fingers lie under the covers and stay.
        private void FitThumb(Side side)
        {
            float w = book.Size.x, sign = side.arm.Side;
            side.arm.Fingers.LieThumb(Palm(sign, w, OutsideOpen, Below, Upwards, SlopeOpen).See(Pose.identity),
                Thumb(sign, w, book.Thickness(side.arm.Left), OutsideOpen, Below, Upwards), side.half);
        }

        // The palm that holds a flat thing by its edge, with the fingers under it. Seen from its foot, with the edge at that distance on
        // the hand's own side.
        private static Pose Palm(float sign, float edge, float outside, float z, float upwards, float slope, float under = Under)
        {
            var fingers = Quaternion.Euler(0f, sign * upwards, 0f) * new Vector3(-sign, 0f, 0f);
            var flat = new Pose(new Vector3(sign * (edge + outside), under, z), Quaternion.LookRotation(fingers, Vector3.down));
            return ReachPath.Sloped(flat, slope, GripKind.Edge);
        }

        private static Pose Thumb(float sign, float edge, float thick, float outside, float z, float upwards)
        {
            return new Pose(new Vector3(sign * (edge - ThumbInside), thick, z + (outside + ThumbInside) * Mathf.Tan(upwards * Mathf.Deg2Rad)), Quaternion.identity);
        }

        // --- Where the hands go. ---

        private Vector3 Near(Side side) => new Vector3(side.arm.Side * 0.55f, -1f, -0.35f).normalized;
        private Vector3 Crossing(Side side) => new Vector3(side.arm.Side * 0.7f, -0.75f, -0.25f).normalized;

        // At the side of the shut book, which may be turned under the hands.
        private Held SideOf(Side side)
        {
            var up = foot.rotation * Vector3.up;
            // Across from the hand that carries it. The further the book is lifted, the more the fingers point up the page, because the
            // arms come from below then.
            var across = Vector3.ProjectOnPlane(side == main ? carried.palm.position - foot.position : foot.position - carried.palm.position, up).normalized;
            var frame = new Pose(foot.position, Quaternion.LookRotation(Vector3.Cross(across * side.arm.Side, up), up));
            var hand = new Held { palm = frame.In(Palm(side.arm.Side, Reach(across, 0f), Outside, 0f, Upwards * lift, Slope)), pole = Near(side), own = 1f };
            if (side == main)
            {
                hand.palm = new Pose(Vector3.Lerp(carried.palm.position, hand.palm.position, lift), Quaternion.Slerp(carried.palm.rotation, hand.palm.rotation, lift));
                hand.pole = Vector3.Slerp(carried.pole, hand.pole, lift);
                hand.own = Mathf.Lerp(carried.own, 1f, lift);
            }
            // The next edge is nearer or further than the one before, and on the way to it the hand goes round the corner.
            var out1 = Vector3.ProjectOnPlane(hand.palm.position - foot.position, up).normalized;
            var spin = Quaternion.AngleAxis(stroke, up);
            hand.palm.position += out1 * (apart + Reach(spin * out1, turn) - Reach(out1, 0f));
            hand.palm = new Pose(foot.position + spin * (hand.palm.position - foot.position), spin * hand.palm.rotation);
            hand.off = spin * out1;
            if (lift <= 0f) return hand;
            // The shut book is lifted off the lap with the hand on it.
            hand.palm = spine.In(low.See(hand.palm));
            hand.off = spine.rotation * Quaternion.Inverse(low.rotation) * hand.off;
            return hand;
        }

        // Her hands rest below the book. They go round it at the side.
        private static Vector3 Beside(Side side) => new Vector3(side.arm.Side * 0.08f, 0.02f, 0f);

        // How far the shut book reaches in that direction when it is turned by so many degrees.
        private float Reach(Vector3 way, float turned)
        {
            var up = foot.rotation * Vector3.up;
            return book.Item.Extent(Quaternion.Inverse(Quaternion.AngleAxis(turned - turn, up) * foot.rotation) * way);
        }

        private Held Half(Side side) => On(side, spine.In(book.Half(side.arm.Left, open)), Palm(side.arm.Side, book.Size.x, OutsideOpen, Below, Upwards, SlopeOpen), side.arm.Side, 0f);

        // The hand that swings the front over from the inside, or a leaf, or shuts the book with the left half from the outside.
        private Held Front(Side side)
        {
            float share = Mathf.SmoothStep(0f, 1f, open / 0.7f);
            return On(side, spine.In(book.Front(open)), Inwards(side, book.Size.x, OutsideCover, OverCover, share), side.arm.Side, share);
        }

        private Held Leaf(Side side)
        {
            // Once it has been turned the hand leaves from where it lies.
            float gone = turning < 0f ? 1f : turning, share = Mathf.SmoothStep(0f, 1f, (gone - 0.1f) / 0.65f);
            return On(side, spine.In(book.LeafEdge(gone)), Inwards(side, 0f, OutsideLeaf, OverLeaf, share), side.arm.Side, share);
        }

        private Held Back(Side side)
        {
            float share = Mathf.SmoothStep(0f, 1f, (0.95f - open) / 0.7f);
            var palm = Palm(side.arm.Side, book.Size.x, Mathf.Lerp(OutsideOpen, -OverCover, share), Below, Mathf.Lerp(Upwards, Over, share), Mathf.Lerp(SlopeOpen, SlopeFlat, share), Mathf.Lerp(Under, UnderFlat, share));
            return On(side, spine.In(book.Half(side.arm.Left, open)), palm, side.arm.Side, share);
        }

        // A hand on a part of the book. Over: how far it has come from holding the edge to lying flat on it.
        private Held On(Side side, Pose part, Pose palm, float outwards, float over) => new Held
        {
            palm = part.In(palm),
            pole = Vector3.Slerp(Near(side), Crossing(side), over),
            own = 1f,
            off = part.rotation * Vector3.Slerp(new Vector3(outwards, 0f, 0f), Vector3.down, over)
        };

        // From holding the edge to lying flat further in.
        private static Pose Inwards(Side side, float edge, float outside, float far, float share)
        {
            return Palm(side.arm.Side, edge, Mathf.Lerp(outside, -far, share), BelowLeaf, Mathf.Lerp(Upwards, Over, share), Mathf.Lerp(SlopeLeaf, SlopeFlat, share), Mathf.Lerp(Under, UnderFlat, share));
        }

        private static void Go(Side side, Func<Held> to, Quaternion[] fingers, float time, bool frees = false, bool takes = false, bool turns = false, Vector3 round = default)
        {
            side.way = new Way { before = side.way, to = to, fingers = fingers, time = time, frees = frees, takes = takes, turns = turns, round = round };
        }

        // Only the fingers change, and the hand stays where it is.
        private static void Change(Side side, Quaternion[] fingers, float time) => Go(side, side.way.to, fingers, time);

        // --- The story. Every step says how many seconds pass until the next one. ---

        private IEnumerator<float> Tell(float turned)
        {
            // The other hand comes to the book.
            Go(other, () => SideOf(other), other.edge, JoinTime, false, true, false, Beside(other));
            // Meanwhile the book goes to where there is room to turn it.
            for (float t = 0f; t < JoinTime; t += Time.deltaTime)
            {
                pushed = Ease(t / JoinTime);
                yield return 0f;
            }
            pushed = 1f;
            foreach (float _ in TurnRound(turned)) yield return 0f;
            Turned = true;
            yield return 0f;
            Change(main, main.edge, 0.2f);
            if (!shut)
                foreach (float _ in OpenUp()) yield return 0f;
            float waited = 0f;
            while (!shut)
            {
                if (waited < HoldTime)
                {
                    waited += Time.deltaTime;
                    yield return 0f;
                    continue;
                }
                Stage = BookStage.Open;
                readFor += Time.deltaTime;
                if (leafAsked)
                {
                    Stage = BookStage.Turning;
                    foreach (float _ in TurnOver()) yield return 0f;
                    leafAsked = false;
                    Stage = BookStage.Open;
                }
                yield return 0f;
            }
            Stage = BookStage.Shutting;
            foreach (float _ in ShutUp()) yield return 0f;
            Stage = BookStage.Shut;
        }

        // The book on the lap is turned until she can read it: both hands push its sides round, reach back and push again.
        private IEnumerable<float> TurnRound(float turned)
        {
            if (Mathf.Abs(turned) < 1f) yield break;
            int again = Mathf.CeilToInt(Mathf.Abs(turned) / 91f);
            float part = turned / (2f * again), done = 0f;
            for (int i = 0; i <= again; i++)
            {
                float from = i == 0 ? 0f : -part, to = i == again ? 0f : part, time = StrokeTime * (i == 0 || i == again ? 1f : 1.6f);
                for (float t = 0f; t < 1f;)
                {
                    t = Mathf.Min(1f, t + Time.deltaTime / time);
                    stroke = Mathf.Lerp(from, to, Ease(t));
                    turn = done + stroke - from;
                    yield return 0f;
                }
                done += to - from;
                if (i == again) break;
                for (float t = 0f; t < 1f;)
                {
                    t = Mathf.Min(1f, t + Time.deltaTime / RegripTime);
                    stroke = Mathf.Lerp(part, -part, Ease(t));
                    apart = 0.03f * 4f * t * (1f - t);
                    yield return 0f;
                }
            }
            stroke = apart = 0f;
        }

        private IEnumerable<float> OpenUp()
        {
            // The right hand gets its fingers between the pages.
            Go(right, () => Front(right), right.front, TakeTime, true, true);
            for (float t = 0f; t < TakeTime * 0.95f; t += Time.deltaTime)
            {
                // The cover comes up a little for them.
                open = Ajar * Ease((t / TakeTime - 0.4f) / 0.5f);
                yield return 0f;
            }
            float ajar = open;
            bool met = false, back = false, over = false;
            for (float t = 0f; t < 1f && !shut;)
            {
                t = Mathf.Min(1f, t + Time.deltaTime / OpenTime);
                // It is lifted first and opened while it lies level over the knees. Anywhere else the front cover would come up right
                // before her chest or her face.
                lift = Ease(t / 0.35f);
                open = Mathf.Lerp(ajar, 1f, Ease((t - 0.15f) / 0.65f));
                raise = Ease((t - 0.55f) / 0.45f);
                // The left hand waits for the front cover where that comes down.
                if (!met && open > 0.6f)
                {
                    met = true;
                    Go(left, () => Half(left), left.half, OpenTime * 0.32f, true, true);
                }
                if (!over && open > 0.1f)
                {
                    over = true;
                    Change(right, right.flat, 0.3f);
                }
                if (!back && open > 0.9f)
                {
                    back = true;
                    Go(right, () => Half(right), right.half, HoldTime, true, true, true, Vector3.up * 0.07f);
                }
                yield return 0f;
            }
        }

        private IEnumerable<float> TurnOver()
        {
            Go(right, () => Leaf(right), right.leaf, 0.5f, true, true);
            for (float t = 0f; t < 0.5f; t += Time.deltaTime)
            {
                // The edge of the leaf comes up while the fingers get under it.
                turning = 0.2f * Ease((t - 0.15f) / 0.35f);
                yield return 0f;
            }
            bool over = false, back = false;
            float begin = turning;
            for (float t = 0f; t < 1f;)
            {
                t = Mathf.Min(1f, t + Time.deltaTime / LeafTime);
                turning = Mathf.Lerp(begin, 1f, Ease(t * 0.96f + 0.04f));
                if (!over && turning > 0.3f)
                {
                    over = true;
                    Change(right, right.flat, 0.25f);
                }
                if (!back && turning > 0.82f)
                {
                    back = true;
                    Go(right, () => Half(right), right.half, HoldTime, true, true, true, Vector3.up * 0.07f);
                }
                yield return 0f;
            }
            turning = -1f;
            book.Next();
            FitThumb(left);
            FitThumb(right);
            readFor = 0f;
            for (float t = 0f; t < HoldTime * 0.7f; t += Time.deltaTime) yield return 0f;
        }

        private IEnumerable<float> ShutUp()
        {
            // The left hand brings its side over. The right one keeps the book from below and takes the thumb out in time.
            float begin = open;
            if (begin > 0f || lift > 0f)
            {
                float from = raise, off = lift;
                bool under = false, over = false, back = false;
                Go(right, () => Half(right), right.half, 0.3f);
                Go(left, () => Back(left), left.half, 0.3f);
                for (float t = 0f; t < 1f;)
                {
                    t = Mathf.Min(1f, t + Time.deltaTime / (ShutTime * Mathf.Lerp(0.5f, 1f, begin)));
                    raise = from * (1f - Ease(t / 0.45f));
                    open = begin * (1f - Ease((t - 0.2f) / 0.6f));
                    lift = off * (1f - Ease((t - 0.65f) / 0.35f));
                    if (!under && t > 0.55f)
                    {
                        under = true;
                        Go(right, () => SideOf(right), right == main ? right.arm.Fingers.Carrying : right.edge, 0.6f);
                    }
                    if (!over && open < 0.93f)
                    {
                        over = true;
                        Change(left, left.flat, 0.25f);
                    }
                    if (!back && open < 0.06f)
                    {
                        back = true;
                        Go(left, () => SideOf(left), left == main ? left.arm.Fingers.Carrying : left.edge, 0.8f, true, true, true, Vector3.up * 0.07f);
                    }
                    yield return 0f;
                }
            }
            open = lift = raise = 0f;
            Change(main, main.arm.Fingers.Carrying, 0.35f);
            // Both hands draw it back to where it is carried.
            float far = pushed;
            for (float t = 0f; t < 0.6f; t += Time.deltaTime)
            {
                pushed = far * (1f - Ease(t / 0.6f));
                yield return 0f;
            }
            pushed = 0f;
            Go(other, () => other.clip, null, LeaveTime, true, false, false, Beside(other));
            for (float t = 0f; t < LeaveTime; t += Time.deltaTime) yield return 0f;
        }

        // --- Every frame. ---

        // Goes on with the story. Before the book's place on the lap is asked for, because that may change with it.
        public void Advance()
        {
            if (story == null || story.MoveNext()) return;
            Stage = BookStage.Shut;
            story = null;
        }

        // Brings the book and the hands where they belong. Carry: the hand with the shut book, as it is carried in this frame.
        public void Place(Held carry, Pose shutFoot, bool seated)
        {
            left.arm.Fingers.Work(false);
            right.arm.Fingers.Work(false);
            carried = carry;
            foot = shutFoot;
            if (seated) push = Quaternion.Inverse(body.rotation) * Push();
            var away = body.rotation * push * pushed;
            foot.position += away;
            carried.palm.position += away;
            var up = foot.rotation * Vector3.up;
            foot.rotation = Quaternion.AngleAxis(turn, up) * foot.rotation;
            var here = new Pose(body.position, body.rotation);
            if (seated || raised.rotation.w == 0f && raised.rotation.x == 0f) 
            {
                raised = here.See(Raise());
                flat = here.See(Flat());
                satHip = Seen(Hip);
                satShoulder = Seen(other.arm.Upper.position);
            }
            low = book.Shut(foot);
            Pose level = here.In(flat), high = here.In(raised);
            if (!seated)
            {
                // She gets up with the book in her hands. It goes along with her shoulders, or her arms would be too short for it, and
                // while she bows for that it does not go down into her legs.
                Vector3 hip = Seen(Hip) - satHip, shoulder = Seen(other.arm.Upper.position) - satShoulder;
                var along = body.rotation * new Vector3(0f, Mathf.Max(hip.y, shoulder.y), shoulder.z);
                level.position += along;
                high.position += along;
            }
            spine = new Pose(Vector3.Lerp(Vector3.Lerp(low.position, level.position, lift), high.position, raise),
                Quaternion.Slerp(Quaternion.Slerp(low.rotation, level.rotation, lift), high.rotation, raise));
            // Shut, its middle is before her, and open, its spine.
            spine.position += body.right * Vector3.Dot(Vector3.Lerp(low.position, high.position, open) - spine.position, body.right);
            book.Show(spine, open, turning);
            Move(left);
            Move(right);
        }

        private Vector3 Hip => (legs[0].position + legs[2].position) * 0.5f;
        private Vector3 Seen(Vector3 point) => Quaternion.Inverse(body.rotation) * (point - body.position);

        // The way along the thighs to where the shut book can be turned.
        private Vector3 Push()
        {
            Vector3 hip = Hip, knee = (legs[1].position + legs[3].position) * 0.5f;
            var along = Vector3.ProjectOnPlane(knee - hip, body.right);
            float corner = new Vector2(book.Size.x, book.Size.z).magnitude * 0.5f, now = Vector3.Dot(foot.position - hip, along.normalized);
            return along.normalized * Mathf.Max(0f, Mathf.Min(corner + Room, along.magnitude * Furthest) - now);
        }

        // The open book on the thighs.
        private Pose Raise()
        {
            Vector3 hip = Hip, knee = (legs[1].position + legs[3].position) * 0.5f;
            var up = Vector3.Cross((knee - hip).normalized, body.right).normalized;
            var rest = Vector3.Lerp(hip, knee, RestAt) + up * (thigh + OffLap);
            float angle = Raised * Mathf.Deg2Rad;
            var top = body.forward * Mathf.Cos(angle) + Vector3.up * Mathf.Sin(angle);
            rest += body.right * Vector3.Dot(body.position - rest, body.right);
            return new Pose(rest + top * (book.Size.z * 0.5f), Quaternion.LookRotation(top, Vector3.Cross(top, body.right)));
        }

        // The book level over the knees, where it is opened and shut.
        private Pose Flat()
        {
            var place = (legs[1].position + legs[3].position) * 0.5f + Vector3.up * (thigh + OffLap);
            place += body.right * Vector3.Dot(body.position - place, body.right);
            return new Pose(place, Quaternion.LookRotation(body.forward, Vector3.up));
        }

        private void Move(Side side)
        {
            var arm = side.arm;
            arm.Fingers.Copy(side.resting);
            side.clip = new Held { palm = arm.Palm, pole = Quaternion.Inverse(body.rotation) * Limb.Pole(arm.Upper, arm.Lower, arm.Hand).normalized };
            var hand = At(side, side.way);
            if (hand.own <= 0f) return;
            arm.Reach(hand.palm, body.rotation * hand.pole, hand.own);
            arm.Fingers.Set(side.shown);
        }

        // Where a hand is on its way, with its fingers.
        private Held At(Side side, Way way)
        {
            way.gone = Mathf.Min(1f, way.gone + Time.deltaTime / Mathf.Max(0.01f, way.time));
            var goal = way.to();
            var bent = way.fingers ?? side.resting;
            if (way.gone >= 1f || way.before == null)
            {
                way.before = null;
                Array.Copy(bent, side.shown, bent.Length);
                return goal;
            }
            var from = At(side, way.before);
            // It draws back from what it held before it goes anywhere else, and comes to the next thing from outside.
            float begin = way.frees ? 0.2f : 0f, end = way.takes ? 0.75f : 1f, t = Ease((way.gone - begin) / (end - begin));
            if (way.frees) from.palm.position += from.off * (Clear * Ease(way.gone / 0.35f));
            if (way.takes) goal.palm.position += goal.off * (Clear * (1f - Ease((way.gone - 0.55f) / 0.45f)));
            float closing = way.takes ? Ease((way.gone - 0.45f) / 0.55f) : t;
            for (int i = 0; i < bent.Length; i++) side.shown[i] = Quaternion.Slerp(side.shown[i], bent[i], closing);
            var turned = Quaternion.Slerp(from.palm.rotation, goal.palm.rotation, t);
            if (way.turns)
            {
                var between = Quaternion.LookRotation(spine.rotation * Vector3.forward, spine.rotation * Vector3.right * side.arm.Side);
                turned = Quaternion.Slerp(Quaternion.Slerp(from.palm.rotation, between, t), Quaternion.Slerp(between, goal.palm.rotation, t), t);
            }
            return new Held
            {
                palm = new Pose(Vector3.Lerp(from.palm.position, goal.palm.position, t) + body.rotation * way.round * (4f * t * (1f - t)), turned),
                pole = Vector3.Slerp(from.pole, goal.pole, t),
                own = Mathf.Lerp(from.own, goal.own, t),
                off = Vector3.Slerp(from.off, goal.off, t)
            };
        }

        private static float Ease(float time)
        {
            float t = Mathf.Clamp01(time);
            return t * t * t * (t * (6f * t - 15f) + 10f);
        }

        // What the eyes are on: where the open book is or is going to be while it is opened and shut, then the lines of the left page
        // and after them those of the right one. They stay on the last line until the leaf is turned.
        public Vector3 Sight
        {
            get
            {
                // The shut one lies so near that she cannot bow her head far enough, and it would be in the way of the cover.
                if (Stage != BookStage.Open && Stage != BookStage.Turning) return body.position + body.rotation * (raised.position + raised.rotation * Vector3.forward * (book.Size.z * 0.3f));
                float line = Mathf.Clamp(readFor / Reading, 0f, 1.999f);
                return spine.position + spine.rotation * book.Point(line < 1f, 0.5f, Mathf.Lerp(0.88f, 0.12f, line - Mathf.Floor(line)));
            }
        }
    }
}
