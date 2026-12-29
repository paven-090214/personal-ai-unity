using System.Collections.Generic;
using UnityEngine;

namespace PersonalAI.Interactions
{
    // One place in it where something can stand, and how much speaks against it. Zero is as good as any.
    public readonly struct RestSpot
    {
        public readonly Pose Foot;
        public readonly float Cost;

        public RestSpot(Pose foot, float cost)
        {
            Foot = foot;
            Cost = cost;
        }
    }

    // The surface of a table or shelf where things can be put down. It is a child of the furniture, so it moves with it.
    // Its own position is the middle of the surface, with Y up. Other things may stand on it: where there is still room is
    // worked out each time.
    public sealed class RestPlace : SceneObject
    {
        private const float LevelTolerance = 3f;
        // What the furniture itself may reach above its surface, and what hardly touches it.
        private const float Skin = 0.02f, Grazing = 0.004f;
        // Distance between two places that are tried, in metres and degrees. Something with straight sides stands straight, or almost.
        private const float Step = 0.08f, RoundStep = 15f, Askew = 15f;
        // Room to the edge, more for something high that can be knocked over, and room for a hand beside other things.
        private const float EdgeRoom = 0.02f, EdgePerHeight = 0.3f, HandRoom = 0.08f;
        // What it counts for when there is less room than that, or when it stands askew.
        private const float NearEdge = 0.3f, Crowded = 0.6f, AskewCost = 0.15f;
        private static readonly Collider[] touched = new Collider[32];
        [SerializeField, Tooltip("Width and depth of the surface, in metres.")] private Vector2 size = new Vector2(0.35f, 0.35f);

        public Vector3 Place => transform.position;
        public Vector2 Size => size;
        public float Heading => transform.eulerAngles.y;
        protected override string Problem => Misplaced;
        public string Misplaced => Vector3.Angle(transform.up, Vector3.up) > LevelTolerance ? "it is tilted" : null;

        public static new RestPlace Find(string id) => SceneObject.Find(id) as RestPlace;

        // The surface on which something stands, or null.
        public static RestPlace Under(Grabbable item) => Under(item.Foot.position);

        public static RestPlace Under(Vector3 foot)
        {
            foreach (var other in SceneObject.All)
            {
                if (!(other is RestPlace place)) continue;
                var at = Quaternion.Inverse(place.transform.rotation) * (foot - place.Place);
                if (Mathf.Abs(at.y) <= Skin && Mathf.Abs(at.x) <= place.size.x * 0.5f && Mathf.Abs(at.z) <= place.size.y * 0.5f) return place;
            }
            return null;
        }

        // The point of the surface that is nearest to this one.
        public Vector3 Nearest(Vector3 point)
        {
            var at = Quaternion.Inverse(transform.rotation) * (point - Place);
            return Place + transform.rotation * new Vector3(Mathf.Clamp(at.x, -size.x * 0.5f, size.x * 0.5f), 0f, Mathf.Clamp(at.z, -size.y * 0.5f, size.y * 0.5f));
        }

        // Where the item could stand now, all over the surface and turned every way. Returns why it cannot, or null.
        public string Spots(Grabbable item, Transform carrier, List<RestSpot> spots)
        {
            spots.Clear();
            if (Misplaced != null) return "UnsuitablePlace";
            Physics.SyncTransforms();
            bool fits = false;
            float wanted = EdgeRoom + item.Size.y * EdgePerHeight;
            for (float turned = 0f; turned < 360f; turned += RoundStep)
            {
                float askew = item.Round ? 0f : Mathf.Abs(Mathf.DeltaAngle(turned, Mathf.Round(turned / 90f) * 90f));
                if (askew > Askew) continue;
                var free = Free(item, turned);
                if (free.x < 0f || free.y < 0f) continue;
                fits = true;
                // It fits the same way whichever way something round is turned. With many spots to choose from, half the ways are enough.
                if (item.Round && turned > 0f) break;
                float cost = askew / Askew * AskewCost + Mathf.Max(0f, 1f - Mathf.Min(free.x, free.y) / wanted) * NearEdge;
                Vector2 inside = Vector2.Max(free - Vector2.one * wanted, Vector2.zero);
                int across = 1 + (int)(2f * inside.x / Step), deep = 1 + (int)(2f * inside.y / Step);
                for (int i = 0; i < across; i++)
                    for (int j = 0; j < deep; j++)
                    {
                        var at = Quaternion.Euler(0f, Heading, 0f) * new Vector3(Along(i, across, inside.x), 0f, Along(j, deep, inside.y));
                        var foot = new Pose(Place + at, Quaternion.Euler(0f, Heading + turned, 0f));
                        if (!(item.Round && item.Protrudes) && !Empty(item, foot, carrier, 0f)) continue;
                        float whole = item.Protrudes ? 0f : cost + Crowding(item, foot, carrier);
                        for (float round = 0f; round < (item.Round ? 360f : 1f); round += across * deep > 4 ? RoundStep * 2f : RoundStep)
                        {
                            var there = new Pose(foot.position, foot.rotation * Quaternion.Euler(0f, round, 0f));
                            // A handle needs room as well.
                            if (item.Round && item.Protrudes && !Empty(item, there, carrier, 0f)) continue;
                            spots.Add(new RestSpot(there, item.Protrudes ? cost + Crowding(item, there, carrier) : whole));
                        }
                    }
            }
            return !fits ? "UnsuitablePlace" : spots.Count == 0 ? "PlaceBlocked" : null;
        }

