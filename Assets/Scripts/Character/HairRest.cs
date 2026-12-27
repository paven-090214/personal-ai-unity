using System.Collections.Generic;
using UniVRM10;
using UnityEngine;

namespace PersonalAI.Character
{
    // Lays the long hair and the hem of the jacket on the seat while Kei sits. The spring bones do not know furniture,
    // and their few long bones would pass through it. This runs after them and changes nothing while Kei stands or walks.
    [DefaultExecutionOrder(11020)]
    [RequireComponent(typeof(Vrm10Instance), typeof(SitMotion))]
    public sealed class HairRest : MonoBehaviour
    {
        // Which springs of the model are laid on the seat. Another hairstyle or other clothes only need other entries here.
        [System.Serializable]
        public struct Strands
        {
            [Tooltip("Beginning of the names of the springs in the VRM.")] public string prefix;
            [Min(0f), Tooltip("Half the thickness, in metres.")] public float thickness;
            [Tooltip("Hangs down beside a narrow seat. Otherwise it stays on the seat.")] public bool hangs;
        }

        [SerializeField] private Strands[] strands =
        {
            new Strands { prefix = "hair_back", thickness = 0.07f, hangs = true },
            new Strands { prefix = "hem", thickness = 0.03f }
        };
        // How far before the front edge a strand begins to slide up onto the seat.
        [SerializeField, Min(0.01f)] private float slope = 0.2f;
        // What does not fit is pushed together. At least this share of a bone's length remains: 0.3 takes away up to 70 %.
        [SerializeField, Range(0.1f, 1f)] private float shortest = 0.3f;

        // How long the hair takes to follow, so that it never jumps from one side to the other.
        [SerializeField, Min(0.01f)] private float followTime = 0.12f;

        // Degrees per second.
        private const float FastestTurn = 240f;

        private sealed class Bone
        {
            public Transform joint, end;
            public Vector3 rest;
            public float length, thickness;
            public bool hangs;
            // Where the strand hangs, left or right of the middle. Zero in the middle.
            public float side;
            // How far it is turned away from where the springs left it, and how much of its length is shown.
            public Quaternion turn = Quaternion.identity;
            public float share = 1f;
        }

        private readonly List<Bone[]> chains = new List<Bone[]>();
        private Quaternion[] hanging;
        private SitMotion motion;
        private bool active;

        private void Start()
        {
            motion = GetComponent<SitMotion>();
            int longest = 0;
            foreach (var spring in GetComponent<Vrm10Instance>().SpringBone.Springs)
            {
                int kind = System.Array.FindIndex(strands, s => !string.IsNullOrEmpty(s.prefix) && spring.Name.StartsWith(s.prefix, System.StringComparison.Ordinal));
                // A single joint has no direction to lay down.
                if (kind < 0 || spring.Joints.Count < 2 || spring.Joints.Exists(j => !j)) continue;
                var bones = new Bone[spring.Joints.Count];
                float x = transform.InverseTransformPoint(spring.Joints[bones.Length - 1].transform.position).x;
                float side = Mathf.Abs(x) < 0.1f ? 0f : Mathf.Sign(x);
                for (int i = 0; i < bones.Length; i++)
                {
                    var joint = spring.Joints[i].transform;
                    // The last bone has no end of its own. The strand goes on about as far as the bone before it.
                    bool last = i == bones.Length - 1;
                    var end = last ? null : spring.Joints[i + 1].transform;
                    var rest = last ? bones[i - 1].rest : end.localPosition;
                    bones[i] = new Bone { joint = joint, end = end, rest = rest, length = joint.TransformVector(rest).magnitude, thickness = strands[kind].thickness, hangs = strands[kind].hangs, side = side };
                }
                chains.Add(bones);
                longest = Mathf.Max(longest, bones.Length);
            }
            hanging = new Quaternion[longest];
            foreach (var kind in strands)
                if (!GetComponent<Vrm10Instance>().SpringBone.Springs.Exists(s => !string.IsNullOrEmpty(kind.prefix) && s.Name.StartsWith(kind.prefix, System.StringComparison.Ordinal)))
                    Debug.LogWarning($"No spring of {name} begins with \"{kind.prefix}\". It will pass through furniture.", this);
        }

