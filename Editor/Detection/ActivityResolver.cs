namespace Natu.Presence.Detection
{
    internal enum Confidence
    {
        /// <summary>手がかりがあるだけで、作業内容とは言えない。表示には使わない。</summary>
        Low = 0,
        /// <summary>専用ウィンドウを使い続けているなど、状況からの推定。</summary>
        Inferred = 1,
        /// <summary>実際の編集やエディターのイベントで確認した。</summary>
        Certain = 2,
    }

    internal readonly struct ActivitySignal
    {
        public readonly ActivityKind Kind;
        public readonly Confidence Confidence;

        public ActivitySignal(ActivityKind kind, Confidence confidence)
        {
            Kind = kind;
            Confidence = confidence;
        }
    }

    internal struct ActivityInputs
    {
        public OperationTracker Operations;
        public ProjectKind Project;
        public bool IsPlaying;
        public bool IsPaused;
        public bool IsAway;
        public long MsSinceInteraction;
        public ActivitySignal Editing;
        public long MsSinceEditing;
    }

    /// <summary>同時に起きている状態から、表示と記録に使う 1 つを選ぶ。</summary>
    internal static class ActivityResolver
    {
        /// <summary>操作がないまま、この時間を過ぎると待機中とする。</summary>
        public const long WaitingAfterMs = 3 * 60 * 1000;

        /// <summary>最後の編集から、この時間を過ぎると詳細な作業内容を使わない。</summary>
        public const long EditingExpiresMs = 5 * 60 * 1000;

        // プライバシーによる共有停止と手動の一時停止は、記録に影響させないため送信側（PresenceComposer）で扱う。
        private static readonly ActivityKind[] OperationPriority =
        {
            ActivityKind.Uploading,
            ActivityKind.Building,
            ActivityKind.SwitchingTarget,
            ActivityKind.Compiling,
            ActivityKind.Importing,
            ActivityKind.LightmapBaking,
            ActivityKind.ProjectLoading,
        };

        public static ActivitySignal Resolve(in ActivityInputs inputs)
        {
            foreach (var kind in OperationPriority)
                if (inputs.Operations.IsActive(kind)) return new ActivitySignal(kind, Confidence.Certain);

            if (inputs.IsPlaying && !inputs.IsAway)
                return new ActivitySignal(inputs.IsPaused ? ActivityKind.TestPaused : ActivityKind.Testing, Confidence.Certain);
            if (inputs.IsAway) return new ActivitySignal(ActivityKind.Away, Confidence.Certain);
            if (inputs.MsSinceInteraction > WaitingAfterMs) return new ActivitySignal(ActivityKind.Waiting, Confidence.Certain);

            var editing = inputs.Editing;
            if (editing.Confidence >= Confidence.Inferred && inputs.MsSinceEditing <= EditingExpiresMs &&
                ActivityKinds.IsAllowed(editing.Kind, inputs.Project)) return editing;
            return new ActivitySignal(ActivityKinds.GenericFor(inputs.Project), Confidence.Certain);
        }
    }
}
