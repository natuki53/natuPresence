using System;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Natu.Presence.Detection
{
    /// <summary>編集された対象。値や入力内容は含めない。</summary>
    internal readonly struct EditTarget
    {
        public readonly UnityEngine.Object Object;
        /// <summary>変更されたプロパティの名前。分からなければ null。</summary>
        public readonly string Property;

        public EditTarget(UnityEngine.Object target, string property = null)
        {
            Object = target;
            Property = property;
        }
    }

    /// <summary>Unity 標準の型から作業内容を推定する。SDK や外部ツールの型は Integrations が先に判定する。</summary>
    internal static class EditClassifier
    {
        public static ActivityKind Classify(in EditTarget target)
        {
            switch (target.Object)
            {
                case null:
                    return ActivityKind.None;
                case Material _:
                    return target.Property != null && target.Property.StartsWith("m_Shader", StringComparison.Ordinal)
                        ? ActivityKind.Shader
                        : ActivityKind.Material;
                case Shader _:
                case ComputeShader _:
                    return ActivityKind.Shader;
                case SkinnedMeshRenderer _:
                    return target.Property != null && target.Property.StartsWith("m_BlendShapeWeights", StringComparison.Ordinal)
                        ? ActivityKind.BlendShape
                        : ActivityKind.None;
                case AnimationClip _:
                    return ActivityKind.Animation;
                case AnimatorController _:
                case AnimatorOverrideController _:
                case AnimatorStateMachine _:
                case AnimatorState _:
                case AnimatorTransitionBase _:
                case BlendTree _:
                case AvatarMask _:
                    return ActivityKind.Animator;
                case Light _:
                case ReflectionProbe _:
                case LightProbeGroup _:
                case LightProbeProxyVolume _:
                case LightingSettings _:
                    return ActivityKind.Lighting;
                case Transform transform:
                    return IsSceneObject(transform) ? ActivityKind.ObjectPlacement : ActivityKind.None;
                case GameObject gameObject:
                    return IsSceneObject(gameObject) ? ActivityKind.ObjectPlacement : ActivityKind.None;
                default:
                    return ActivityKind.None;
            }
        }

        /// <summary>専用ウィンドウの型名から推定する。型名の比較だけを行い、内部 API は呼ばない。</summary>
        public static ActivityKind ClassifyWindow(string typeName)
        {
            switch (typeName)
            {
                case "UnityEditor.AnimationWindow": return ActivityKind.Animation;
                case "UnityEditor.Graphs.AnimatorControllerTool": return ActivityKind.Animator;
                case "UnityEditor.LightingWindow": return ActivityKind.Lighting;
                case "UnityEditor.ShaderGraph.Drawing.MaterialGraphEditWindow": return ActivityKind.Shader;
                default: return ActivityKind.None;
            }
        }

        private static bool IsSceneObject(UnityEngine.Object target) => !EditorUtility.IsPersistent(target);
    }
}
