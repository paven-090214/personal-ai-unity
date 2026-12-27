using System.Collections.Generic;
using UnityEngine;

namespace PersonalAI.Interactions
{
    public enum SeatState { Available, Reserved, Occupied }

    // One place to sit. It is a child of the furniture, so it moves with it. Its own position is where Kei's hips
    // come to rest, at floor level, and its z axis is the way she faces.
    public sealed class Seat : MonoBehaviour
    {
        private static readonly List<Seat> seats = new List<Seat>();
        public static IReadOnlyList<Seat> All => seats;

        [SerializeField] private string id;
        [SerializeField, Tooltip("What the AI calls it.")] private string label;
        [SerializeField, Tooltip("Where Kei stands before sitting down and after getting up.")] private Transform approach;
        [SerializeField, Min(0f), Tooltip("Top of the seat above the floor, in metres.")] private float height = 0.45f;
        private object user;

        public string Id => id;
        public string Label => label;
        public float Height => height;
        public SeatState State { get; private set; }
        public Vector3 Place => transform.position;
        public Vector3 Approach => approach.position;
        // Degrees clockwise from the world's z axis.
        public float Heading => transform.eulerAngles.y;

        public static Seat Find(string id)
        {
            foreach (var seat in seats)
                if (seat.id == id) return seat;
            return null;
        }

        private void OnEnable()
        {
            if (Find(id)) Debug.LogError($"Two seats are called {id}.", this);
            seats.Add(this);
        }

        private void OnDisable() => seats.Remove(this);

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
