using System.Collections.Generic;
using Natu.Presence.Detection;
using Natu.Presence.Integrations;
using NUnit.Framework;
using UnityEditor.Animations;
using UnityEngine;

namespace Natu.Presence.Tests
{
    internal sealed class DetectionTests
    {
        private const long Hour = 3_600_000;

        private static ActivityInputs Inputs(params ActivityKind[] operations)
        {
            var tracker = new OperationTracker();
            foreach (var kind in operations) tracker.Begin(kind, 0, null, Hour);
            return new ActivityInputs { Operations = tracker, Project = ProjectKind.Avatar, MsSinceEditing = Hour };
        }

        [Test]
        public void AppliesPriority()
        {
            var order = new[]
            {
                ActivityKind.Uploading, ActivityKind.Building, ActivityKind.SwitchingTarget, ActivityKind.Compiling,
                ActivityKind.Importing, ActivityKind.LightmapBaking,
            };
            for (var i = 0; i < order.Length; i++)
            {
                var rest = new List<ActivityKind>(order).GetRange(i, order.Length - i);
                rest.Reverse();
                var inputs = Inputs(rest.ToArray());
                inputs.IsPlaying = inputs.IsAway = true;
                Assert.That(ActivityResolver.Resolve(inputs).Kind, Is.EqualTo(order[i]));
            }
        }

        [Test]
        public void ResolvesPlayAwayEditingAndGeneric()
        {
            var inputs = Inputs();
            inputs.Editing = new ActivitySignal(ActivityKind.PhysBone, Confidence.Certain);
            inputs.MsSinceEditing = 1000;
            inputs.IsPlaying = true;
            Assert.That(ActivityResolver.Resolve(inputs).Kind, Is.EqualTo(ActivityKind.Testing));
            inputs.IsPaused = true;
            Assert.That(ActivityResolver.Resolve(inputs).Kind, Is.EqualTo(ActivityKind.TestPaused));
            inputs.IsAway = true;
            Assert.That(ActivityResolver.Resolve(inputs).Kind, Is.EqualTo(ActivityKind.Away));
            inputs.IsPlaying = inputs.IsAway = false;
            Assert.That(ActivityResolver.Resolve(inputs).Kind, Is.EqualTo(ActivityKind.PhysBone));
            inputs.Project = ProjectKind.World;
            inputs.Editing = new ActivitySignal(ActivityKind.ExpressionsMenu, Confidence.Certain);
            Assert.That(ActivityResolver.Resolve(inputs).Kind, Is.EqualTo(ActivityKind.WorldEditing), "種類に合わない推定は使わない");
            inputs.Project = ProjectKind.Avatar;
            inputs.Editing = new ActivitySignal(ActivityKind.PhysBone, Confidence.Low);
            Assert.That(ActivityResolver.Resolve(inputs).Kind, Is.EqualTo(ActivityKind.AvatarEditing));
            inputs.MsSinceInteraction = ActivityResolver.WaitingAfterMs + 1;
            Assert.That(ActivityResolver.Resolve(inputs).Kind, Is.EqualTo(ActivityKind.Waiting));
        }

        [Test]
        public void KeepsLilToonUntilFiveMinutesAfterTheLastEditWhileActive()
        {
            var clock = new FakeClock();
            var inputs = Inputs();
            using (var detector = new EditingDetector(clock, _ => ActivityKind.None, () => { }))
            {
                ActivityKind Resolve(long idleMs = 0)
                {
                    inputs.Editing = detector.Signal;
                    inputs.MsSinceEditing = clock.Stamp - detector.SignalStamp;
                    inputs.MsSinceInteraction = idleMs;
                    return ActivityResolver.Resolve(inputs).Kind;
                }

                detector.Report(ActivityKind.LilToonMaterial);
                clock.Advance(15_000);
                Assert.That(Resolve(15_000), Is.EqualTo(ActivityKind.LilToonMaterial));
                clock.Advance(165_001);
                Assert.That(Resolve(180_001), Is.EqualTo(ActivityKind.Waiting));
                detector.Report(ActivityKind.LilToonMaterial);
                clock.Advance(300_000);
                Assert.That(Resolve(), Is.EqualTo(ActivityKind.LilToonMaterial));
                clock.Advance(1);
                Assert.That(Resolve(), Is.EqualTo(ActivityKind.AvatarEditing));
            }
        }

        [Test]
        public void ReleasesOperationsThatNeverReportTheirEnd()
        {
            var tracker = new OperationTracker();
            var ended = new List<(ActivityKind, long, bool)>();
            tracker.Ended += (kind, duration, timedOut) => ended.Add((kind, duration, timedOut));
            var running = true;
            tracker.Begin(ActivityKind.Uploading, 0, () => running, 1000);
            tracker.Begin(ActivityKind.Importing, 0, null, 1000);
            tracker.Tick(5000);
            Assert.That(tracker.IsActive(ActivityKind.Uploading), Is.True, "実行中と確認できる間は打ち切らない");
            Assert.That(tracker.IsActive(ActivityKind.Importing), Is.False);
            running = false;
            tracker.Tick(6000);
            tracker.Tick(9000);
            Assert.That(tracker.IsActive(ActivityKind.Uploading), Is.False);
            Assert.That(ended, Is.EqualTo(new[] { (ActivityKind.Importing, 5000L, true), (ActivityKind.Uploading, 9000L, true) }));
        }

        [Test]
        public void NotifiesOncePerOperation()
        {
            var tracker = new OperationTracker();
            int began = 0, ended = 0;
            tracker.Began += () => began++;
            tracker.Ended += (_, __, ___) => ended++;
            tracker.Begin(ActivityKind.Building, 0, null, 10);
            tracker.Begin(ActivityKind.Building, 1, null, 10);
            tracker.End(ActivityKind.Building, 2);
            tracker.End(ActivityKind.Building, 3);
            Assert.That((began, ended), Is.EqualTo((1, 1)));
        }

