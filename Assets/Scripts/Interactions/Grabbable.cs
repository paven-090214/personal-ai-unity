using System;
using System.Collections.Generic;
using UnityEngine;

namespace PersonalAI.Interactions
{
    public enum GrabState { Available, Reserved, Held }
    // Upright things are carried level in front of the body. Others may hang from the hand beside the leg.
    public enum CarryStyle { Upright, Hanging }
    [Flags] public enum GripHand { Right = 1, Left = 2, Either = 3 }

    // Round: the fingers go round it. Edge: they go under the edge of something flat, and the thumb lies on top.
    // Handle: they go through the opening of a handle. Another kind needs its way in, in ReachPath, and what counts as held, in Fingers.
    public enum GripKind { Round, Edge, Handle }

    // One way to take hold of it.
    [Serializable]
    public struct Grip
    {
        public GripKind kind;
        [Tooltip("Where the palm is. Z is the way the fingers point, Y the back of the hand.")] public Transform palm;
        [Tooltip("Where the pad of the thumb lies, with Y away from the surface. Empty: across from the fingers.")] public Transform thumb;
        public GripHand hand;
        [Range(0f, 180f), Tooltip("How far the hand can be turned to either side round something upright. 180: from everywhere.")] public float spread;
        [Tooltip("What it is turned round. Empty: the middle of the thing.")] public Transform middle;
        [Range(0f, 75f), Tooltip("How far the hand may slope down towards the fingers, for an arm that comes from above.")] public float slope;
        [Range(0f, 15f), Tooltip("Degrees by which the near edge comes up, so that something fits below a thing that lies flat.")] public float tilt;
        [Range(0f, 0.1f), Tooltip("How far the hand slides into place at the end: under an edge or through a handle, in metres.")] public float slide;
        [Tooltip("Where the other hand helps. Empty: one hand is enough.")] public Transform helper;
    }

    // Something thin that sticks out, such as a handle: a round bar along these points, seen from the foot. Its two ends are on
    // the thing, and what lies between is open.
    [Serializable]
    public struct Bar
    {
        public Vector3[] points;
        [Min(0.001f)] public float radius;
    }

    // What the fingers can feel. All places are seen from its foot.
    public interface ISolid
    {
        Vector3 Size { get; }
        // Metres from the surface to a point. Negative inside.
        float Distance(Vector3 point);
        bool Opening(Vector3 from, Vector3 to);
    }

    // Something Kei can pick up and put down elsewhere. It says where it can be held, not how Kei moves.
    // All places are children, so they move with it.
    public sealed class Grabbable : SceneObject, ISolid
    {
        private static readonly List<Grabbable> things = new List<Grabbable>();
        public static new IReadOnlyList<Grabbable> All => things;

        [SerializeField, Tooltip("Middle of the underside, with Y up while it rests.")] private Transform foot;
        [SerializeField, Tooltip("Width, height and depth above the foot, in metres.")] private Vector3 size;
        [SerializeField, Tooltip("A cylinder as wide as its size. Otherwise a box.")] private bool round;
        [SerializeField] private Bar[] bars = Array.Empty<Bar>();
        [SerializeField] private CarryStyle carry;
        [SerializeField] private Grip[] grips = Array.Empty<Grip>();
        // How near something carried comes to other things before it moves aside, and the overlap in height at which it does so fully.
        private const float Room = 0.08f, Overlapping = 0.02f;
        // Where the object itself is, seen from its foot.
        private Pose own;
        private object user;
        private readonly List<Collider> solid = new List<Collider>();

        public Vector3 Size => size;
        public bool Round => round;
        public CarryStyle Carry => carry;
        public IReadOnlyList<Grip> Grips => grips;
        public GrabState State { get; private set; }
        public Pose Foot => new Pose(foot.position, foot.rotation);
        public override Vector3 SightPoint => foot ? foot.position + foot.up * (size.y * 0.5f) : base.SightPoint;

        protected override string Problem
        {
            get
            {
                if (!foot) return "it has no foot to stand on";
                if (Mathf.Min(size.x, size.y, size.z) <= 0f) return "it has no size";
                if (grips.Length == 0) return "it has no grip";
                foreach (var grip in grips)
                    if (!grip.palm || (grip.hand & GripHand.Either) == 0) return "one of its grips has no place or no hand";
                return null;
            }
        }

        public static new Grabbable Find(string id) => SceneObject.Find(id) as Grabbable;

        protected override void OnEnable()
        {
            base.OnEnable();
            if (SceneObject.Find(Id) != this) return;
            things.Add(this);
            var back = Quaternion.Inverse(foot.rotation);
            own = new Pose(back * (transform.position - foot.position), back * transform.rotation);
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            things.Remove(this);
        }

        // Puts it where its foot has this pose.
        public void MoveTo(Pose place)
        {
            transform.SetPositionAndRotation(place.position + place.rotation * own.position, place.rotation * own.rotation);
        }

        // Metres from the surface to a point given from the foot. Negative inside.
        public float Distance(Vector3 point)
        {
            point.y -= size.y * 0.5f;
            // Something round has only two directions, outwards and up.
            float across = round ? new Vector2(point.x, point.z).magnitude : Mathf.Abs(point.x);
            var away = new Vector3(across - size.x * 0.5f, Mathf.Abs(point.y) - size.y * 0.5f, round ? -size.x : Mathf.Abs(point.z) - size.z * 0.5f);
            float nearest = Mathf.Min(Mathf.Max(away.x, away.y, away.z), 0f) + Vector3.Max(away, Vector3.zero).magnitude;
            point.y += size.y * 0.5f;
            foreach (var bar in bars)
                for (int i = 1; i < bar.points.Length; i++)
                {
                    Vector3 from = bar.points[i - 1], way = bar.points[i] - from;
                    float along = Mathf.Clamp01(Vector3.Dot(point - from, way) / way.sqrMagnitude);
                    nearest = Mathf.Min(nearest, (from + way * along - point).magnitude - bar.radius);
                }
            return nearest;
        }

