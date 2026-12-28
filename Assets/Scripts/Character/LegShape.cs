using System.Collections.Generic;
using UnityEngine;

namespace PersonalAI.Character
{
    // How thick the thighs, the calves and the feet are, as a row of flattened balls along each bone. It is measured from the skin and the
    // shoes of the model, so another body needs no other numbers.
    internal sealed class LegShape
    {
        private struct Ball
        {
            // 0 thigh, 1 calf, 2 foot.
            public int part;
            // Share of the way from one joint to the next, and how far the middle lies in front of the bone and to the right.
            public float along, ahead, aside;
            // Half of its size from front to back and from side to side, and the larger of both.
            public float deep, wide, radius;
        }

        // Up at the hips the thighs always touch.
        private static readonly float[] Thigh = { 0.4f, 0.55f, 0.7f, 0.85f, 1f }, Calf = { 0.12f, 0.25f, 0.38f, 0.51f, 0.64f, 0.77f, 0.9f };
        private static readonly float[] Shoe = { 0.1f, 0.37f, 0.63f, 0.9f };
        private readonly Ball[][] balls = new Ball[2][];
        private readonly Vector3[][] places = new Vector3[2][];
        // Degrees by which the line from the ankle to the ball of the foot points down while the foot stands flat.
        private float slope;
        // From the hip joint to the ankle.
        public float Length { get; private set; }
        // Two feet beside each other need this much between their middle lines.
        public float Foot { get; private set; }

        // Returns nothing when the model has no legs that can be measured.
        public static LegShape Measure(Animator animator, Transform actor)
        {
            if (!animator.isHuman) return null;
            var human = new Dictionary<Transform, HumanBodyBones>();
            for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
                if (animator.GetBoneTransform((HumanBodyBones)i)) human[animator.GetBoneTransform((HumanBodyBones)i)] = (HumanBodyBones)i;
            // The skin is the mesh with the face. Of the clothes only what is below the knees counts, a skirt gives way.
            SkinnedMeshRenderer skin = null;
            var renderers = actor.GetComponentsInChildren<SkinnedMeshRenderer>();
            foreach (var renderer in renderers)
                if (renderer.sharedMesh && renderer.sharedMesh.isReadable && (!skin || renderer.sharedMesh.blendShapeCount > skin.sharedMesh.blendShapeCount)) skin = renderer;
            if (!skin) return null;
            var points = new Dictionary<HumanBodyBones, List<Vector3>>();
            var baked = new Mesh();
            var vertices = new List<Vector3>();
            foreach (var renderer in renderers)
            {
                if (!renderer.sharedMesh || !renderer.sharedMesh.isReadable) continue;
                var weights = renderer.sharedMesh.boneWeights;
                if (weights.Length == 0) continue;
                renderer.BakeMesh(baked, true);
                baked.GetVertices(vertices);
                var owners = new HumanBodyBones[renderer.bones.Length];
                for (int i = 0; i < owners.Length; i++)
                {
                    var bone = renderer.bones[i];
                    while (bone && !human.ContainsKey(bone)) bone = bone.parent;
                    owners[i] = bone ? human[bone] : HumanBodyBones.LastBone;
                }
                for (int i = 0; i < vertices.Count; i++)
                {
                    var owner = owners[weights[i].boneIndex0];
                    if (owner == HumanBodyBones.LeftToes) owner = HumanBodyBones.LeftFoot;
                    if (owner == HumanBodyBones.RightToes) owner = HumanBodyBones.RightFoot;
                    bool thigh = owner == HumanBodyBones.LeftUpperLeg || owner == HumanBodyBones.RightUpperLeg;
                    if (thigh && renderer != skin || !thigh && owner != HumanBodyBones.LeftLowerLeg && owner != HumanBodyBones.RightLowerLeg &&
                        owner != HumanBodyBones.LeftFoot && owner != HumanBodyBones.RightFoot) continue;
                    if (!points.TryGetValue(owner, out var list)) points[owner] = list = new List<Vector3>();
                    list.Add(renderer.transform.TransformPoint(vertices[i]));
                }
            }
            Object.Destroy(baked);
            var shape = new LegShape();
            for (int leg = 0; leg < 2; leg++)
            {
                HumanBodyBones upper = leg == 0 ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg, lower = leg == 0 ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg,
                    foot = leg == 0 ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot, toe = leg == 0 ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes;
                if (!animator.GetBoneTransform(toe) || !points.ContainsKey(upper) || !points.ContainsKey(lower) || !points.ContainsKey(foot)) return null;
                Vector3 hip = animator.GetBoneTransform(upper).position, knee = animator.GetBoneTransform(lower).position, ankle = animator.GetBoneTransform(foot).position;
                var found = new List<Ball>();
                Slices(found, 0, points[upper], Thigh, hip, knee, actor.forward);
                Slices(found, 1, points[lower], Calf, knee, ankle, actor.forward);
                // From the heel to the tip of the shoe.
                float back = float.PositiveInfinity, front = float.NegativeInfinity;
                foreach (var point in points[foot])
                {
                    float ahead = Vector3.Dot(point - ankle, actor.forward);
                    back = Mathf.Min(back, ahead);
                    front = Mathf.Max(front, ahead);
                }
                Slices(found, 2, points[foot], Shoe, ankle + actor.forward * back, ankle + actor.forward * front, Vector3.up);
                for (int i = 0; i < found.Count; i++)
                {
                    var ball = found[i];
                    // Metres from the ankle, because the ball of the foot is not where the shoe ends.
                    if (ball.part == 2) ball.along = Mathf.Lerp(back, front, ball.along);
                    found[i] = ball;
                }
                float wide = 0f;
                foreach (var ball in found)
                    if (ball.part == 2) wide = Mathf.Max(wide, ball.wide);
                shape.Foot += wide;
                shape.balls[leg] = found.ToArray();
                shape.places[leg] = new Vector3[found.Count];
                var flat = animator.GetBoneTransform(toe).position - ankle;
                shape.slope += Mathf.Atan2(-flat.y, new Vector2(flat.x, flat.z).magnitude) * Mathf.Rad2Deg * 0.5f;
                shape.Length += (Vector3.Distance(hip, knee) + Vector3.Distance(knee, ankle)) * 0.5f;
            }
            return shape;
        }

