using System;
using Natu.Presence.Detection;
using Natu.Presence.Storage;
using VRC.SDKBase.Editor;

namespace Natu.Presence.Integrations.VRChat
{
    /// <summary>
    /// VRChat SDK の公開イベントからビルドとアップロードの状態を読み取る。
    /// SDK の処理を呼び出したり、止めたり、変えたりはしない。
    /// </summary>
    internal sealed class SdkBuildMonitor<T> : IDisposable where T : class, IVRCSdkBuilderApi
    {
        private const long LimitMs = 60 * 60 * 1000;

        private readonly IIntegrationHost _host;
        private T _builder;

        public SdkBuildMonitor(IIntegrationHost host)
        {
            _host = host;
            VRCSdkControlPanel.OnSdkPanelEnable += OnPanelEnable;
            VRCSdkControlPanel.OnSdkPanelDisable += OnPanelDisable;
            // Domain Reload の後も SDK パネルが開いたままなら、有効化の通知はすでに終わっていることがある。
            if (VRCSdkControlPanel.window != null) OnPanelEnable(null, EventArgs.Empty);
        }

        public void Dispose()
        {
            VRCSdkControlPanel.OnSdkPanelEnable -= OnPanelEnable;
            VRCSdkControlPanel.OnSdkPanelDisable -= OnPanelDisable;
            Attach(null);
        }

        /// <summary>SDK パネルが作り直されるたびにビルダーも変わるため、古い購読を外してから登録する。</summary>
        internal void Attach(T builder)
        {
            if (ReferenceEquals(_builder, builder)) return;
            if (_builder != null)
            {
                _builder.OnSdkBuildStart -= OnBuildStart;
                _builder.OnSdkBuildSuccess -= OnBuildSuccess;
                _builder.OnSdkBuildError -= OnBuildError;
                _builder.OnSdkBuildFinish -= OnBuildFinish;
                _builder.OnSdkUploadStart -= OnUploadStart;
                _builder.OnSdkUploadSuccess -= OnUploadSuccess;
                _builder.OnSdkUploadError -= OnUploadError;
                _builder.OnSdkUploadFinish -= OnUploadFinish;
            }
            _builder = builder;
            if (builder == null) return;
            builder.OnSdkBuildStart += OnBuildStart;
            builder.OnSdkBuildSuccess += OnBuildSuccess;
            builder.OnSdkBuildError += OnBuildError;
            builder.OnSdkBuildFinish += OnBuildFinish;
            builder.OnSdkUploadStart += OnUploadStart;
            builder.OnSdkUploadSuccess += OnUploadSuccess;
            builder.OnSdkUploadError += OnUploadError;
            builder.OnSdkUploadFinish += OnUploadFinish;
            if (builder.BuildState == SdkBuildState.Building) OnBuildStart(null, null);
            if (builder.UploadState == SdkUploadState.Uploading) OnUploadStart(null, EventArgs.Empty);
        }

        private void OnPanelEnable(object sender, EventArgs args)
        {
            if (VRCSdkControlPanel.window != null && VRCSdkControlPanel.TryGetBuilder<T>(out var builder)) Attach(builder);
        }

        private void OnPanelDisable(object sender, EventArgs args) => Attach(null);

        // 開始の引数はアバターとワールドで異なるため使わない。成否は Success / Error で判定する（Finish は失敗時にも届く）。
        // 例外で Finish が届かない場合は、ビルダーの状態を確認して解除する。
        private void OnBuildStart(object sender, object target)
        {
            var builder = _builder;
            _host.Operations.Begin(ActivityKind.Building, _host.Clock.Stamp, () => IsBuilding(builder), LimitMs);
        }

        private void OnBuildSuccess(object sender, string path) => _host.ReportOutcome(WorkEventKind.Build, WorkEventOutcome.Success);
        private void OnBuildError(object sender, string error) => _host.ReportOutcome(WorkEventKind.Build, WorkEventOutcome.Failure);
        private void OnBuildFinish(object sender, string message) => _host.Operations.End(ActivityKind.Building, _host.Clock.Stamp);

        private void OnUploadStart(object sender, EventArgs args)
        {
            var builder = _builder;
            _host.Operations.Begin(ActivityKind.Uploading, _host.Clock.Stamp, () => IsUploading(builder), LimitMs);
        }

        private void OnUploadSuccess(object sender, string contentId) => _host.ReportOutcome(WorkEventKind.Upload, WorkEventOutcome.Success);
        private void OnUploadError(object sender, string error) => _host.ReportOutcome(WorkEventKind.Upload, WorkEventOutcome.Failure);
        private void OnUploadFinish(object sender, string message) => _host.Operations.End(ActivityKind.Uploading, _host.Clock.Stamp);

        private bool IsBuilding(T builder) => builder != null && ReferenceEquals(builder, _builder) && builder.BuildState == SdkBuildState.Building;

        private bool IsUploading(T builder) => builder != null && ReferenceEquals(builder, _builder) && builder.UploadState == SdkUploadState.Uploading;
    }
}
