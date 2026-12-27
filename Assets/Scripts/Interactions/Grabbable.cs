using System;
using System.Collections.Generic;
using UnityEngine;

namespace PersonalAI.Interactions
{
    public enum GrabState { Available, Reserved, Held }
    // Upright things are carried level in front of the body. Others may hang from the hand beside the leg.
    public enum CarryStyle { Upright, Hanging }
    [Flags] public enum GripHand { Right = 1, Left = 2, Either = 3 }

    // One way to take hold of it.
    [Serializable]
    public struct Grip
    {
        [Tooltip("Where the palm lies on the surface. Z is the way the fingers point, Y the back of the hand.")] public Transform palm;
        public GripHand hand;
        [Range(0f, 180f), Tooltip("How far it can be turned to either side round something upright. 180: from everywhere.")] public float spread;
        [Range(0f, 60f), Tooltip("How far the hand may slope down towards the fingers, for an arm that comes from above.")] public float slope;
        [Range(0f, 15f), Tooltip("Degrees by which the near edge comes up, so that the thumb fits below something flat.")] public float tilt;
        [Tooltip("Where the other hand helps. Empty: one hand is enough.")] public Transform helper;
    }

    // Something Kei can pick up and put down elsewhere. It says where it can be held, not how Kei moves.
    // All places are children, so they move with it.
    public sealed class Grabbable : SceneObject
    {
        private static readonly List<Grabbable> things = new List<Grabbable>();
        public static new IReadOnlyList<Grabbable> All => things;

        [SerializeField, Tooltip("Middle of the underside, with Y up while it rests.")] private Transform foot;
        [SerializeField, Tooltip("Width, height and depth above the foot, in metres.")] private Vector3 size;
        [SerializeField, Tooltip("A cylinder as wide as its size. Otherwise a box.")] private bool round;
        [SerializeField] private CarryStyle carry;
        [SerializeField] private Grip[] grips = Array.Empty<Grip>();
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
            return Mathf.Min(Mathf.Max(away.x, away.y, away.z), 0f) + Vector3.Max(away, Vector3.zero).magnitude;
        }

        // Half its length along a level direction given from the foot.
        public float Extent(Vector3 direction)
        {
            return round ? size.x * 0.5f : Mathf.Abs(direction.x) * size.x * 0.5f + Mathf.Abs(direction.z) * size.z * 0.5f;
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