        [Test]
        public void ClassifiesUnityObjects()
        {
            var material = new Material(Shader.Find("Standard"));
            var clip = new AnimationClip();
            var controller = new AnimatorController();
            var gameObject = new GameObject("test", typeof(SkinnedMeshRenderer), typeof(Light));
            try
            {
                Assert.That(Classify(material), Is.EqualTo(ActivityKind.Material));
                Assert.That(Classify(material, "m_Shader"), Is.EqualTo(ActivityKind.Shader));
                Assert.That(Classify(clip), Is.EqualTo(ActivityKind.Animation));
                Assert.That(Classify(controller), Is.EqualTo(ActivityKind.Animator));
                Assert.That(Classify(gameObject.GetComponent<Light>()), Is.EqualTo(ActivityKind.Lighting));
                Assert.That(Classify(gameObject.GetComponent<SkinnedMeshRenderer>(), "m_BlendShapeWeights.Array.data[0]"), Is.EqualTo(ActivityKind.BlendShape));
                Assert.That(Classify(gameObject.transform, "m_LocalPosition.x"), Is.EqualTo(ActivityKind.ObjectPlacement));
                Assert.That(Classify(null), Is.EqualTo(ActivityKind.None));
            }
            finally
            {
                foreach (var item in new Object[] { material, clip, controller, gameObject }) Object.DestroyImmediate(item);
            }
        }

        private static ActivityKind Classify(Object target, string property = null) => EditClassifier.Classify(new EditTarget(target, property));

        [TestCase("ObjectToggle", ActivityKind.ObjectToggle)]
        [TestCase("BoneProxy", ActivityKind.Accessory)]
        [TestCase("MenuItem", ActivityKind.MenuSetup)]
        [TestCase("Parameters", ActivityKind.ParameterSetup)]
        [TestCase("ShapeChanger", ActivityKind.BlendShape)]
        [TestCase("BlendshapeSync", ActivityKind.BlendShapeSync)]
        [TestCase("MaterialSetter", ActivityKind.MaterialSwitch)]
        [TestCase("MaterialSwap", ActivityKind.MaterialSwitch)]
        [TestCase("MeshCutter", ActivityKind.MeshSettings)]
        [TestCase("ScaleAdjuster", ActivityKind.ScaleAdjustment)]
        [TestCase("PBBlocker", ActivityKind.PhysBone)]
        [TestCase("GlobalCollider", ActivityKind.ColliderSetup)]
        public void DistinguishesModularAvatarTasks(string component, ActivityKind expected)
        {
            var kind = ExternalToolIntegration.ClassifyModularAvatar("ModularAvatar" + component);
            Assert.That(kind, Is.EqualTo(expected));
            Assert.That(ActivityKinds.IsAllowed(kind, ProjectKind.Avatar), Is.True);
            Assert.That(ActivityKinds.IsDetailedEditing(kind), Is.True);
            if (kind != ActivityKind.BlendShape && kind != ActivityKind.PhysBone)
                Assert.That(ActivityKinds.IsAllowed(kind, ProjectKind.World), Is.False);
        }

        [TestCase("lilToon", true)]
        [TestCase("Hidden/lilToonCutoutOutline", true)]
        [TestCase("Hidden/lilToonLiteOnePassTransparent", true)]
        [TestCase("_lil/lilToonMulti", true)]
        [TestCase("_lil/[Optional] lilToonFurOnlyCutout", true)]
        [TestCase("Hidden/ltsother_baker", false)]
        [TestCase("Hidden/ltspass_opaque", false)]
        [TestCase(".poiyomi/Poiyomi Toon + Lil Fur", false)]
        [TestCase("Custom/lilToon", false)]
        [TestCase("Standard", false)]
        [TestCase(null, false)]
        public void RecognizesLilToonByShaderPath(string shader, bool expected) =>
            Assert.That(ExternalToolIntegration.IsLilToonShader(shader), Is.EqualTo(expected));

        [TestCase(".poiyomi/Poiyomi Toon", true)]
        [TestCase(".poiyomi/Old Versions/8.1/Poiyomi Toon", true)]
        [TestCase("Hidden/Locked/.poiyomi/Poiyomi Toon/1234", true)]
        [TestCase("Hidden/Locked/Poiyomi/Poiyomi Toon/1234", true)]
        [TestCase("Hidden/Poi/TexturePacker", false)]
        [TestCase("Hidden/Locked/lilToon/Poiyomi", false)]
        [TestCase(".poiyomiExtra/Test", false)]
        [TestCase("Standard", false)]
        [TestCase(null, false)]
        public void RecognizesPoiyomiByShaderPath(string shader, bool expected) =>
            Assert.That(ExternalToolIntegration.IsPoiyomiShader(shader), Is.EqualTo(expected));

        [Test]
        public void IgnoresTypesOfUnknownTools()
        {
            Assert.That(ExternalToolIntegration.ClassifyType(typeof(DetectionTests)), Is.EqualTo(ActivityKind.None));
            Assert.That(ExternalToolIntegration.ClassifyType(typeof(nadena.dev.modular_avatar.core.ModularAvatarMergeArmature)), Is.EqualTo(ActivityKind.Costume));
            Assert.That(ExternalToolIntegration.ClassifyType(typeof(nadena.dev.modular_avatar.core.SomethingNew)), Is.EqualTo(ActivityKind.Gimmick));
        }
    }
}

// 型名だけで判定することを、外部ツールを導入せずに確かめるための型。
namespace nadena.dev.modular_avatar.core
{
    internal sealed class ModularAvatarMergeArmature { }
    internal sealed class SomethingNew { }
}
