using System.Linq;
using UniVRM10;

namespace PersonalAI.Diagnostics
{
    internal sealed class HairPreview
    {
        private readonly Vrm10Instance vrm;
        private readonly Vrm10InstanceSpringBone.Spring[] chains;
        private bool enabled = true;

        public HairPreview(Vrm10Instance instance)
        {
            vrm = instance;
            chains = vrm.SpringBone.Springs.ToArray();
            foreach (var chain in chains.Where(IsHair))
            {
                foreach (var joint in chain.Joints)
                    joint.m_stiffnessForce = 4f;
            }
            vrm.Runtime.SpringBone.ReconstructSpringBone();
        }

        private static bool IsHair(Vrm10InstanceSpringBone.Spring chain)
        {
            return chain.Name.StartsWith("hair_", System.StringComparison.Ordinal);
        }

        public void SetEnabled(bool value)
        {
            if (value == enabled) return;
            enabled = value;
            var springs = vrm.SpringBone.Springs;
            vrm.Runtime.SpringBone.RestoreInitialTransform();
            springs.Clear();
            springs.AddRange(chains.Where(chain => enabled || !IsHair(chain)));
            vrm.Runtime.SpringBone.ReconstructSpringBone();
            vrm.Runtime.SpringBone.RestoreInitialTransform();
        }
    }
}
