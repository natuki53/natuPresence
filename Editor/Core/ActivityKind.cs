namespace Natu.Presence
{
    /// <summary>作業内容。値はデータベースと書き出しファイルに保存するため変更しない。</summary>
    internal enum ActivityKind
    {
        None = 0,

        GeneralEditing = 1,
        AvatarEditing = 2,
        WorldEditing = 3,

        Costume = 10,
        Material = 11,
        Shader = 12,
        Animator = 13,
        Animation = 14,
        ExpressionsMenu = 15,
        ExpressionParameters = 16,
        PhysBone = 17,
        BlendShape = 18,
        Gimmick = 19,
        Accessory = 20,
        ObjectToggle = 21,
        MaterialSwitch = 22,
        BlendShapeSync = 23,
        MenuSetup = 24,
        ParameterSetup = 25,
        MeshSettings = 26,
        ScaleAdjustment = 27,
        PoiyomiMaterial = 28,
        ColliderSetup = 29,

        ObjectPlacement = 30,
        Lighting = 31,
        Udon = 32,
        LilToonMaterial = 33,

        ProjectLoading = 50,
        Importing = 51,
        Compiling = 52,
        LightmapBaking = 53,
        SwitchingTarget = 54,
        Building = 55,
        Uploading = 56,

        Testing = 70,
        TestPaused = 71,

        Waiting = 80,
        Away = 81,
    }

    /// <summary>VRChat SDK の構成から決まるプロジェクトの種類。値は保存するため変更しない。</summary>
    internal enum ProjectKind
    {
        General = 0,
        Avatar = 1,
        World = 2,
        Mixed = 3,
        SdkOnly = 4,
    }

    /// <summary>ビルドターゲット。値は保存するため変更しない。</summary>
    internal enum PlatformKind
    {
        Unknown = 0,
        Windows = 1,
        Android = 2,
        IOS = 3,
        MacOS = 4,
        Linux = 5,
        WebGL = 6,
        Other = 99,
    }

    internal static class ActivityKinds
    {
        public static bool IsOperation(ActivityKind kind) => kind >= ActivityKind.ProjectLoading && kind <= ActivityKind.Uploading;

        public static bool IsDetailedEditing(ActivityKind kind) => kind >= ActivityKind.Costume && kind <= ActivityKind.LilToonMaterial;

        public static ActivityKind GenericFor(ProjectKind kind)
        {
            switch (kind)
            {
                case ProjectKind.Avatar: return ActivityKind.AvatarEditing;
                case ProjectKind.World: return ActivityKind.WorldEditing;
                default: return ActivityKind.GeneralEditing;
            }
        }

        /// <summary>プロジェクトの種類に合わない推定を除く。</summary>
        public static bool IsAllowed(ActivityKind kind, ProjectKind project)
        {
            if (project == ProjectKind.Mixed) return true;
            switch (kind)
            {
                case ActivityKind.Costume:
                case ActivityKind.ExpressionsMenu:
                case ActivityKind.ExpressionParameters:
                case ActivityKind.Accessory:
                case ActivityKind.ObjectToggle:
                case ActivityKind.MaterialSwitch:
                case ActivityKind.BlendShapeSync:
                case ActivityKind.MenuSetup:
                case ActivityKind.ParameterSetup:
                case ActivityKind.MeshSettings:
                case ActivityKind.ScaleAdjustment:
                case ActivityKind.ColliderSetup:
                    return project == ProjectKind.Avatar;
                case ActivityKind.Gimmick:
                case ActivityKind.PhysBone:
                    return project == ProjectKind.Avatar || project == ProjectKind.World;
                case ActivityKind.ObjectPlacement:
                case ActivityKind.Lighting:
                    return project != ProjectKind.Avatar;
                case ActivityKind.Udon:
                    return project == ProjectKind.World;
                default:
                    return true;
            }
        }
    }
}
