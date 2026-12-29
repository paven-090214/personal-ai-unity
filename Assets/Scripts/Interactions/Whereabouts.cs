using System.Collections.Generic;
using UnityEngine;

namespace PersonalAI.Interactions
{
    // What can be said about a thing at this moment. It is read from the room each time, so it cannot be out of date.
    public readonly struct Whereabouts
    {
        public readonly string Id;
        public readonly string Label;
        public readonly GrabState State;
        // The surface it stands on. Null while it is carried, and when it stands somewhere that is not registered.
        public readonly string PlaceId;
        public readonly Vector3 Position;

        private Whereabouts(Grabbable thing)
        {
            Id = thing.Id;
            Label = thing.Label;
            State = thing.State;
            var place = State == GrabState.Held ? null : RestPlace.Under(thing);
            PlaceId = place ? place.Id : null;
            Position = thing.Foot.position;
        }

        // False when no such thing is in the room.
        public static bool Find(string id, out Whereabouts found)
        {
            var thing = Grabbable.Find(id);
            found = thing ? new Whereabouts(thing) : default;
            return thing;
        }

        // Everything that can be picked up, or only what stands on one surface.
        public static List<Whereabouts> All(string placeId = null)
        {
            var all = new List<Whereabouts>();
            foreach (var thing in Grabbable.All)
            {
                var one = new Whereabouts(thing);
                if (placeId == null || one.PlaceId == placeId) all.Add(one);
            }
            return all;
        }
    }
}
