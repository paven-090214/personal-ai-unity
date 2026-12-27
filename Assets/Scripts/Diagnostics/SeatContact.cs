using System.Collections.Generic;
using PersonalAI.Actions;
using PersonalAI.Character;
using PersonalAI.Interactions;
using UnityEngine;
using UnityEngine.Rendering;

namespace PersonalAI.Diagnostics
{
    // How a part of the body lies on the seat, in metres. A positive gap is air, a negative one is how deep it is pressed in.
    public struct ContactReading
    {
        public bool Measured;
        public float Gap;
        // Where the gap is smallest.
        public Vector3 Point;
        // Surface that touches the seat or is pressed into it, in square metres.
        public float Area;
        public float Lift => Mathf.Max(0f, Gap);
        public float Depth => Mathf.Max(0f, -Gap);
    }

    // Measures the final pose of the body mesh against the real shape of the seat, not against the hip bone or the boxes used
    // for finding a way. Clothes, hair and feet do not count. It only looks: nothing here changes the motion.
    [DefaultExecutionOrder(11030)]
    [RequireComponent(typeof(Animator))]
    public sealed class SeatContact : MonoBehaviour
    {
        // Closer than this counts as touching.
        public const float Touch = 0.002f;
        // Share of the thigh, from the hip joint, that belongs to the buttocks.
        private const float ButtockShare = 0.35f;
        // The surface is looked for this far above and below the registered height. The backrest and the armrests are higher.
        private const float Above = 0.12f, Below = 0.3f;

        [SerializeField, Tooltip("Mesh with the skin. Empty: the one with the most face shapes.")] private SkinnedMeshRenderer body;

        private readonly List<Collider> surfaces = new List<Collider>();
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly Dictionary<Renderer, (Material[] materials, int layer)> looks = new Dictionary<Renderer, (Material[], int)>();
        private readonly List<SkinnedMeshRenderer> hidden = new List<SkinnedMeshRenderer>();
        private readonly List<(SkinnedMeshRenderer renderer, int[] left, int[] right)> soles = new List<(SkinnedMeshRenderer, int[], int[])>();
        private Animator animator;
        private ActionExecutor executor;
        private SitMotion motion;
        private Seat seat;
        private Mesh baked, patch;
        private GameObject patchObject, marker;
        private Material ghost, paint;
        // Zero: not part of the seat contact. One: buttocks. Two: thighs. Negative on the left.
        private int[] parts;
        private int[] triangles;
        private float[] gaps;
        private bool shown;

        public ContactReading Left { get; private set; }
        public ContactReading Right { get; private set; }
        public ContactReading Thighs { get; private set; }
        // Lowest point of each shoe above the floor. Negative below it.
        public float LeftSole { get; private set; }
        public float RightSole { get; private set; }
        public Vector3 HipBone => animator.GetBoneTransform(HumanBodyBones.Hips).position;
        public Seat Seat => seat;
        public ContactReading Buttocks => !Right.Measured || Left.Measured && Left.Gap < Right.Gap ? Join(Left, Right) : Join(Right, Left);

        private static ContactReading Join(ContactReading deeper, ContactReading other)
        {
            deeper.Area += other.Area;
            return deeper;
        }

        private void Awake()
        {
            animator = GetComponent<Animator>();
            motion = GetComponent<SitMotion>();
            executor = GetComponentInParent<ActionExecutor>();
            baked = new Mesh { name = "Baked body" };
            var all = GetComponentsInChildren<SkinnedMeshRenderer>();
            if (!body)
                foreach (var candidate in all)
                    if (candidate.sharedMesh && (!body || candidate.sharedMesh.blendShapeCount > body.sharedMesh.blendShapeCount)) body = candidate;
            if (!body)
            {
                enabled = false;
                return;
            }
            FindParts();
            foreach (var renderer in all)
            {
                if (!renderer.sharedMesh) continue;
                var left = Weighted(renderer, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes);
                var right = Weighted(renderer, HumanBodyBones.RightFoot, HumanBodyBones.RightToes);
                if (left.Count + right.Count > 0) soles.Add((renderer, left.ToArray(), right.ToArray()));
            }
        }

        // Vertices that follow these bones, or helper bones below them, more than anything else.
        private List<int> Weighted(SkinnedMeshRenderer renderer, params HumanBodyBones[] wanted)
        {
            var human = new HashSet<Transform>();
            for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
                if (animator.GetBoneTransform((HumanBodyBones)i)) human.Add(animator.GetBoneTransform((HumanBodyBones)i));
            var targets = new HashSet<Transform>();
            foreach (var bone in wanted)
                if (animator.GetBoneTransform(bone)) targets.Add(animator.GetBoneTransform(bone));
            var bones = renderer.bones;
            var mine = new bool[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                var bone = bones[i];
                while (bone && !human.Contains(bone)) bone = bone.parent;
                mine[i] = bone && targets.Contains(bone);
            }
            var found = new List<int>();
            var weights = renderer.sharedMesh.boneWeights;
            for (int i = 0; i < weights.Length; i++)
            {
                var w = weights[i];
                float share = (mine[w.boneIndex0] ? w.weight0 : 0f) + (mine[w.boneIndex1] ? w.weight1 : 0f) +
                    (mine[w.boneIndex2] ? w.weight2 : 0f) + (mine[w.boneIndex3] ? w.weight3 : 0f);
                if (share > 0.5f) found.Add(i);
            }
            return found;
        }

