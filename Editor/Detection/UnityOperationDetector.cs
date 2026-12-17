using System;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Compilation;

namespace Natu.Presence.Detection
{
    /// <summary>コンパイル、インポート、ベイク、ビルド、ターゲット変更を Unity の公開イベントから検知する。</summary>
    internal sealed class UnityOperationDetector : IDisposable
    {
        private const string TargetKey = Product.Name + ".activeBuildTarget";
        private const long LoadingLimitMs = 60_000;

        private static UnityOperationDetector _current;

        private readonly OperationTracker _operations;
        private readonly IClock _clock;

        public UnityOperationDetector(OperationTracker operations, IClock clock, bool isEditorStartup)
        {
            _operations = operations;
            _clock = clock;
            _current = this;
            CompilationPipeline.compilationStarted += OnCompilationStarted;
            CompilationPipeline.compilationFinished += OnCompilationFinished;
            AssetDatabase.importPackageStarted += OnPackageImportStarted;
            AssetDatabase.importPackageCompleted += OnPackageImportEnded;
            AssetDatabase.importPackageCancelled += OnPackageImportEnded;
            AssetDatabase.importPackageFailed += OnPackageImportFailed;
            Lightmapping.bakeStarted += OnBakeStarted;
            Lightmapping.bakeCompleted += OnBakeCompleted;

            if (isEditorStartup) Begin(ActivityKind.ProjectLoading, () => EditorApplication.isUpdating || EditorApplication.isCompiling);
            if (Lightmapping.isRunning) OnBakeStarted();
            CheckTargetChange();
        }

        public void Dispose()
        {
            if (_current == this) _current = null;
            CompilationPipeline.compilationStarted -= OnCompilationStarted;
            CompilationPipeline.compilationFinished -= OnCompilationFinished;
            AssetDatabase.importPackageStarted -= OnPackageImportStarted;
            AssetDatabase.importPackageCompleted -= OnPackageImportEnded;
            AssetDatabase.importPackageCancelled -= OnPackageImportEnded;
            AssetDatabase.importPackageFailed -= OnPackageImportFailed;
            Lightmapping.bakeStarted -= OnBakeStarted;
            Lightmapping.bakeCompleted -= OnBakeCompleted;
        }

        public void Tick()
        {
            if (EditorApplication.isCompiling && !_operations.IsActive(ActivityKind.Compiling)) OnCompilationStarted(null);
            if (EditorApplication.isUpdating && !_operations.IsActive(ActivityKind.Importing) &&
                !_operations.IsActive(ActivityKind.ProjectLoading)) Begin(ActivityKind.Importing, () => EditorApplication.isUpdating);
        }

        private void Begin(ActivityKind kind, Func<bool> isRunning) => _operations.Begin(kind, _clock.Stamp, isRunning, LoadingLimitMs);

        private void OnCompilationStarted(object _) => Begin(ActivityKind.Compiling, () => EditorApplication.isCompiling);
        private void OnCompilationFinished(object _) => _operations.End(ActivityKind.Compiling, _clock.Stamp);
        private void OnPackageImportStarted(string _) => Begin(ActivityKind.Importing, null);
        private void OnPackageImportEnded(string _) => _operations.End(ActivityKind.Importing, _clock.Stamp);
        private void OnPackageImportFailed(string _, string __) => _operations.End(ActivityKind.Importing, _clock.Stamp);
        private void OnBakeStarted() => Begin(ActivityKind.LightmapBaking, () => Lightmapping.isRunning);
        private void OnBakeCompleted() => _operations.End(ActivityKind.LightmapBaking, _clock.Stamp);

        /// <summary>切り替え中はエディターが止まり、直後に Domain Reload が起きるため、前回の値と比べて検知する。</summary>
        private void CheckTargetChange()
        {
            var target = EditorUserBuildSettings.activeBuildTarget.ToString();
            var previous = SessionState.GetString(TargetKey, "");
            SessionState.SetString(TargetKey, target);
            if (previous != "" && previous != target)
                Begin(ActivityKind.SwitchingTarget, () => EditorApplication.isUpdating || EditorApplication.isCompiling);
        }

        private sealed class TargetListener : IActiveBuildTargetChanged
        {
            public int callbackOrder => 0;
            public void OnActiveBuildTargetChanged(BuildTarget previousTarget, BuildTarget newTarget) => _current?.CheckTargetChange();
        }

        /// <summary>VRChat SDK を使わない Unity のプレイヤービルド。失敗時は通知がないため、実行中かどうかで終了を判定する。</summary>
        private sealed class BuildListener : IPreprocessBuildWithReport, IPostprocessBuildWithReport
        {
            public int callbackOrder => 0;

            public void OnPreprocessBuild(BuildReport report) =>
                _current?.Begin(ActivityKind.Building, () => BuildPipeline.isBuildingPlayer);

            public void OnPostprocessBuild(BuildReport report)
            {
                var detector = _current;
                if (detector == null || !detector._operations.IsActive(ActivityKind.Building)) return;
                detector.PlayerBuildSucceeded?.Invoke();
                detector._operations.End(ActivityKind.Building, detector._clock.Stamp);
            }
        }

        public event Action PlayerBuildSucceeded;
    }
}
