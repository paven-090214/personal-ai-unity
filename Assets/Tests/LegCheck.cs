#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Bone = UnityEngine.HumanBodyBones;

namespace PersonalAI.Tests
{
    // How deep the legs are in each other, measured with the real skin and shoes in convex slices that follow the bones. It knows
    // nothing of what the walking code expects of the legs.
    internal sealed class LegCheck
    {
        private sealed class Slice
        {
            public Transform bone;
            public MeshCollider shape;
            public Vector3 middle;
            public float size;
            public string name;
        }

        // Further up the thighs always touch.
        private static readonly float[] Thigh = { 0.34f, 0.56f, 0.78f, 1.05f }, Calf = { -0.05f, 0.17f, 0.34f, 0.5f, 0.67f, 0.84f, 1.1f };
        // An ankle lower than this belongs to a foot on the floor or close to it.
        private const float Low = 0.16f;
        // Used by nothing else.
        private const int Layer = 29;
        private readonly List<Slice>[] legs = { new List<Slice>(), new List<Slice>() };
        private readonly Transform[] feet;
        private readonly Transform actor;
        private readonly GameObject root;

        // Metres, and which parts touch.
        public float Overlap { get; private set; }
        public string Parts { get; private set; }
        // How far the feet are apart to the sides while both are low.
        public float Width { get; private set; }

        // She has to stand upright.
        public LegCheck(Animator animator, Transform actor)
        {
            this.actor = actor;
            feet = new[] { animator.GetBoneTransform(Bone.LeftFoot), animator.GetBoneTransform(Bone.RightFoot) };
            root = new GameObject("Leg slices");
            var human = new Dictionary<Transform, Bone>();
            for (int i = 0; i < (int)Bone.LastBone; i++)
                if (animator.GetBoneTransform((Bone)i)) human[animator.GetBoneTransform((Bone)i)] = (Bone)i;
            var renderers = animator.GetComponentsInChildren<SkinnedMeshRenderer>().Where(r => r.sharedMesh).ToArray();
            var skin = renderers.OrderByDescending(r => r.sharedMesh.blendShapeCount).First();
            for (int leg = 0; leg < 2; leg++)
            {
                var bones = leg == 0 ? new[] { Bone.LeftUpperLeg, Bone.LeftLowerLeg, Bone.LeftFoot, Bone.LeftToes } :
                    new[] { Bone.RightUpperLeg, Bone.RightLowerLeg, Bone.RightFoot, Bone.RightToes };
                var points = bones.ToDictionary(b => b, _ => new List<Vector3>());
                foreach (var renderer in renderers)
                {
                    var baked = new Mesh();
                    renderer.BakeMesh(baked, true);
                    var vertices = baked.vertices;
                    var weights = renderer.sharedMesh.boneWeights;
                    for (int i = 0; i < vertices.Length && i < weights.Length; i++)
                    {
                        var owner = renderer.bones[weights[i].boneIndex0];
                        while (owner && !human.ContainsKey(owner)) owner = owner.parent;
                        // A skirt gives way.
                        if (owner && points.TryGetValue(human[owner], out var list) && (human[owner] != bones[0] || renderer == skin))
                            list.Add(renderer.transform.TransformPoint(vertices[i]));
                    }
                    Object.DestroyImmediate(baked);
                }
                Transform Joint(int i) => animator.GetBoneTransform(bones[i]);
                Cut(leg, "thigh", Joint(0), points[bones[0]], Joint(0).position, Joint(1).position, Thigh, 0.02f);
                Cut(leg, "calf", Joint(1), points[bones[1]], Joint(1).position, Joint(2).position, Calf, 0.02f);
                var foot = points[bones[2]].Concat(points[bones[3]]).ToList();
                float back = foot.Min(p => Vector3.Dot(p - Joint(2).position, actor.forward)), front = foot.Max(p => Vector3.Dot(p - Joint(2).position, actor.forward));
                Cut(leg, "foot", Joint(2), foot, Joint(2).position + actor.forward * back, Joint(2).position + actor.forward * front, new[] { 0f, 0.33f, 0.67f, 1f }, 0.05f);
            }
        }

        private void Cut(int leg, string name, Transform bone, List<Vector3> points, Vector3 from, Vector3 to, float[] at, float more)
        {
            var way = to - from;
            for (int k = 0; k + 1 < at.Length; k++)
            {
                var part = points.Where(p =>
                {
                    float along = Vector3.Dot(p - from, way) / way.sqrMagnitude;
                    return along >= at[k] - more && along <= at[k + 1] + more;
                }).Select(bone.InverseTransformPoint).ToArray();
                if (part.Length < 6) continue;
                var mesh = new Mesh { vertices = part, triangles = Enumerable.Range(0, part.Length - 2).SelectMany(i => new[] { 0, i + 1, i + 2 }).ToArray() };
                var holder = new GameObject(name) { layer = Layer };
                holder.transform.SetParent(root.transform, false);
                var shape = holder.AddComponent<MeshCollider>();
                shape.convex = true;
                shape.sharedMesh = mesh;
                var middle = part.Aggregate(Vector3.zero, (sum, p) => sum + p) / part.Length;
                legs[leg].Add(new Slice { bone = bone, shape = shape, middle = middle, size = part.Max(p => (p - middle).magnitude), name = name + k });
            }
        }

        public void Look()
        {
            Overlap = 0f;
            Parts = null;
            foreach (var left in legs[0])
                foreach (var right in legs[1])
                {
                    if (Vector3.Distance(left.bone.TransformPoint(left.middle), right.bone.TransformPoint(right.middle)) > left.size + right.size) continue;
                    if (!Physics.ComputePenetration(left.shape, left.bone.position, left.bone.rotation, right.shape, right.bone.position, right.bone.rotation, out _, out float depth) ||
                        depth <= Overlap) continue;
                    Overlap = depth;
                    Parts = left.name + " " + right.name;
                }
            bool low = Mathf.Max(feet[0].position.y, feet[1].position.y) - actor.position.y < Low;
            Width = low ? Mathf.Abs(Vector3.Dot(feet[1].position - feet[0].position, actor.right)) : 0f;
        }
    }
}
#endif
