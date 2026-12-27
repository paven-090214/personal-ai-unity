using UnityEngine;

namespace PersonalAI.Interactions
{
    // A free part of a table or shelf where something can be put down. It is a child of the furniture, so it moves with it.
    // Its own position is the middle of the surface, with Y up.
    public sealed class RestPlace : SceneObject
    {
        private const float LevelTolerance = 3f;
        // What the furniture itself reaches above its surface.
        private const float Skin = 0.02f;
        private static readonly Collider[] touched = new Collider[32];
        [SerializeField, Tooltip("Width and depth of the free surface, in metres.")] private Vector2 size = new Vector2(0.35f, 0.35f);

        public Vector3 Place => transform.position;
        public float Heading => transform.eulerAngles.y;
        protected override string Problem => Misplaced;
        public string Misplaced => Vector3.Angle(transform.up, Vector3.up) > LevelTolerance ? "it is tilted" : null;

        public static new RestPlace Find(string id) => SceneObject.Find(id) as RestPlace;

        // Where the foot of something stands on it, turned to face this way.
        public Pose Stand(float heading) => new Pose(Place, Quaternion.Euler(0f, heading, 0f));

        public bool Fits(Grabbable item, float heading)
        {
            var turn = Quaternion.Euler(0f, Heading - heading, 0f);
            return item.Extent(turn * Vector3.right) <= size.x * 0.5f && item.Extent(turn * Vector3.forward) <= size.y * 0.5f;
        }

        // Whether nothing registered and nothing solid is where the item would stand.
        public bool Clear(Grabbable item, float heading, Transform carrier)
        {
            var pose = Stand(heading);
            foreach (var other in Grabbable.All)
                if (other != item && other.State != GrabState.Held && Overlap(item, pose, other)) return false;
            var half = new Vector3(item.Size.x, item.Size.y - Skin, item.Size.z) * 0.5f;
            half.y = Mathf.Max(half.y, 0.005f);
            // The surfaces that SeatContact measures are on a layer of their own, which is left out here.
            Physics.SyncTransforms();
            int count = Physics.OverlapBoxNonAlloc(Place + Vector3.up * (Skin + half.y), half, touched, pose.rotation,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (!touched[i].transform.IsChildOf(item.transform) && !(carrier && touched[i].transform.IsChildOf(carrier))) return false;
            return true;
        }

        // Two upright boxes. They are apart when one of their sides separates them.
        private static bool Overlap(Grabbable item, Pose pose, Grabbable other)
        {
            var foot = other.Foot;
            if (foot.position.y >= pose.position.y + item.Size.y || foot.position.y + other.Size.y <= pose.position.y + 0.005f) return false;
            var offset = Vector3.ProjectOnPlane(foot.position - pose.position, Vector3.up);
            foreach (var turn in new[] { pose.rotation, foot.rotation })
                foreach (var side in new[] { Vector3.right, Vector3.forward })
                {
                    var axis = turn * side;
                    float room = item.Extent(Quaternion.Inverse(pose.rotation) * axis) + other.Extent(Quaternion.Inverse(foot.rotation) * axis);
                    if (Mathf.Abs(Vector3.Dot(offset, axis)) >= room) return false;
                }
            return true;
        }
    }
}
