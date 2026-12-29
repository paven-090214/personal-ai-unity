using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace PersonalAI.Character
{
    public sealed class WalkSurface : MonoBehaviour
    {
        [SerializeField] private BoxCollider floor;
        [SerializeField] private List<BoxCollider> furniture = new List<BoxCollider>();
        [SerializeField, Min(0.1f)] private float clearance = 0.38f;
        // A second area for the last steps to something Kei uses. She stands right in front of a table to reach what lies on it.
        [SerializeField, Min(0.1f)] private float nearClearance = 0.2f;
        private readonly NavMeshData[] data = new NavMeshData[2];
        private readonly NavMeshDataInstance[] instances = new NavMeshDataInstance[2];
        private static int nearAgent = -1;

        internal static NavMeshQueryFilter Usual => new NavMeshQueryFilter { agentTypeID = NavMesh.GetSettingsByIndex(0).agentTypeID, areaMask = NavMesh.AllAreas };
        internal static NavMeshQueryFilter Near => new NavMeshQueryFilter { agentTypeID = nearAgent, areaMask = NavMesh.AllAreas };

        // Raised after the walkable area changes, so planned routes can be checked again.
        public static event System.Action Changed;

        private static readonly List<WalkSurface> rooms = new List<WalkSurface>();

        private void OnEnable()
        {
            rooms.Add(this);
            Build();
        }

        // Furniture on the floor, seen from above.
        private readonly struct Block
        {
            private readonly Vector2 middle, right, forward;
            private readonly float width, depth, reach;
            public readonly float Top;

            public Block(BoxCollider box)
            {
                Vector2 Flat(Vector3 v) => new Vector2(v.x, v.z);
                var place = box.transform;
                middle = Flat(place.TransformPoint(box.center));
                right = Flat(place.right).normalized;
                forward = Flat(place.forward).normalized;
                width = box.size.x * 0.5f * Mathf.Abs(place.lossyScale.x);
                depth = box.size.z * 0.5f * Mathf.Abs(place.lossyScale.z);
                reach = width + depth;
                Top = box.bounds.max.y;
            }

            public bool Holds(float x, float z, float around, out Vector2 way)
            {
                way = default;
                x -= middle.x;
                z -= middle.y;
                float far = reach + 2f * around;
                if (x > far || x < -far || z > far || z < -far) return false;
                float across = x * right.x + z * right.y, along = x * forward.x + z * forward.y;
                float outX = width + around - Mathf.Abs(across), outZ = depth + around - Mathf.Abs(along);
                if (outX <= 0f || outZ <= 0f) return false;
                way = outX < outZ ? right * (outX * Mathf.Sign(across)) : forward * (outZ * Mathf.Sign(along));
                return true;
            }
        }

        private readonly List<Block> blocks = new List<Block>();

        // The shortest way out of the furniture for a place on the floor, or for something that thick. Zero when it is free, and also
        // above furniture that is lower than Bottom.
        internal static Vector3 WayOut(Vector3 place, float around = 0f, float bottom = float.NegativeInfinity)
        {
            foreach (var room in rooms)
                foreach (var block in room.blocks)
                    if (block.Top > bottom && block.Holds(place.x, place.z, around, out var way)) return new Vector3(way.x, 0f, way.y);
            return Vector3.zero;
        }

        // Furniture that appears or disappears while the room is in use.
        public void Add(BoxCollider box)
        {
            if (!furniture.Contains(box)) furniture.Add(box);
            Rebuild();
        }

        public void Remove(BoxCollider box)
        {
            furniture.Remove(box);
            Rebuild();
        }

        // Call after furniture moves, or is switched on or off.
        public void Rebuild()
        {
            Clear();
            Build();
            Changed?.Invoke();
        }

        private void Build()
        {
            var sources = new List<NavMeshBuildSource> { Box(floor, 0) };
            blocks.Clear();
            foreach (var obstacle in furniture)
            {
                if (!obstacle || !obstacle.enabled || !obstacle.gameObject.activeInHierarchy) continue;
                sources.Add(Box(obstacle, 1));
                if (obstacle.bounds.min.y < floor.bounds.max.y + 0.2f) blocks.Add(new Block(obstacle));
            }
            if (nearAgent < 0) nearAgent = NavMesh.CreateSettings().agentTypeID;
            var bounds = floor.bounds;
            bounds.Expand(Vector3.up * 4f);
            for (int i = 0; i < data.Length; i++)
            {
                var settings = i == 0 ? NavMesh.GetSettingsByIndex(0) : NavMesh.GetSettingsByID(nearAgent);
                settings.agentRadius = i == 0 ? clearance : nearClearance;
                settings.agentHeight = 1.8f;
                settings.overrideVoxelSize = true;
                settings.voxelSize = 0.05f;
                data[i] = NavMeshBuilder.BuildNavMeshData(settings, sources, bounds, Vector3.zero, Quaternion.identity);
                if (data[i]) instances[i] = NavMesh.AddNavMeshData(data[i]);
            }
        }

        private static NavMeshBuildSource Box(BoxCollider box, int area)
        {
            return new NavMeshBuildSource
            {
                shape = NavMeshBuildSourceShape.Box,
                transform = box.transform.localToWorldMatrix * Matrix4x4.Translate(box.center),
                size = box.size,
                area = area
            };
        }

        private void OnDisable()
        {
            rooms.Remove(this);
            Clear();
        }

        private void Clear()
        {
            for (int i = 0; i < data.Length; i++)
            {
                if (instances[i].valid) instances[i].Remove();
                if (data[i]) Destroy(data[i]);
            }
        }
    }
}
