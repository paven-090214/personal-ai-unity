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

        private void Awake()
        {
            vrm = GetComponent<Vrm10Instance>();
            foreach (var chain in vrm.SpringBone.Springs)
            {
                if (!chain.Name.StartsWith("hair_")) continue;
                foreach (var joint in chain.Joints)
                    rest[joint.transform] = joint.transform.localRotation;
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
                    float limit = chain.Name == "hair_front" ? 8f : i == 0 ? 13f : 12f;
                    bone.localRotation = Quaternion.RotateTowards(rest[bone], bone.localRotation, limit);
                }
            }
        }
    }
}