        private static void Slices(List<Ball> found, int part, List<Vector3> points, float[] shares, Vector3 from, Vector3 to, Vector3 ahead)
        {
            var way = to - from;
            float length = way.magnitude;
            way /= length;
            ahead = Vector3.ProjectOnPlane(ahead, way).normalized;
            var right = Vector3.Cross(Vector3.up, part == 2 ? way : ahead).normalized;
            float half = (shares[1] - shares[0]) * 0.6f;
            foreach (float share in shares)
            {
                Vector2 least = Vector2.positiveInfinity, most = Vector2.negativeInfinity;
                foreach (var point in points)
                {
                    float along = Vector3.Dot(point - from, way) / length;
                    if (Mathf.Abs(along - share) > half) continue;
                    var seen = new Vector2(Vector3.Dot(point - from, ahead), Vector3.Dot(point - from, right));
                    least = Vector2.Min(least, seen);
                    most = Vector2.Max(most, seen);
                }
                if (most.x < least.x) continue;
                var middle = (least + most) * 0.5f;
                var size = (most - least) * 0.5f;
                found.Add(new Ball { part = part, along = share, ahead = middle.x, aside = middle.y, deep = size.x, wide = size.y, radius = Mathf.Max(size.x, size.y) });
            }
        }

        // How deep the legs are in each other, in metres. Below zero: how far they are apart. Facing: where the knees point.
        public float Overlap(Leg left, Leg right, Vector3 leftFacing, Vector3 rightFacing)
        {
            Put(0, left, leftFacing);
            Put(1, right, rightFacing);
            float most = float.NegativeInfinity;
            for (int i = 0; i < balls[0].Length; i++)
            {
                var place = places[0][i];
                float radius = balls[0][i].radius;
                for (int j = 0; j < balls[1].Length; j++)
                {
                    float x = place.x - places[1][j].x, y = place.y - places[1][j].y, z = place.z - places[1][j].z;
                    float near = radius + balls[1][j].radius - most, apart = x * x + y * y + z * z;
                    if (near <= 0f || apart >= near * near) continue;
                    // The legs are not round. What counts is their size on the line between both.
                    float distance = Mathf.Sqrt(apart);
                    var line = distance > 0.0001f ? new Vector3(x, y, z) / distance : Vector3.right;
                    most = Mathf.Max(most, Size(0, i, line) + Size(1, j, line) - distance);
                }
            }
            return most;
        }

        private readonly Vector3[] aheads = new Vector3[6], acrosses = new Vector3[6];

        private float Size(int leg, int ball, Vector3 line)
        {
            var it = balls[leg][ball];
            float ahead = Vector3.Dot(line, aheads[leg * 3 + it.part]), across = Vector3.Dot(line, acrosses[leg * 3 + it.part]);
            float deep = ahead * it.deep, wide = across * it.wide;
            // Along the bone it is as large as it is wide.
            return Mathf.Sqrt(deep * deep + wide * wide + Mathf.Max(0f, 1f - ahead * ahead - across * across) * it.wide * it.wide);
        }

        private void Put(int leg, Leg joints, Vector3 facing)
        {
            var across = Vector3.Cross(Vector3.up, facing).normalized;
            Vector3 thigh = joints.lower - joints.upper, calf = joints.foot - joints.lower, foot = (joints.toe - joints.foot).normalized;
            Vector3 thighAhead = Vector3.Cross(across, -thigh).normalized, calfAhead = Vector3.Cross(across, -calf).normalized;
            // The line from the ankle to the ball slopes down while the foot stands flat.
            Vector3 footAcross = Vector3.Cross(Vector3.up, foot).normalized, sole = Quaternion.AngleAxis(-slope, footAcross) * foot, footUp = Vector3.Cross(sole, footAcross);
            aheads[leg * 3] = thighAhead;
            aheads[leg * 3 + 1] = calfAhead;
            aheads[leg * 3 + 2] = footUp;
            acrosses[leg * 3] = acrosses[leg * 3 + 1] = across;
            acrosses[leg * 3 + 2] = footAcross;
            for (int i = 0; i < balls[leg].Length; i++)
            {
                var ball = balls[leg][i];
                places[leg][i] = ball.part == 0 ? joints.upper + thigh * ball.along + thighAhead * ball.ahead + across * ball.aside :
                    ball.part == 1 ? joints.lower + calf * ball.along + calfAhead * ball.ahead + across * ball.aside :
                    joints.foot + sole * ball.along + footUp * ball.ahead + footAcross * ball.aside;
            }
        }

    }
}
