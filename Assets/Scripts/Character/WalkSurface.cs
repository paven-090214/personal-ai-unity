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

        private void OnEnable() => Build();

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
            foreach (var obstacle in furniture)
                if (obstacle && obstacle.enabled && obstacle.gameObject.activeInHierarchy) sources.Add(Box(obstacle, 1));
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

        private void OnDisable() => Clear();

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
