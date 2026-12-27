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
        private NavMeshData data;
        private NavMeshDataInstance instance;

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
            var settings = NavMesh.GetSettingsByIndex(0);
            settings.agentRadius = clearance;
            settings.agentHeight = 1.8f;
            settings.overrideVoxelSize = true;
            settings.voxelSize = 0.05f;
            var bounds = floor.bounds;
            bounds.Expand(Vector3.up * 4f);
            data = NavMeshBuilder.BuildNavMeshData(settings, sources, bounds, Vector3.zero, Quaternion.identity);
            if (data) instance = NavMesh.AddNavMeshData(data);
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
            if (instance.valid) instance.Remove();
            if (data) Destroy(data);
        }
    }
}