        private void FindParts()
        {
            Bake(body);
            parts = new int[vertices.Count];
            gaps = new float[vertices.Count];
            var leftHip = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg).position;
            var rightHip = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg).position;
            var leftThigh = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg).position - leftHip;
            var rightThigh = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg).position - rightHip;
            foreach (int i in Weighted(body, HumanBodyBones.Hips, HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg))
            {
                bool left = (vertices[i] - leftHip).sqrMagnitude < (vertices[i] - rightHip).sqrMagnitude;
                var thigh = left ? leftThigh : rightThigh;
                float along = Vector3.Dot(vertices[i] - (left ? leftHip : rightHip), thigh) / thigh.sqrMagnitude;
                parts[i] = (along < ButtockShare ? 1 : 2) * (left ? -1 : 1);
            }
            var all = body.sharedMesh.triangles;
            var used = new List<int>();
            for (int i = 0; i < all.Length; i += 3)
                if (parts[all[i]] != 0 && parts[all[i + 1]] != 0 && parts[all[i + 2]] != 0)
                {
                    used.Add(all[i]);
                    used.Add(all[i + 1]);
                    used.Add(all[i + 2]);
                }
            triangles = used.ToArray();
        }

        // Leaves the vertices in world space.
        private void Bake(SkinnedMeshRenderer renderer)
        {
            renderer.BakeMesh(baked, true);
            baked.GetVertices(vertices);
            var matrix = renderer.transform.localToWorldMatrix;
            for (int i = 0; i < vertices.Count; i++) vertices[i] = matrix.MultiplyPoint3x4(vertices[i]);
        }

        private void LateUpdate()
        {
            var now = executor ? executor.Seat : null;
            if (now != seat) Use(now);
            if (!seat || !motion || motion.Stage == SitStage.Standing)
            {
                Left = Right = Thighs = default;
                if (patchObject) patchObject.SetActive(false);
                if (marker) marker.SetActive(false);
                return;
            }
            Measure();
            if (shown) Draw();
        }

        // Takes the visible meshes of the furniture as the surface. In a player their meshes must be readable.
        public void Use(Seat next)
        {
            Restore();
            foreach (var surface in surfaces)
                if (surface) Destroy(surface.gameObject);
            surfaces.Clear();
            seat = next;
            if (!seat) return;
            var furniture = seat.transform.parent ? seat.transform.parent : seat.transform;
            foreach (var filter in furniture.GetComponentsInChildren<MeshFilter>())
            {
                if (!filter.sharedMesh || !filter.GetComponent<MeshRenderer>()) continue;
                // A child of the furniture is not in the way of sitting down.
                var copy = new GameObject("Seat surface") { layer = 2, hideFlags = HideFlags.DontSave };
                copy.transform.SetParent(filter.transform, false);
                var surface = copy.AddComponent<MeshCollider>();
                surface.sharedMesh = filter.sharedMesh;
                surfaces.Add(surface);
            }
            Physics.SyncTransforms();
            if (shown) Reveal();
        }

        // Height of the real seat under this point. False beside the seat.
        public bool Surface(Vector3 point, out float height)
        {
            float top = seat.Place.y + seat.Height;
            var ray = new Ray(new Vector3(point.x, top + Above, point.z), Vector3.down);
            height = float.NegativeInfinity;
            foreach (var surface in surfaces)
                if (surface && surface.Raycast(ray, out var hit, Above + Below)) height = Mathf.Max(height, hit.point.y);
            return !float.IsNegativeInfinity(height);
        }

        public void Measure()
        {
            float left = float.PositiveInfinity, right = float.PositiveInfinity;
            foreach (var (renderer, leftSole, rightSole) in soles)
            {
                Bake(renderer);
                foreach (int i in leftSole) left = Mathf.Min(left, vertices[i].y);
                foreach (int i in rightSole) right = Mathf.Min(right, vertices[i].y);
            }
            LeftSole = left - seat.Place.y;
            RightSole = right - seat.Place.y;
            Bake(body);
            ContactReading l = default, r = default, t = default;
            for (int i = 0; i < parts.Length; i++)
            {
                gaps[i] = float.NaN;
                if (parts[i] == 0 || !Surface(vertices[i], out float height)) continue;
                gaps[i] = vertices[i].y - height;
                if (Mathf.Abs(parts[i]) == 2) Take(ref t, i);
                else if (parts[i] < 0) Take(ref l, i);
                else Take(ref r, i);
            }
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                if (!((gaps[a] + gaps[b] + gaps[c]) / 3f <= Touch)) continue;
                float area = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]).magnitude * 0.5f;
                if (Mathf.Abs(parts[a]) == 2) t.Area += area;
                else if (parts[a] < 0) l.Area += area;
                else r.Area += area;
            }
            Left = l;
            Right = r;
            Thighs = t;
        }

        private void Take(ref ContactReading reading, int i)
        {
            if (reading.Measured && gaps[i] >= reading.Gap) return;
            reading.Measured = true;
            reading.Gap = gaps[i];
            reading.Point = vertices[i];
        }

        // Hides clothes and hair, makes the skin and the furniture see-through and paints the part over the seat:
        // red is pressed in, green touches, blue is above it. The yellow ball is the hip bone.
        public bool Shown
        {
            get => shown;
            set
            {
                if (shown == value) return;
                shown = value;
                if (shown) Reveal();
                else Restore();
            }
        }

        private void Reveal()
        {
            if (!ghost) Prepare();
            foreach (var renderer in GetComponentsInChildren<SkinnedMeshRenderer>())
                if (renderer != body && !renderer.forceRenderingOff)
                {
                    renderer.forceRenderingOff = true;
                    hidden.Add(renderer);
                }
            See(body);
            foreach (var surface in surfaces) See(surface.transform.parent.GetComponent<MeshRenderer>());
        }

        private void See(Renderer renderer)
        {
            if (looks.ContainsKey(renderer)) return;
            looks.Add(renderer, (renderer.sharedMaterials, renderer.gameObject.layer));
            // On the layer of the body, so a camera can show just the two.
            renderer.gameObject.layer = body.gameObject.layer;
            var clear = new Material[renderer.sharedMaterials.Length];
            for (int i = 0; i < clear.Length; i++) clear[i] = ghost;
            renderer.sharedMaterials = clear;
        }

        private void Restore()
        {
            foreach (var look in looks)
                if (look.Key)
                {
                    look.Key.sharedMaterials = look.Value.materials;
                    look.Key.gameObject.layer = look.Value.layer;
                }
            looks.Clear();
            foreach (var renderer in hidden)
                if (renderer) renderer.forceRenderingOff = false;
            hidden.Clear();
            if (patchObject) patchObject.SetActive(false);
            if (marker) marker.SetActive(false);
        }

        private void Prepare()
        {
            ghost = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            SeeThrough(ghost);
            ghost.color = new Color(0.62f, 0.7f, 0.8f, 0.28f);
            paint = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
            patch = new Mesh { name = "Seat contact", indexFormat = IndexFormat.UInt32 };
            patchObject = new GameObject("Seat contact", typeof(MeshFilter), typeof(MeshRenderer));
            patchObject.GetComponent<MeshFilter>().sharedMesh = patch;
            patchObject.GetComponent<MeshRenderer>().sharedMaterial = paint;
            marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            marker.name = "Hip bone";
            patchObject.layer = marker.layer = body.gameObject.layer;
            Destroy(marker.GetComponent<Collider>());
            marker.transform.localScale = Vector3.one * 0.03f;
            var yellow = marker.GetComponent<MeshRenderer>().material = new Material(paint);
            yellow.color = new Color(1f, 0.85f, 0.1f);
            // The hip bone inside stays visible through the paint.
            SeeThrough(paint);
            paint.renderQueue++;
            paint.color = new Color(1f, 1f, 1f, 0.7f);
        }

        private static void SeeThrough(Material material)
        {
            material.SetFloat("_Surface", 1f);
            material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_ZWrite", 0f);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.renderQueue = (int)RenderQueue.Transparent;
        }

        private void Draw()
        {
            var colors = new Color[vertices.Count];
            for (int i = 0; i < colors.Length; i++)
                colors[i] = float.IsNaN(gaps[i]) || gaps[i] > 0.05f ? new Color(0.75f, 0.78f, 0.82f) :
                    gaps[i] > Touch ? Color.Lerp(new Color(0.35f, 0.75f, 1f), new Color(0.75f, 0.78f, 0.82f), gaps[i] / 0.05f) :
                    gaps[i] >= -Touch ? new Color(0.15f, 0.8f, 0.3f) :
                    Color.Lerp(new Color(1f, 0.75f, 0.2f), new Color(0.9f, 0.1f, 0.1f), (-gaps[i] - Touch) / 0.015f);
            patch.Clear();
            patch.SetVertices(vertices);
            patch.SetColors(colors);
            patch.SetTriangles(triangles, 0);
            patchObject.SetActive(true);
            marker.SetActive(true);
            marker.transform.position = HipBone;
        }

        private void OnDisable()
        {
            Shown = false;
            Use(null);
        }

        private void OnDestroy()
        {
            if (marker) Destroy(marker.GetComponent<MeshRenderer>().sharedMaterial);
            Destroy(marker);
            Destroy(patchObject);
            Destroy(patch);
            Destroy(baked);
            Destroy(ghost);
            Destroy(paint);
        }
    }
}