        private void LateUpdate()
        {
            bool sitting = motion.Stage != SitStage.Standing && motion.Space.Known;
            if (!sitting && !active) return;
            active = sitting;
            float follow = 1f - Mathf.Exp(-Time.deltaTime / followTime);
            foreach (var chain in chains)
            {
                // A bone that is turned here takes the next ones along. They keep hanging the way the springs left them.
                for (int i = 0; i < chain.Length; i++) hanging[i] = chain[i].joint.rotation;
                for (int i = 0; i < chain.Length; i++)
                {
                    var bone = chain[i];
                    if (bone.end) bone.end.localPosition = bone.rest;
                    else bone.joint.localScale = Vector3.one;
                    bone.joint.rotation = hanging[i];
                    var turn = Quaternion.identity;
                    float share = 1f;
                    if (sitting) Fit(bone, out turn, out share);
                    bone.turn = Quaternion.RotateTowards(bone.turn, Quaternion.Slerp(bone.turn, turn, follow), FastestTurn * Time.deltaTime);
                    bone.share = Mathf.Lerp(bone.share, share, follow);
                    // Back to the springs alone once nothing is left to see.
                    if (!sitting && Quaternion.Angle(bone.turn, Quaternion.identity) < 0.1f && bone.share > 0.999f)
                    {
                        bone.turn = Quaternion.identity;
                        bone.share = 1f;
                        continue;
                    }
                    active = true;
                    bone.joint.rotation = bone.turn * hanging[i];
                    if (sitting && bone.hangs) bone.share = Mathf.Min(bone.share, BeforeBack(bone));
                    if (bone.end) bone.end.localPosition = bone.rest * bone.share;
                    else bone.joint.localScale = Vector3.one * bone.share;
                }
            }
        }

        // While it still turns it may point into the backrest. Then only the part in front of it is shown.
        private float BeforeBack(Bone bone)
        {
            var space = motion.Space;
            var frame = motion.SeatPose;
            var inverse = Quaternion.Inverse(frame.rotation);
            var head = inverse * (bone.joint.position - frame.position);
            var end = inverse * (bone.joint.TransformPoint(bone.rest) - frame.position);
            if (space.openSides && (end.x > space.right || end.x < -space.left)) return 1f;
            float back = Back(space, end.y + KeiPosture.FloorDepth, 0f);
            if (end.z >= back || head.z <= back) return 1f;
            return Mathf.Max(shortest, (head.z - back) / (head.z - end.z));
        }

