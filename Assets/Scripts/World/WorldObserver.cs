using System;
using System.Collections.Generic;
using PersonalAI.Actions;
using PersonalAI.Character;
using PersonalAI.Interactions;
using UnityEngine;

namespace PersonalAI.World
{
    // Reads the state of the room and of Kei from what is registered. It changes nothing and keeps nothing but the last state, to see
    // whether something is different. Only for Unity's main thread.
    public sealed class WorldObserver
    {
        // What stands still may be read a little differently each time.
        private const float Moved = 0.03f;
        private readonly ActionExecutor executor;
        private readonly OfficeLocomotion walker;
        private readonly string session = Guid.NewGuid().ToString("N");
        private WorldState noted;
        private string facts;

        public WorldObserver(ActionExecutor executor)
        {
            this.executor = executor;
            walker = executor.GetComponentInChildren<OfficeLocomotion>();
        }

        public WorldState Look()
        {
            var state = new WorldState { SessionId = session, Character = Kei(), Objects = new List<ObjectState>(), Ended = new List<ActionRecord>() };
            foreach (var item in SceneObject.All) state.Objects.Add(Describe(item));
            foreach (var place in state.Objects)
                if (place.Kind == "place")
                    foreach (var item in state.Objects)
                        if (item.PlaceId == place.Id) place.Items.Add(item.Id);
            foreach (string id in executor.Ended)
                if (executor.Find(id, out var record)) state.Ended.Add(record);

            string now = state.Facts();
            bool same = noted != null && now == facts && Still(noted, state);
            state.Revision = noted == null ? 1 : same ? noted.Revision : noted.Revision + 1;
            // Compared with the state in which the number went up, so that something slow is noticed as well.
            if (same) return state;
            noted = state;
            facts = now;
            return state;
        }

        // Both have the same objects. What Kei moves herself does not count while she does it: her body, what she carries and the chair
        // on which she rolls. Neither does what is only looked at: a camera may follow her.
        private static bool Still(WorldState before, WorldState now)
        {
            if (!now.Character.Moving && !now.Character.Busy && Vector3.Distance(before.Character.Position, now.Character.Position) > Moved) return false;
            for (int i = 0; i < now.Objects.Count; i++)
            {
                var item = now.Objects[i];
                bool hers = item.Carried || item.Id == now.Character.SeatId;
                if (item.Kind != "object" && !hers && Vector3.Distance(before.Objects[i].Position, item.Position) > Moved) return false;
            }
            return true;
        }

        private CharacterState Kei()
        {
            // For a moment after she has shut it her hands are still at the book.
            bool reads = executor.Reading && executor.Reading.Open > 0f;
            return new CharacterState
            {
                Position = walker.Position, Heading = walker.Heading, Posture = Name(executor.Posture), Moving = walker.Active, Busy = executor.Busy,
                Action = Running(executor.CurrentAction), Look = Running(executor.CurrentLook),
                SeatId = Id(executor.Seat), HoldingId = Id(executor.Holding), ReadingId = reads ? Id(executor.Holding) : null,
                UsingId = Id(executor.Using), LookTargetId = Id(executor.LookTarget), Sees = executor.LookState == LookState.OnTarget,
                Affordances = Offer(null, "stand", "look_ahead")
            };
        }

        private ActionResult? Running(string id) => executor.Find(id, out var record) ? record.Result : (ActionResult?)null;

        private ObjectState Describe(SceneObject item)
        {
            var state = new ObjectState { Id = item.Id, Label = item.Label, Kind = "object", Position = item.transform.position };
            switch (item)
            {
                case Seat seat:
                    state.Kind = "seat";
                    state.State = Name(seat.State);
                    state.Affordances = Offer(item, "look_at", "sit");
                    break;
                case RestPlace _:
                    state.Kind = "place";
                    state.Items = new List<string>();
                    state.Affordances = Offer(item, "look_at", "place");
                    break;
                case Computer computer:
                    state.Kind = "computer";
                    state.On = computer.On;
                    state.Affordances = Offer(item, "look_at", "use_computer", "type", "click_mouse", "leave_computer");
                    break;
                case Grabbable thing:
                    bool readable = thing.TryGetComponent<Book>(out var book) && book.Ready;
                    Whereabouts.Find(item.Id, out var there);
                    state.Kind = readable ? "book" : "item";
                    state.State = Name(there.State);
                    state.Position = there.Position;
                    state.PlaceId = there.PlaceId;
                    state.Affordances = readable ? Offer(item, "look_at", "pick_up", "read", "turn_page", "close_book") : Offer(item, "look_at", "pick_up");
                    if (!readable) break;
                    state.Page = book.Page;
                    state.Leaves = book.Leaves;
                    state.Open = book.Open > 0f;
                    break;
                default:
                    state.Affordances = Offer(item, "look_at");
                    break;
            }
            var way = state.Position - walker.Position;
            state.Distance = new Vector2(way.x, way.z).magnitude;
            return state;
        }

        private List<Affordance> Offer(SceneObject item, params string[] kinds)
        {
            var offer = new List<Affordance>();
            foreach (string kind in kinds) offer.Add(new Affordance(kind, Reason(kind, item)));
            return offer;
        }

        // Some requests do not name an object, because they go to the one she already has.
        private string Reason(string kind, SceneObject item)
        {
            string reason = executor.Check(kind, Id(item));
            if (reason != null) return reason;
            if (kind == "read" || kind == "turn_page" || kind == "close_book") return executor.Holding == item ? null : "NotHolding";
            if (kind == "type" || kind == "click_mouse" || kind == "leave_computer") return executor.Using == item ? null : "NotUsing";
            return null;
        }

        private static string Id(SceneObject item) => item ? item.Id : null;
        private static string Name(Enum value) => value.ToString().ToLowerInvariant();
    }
}
