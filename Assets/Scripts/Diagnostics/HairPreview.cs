using System.Linq;
using UniVRM10;

namespace PersonalAI.Diagnostics
{
    internal sealed class HairPreview
    {
        private readonly Vrm10Instance vrm;
        private readonly Vrm10InstanceSpringBone.Spring[] chains;
        private bool enabled = true;

        public HairPreview(Vrm10Instance instance, bool tuned)
        {
            vrm = instance;
            chains = vrm.SpringBone.Springs.ToArray();
            SetProfile(tuned);
        }

        public void SetProfile(bool tuned)
        {
            foreach (var chain in chains.Where(IsHair))
            {
                for (int i = 0; i < chain.Joints.Count; i++)
                {
                    var joint = chain.Joints[i];
                    joint.m_stiffnessForce = !tuned ? 4f : chain.Name switch
                    {
                        "hair_front" => 7f,
                        "hair_sideL" or "hair_sideR" => 4.5f,
                        _ => i == 0 ? 4.5f : 3.2f
                    };
                    joint.m_dragForce = tuned && chain.Name == "hair_front" ? 0.32f : 0.4f;
                }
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