        // How to turn one bone so that its end stays on the seat, and how far to push it together when there is not enough room.
        private void Fit(Bone bone, out Quaternion turn, out float share)
        {
            turn = Quaternion.identity;
            share = 1f;
            var space = motion.Space;
            var frame = motion.SeatPose;
            var inverse = Quaternion.Inverse(frame.rotation);
            var joint = bone.joint.position;
            var along = bone.joint.TransformPoint(bone.rest) - joint;
            var head = inverse * (joint - frame.position);
            head.y = joint.y - (frame.position.y - KeiPosture.FloorDepth);
            var end = head + inverse * along;
            var goal = end;
            // A strand in the middle goes to where there is more room.
            float side = bone.side != 0f ? bone.side : space.right >= space.left ? 1f : -1f;
            float edge = side > 0f ? space.right : space.left;
            bool open = space.openSides && bone.hangs;
            // Past the side of a narrow seat only the floor is below.
            bool outer = open && bone.side != 0f;
            float beside = outer ? 1f : open ? Mathf.SmoothStep(0f, 1f, (side * head.x - edge + 0.05f) / 0.05f) : 0f;
            if (outer)
            {
                // The outer strands hang down beside it from the start.
                float over = Surface(space, end.z) / motion.SeatHeight, aside = side * (edge + bone.thickness) - head.x;
                if (side * (head.x + aside - end.x) > 0f)
                    goal.x = Mathf.Lerp(end.x, head.x + Mathf.Clamp(aside, -bone.length * 0.9f, bone.length * 0.9f), over);
                // In front of the backrest until it is past its side.
                float past = Mathf.SmoothStep(0f, 1f, (side * head.x - edge) / 0.05f);
                goal.z = Mathf.Lerp(Mathf.Max(goal.z, Back(space, goal.y, bone.thickness)), goal.z, past);
                goal = head + (goal - head).normalized * bone.length;
            }
            float surface = Surface(space, end.z) * (1f - beside) + bone.thickness;
            float deep = surface - end.y;
            if (deep > 0f && open && beside < 1f)
            {
                // Sweep it over the side. From there the next bone hangs down.
                float limit = bone.length * 0.98f;
                float aside = Mathf.Clamp(side * (edge + 2f * bone.thickness) - head.x, -limit, limit);
                float depth = Mathf.Max(Mathf.Min(end.z, head.z), Back(space, head.y, bone.thickness)) - head.z;
                float left = Mathf.Sqrt(Mathf.Max(0f, bone.length * bone.length - aside * aside));
                depth = Mathf.Clamp(depth, -left, left);
                float drop = Mathf.Sqrt(Mathf.Max(0f, left * left - depth * depth));
                var over = new Vector3(head.x + aside, Mathf.Max(head.y - drop, surface), head.z + depth);
                goal = Vector3.Lerp(end, over, Mathf.SmoothStep(0f, 1f, deep / 0.15f));
                goal = head + (goal - head).normalized * bone.length;
            }
            else if (deep > 0f)
            {
                // Lay the bone down. It keeps its length and slides away backwards.
                goal.y = Mathf.Min(surface, head.y + bone.length);
                float drop = goal.y - head.y, reach = Mathf.Sqrt(Mathf.Max(0f, bone.length * bone.length - drop * drop));
                var way = (new Vector2(end.x - head.x, end.z - head.z) + new Vector2(0f, -0.05f)).normalized * reach;
                goal.x = head.x + way.x;
                goal.z = head.z + way.y;
            }
            if (beside < 1f)
            {
                float back = Back(space, goal.y, bone.thickness);
                if (goal.z < back)
                {
                    // Turn aside in front of the backrest, away from an armrest close by.
                    float way = open || edge > 0.3f ? side : -side;
                    float drop = goal.y - head.y, depth = back - head.z;
                    goal.x = head.x + way * Mathf.Sqrt(Mathf.Max(0f, bone.length * bone.length - drop * drop - depth * depth));
                    goal.z = back;
                }
                if (!open && goal.y < space.backHeight + motion.SeatHeight)
                    goal.x = Mathf.Clamp(goal.x, -space.left + bone.thickness, space.right - bone.thickness);
            }
            if ((goal - end).sqrMagnitude < 1e-8f) return;
            var to = frame.rotation * (goal - head);
            if (to.sqrMagnitude < 1e-6f) return;
            turn = Quaternion.FromToRotation(along, to);
            share = Mathf.Clamp(to.magnitude / bone.length, shortest, 1f);
        }

        // Height of what lies under a strand: the seat, and a slope before its front edge.
        private float Surface(SeatSpace space, float z)
        {
            return motion.SeatHeight * Mathf.SmoothStep(1f, 0f, (z - space.front) / slope);
        }

        // Front of the backrest at this height, as a position along the way Kei faces.
        private float Back(SeatSpace space, float y, float thickness)
        {
            // The body slides back while it sits down and the strands follow late, so they keep more than their own thickness away.
            float above = y - motion.SeatHeight;
            if (space.back <= 0f) return float.NegativeInfinity;
            // Above its top the strand may lean over it, further with every centimetre.
            float over = 3f * Mathf.Max(0f, above - space.backHeight);
            return -space.back - over - Mathf.Max(0f, above) * Mathf.Tan(space.backLean * Mathf.Deg2Rad) + thickness * 2.2f;
        }
    }
}
