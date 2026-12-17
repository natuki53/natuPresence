using System;
using System.Collections.Generic;
using System.Linq;
using Natu.Presence.Detection;
using Natu.Presence.Integrations;
using Natu.Presence.Integrations.VRChat;
using Natu.Presence.Storage;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using VRC.SDKBase.Editor;

namespace Natu.Presence.Tests
{
    internal sealed class SdkIntegrationTests
    {
        private sealed class Host : IIntegrationHost, IClock
        {
            public long Now;
            public readonly List<(WorkEventKind, WorkEventOutcome)> Outcomes = new List<(WorkEventKind, WorkEventOutcome)>();

            public IClock Clock => this;
            public OperationTracker Operations { get; } = new OperationTracker();
            public long Stamp => Now;
            public DateTime UtcNow => UnixTime.FromMs(Now);
            public void ReportOutcome(WorkEventKind kind, WorkEventOutcome outcome) => Outcomes.Add((kind, outcome));
        }

#pragma warning disable 67
        /// <summary>SDK の公開インターフェースだけを実装した、ビルダーの代わり。</summary>
        private sealed class FakeBuilder : IVRCSdkBuilderApi
        {
            public event EventHandler<object> OnSdkBuildStart;
            public event EventHandler<string> OnSdkBuildProgress;
            public event EventHandler<string> OnSdkBuildFinish;
            public event EventHandler<string> OnSdkBuildSuccess;
            public event EventHandler<string> OnSdkBuildError;
            public event EventHandler<SdkBuildState> OnSdkBuildStateChange;
            public event EventHandler OnSdkUploadStart;
            public event EventHandler<(string status, float percentage)> OnSdkUploadProgress;
            public event EventHandler<string> OnSdkUploadFinish;
            public event EventHandler<string> OnSdkUploadSuccess;
            public event EventHandler<string> OnSdkUploadError;
            public event EventHandler<SdkUploadState> OnSdkUploadStateChange;
            public SdkBuildState BuildState { get; set; }
            public SdkUploadState UploadState { get; set; }
            public EventHandler OnContentChanged { get; set; }
            public EventHandler OnShouldRevalidate { get; set; }
            public void ShowSettingsOptions() { }
            public bool IsValidBuilder(out string message)
            {
                message = null;
                return true;
            }
            public void Initialize() { }
            public void CreateBuilderErrorGUI(VisualElement root) { }
            public void CreateContentInfoGUI(VisualElement root) { }
            public void CreateBuildGUI(VisualElement root) { }
            public void CreateValidationsGUI(VisualElement root) { }
            public void RegisterBuilder(VRCSdkControlPanel baseBuilder) { }
            public void SelectAllComponents() { }
            public void CancelUpload() => throw new InvalidOperationException("SDK を操作してはならない");

            public void StartBuild()
            {
                BuildState = SdkBuildState.Building;
                OnSdkBuildStart?.Invoke(this, EventArgs.Empty);
            }

            public void EndBuild(bool success)
            {
                if (success) OnSdkBuildSuccess?.Invoke(this, "path");
                else OnSdkBuildError?.Invoke(this, "error");
                BuildState = success ? SdkBuildState.Success : SdkBuildState.Failure;
                OnSdkBuildFinish?.Invoke(this, "finished");
            }

            public void StartUpload()
            {
                UploadState = SdkUploadState.Uploading;
                OnSdkUploadStart?.Invoke(this, EventArgs.Empty);
            }

            public void EndUpload(bool success)
            {
                if (success) OnSdkUploadSuccess?.Invoke(this, "id");
                else OnSdkUploadError?.Invoke(this, "error");
                UploadState = success ? SdkUploadState.Success : SdkUploadState.Failure;
                OnSdkUploadFinish?.Invoke(this, "finished");
            }

            public bool HasSubscribers => OnSdkBuildStart != null || OnSdkUploadFinish != null;
        }
#pragma warning restore 67

        private Host _host;
        private FakeBuilder _builder;
        private SdkBuildMonitor<IVRCSdkBuilderApi> _monitor;

