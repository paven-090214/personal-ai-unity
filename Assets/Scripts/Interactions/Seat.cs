using System.Collections.Generic;
using PersonalAI.Character;
using UnityEngine;

namespace PersonalAI.Interactions
{
    public enum SeatState { Available, Reserved, Occupied }

    // One place to sit. It is a child of the furniture, so it moves with it. Its own position is where Kei's hips
    // come to rest, at floor level, and its z axis is the way she faces.
    public sealed class Seat : SceneObject
    {
        // The clips step straight back onto the seat.
        private const float SideTolerance = 0.02f, LevelTolerance = 0.02f, HeadingTolerance = 3f;
        // Kei's own width on the way, from above the shoes and the wheels of a chair to her chest.
        private const float BodyRadius = 0.2f, BodyBottom = 0.15f, BodyTop = 1.1f;
        private static readonly List<Seat> seats = new List<Seat>();
        private static readonly Collider[] touched = new Collider[32];
        public static new IReadOnlyList<Seat> All => seats;

        [SerializeField, Tooltip("Where Kei stands before sitting down and after getting up.")] private Transform approach;
        [SerializeField, Min(0f), Tooltip("Top of the seat above the floor, in metres.")] private float height = 0.45f;
        [SerializeField] private SeatSpace space;
        private object user;

        public float Height => height;
        public SeatSpace Space => space;
        // While it is not available, the furniture must stay where it is.
        public SeatState State { get; private set; }
        public Vector3 Place => transform.position;
        public Vector3 Approach => approach.position;
        // Degrees clockwise from the world's z axis.
        public float Heading => transform.eulerAngles.y;

        public override Vector3 SightPoint => Place + Vector3.up * height;
        protected override string Problem => Misplaced;

        public static new Seat Find(string id) => SceneObject.Find(id) as Seat;

        protected override void OnEnable()
        {
            base.OnEnable();
            if (SceneObject.Find(Id) == this) seats.Add(this);
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            seats.Remove(this);
        }

        // What is wrong with the place to stand, or null. It has to be straight in front, level, and face the same way.
        public string Misplaced
        {
            get
            {
                if (!approach) return "it has no place to stand";
                if (Vector3.Angle(transform.up, Vector3.up) > HeadingTolerance) return "it is tilted";
                var offset = approach.position - transform.position;
                if (Mathf.Abs(offset.y) > LevelTolerance) return "the place to stand is on another level";
                if (Vector3.Dot(offset, transform.forward) <= 0f || Mathf.Abs(Vector3.Dot(offset, transform.right)) > SideTolerance)
                    return "the place to stand is not straight in front of it";
                if (Vector3.Angle(approach.forward, transform.forward) > HeadingTolerance) return "the place to stand faces another way";
                return null;
            }
        }

        // Whether nothing but the furniture itself is between the place to stand and the seat.
        public bool Clear(Transform sitter)
        {
            var forward = transform.forward;
            float length = Vector3.Distance(Place, Approach);
            var center = (Place + Approach) * 0.5f + Vector3.up * (BodyBottom + BodyTop) * 0.5f;
            var half = new Vector3(BodyRadius, (BodyTop - BodyBottom) * 0.5f, length * 0.5f);
            Physics.SyncTransforms();
            int count = Physics.OverlapBoxNonAlloc(center, half, touched, Quaternion.LookRotation(forward, Vector3.up),
                Physics.AllLayers, QueryTriggerInteraction.Ignore);
            var furniture = transform.parent ? transform.parent : transform;
            for (int i = 0; i < count; i++)
                if (!touched[i].transform.IsChildOf(furniture) && !(sitter && touched[i].transform.IsChildOf(sitter))) return false;
            return true;
        }

        // Reserved while somebody is on the way, occupied once they sit.
        public bool Reserve(object by)
        {
            if (State != SeatState.Available) return false;
            user = by;
            State = SeatState.Reserved;
            return true;
        }

        public void Occupy(object by)
        {
            if (user == by) State = SeatState.Occupied;
        }

        public void Release(object by)
        {
            if (user != by) return;
            user = null;
            State = SeatState.Available;
        }
    }
}