        private static float Along(int i, int count, float half) => count == 1 ? 0f : Mathf.Lerp(-half, half, i / (count - 1f));

        // How far the item can be moved to the side and in depth when it is turned like this. Negative when it is too wide.
        private Vector2 Free(Grabbable item, float turned)
        {
            var back = Quaternion.Euler(0f, -turned, 0f);
            // Of something round only the body has to stand on it. Its handle may reach over the edge.
            if (item.Round) return size * 0.5f - Vector2.one * (item.Size.x * 0.5f);
            return size * 0.5f - new Vector2(Mathf.Max(item.Reach(back * Vector3.right), item.Reach(back * Vector3.left)), Mathf.Max(item.Reach(back * Vector3.forward), item.Reach(back * Vector3.back)));
        }

        // Whether nothing registered and nothing solid is where the item would stand.
        public bool Clear(Grabbable item, Pose foot, Transform carrier)
        {
            Physics.SyncTransforms();
            return Empty(item, foot, carrier, 0f);
        }

        // Something is so near that a hand would hardly get between.
        private float Crowding(Grabbable item, Pose foot, Transform carrier)
        {
            float gap = Empty(item, foot, carrier, HandRoom * 0.5f) ? HandRoom : HandRoom * 0.5f;
            foreach (var other in Grabbable.All)
                if (other != item && other.State != GrabState.Held) gap = Mathf.Min(gap, item.Gap(other, foot, out _));
            return (1f - Mathf.Max(0f, gap) / HandRoom) * Crowded;
        }

        // The furniture itself, not something flat that lies on it.
        private static bool Under(Bounds solid, float surface) => solid.max.y <= surface + Skin && solid.min.y < surface - Skin;

        private static bool Empty(Grabbable item, Pose foot, Transform carrier, float room)
        {
            foreach (var other in Grabbable.All)
                if (other != item && other.State != GrabState.Held && Overlap(item, foot, other)) return false;
            var half = new Vector3(item.Size.x * 0.5f + room, (item.Size.y - Grazing) * 0.5f, item.Size.z * 0.5f + room);
            // The surfaces that SeatContact measures are on a layer of their own, which is left out here.
            int count = Physics.OverlapBoxNonAlloc(foot.position + Vector3.up * (Grazing + half.y), half, touched, foot.rotation,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            bool Matters(Collider solid) => !Under(solid.bounds, foot.position.y) && !solid.transform.IsChildOf(item.transform) && !(carrier && solid.transform.IsChildOf(carrier));
            for (int i = 0; i < count; i++)
                if (Matters(touched[i])) return false;
            return !item.Protrudes || !item.ProtrudesInto(foot, Matters);
        }

        // Two upright boxes with what reaches out of them. They are apart when one of their sides separates them.
        private static bool Overlap(Grabbable item, Pose pose, Grabbable other)
        {
            var foot = other.Foot;
            if (foot.position.y >= pose.position.y + item.Size.y || foot.position.y + other.Size.y <= pose.position.y + 0.005f) return false;
            var offset = Vector3.ProjectOnPlane(foot.position - pose.position, Vector3.up);
            foreach (var turn in new[] { pose.rotation, foot.rotation })
                foreach (var side in new[] { Vector3.right, Vector3.forward })
                {
                    // From the one towards the other.
                    var axis = turn * side * (Vector3.Dot(offset, turn * side) < 0f ? -1f : 1f);
                    float room = item.Reach(Quaternion.Inverse(pose.rotation) * axis) + other.Reach(Quaternion.Inverse(foot.rotation) * -axis);
                    if (Vector3.Dot(offset, axis) >= room) return false;
                }
            return true;
        }
    }
}
