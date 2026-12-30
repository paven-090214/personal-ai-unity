using System.Collections.Generic;
using System.Linq;
using PersonalAI.Actions;
using UnityEngine;

namespace PersonalAI.World
{
    // Something that can be done with an object, or by Kei alone, and why it would be rejected now. Null when it would be accepted.
    public readonly struct Affordance
    {
        public readonly string Type, Reason;
        public bool Possible => Reason == null;

        public Affordance(string type, string reason)
        {
            Type = type;
            Reason = reason;
        }
    }

    // One registered object. What does not apply to its kind is null.
    public sealed class ObjectState
    {
        public string Id, Label;
        // "seat", "item", "book", "place", "computer", or "object" for something that can only be looked at.
        public string Kind;
        // Metres in the world, with Y up. Distance is level, from Kei.
        public Vector3 Position;
        public float Distance;
        // A seat: "available", "reserved" or "occupied". An item: "available", "reserved" or "held".
        public string State;
        // The surface on which an item stands. Null while it is held, and when it stands somewhere that is not registered.
        public string PlaceId;
        // What stands on a place.
        public List<string> Items;
        // The leaves of a book on the left side, and all of them. They say nothing about the document that belongs to it.
        public int? Page, Leaves;
        public bool? Open;
        // A computer that somebody uses.
        public bool? On;
        public List<Affordance> Affordances;

        public bool Carried => State == "held";
    }

    public sealed class CharacterState
    {
        public Vector3 Position;
        // Degrees clockwise from the world's z axis.
        public float Heading;
        // "standing" or "sitting". It changes when sitting down or getting up has ended.
        public string Posture;
        public bool Moving;
        // No new action of the body is accepted, also when none has an ID: she may still be shutting a book.
        public bool Busy;
        // The actions that run now, or null. Looking runs beside the other.
        public ActionResult? Action, Look;
        // The object with which she does it, or null.
        public string SeatId, HoldingId, ReadingId, UsingId, LookTargetId;
        // Whether her eyes are on what she was told to look at.
        public bool Sees;
        public List<Affordance> Affordances;
    }

    // Everything Kei could know about the room and herself at one moment. It is a copy and does not change any more.
    public sealed class WorldState
    {
        public const int SchemaVersion = 1;
        public string SessionId;
        // Goes up when something has changed since the last time somebody asked.
        public int Revision;
        public CharacterState Character;
        public List<ObjectState> Objects;
        // The last actions that ended, the latest at the end.
        public List<ActionRecord> Ended;

        public ObjectState Find(string id) => Objects.Find(item => item.Id == id);

        public string ToJson() => JsonText.Write(Fields());

        internal Dictionary<string, object> Fields() => new Dictionary<string, object>
        {
            ["schema_version"] = SchemaVersion, ["session_id"] = SessionId, ["revision"] = Revision,
            ["character"] = Fields(Character, true), ["objects"] = Objects.Select(item => Fields(item, true)), ["ended_actions"] = Ended.Select(Fields)
        };

        // The same without its number and without what is measured.
        internal string Facts() => JsonText.Write(new object[] { Fields(Character, false), Objects.Select(item => Fields(item, false)), Ended.Select(Fields) });

        private static Dictionary<string, object> Fields(CharacterState kei, bool measured)
        {
            var fields = new Dictionary<string, object>();
            if (measured)
            {
                fields["position"] = kei.Position;
                fields["heading"] = kei.Heading;
                // Her eyes wander off it and back while she moves.
                fields["sees_target"] = kei.Sees;
            }
            fields["posture"] = kei.Posture;
            fields["moving"] = kei.Moving;
            fields["busy"] = kei.Busy;
            fields["action"] = kei.Action.HasValue ? Fields(kei.Action.Value) : null;
            fields["look"] = kei.Look.HasValue ? Fields(kei.Look.Value) : null;
            fields["seat_id"] = kei.SeatId;
            fields["holding_id"] = kei.HoldingId;
            fields["reading_id"] = kei.ReadingId;
            fields["using_id"] = kei.UsingId;
            fields["look_target_id"] = kei.LookTargetId;
            fields["affordances"] = kei.Affordances.Select(Fields);
            return fields;
        }

        private static Dictionary<string, object> Fields(ObjectState item, bool measured)
        {
            var fields = new Dictionary<string, object> { ["object_id"] = item.Id, ["label"] = item.Label, ["kind"] = item.Kind };
            if (measured)
            {
                fields["position"] = item.Position;
                fields["distance"] = item.Distance;
            }
            if (item.State != null) fields["state"] = item.State;
            // Here it does say something that there is none.
            if (item.Kind == "item" || item.Kind == "book") fields["place_id"] = item.PlaceId;
            if (item.Items != null) fields["items"] = item.Items;
            if (item.Page.HasValue) fields["page"] = item.Page.Value;
            if (item.Leaves.HasValue) fields["leaves"] = item.Leaves.Value;
            if (item.Open.HasValue) fields["open"] = item.Open.Value;
            if (item.On.HasValue) fields["on"] = item.On.Value;
            fields["affordances"] = item.Affordances.Select(Fields);
            return fields;
        }

        private static Dictionary<string, object> Fields(Affordance affordance)
        {
            var fields = new Dictionary<string, object> { ["type"] = affordance.Type, ["possible"] = affordance.Possible };
            if (!affordance.Possible) fields["reason"] = affordance.Reason;
            return fields;
        }

        internal static Dictionary<string, object> Fields(ActionRecord record)
        {
            var fields = Fields(record.Result);
            // What it had achieved has ended since.
            if (record.Over.HasValue) fields["over"] = record.Over.Value.Reason;
            return fields;
        }

        internal static Dictionary<string, object> Fields(ActionResult result) => new Dictionary<string, object>
        {
            ["action_id"] = result.ActionId, ["type"] = result.Type, ["target_id"] = result.TargetId,
            ["status"] = result.Status == ActionStatus.Accepted ? "running" : result.Status.ToString().ToLowerInvariant(), ["reason"] = result.Reason
        };
    }
}
