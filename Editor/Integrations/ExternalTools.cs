using System;
using System.Collections.Generic;
using Natu.Presence.Detection;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using UnityEngine;

namespace Natu.Presence.Integrations
{
    internal enum ToolSupport
    {
        /// <summary>このツールのコンポーネントやアセットの編集を検知する。</summary>
        DetectsEditing,
        /// <summary>導入されているかどうかだけを確認する。</summary>
        PresenceOnly,
    }

    internal sealed class ExternalTool
    {
        public string Name;
        public string PackageId;
        public ToolSupport Support;

        public string InstalledVersion => PackageInfo.FindForAssetPath("Packages/" + PackageId)?.version;
    }

    /// <summary>
    /// 外部ツールとの連携。どのツールも必須にせず、アセンブリも参照しない。
    /// 編集された対象の型名とシェーダー名を比べるだけで、ツールの内部 API やリフレクションは使わない。
    /// </summary>
    internal sealed class ExternalToolIntegration : PresenceIntegration
    {
        private const string ModularAvatarNamespace = "nadena.dev.modular_avatar.core";

        public static readonly IReadOnlyList<ExternalTool> Tools = new[]
        {
            new ExternalTool { Name = "Modular Avatar", PackageId = "nadena.dev.modular-avatar", Support = ToolSupport.DetectsEditing },
            // ビルド中の通知は内部 API のため使わない。ビルドは VRChat SDK のイベントで検知する。
            new ExternalTool { Name = "NDMF", PackageId = "nadena.dev.ndmf", Support = ToolSupport.PresenceOnly },
            new ExternalTool { Name = "lilToon", PackageId = "jp.lilxyzw.liltoon", Support = ToolSupport.DetectsEditing },
            new ExternalTool { Name = "Poiyomi Toon", PackageId = "com.poiyomi.toon", Support = ToolSupport.DetectsEditing },
            new ExternalTool { Name = "VRCFury", PackageId = "com.vrcfury.vrcfury", Support = ToolSupport.DetectsEditing },
            // UdonSharp は VRChat SDK - Worlds に同梱されている。
            new ExternalTool { Name = "UdonSharp", PackageId = "com.vrchat.worlds", Support = ToolSupport.DetectsEditing },
        };

        private readonly Dictionary<Type, ActivityKind> _kinds = new Dictionary<Type, ActivityKind>();

        public override ActivityKind Classify(in EditTarget target)
        {
            // 同じマテリアルでもシェーダーは変更できるため、型ごとのキャッシュには入れない。
            if (target.Object is Material material && material != null)
            {
                var shader = material.shader;
                if (shader == null) return ActivityKind.None;
                var name = shader.name;
                if (IsLilToonShader(name)) return ActivityKind.LilToonMaterial;
                return IsPoiyomiShader(name) ? ActivityKind.PoiyomiMaterial : ActivityKind.None;
            }
            if (!(target.Object is Component) && !(target.Object is ScriptableObject)) return ActivityKind.None;
            // スライダーの操作中などは続けて呼ばれるため、型名の比較は型ごとに 1 回だけ行う。
            var type = target.Object.GetType();
            if (!_kinds.TryGetValue(type, out var kind)) _kinds[type] = kind = ClassifyType(type);
            return kind;
        }

        internal static bool IsLilToonShader(string name)
        {
            // 透過や輪郭線などの設定で内部のシェーダー名が変わる。ベイク用の Hidden/lts* は対象外。
            return name != null && (name.Equals("lilToon", StringComparison.OrdinalIgnoreCase) ||
                                    name.StartsWith("Hidden/lilToon", StringComparison.OrdinalIgnoreCase) ||
                                    name.StartsWith("_lil/lilToon", StringComparison.OrdinalIgnoreCase) ||
                                    name.StartsWith("_lil/[Optional] lilToon", StringComparison.OrdinalIgnoreCase));
        }

        internal static bool IsPoiyomiShader(string name)
        {
            // ロック後の名前には元のシェーダー名と識別子が入る。判定に接頭辞だけを使う。
            return name != null && (name.StartsWith(".poiyomi/", StringComparison.OrdinalIgnoreCase) ||
                                    name.StartsWith("Poiyomi/", StringComparison.OrdinalIgnoreCase) ||
                                    name.StartsWith("Hidden/Locked/.poiyomi/", StringComparison.OrdinalIgnoreCase) ||
                                    name.StartsWith("Hidden/Locked/Poiyomi/", StringComparison.OrdinalIgnoreCase));
        }

        internal static ActivityKind ClassifyType(Type type)
        {
            var space = type.Namespace ?? "";
            if (space == ModularAvatarNamespace || space.StartsWith(ModularAvatarNamespace + ".", StringComparison.Ordinal))
                return ClassifyModularAvatar(type.Name);
            if (space == "VF.Model" || space == "VF.Component") return ActivityKind.Gimmick;
            for (var t = type; t != null; t = t.BaseType)
                if (t.FullName == "UdonSharp.UdonSharpBehaviour" || t.FullName == "UdonSharp.UdonSharpProgramAsset") return ActivityKind.Udon;
            return ActivityKind.None;
        }

        internal static ActivityKind ClassifyModularAvatar(string name)
        {
            switch (name)
            {
                case "ModularAvatarMergeArmature":
                    return ActivityKind.Costume;
                case "ModularAvatarBoneProxy":
                case "ModularAvatarVisibleHeadAccessory":
                    return ActivityKind.Accessory;
                case "ModularAvatarObjectToggle":
                    return ActivityKind.ObjectToggle;
                case "ModularAvatarShapeChanger":
                    return ActivityKind.BlendShape;
                case "ModularAvatarMaterialSetter":
                case "ModularAvatarMaterialSwap":
                    return ActivityKind.MaterialSwitch;
                case "ModularAvatarMeshSettings":
                case "ModularAvatarMeshCutter":
                case "ModularAvatarRemoveVertexColor":
                    return ActivityKind.MeshSettings;
                case "ModularAvatarScaleAdjuster":
                    return ActivityKind.ScaleAdjustment;
                case "ModularAvatarBlendshapeSync":
                    return ActivityKind.BlendShapeSync;
                case "ModularAvatarPBBlocker":
                    return ActivityKind.PhysBone;
                case "ModularAvatarGlobalCollider":
                    return ActivityKind.ColliderSetup;
                case "ModularAvatarMenuItem":
                case "ModularAvatarMenuInstaller":
                case "ModularAvatarMenuGroup":
                    return ActivityKind.MenuSetup;
                case "ModularAvatarParameters":
                case "ModularAvatarSyncParameterSequence":
                    return ActivityKind.ParameterSetup;
                case "ModularAvatarMergeAnimator":
                case "ModularAvatarMergeBlendTree":
                    return ActivityKind.Animator;
                default:
                    return ActivityKind.Gimmick;
            }
        }
    }
}
