using Natu.Presence.Detection;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.SDK3.Editor;
using VRC.Udon;

namespace Natu.Presence.Integrations.VRChat
{
    /// <summary>VRChat SDK - Worlds との連携。</summary>
    internal sealed class WorldSdkIntegration : PresenceIntegration
    {
        private SdkBuildMonitor<IVRCSdkWorldBuilderApi> _monitor;

        public override void Enable(IIntegrationHost host) => _monitor = new SdkBuildMonitor<IVRCSdkWorldBuilderApi>(host);

        public override void Disable() => _monitor?.Dispose();

        public override ActivityKind Classify(in EditTarget target) =>
            target.Object is UdonBehaviour || target.Object is AbstractUdonProgramSource ? ActivityKind.Udon : ActivityKind.None;

        public override ProjectKind DetectSceneKind() =>
            Object.FindObjectOfType<VRCSceneDescriptor>(true) != null ? ProjectKind.World : ProjectKind.General;
    }
}
