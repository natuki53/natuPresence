using System.Text.RegularExpressions;
using UnityEditor;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using UnityEngine;

namespace Natu.Presence.Detection
{
    /// <summary>
    /// 導入されている VRChat SDK。有無は、公式が推奨する Assembly Definition の Version Defines で判定する。
    /// </summary>
    internal static class ProjectEnvironment
    {
#if NATUPRESENCE_VRC_BASE
        public const bool HasBaseSdk = true;
#else
        public const bool HasBaseSdk = false;
#endif
#if NATUPRESENCE_VRC_AVATARS
        public const bool HasAvatarSdk = true;
#else
        public const bool HasAvatarSdk = false;
#endif
#if NATUPRESENCE_VRC_WORLDS
        public const bool HasWorldSdk = true;
#else
        public const bool HasWorldSdk = false;
#endif

        private static string _sdkVersion;

        public static ProjectKind Kind => Classify(HasBaseSdk, HasAvatarSdk, HasWorldSdk);

        public static ProjectKind Classify(bool hasBase, bool hasAvatars, bool hasWorlds)
        {
            if (hasAvatars && hasWorlds) return ProjectKind.Mixed;
            if (hasAvatars) return ProjectKind.Avatar;
            if (hasWorlds) return ProjectKind.World;
            return hasBase ? ProjectKind.SdkOnly : ProjectKind.General;
        }

        /// <summary>導入されていなければ空文字列。</summary>
        public static string SdkVersion =>
            _sdkVersion ?? (_sdkVersion = HasBaseSdk ? PackageInfo.FindForAssetPath("Packages/com.vrchat.base")?.version ?? "" : "");

        /// <summary>2022.3.22f1 から 2022.3.22 のように、リリースの種類を除いた版。</summary>
        public static string UnityVersion { get; } = Regex.Match(Application.unityVersion, @"^\d+\.\d+\.\d+").Value;

        public static PlatformKind Platform => ToPlatform(EditorUserBuildSettings.activeBuildTarget);

        internal static PlatformKind ToPlatform(BuildTarget target)
        {
            switch (target)
            {
                case BuildTarget.StandaloneWindows:
                case BuildTarget.StandaloneWindows64: return PlatformKind.Windows;
                case BuildTarget.Android: return PlatformKind.Android;
                case BuildTarget.iOS: return PlatformKind.IOS;
                case BuildTarget.StandaloneOSX: return PlatformKind.MacOS;
                case BuildTarget.StandaloneLinux64: return PlatformKind.Linux;
                case BuildTarget.WebGL: return PlatformKind.WebGL;
                default: return PlatformKind.Other;
            }
        }
    }
}
