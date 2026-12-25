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
        private Vrm10Instance vrm;

        private void OnEnable()
        {
            vrm = GetComponent<Vrm10Instance>();
            foreach (var chain in vrm.SpringBone.Springs)
            {
                if (!chain.Name.StartsWith("hair_")) continue;
                foreach (var joint in chain.Joints)
                    if (!rest.ContainsKey(joint.transform)) rest.Add(joint.transform, joint.transform.localRotation);
            }
        }

        private void LateUpdate()
        {
            foreach (var chain in vrm.SpringBone.Springs)
            {
                if (!chain.Name.StartsWith("hair_")) continue;
                for (int i = 0; i < chain.Joints.Count; i++)
                {
                    var bone = chain.Joints[i].transform;
                    if (!rest.TryGetValue(bone, out var initial)) continue;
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
