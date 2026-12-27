using System.Collections.Generic;
using UniVRM10;
using UnityEngine;

namespace PersonalAI.Character
{
    [DefaultExecutionOrder(11001)]
    [RequireComponent(typeof(Vrm10Instance))]
    public sealed class HairLimits : MonoBehaviour
    {
        private readonly Dictionary<Transform, Quaternion> rest = new Dictionary<Transform, Quaternion>();
        // First bones whose parent copies another strand instead of following the head.
        private readonly HashSet<Transform> copying = new HashSet<Transform>();
        private Vrm10Instance vrm;
        private GazeMotion gaze;
        private BodyLean lean;

        private void OnEnable()
        {
            vrm = GetComponent<Vrm10Instance>();
            gaze = GetComponent<GazeMotion>();
            lean = GetComponent<BodyLean>();
            foreach (var chain in vrm.SpringBone.Springs)
            {
                if (!chain.Name.StartsWith("hair_")) continue;
                var first = chain.Joints.Count > 0 ? chain.Joints[0].transform : null;
                if (first && first.parent.GetComponent<IVrm10Constraint>() != null) copying.Add(first);
                foreach (var joint in chain.Joints)
                    if (!rest.ContainsKey(joint.transform)) rest.Add(joint.transform, joint.transform.localRotation);
            }
        }

        private void LateUpdate()
        {
            // Both move the head away from where the clip has it.
            bool leaning = lean && lean.Angle > 0f, nodding = gaze && !gaze.AtRest || leaning;
            var nod = gaze ? gaze.Nod : Quaternion.identity;
            if (leaning) nod *= lean.Turn;
            foreach (var chain in vrm.SpringBone.Springs)
            {
                if (!chain.Name.StartsWith("hair_")) continue;
                for (int i = 0; i < chain.Joints.Count; i++)
                {
                    var bone = chain.Joints[i].transform;
                    if (!rest.TryGetValue(bone, out var initial)) continue;
                    // Looking down must not lift the long hair with the head. Only the fringe goes along.
                    // A strand that copies another one hangs down with it already.
                    if (nodding && i == 0 && chain.Name != "hair_front" && !copying.Contains(bone))
                    {
                        var parent = bone.parent.rotation;
                        initial = Quaternion.Inverse(parent) * Quaternion.Inverse(nod) * parent * initial;
                    }
                    float limit = chain.Name == "hair_front" ? 8f : i == 0 ? 13f : 12f + i;
                    float angle = Quaternion.Angle(initial, bone.localRotation);
                    float softStart = limit * 0.75f;
                    if (angle <= softStart) continue;
                    float range = limit - softStart;
                    float allowed = limit - range * Mathf.Exp(-(angle - softStart) / range);
                    bone.localRotation = Quaternion.RotateTowards(initial, bone.localRotation, allowed);
                }
            }
        }
    }
}