        // Whether the line between two points, given from the foot, goes through the opening of a handle.
        public bool Opening(Vector3 from, Vector3 to)
        {
            foreach (var bar in bars)
            {
                var points = bar.points;
                if (points.Length < 3) continue;
                var normal = Vector3.zero;
                for (int i = 0; i < points.Length; i++) normal += Vector3.Cross(points[i] - points[0], points[(i + 1) % points.Length] - points[0]);
                float before = Vector3.Dot(from - points[0], normal), after = Vector3.Dot(to - points[0], normal);
                if (before * after >= 0f) continue;
                var cross = Vector3.Lerp(from, to, before / (before - after));
                // Inside when it is seen all the way round.
                float round = 0f;
                for (int i = 0; i < points.Length; i++) round += Vector3.SignedAngle(points[i] - cross, points[(i + 1) % points.Length] - cross, normal);
                if (Mathf.Abs(round) > 180f) return true;
            }
            return false;
        }

        // Half the length of its body along a level direction given from the foot.
        public float Extent(Vector3 direction)
        {
            return round ? size.x * 0.5f : Mathf.Abs(direction.x) * size.x * 0.5f + Mathf.Abs(direction.z) * size.z * 0.5f;
        }

        // How far it reaches in that direction with its handles.
        public float Reach(Vector3 direction)
        {
            float far = Extent(direction);
            foreach (var bar in bars)
                foreach (var point in bar.points) far = Mathf.Max(far, point.x * direction.x + point.z * direction.z + bar.radius);
            return far;
        }

        // Whether something reaches out of its body, so that it matters which way it is turned even when it is round.
        public bool Protrudes => bars.Length > 0;

        // Whether what reaches out of it touches something solid when its foot is there.
        internal bool ProtrudesInto(Pose there, System.Func<Collider, bool> matters)
        {
            foreach (var bar in bars)
                for (int i = 1; i < bar.points.Length; i++)
                {
                    int count = Physics.OverlapCapsuleNonAlloc(there.position + there.rotation * bar.points[i - 1], there.position + there.rotation * bar.points[i], bar.radius, touched,
                        Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                    for (int j = 0; j < count; j++)
                        if (matters(touched[j])) return true;
                }
            return false;
        }

        private static readonly Collider[] touched = new Collider[16];

        // The room between it, with its foot there, and another thing at the same height. Way leads away from that thing.
        public float Gap(Grabbable other, Pose there, out Vector3 way)
        {
            way = Vector3.zero;
            var its = other.Foot;
            if (Mathf.Min(there.position.y + size.y, its.position.y + other.size.y) <= Mathf.Max(there.position.y, its.position.y)) return float.PositiveInfinity;
            const float d = 0.001f;
            var point = Quaternion.Inverse(its.rotation) * (there.position - its.position);
            point.y = other.size.y * 0.5f;
            float far = other.Distance(point);
            way = new Vector3(other.Distance(point + Vector3.right * d) - far, 0f, other.Distance(point + Vector3.forward * d) - far).normalized;
            way = its.rotation * way;
            return far - Reach(Quaternion.Inverse(there.rotation) * -way);
        }

        // How far it has to move aside there to pass the other things. It keeps less room from those that stand close to its places.
        public Vector3 Aside(Pose there, params Pose[] places)
        {
            var aside = Vector3.zero;
            foreach (var other in things)
            {
                if (other == this || other.State == GrabState.Held) continue;
                float gap = Gap(other, there, out var way), room = Room;
                if (gap >= room) continue;
                foreach (var place in places) room = Mathf.Min(room, Gap(other, place, out _));
                if (gap >= room || room < 0.001f) continue;
                float lower = Mathf.Min(there.position.y + size.y, other.foot.position.y + other.size.y) - Mathf.Max(there.position.y, other.foot.position.y);
                // It begins gently, and leaves room even when the straight way would lead through the edge of the other thing.
                float less = Mathf.Min(room - gap, 2f * room);
                aside += way * (less * less / (4f * room) * Mathf.Clamp01(lower / Overlapping));
            }
            return aside;
        }

        // How far it reaches past the palm, the way the fingers point. The palm is seen from the foot.
        public float Hang(Pose palm)
        {
            var fingers = palm.rotation * Vector3.forward;
            return Mathf.Max(0f, Extent(fingers) - Vector3.Dot(palm.position, fingers));
        }

        // Reserved while somebody is on the way, held from the moment the hand closes.
        public bool Reserve(object by)
        {
            if (State != GrabState.Available) return false;
            user = by;
            State = GrabState.Reserved;
            return true;
        }

        // In the hand it must not stand in anybody's way.
        public void Hold(object by)
        {
            if (user != by) return;
            State = GrabState.Held;
            solid.Clear();
            foreach (var item in GetComponentsInChildren<Collider>())
            {
                if (!item.enabled) continue;
                item.enabled = false;
                solid.Add(item);
            }
        }

        public void Release(object by)
        {
            if (user != by) return;
            user = null;
            State = GrabState.Available;
            foreach (var item in solid)
                if (item) item.enabled = true;
            solid.Clear();
        }
    }
}
