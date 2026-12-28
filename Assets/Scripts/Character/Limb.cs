using UnityEngine;

namespace PersonalAI.Character
{
    // Shared by the arms and the legs.
    internal static class Limb
    {
        // Without a human avatar the children named like the human bones are used.
        public static Transform Find(Animator animator, Transform model, HumanBodyBones bone)
        {
            if (animator && animator.isHuman) return animator.GetBoneTransform(bone);
            foreach (var child in model.GetComponentsInChildren<Transform>())
                if (child.name == bone.ToString()) return child;
            return null;
        }

        // Turns two bones so that the end comes to the target, with the joint between them on the side of the pole.
        // Returns by how many metres it falls short.
        public static float Solve(Transform upper, Transform lower, Transform end, Vector3 target, Vector3 pole)
        {
            var root = upper.position;
            float first = Vector3.Distance(root, lower.position), second = Vector3.Distance(lower.position, end.position);
            var way = target - root;
            float distance = way.magnitude, longest = (first + second) * 0.9995f;
            if (distance < 0.0001f) return 0f;
            way /= distance;
            float length = Mathf.Clamp(distance, Mathf.Abs(first - second) + 0.001f, longest);
            var joint = Joint(root, first, second, target, pole);
            upper.rotation = Quaternion.FromToRotation(lower.position - root, joint - root) * upper.rotation;
            lower.rotation = Quaternion.FromToRotation(end.position - lower.position, root + way * length - lower.position) * lower.rotation;
            return Mathf.Max(0f, distance - longest);
        }

        // Where the joint between two bones of these lengths is when the end comes to the target, or as close as it gets.
        public static Vector3 Joint(Vector3 root, float first, float second, Vector3 target, Vector3 pole)
        {
            var way = target - root;
            float distance = Mathf.Max(way.magnitude, 0.0001f);
            way /= distance;
            float length = Mathf.Clamp(distance, Mathf.Abs(first - second) + 0.001f, (first + second) * 0.9995f);
            float cos = Mathf.Clamp((first * first + length * length - second * second) / (2f * first * length), -1f, 1f);
            var side = Vector3.ProjectOnPlane(pole, way).normalized;
            return root + (way * cos + side * Mathf.Sqrt(1f - cos * cos)) * first;
        }

        // Which way the joint in the middle points now.
        public static Vector3 Pole(Transform upper, Transform lower, Transform end)
        {
            return Vector3.ProjectOnPlane(lower.position - upper.position, end.position - upper.position);
        }

        // A pose that is given from another one, in the space of that one.
        public static Pose In(this Pose from, Pose local) => new Pose(from.position + from.rotation * local.position, from.rotation * local.rotation);

        // The other way round: how the pose looks from this one.
        public static Pose See(this Pose from, Pose world)
        {
            var back = Quaternion.Inverse(from.rotation);
            return new Pose(back * (world.position - from.position), back * world.rotation);
        }
    }
}