        [SetUp]
        public void SetUp()
        {
            _host = new Host();
            _builder = new FakeBuilder();
            _monitor = new SdkBuildMonitor<IVRCSdkBuilderApi>(_host);
            _monitor.Attach(_builder);
        }

        [TearDown]
        public void TearDown() => _monitor.Dispose();

        [TestCase(true, WorkEventOutcome.Success)]
        [TestCase(false, WorkEventOutcome.Failure)]
        public void TracksBuildAndUpload(bool success, WorkEventOutcome outcome)
        {
            _builder.StartBuild();
            Assert.That(_host.Operations.IsActive(ActivityKind.Building), Is.True);
            _builder.EndBuild(success);
            Assert.That(_host.Operations.IsActive(ActivityKind.Building), Is.False);
            _builder.StartUpload();
            Assert.That(_host.Operations.IsActive(ActivityKind.Uploading), Is.True);
            _builder.EndUpload(success);
            Assert.That(_host.Operations.IsActive(ActivityKind.Uploading), Is.False);
            Assert.That(_host.Outcomes, Is.EqualTo(new[] { (WorkEventKind.Build, outcome), (WorkEventKind.Upload, outcome) }));
        }

        [Test]
        public void ReleasesStateWhenSdkNeverReportsTheEnd()
        {
            _builder.StartUpload();
            _host.Now = 2 * 3_600_000;
            _host.Operations.Tick(_host.Now);
            Assert.That(_host.Operations.IsActive(ActivityKind.Uploading), Is.True, "長いアップロードを打ち切らない");
            _builder.UploadState = SdkUploadState.Idle; // 例外や中止で、終了の通知がないまま元に戻った
            _host.Now += 10_000;
            _host.Operations.Tick(_host.Now);
            Assert.That(_host.Operations.IsActive(ActivityKind.Uploading), Is.False);
            Assert.That(_host.Outcomes, Is.Empty);
        }

        [Test]
        public void ReleasesStateWhenPanelIsClosed()
        {
            _builder.StartBuild();
            _monitor.Attach(null);
            _host.Now = 10_000;
            _host.Operations.Tick(_host.Now);
            Assert.That(_host.Operations.IsActive(ActivityKind.Building), Is.False);
        }

        [Test]
        public void RemovesSubscriptions()
        {
            var other = new FakeBuilder();
            _monitor.Attach(other);
            Assert.That((_builder.HasSubscribers, other.HasSubscribers), Is.EqualTo((false, true)));
            _monitor.Dispose();
            Assert.That(other.HasSubscribers, Is.False);
        }

        [Test]
        public void DetectsOperationAlreadyInProgress()
        {
            var busy = new FakeBuilder { UploadState = SdkUploadState.Uploading };
            _monitor.Attach(busy);
            Assert.That(_host.Operations.IsActive(ActivityKind.Uploading), Is.True);
        }

        private static Type FindType(string name) => AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetType(name)).FirstOrDefault(t => t != null && typeof(UnityEngine.Object).IsAssignableFrom(t));

