using Natu.Presence.Detection;
using VRC.Dynamics;

namespace Natu.Presence.Integrations.VRChat
{
    /// <summary>アバターとワールドの両方で使える、PhysBone・Contact・Constraint の編集を検知する。</summary>
    internal sealed class DynamicsIntegration : PresenceIntegration
    {
        public override ActivityKind Classify(in EditTarget target)
        {
            switch (target.Object)
            {
                case VRCPhysBoneBase _:
                case VRCPhysBoneColliderBase _: return ActivityKind.PhysBone;
                case ContactBase _:
                case VRCConstraintBase _: return ActivityKind.Gimmick;
                default: return ActivityKind.None;
            }
        }
    }
}
