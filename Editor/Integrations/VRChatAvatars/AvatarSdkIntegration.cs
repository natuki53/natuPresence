using Natu.Presence.Detection;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDK3A.Editor;
using VRC.SDKBase;

namespace Natu.Presence.Integrations.VRChat
{
    /// <summary>VRChat SDK - Avatars との連携。</summary>
    internal sealed class AvatarSdkIntegration : PresenceIntegration
    {
        private SdkBuildMonitor<IVRCSdkAvatarBuilderApi> _monitor;

        public override void Enable(IIntegrationHost host) => _monitor = new SdkBuildMonitor<IVRCSdkAvatarBuilderApi>(host);

        public override void Disable() => _monitor?.Dispose();

        public override ActivityKind Classify(in EditTarget target)
        {
            switch (target.Object)
            {
                case VRCExpressionsMenu _: return ActivityKind.ExpressionsMenu;
                case VRCExpressionParameters _: return ActivityKind.ExpressionParameters;
                case VRC_AvatarParameterDriver _:
                case VRC_AnimatorTrackingControl _:
                case VRC_AnimatorLayerControl _:
                case VRC_PlayableLayerControl _: return ActivityKind.Animator;
                default: return ActivityKind.None;
            }
        }

        public override string FindAvatarName(GameObject selected)
        {
            var descriptor = selected.GetComponentInParent<VRCAvatarDescriptor>(true);
            return descriptor == null ? null : descriptor.gameObject.name;
        }

        public override ProjectKind DetectSceneKind() =>
            Object.FindObjectOfType<VRCAvatarDescriptor>(true) != null ? ProjectKind.Avatar : ProjectKind.General;
    }
}