        // 導入されている SDK と外部ツールの実際の型で判定を確かめる。導入されていないものは対象外になる。
        [TestCase("VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu", ActivityKind.ExpressionsMenu)]
        [TestCase("VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters", ActivityKind.ExpressionParameters)]
        [TestCase("VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone", ActivityKind.PhysBone)]
        [TestCase("VRC.SDK3.Dynamics.Contact.Components.VRCContactSender", ActivityKind.Gimmick)]
        [TestCase("VRC.SDK3.Dynamics.Constraint.Components.VRCParentConstraint", ActivityKind.Gimmick)]
        [TestCase("nadena.dev.modular_avatar.core.ModularAvatarMergeArmature", ActivityKind.Costume)]
        [TestCase("nadena.dev.modular_avatar.core.ModularAvatarBoneProxy", ActivityKind.Accessory)]
        [TestCase("nadena.dev.modular_avatar.core.ModularAvatarVisibleHeadAccessory", ActivityKind.Accessory)]
        [TestCase("nadena.dev.modular_avatar.core.ModularAvatarObjectToggle", ActivityKind.ObjectToggle)]
        [TestCase("nadena.dev.modular_avatar.core.ModularAvatarShapeChanger", ActivityKind.BlendShape)]
        [TestCase("nadena.dev.modular_avatar.core.ModularAvatarMaterialSetter", ActivityKind.MaterialSwitch)]
        [TestCase("nadena.dev.modular_avatar.core.ModularAvatarMaterialSwap", ActivityKind.MaterialSwitch)]
        [TestCase("nadena.dev.modular_avatar.core.ModularAvatarMeshSettings", ActivityKind.MeshSettings)]
        [TestCase("nadena.dev.modular_avatar.core.ModularAvatarMeshCutter", ActivityKind.MeshSettings)]
        [TestCase("nadena.dev.modular_avatar.core.ModularAvatarRemoveVertexColor", ActivityKind.MeshSettings)]
        [TestCase("nadena.dev.modular_avatar.core.ModularAvatarScaleAdjuster", ActivityKind.ScaleAdjustment)]
        [TestCase("nadena.dev.modular_avatar.core.ModularAvatarBlendshapeSync", ActivityKind.BlendShapeSync)]
        [TestCase("nadena.dev.modular_avatar.core.ModularAvatarPBBlocker", ActivityKind.PhysBone)]
        [TestCase("nadena.dev.modular_avatar.core.ModularAvatarGlobalCollider", ActivityKind.ColliderSetup)]
        [TestCase("nadena.dev.modular_avatar.core.ModularAvatarMenuItem", ActivityKind.MenuSetup)]
        [TestCase("nadena.dev.modular_avatar.core.ModularAvatarMenuInstaller", ActivityKind.MenuSetup)]
        [TestCase("nadena.dev.modular_avatar.core.ModularAvatarMenuGroup", ActivityKind.MenuSetup)]
        [TestCase("nadena.dev.modular_avatar.core.ModularAvatarParameters", ActivityKind.ParameterSetup)]
        [TestCase("nadena.dev.modular_avatar.core.ModularAvatarSyncParameterSequence", ActivityKind.ParameterSetup)]
        [TestCase("nadena.dev.modular_avatar.core.ModularAvatarMergeAnimator", ActivityKind.Animator)]
        [TestCase("nadena.dev.modular_avatar.core.ModularAvatarMergeBlendTree", ActivityKind.Animator)]
        [TestCase("VRC.Udon.UdonBehaviour", ActivityKind.Udon)]
        [TestCase("UdonSharp.UdonSharpProgramAsset", ActivityKind.Udon)]
        public void ClassifiesInstalledTypes(string typeName, ActivityKind expected)
        {
            var type = FindType(typeName);
            if (type == null) Assert.Ignore(typeName + " is not installed");
            var holder = new GameObject("test");
            UnityEngine.Object target = null;
            using (var integrations = new IntegrationSet(_host))
            {
                try
                {
                    target = typeof(Component).IsAssignableFrom(type) ? holder.AddComponent(type) : (UnityEngine.Object)ScriptableObject.CreateInstance(type);
                    Assert.That(integrations.Classify(new EditTarget(target)), Is.EqualTo(expected));
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(target);
                    UnityEngine.Object.DestroyImmediate(holder);
                }
            }
        }

