using System;
using UnityEditor;

namespace Natu.Presence.Detection
{
    /// <summary>
    /// 編集イベントと使用中のウィンドウから、いまの編集内容を推定する。
    /// イベントは変更の種類を見るだけで、値の読み取りやシーン全体の走査は行わない。
    /// </summary>
    internal sealed class EditingDetector : IDisposable
    {
        private const int MaxTargetsPerEvent = 4;
        private const long WindowDwellMs = 10_000;

        private readonly IClock _clock;
        private readonly Func<EditTarget, ActivityKind> _classify;
        private readonly Action _onEdit;
        private string _window;
        private long _windowSince;

        public EditingDetector(IClock clock, Func<EditTarget, ActivityKind> classify, Action onEdit)
        {
            _clock = clock;
            _classify = classify;
            _onEdit = onEdit;
            Undo.postprocessModifications += OnModifications;
            ObjectChangeEvents.changesPublished += OnChanges;
        }

        public ActivitySignal Signal { get; private set; }
        public long SignalStamp { get; private set; }

        public void Dispose()
        {
            Undo.postprocessModifications -= OnModifications;
            ObjectChangeEvents.changesPublished -= OnChanges;
        }

        /// <summary>専用ウィンドウを使い続けていれば、編集イベントがなくても推定として扱う。</summary>
        public void Tick(EditorWindow focused, bool recentlyInteracted)
        {
            var now = _clock.Stamp;
            var name = focused == null ? null : focused.GetType().FullName;
            if (name != _window)
            {
                _window = name;
                _windowSince = now;
            }
            if (name == null || !recentlyInteracted || now - _windowSince < WindowDwellMs) return;
            var kind = EditClassifier.ClassifyWindow(name);
            if (kind == ActivityKind.None) return;
            // 直前に確認できた編集のほうが確かなので、しばらくは置き換えない。
            if (Signal.Confidence == Confidence.Certain && now - SignalStamp < WindowDwellMs) return;
            if (Signal.Kind == kind && Signal.Confidence == Confidence.Certain) SignalStamp = now;
            else Set(new ActivitySignal(kind, Confidence.Inferred), now);
        }

        internal void Report(ActivityKind kind)
        {
            if (kind != ActivityKind.None) Set(new ActivitySignal(kind, Confidence.Certain), _clock.Stamp);
        }

        private void Set(ActivitySignal signal, long now)
        {
            Signal = signal;
            SignalStamp = now;
        }

        private UndoPropertyModification[] OnModifications(UndoPropertyModification[] modifications)
        {
            try
            {
                // Play Mode 中の変更と、アニメーション記録のプレビューは制作内容として扱わない。
                if (!EditorApplication.isPlayingOrWillChangePlaymode && modifications != null)
                {
                    _onEdit();
                    var count = Math.Min(modifications.Length, MaxTargetsPerEvent);
                    for (var i = 0; i < count; i++)
                    {
                        var current = modifications[i].currentValue;
                        if (current == null || current.target == null) continue;
                        var kind = _classify(new EditTarget(current.target, current.propertyPath));
                        if (kind == ActivityKind.None) continue;
                        Report(kind);
                        break;
                    }
                }
            }
            catch (Exception e)
            {
                PresenceLog.Warn("detect:undo", "編集内容を判定できませんでした。", e);
            }
            return modifications;
        }

        private void OnChanges(ref ObjectChangeEventStream stream)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            try
            {
                var count = Math.Min(stream.length, MaxTargetsPerEvent);
                for (var i = 0; i < count; i++)
                {
                    var id = 0;
                    switch (stream.GetEventType(i))
                    {
                        case ObjectChangeKind.CreateGameObjectHierarchy:
                            stream.GetCreateGameObjectHierarchyEvent(i, out var created);
                            id = created.instanceId;
                            break;
                        case ObjectChangeKind.ChangeAssetObjectProperties:
                            stream.GetChangeAssetObjectPropertiesEvent(i, out var asset);
                            id = asset.instanceId;
                            break;
                        case ObjectChangeKind.CreateAssetObject:
                            stream.GetCreateAssetObjectEvent(i, out var createdAsset);
                            id = createdAsset.instanceId;
                            break;
                    }
                    if (id == 0) continue;
                    var kind = _classify(new EditTarget(EditorUtility.InstanceIDToObject(id)));
                    if (kind == ActivityKind.None) continue;
                    // 同じ編集を Undo 側でより詳しく判定できていれば、そちらを優先する。
                    if (Signal.Confidence == Confidence.Certain && _clock.Stamp - SignalStamp < 1000) continue;
                    Report(kind);
                    break;
                }
            }
            catch (Exception e)
            {
                PresenceLog.Warn("detect:changes", "編集内容を判定できませんでした。", e);
            }
        }
    }
}