        [Test]
        public void DetectsObjectToggleAndPoiyomiEditsThroughUnityUndo()
        {
            var type = FindType("nadena.dev.modular_avatar.core.ModularAvatarObjectToggle");
            var shader = Shader.Find(".poiyomi/Poiyomi Toon");
            if (type == null || shader == null) Assert.Ignore("Modular Avatar and Poiyomi Toon are required");
            var holder = new GameObject("sample");
            var material = new Material(shader);
            try
            {
                var toggle = (Behaviour)holder.AddComponent(type);
                using (var integrations = new IntegrationSet(_host))
                using (var detector = new EditingDetector(_host, integrations.Classify, () => { }))
                {
                    UnityEditor.Undo.RecordObject(toggle, "Toggle");
                    toggle.enabled = !toggle.enabled;
                    UnityEditor.Undo.FlushUndoRecordObjects();
                    Assert.That(detector.Signal.Kind, Is.EqualTo(ActivityKind.ObjectToggle));
                    UnityEditor.Undo.RecordObject(material, "Color");
                    material.SetColor("_Color", Color.green);
                    UnityEditor.Undo.FlushUndoRecordObjects();
                    Assert.That(detector.Signal.Kind, Is.EqualTo(ActivityKind.PoiyomiMaterial));
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(material);
                UnityEngine.Object.DestroyImmediate(holder);
            }
        }

        [TestCase("lilToon")]
        [TestCase("Hidden/lilToonTransparentOutline")]
        [TestCase("_lil/lilToonMulti")]
        [TestCase("_lil/[Optional] lilToonOverlay")]
        public void DetectsLilToonColorEdits(string shaderName)
        {
            var shader = Shader.Find(shaderName);
            if (shader == null) Assert.Ignore(shaderName + " is not installed");
            var material = new Material(shader);
            try
            {
                using (var integrations = new IntegrationSet(_host))
                using (var detector = new EditingDetector(_host, integrations.Classify, () => { }))
                {
                    UnityEditor.Undo.RecordObject(material, "Color");
                    material.SetColor("_Color", Color.green);
                    UnityEditor.Undo.FlushUndoRecordObjects();
                    Assert.That(detector.Signal.Kind, Is.EqualTo(ActivityKind.LilToonMaterial));
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(material); }
        }

        [Test]
        public void FollowsShaderChangesOnTheSameMaterial()
        {
            var shader = Shader.Find(".poiyomi/Poiyomi Toon");
            if (shader == null) Assert.Ignore("Poiyomi Toon is not installed");
            var material = new Material(shader);
            try
            {
                using (var integrations = new IntegrationSet(_host))
                {
                    Assert.That(integrations.Classify(new EditTarget(material)), Is.EqualTo(ActivityKind.PoiyomiMaterial));
                    var lilToon = Shader.Find("lilToon");
                    if (lilToon != null)
                    {
                        material.shader = lilToon;
                        Assert.That(integrations.Classify(new EditTarget(material)), Is.EqualTo(ActivityKind.LilToonMaterial));
                    }
                    material.shader = Shader.Find("Standard");
                    Assert.That(integrations.Classify(new EditTarget(material)), Is.EqualTo(ActivityKind.Material));
                    material.shader = shader;
                    Assert.That(integrations.Classify(new EditTarget(material, "m_Shader")), Is.EqualTo(ActivityKind.PoiyomiMaterial));
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(material); }
        }

        [TestCase("VRC.SDK3.Avatars.Components.VRCAvatarDescriptor", ProjectKind.Avatar)]
        [TestCase("VRC.SDK3.Components.VRCSceneDescriptor", ProjectKind.World)]
        public void DetectsKindFromScene(string typeName, ProjectKind expected)
        {
            var type = FindType(typeName);
            if (type == null) Assert.Ignore(typeName + " is not installed");
            var root = new GameObject("MyAvatar");
            var child = new GameObject("child");
            child.transform.SetParent(root.transform);
            using (var integrations = new IntegrationSet(_host))
            {
                try
                {
                    root.AddComponent(type);
                    Assert.That(integrations.DetectSceneKind(), Is.EqualTo(expected));
                    Assert.That(integrations.FindAvatarName(child), Is.EqualTo(expected == ProjectKind.Avatar ? "MyAvatar" : null));
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(root);
                }
            }
        }

        [Test]
        public void ReadsSdkFromPackages()
        {
            Assert.That(ProjectEnvironment.SdkVersion, Does.Match(@"^\d+\.\d+\.\d+"));
#if UDON
            Assert.That(ProjectEnvironment.Kind, Is.EqualTo(ProjectKind.World));
#else
            Assert.That(ProjectEnvironment.Kind, Is.EqualTo(ProjectKind.Avatar));
#endif
        }
    }
}
