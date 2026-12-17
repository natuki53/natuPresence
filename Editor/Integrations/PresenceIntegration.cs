using System;
using System.Collections.Generic;
using Natu.Presence.Detection;
using Natu.Presence.Storage;
using UnityEditor;
using UnityEngine;

namespace Natu.Presence.Integrations
{
    /// <summary>連携機能に渡す、本体側の窓口。</summary>
    internal interface IIntegrationHost
    {
        IClock Clock { get; }
        OperationTracker Operations { get; }
        /// <summary>実行中のビルドまたはアップロードの成否を記録する。処理の終了とは別に通知する。</summary>
        void ReportOutcome(WorkEventKind kind, WorkEventOutcome outcome);
    }

    /// <summary>
    /// SDK や外部ツールとの連携の単位。引数のないコンストラクターを持つ派生クラスは、起動時に自動で読み込まれる。
    /// 本体のアセンブリから SDK を参照しないように、SDK の型を使う実装は別のアセンブリに置く。
    /// </summary>
    internal abstract class PresenceIntegration
    {
        public virtual void Enable(IIntegrationHost host) { }
        public virtual void Disable() { }

        /// <summary>編集された対象から作業内容を判定する。担当外なら None。</summary>
        public virtual ActivityKind Classify(in EditTarget target) => ActivityKind.None;

        /// <summary>選択中のオブジェクトが属するアバターの名前。分からなければ null。</summary>
        public virtual string FindAvatarName(GameObject selected) => null;

        /// <summary>開いているシーンから、アバターとワールドのどちらを制作しているかを判定する。シーンの切り替え時だけ呼ばれる。</summary>
        public virtual ProjectKind DetectSceneKind() => ProjectKind.General;
    }

    internal sealed class IntegrationSet : IDisposable
    {
        private readonly List<PresenceIntegration> _items = new List<PresenceIntegration>();

        public IntegrationSet(IIntegrationHost host)
        {
            foreach (var type in TypeCache.GetTypesDerivedFrom<PresenceIntegration>())
            {
                if (type.IsAbstract || type.GetConstructor(Type.EmptyTypes) == null) continue;
                try
                {
                    var item = (PresenceIntegration)Activator.CreateInstance(type);
                    item.Enable(host);
                    _items.Add(item);
                }
                catch (Exception e)
                {
                    PresenceLog.Warn("integration:" + type.FullName, $"連携 {type.Name} を開始できませんでした。", e);
                }
            }
        }

        public void Dispose()
        {
            foreach (var item in _items) item.Disable();
            _items.Clear();
        }

        public ActivityKind Classify(EditTarget target)
        {
            foreach (var item in _items)
            {
                var kind = item.Classify(target);
                if (kind != ActivityKind.None) return kind;
            }
            return EditClassifier.Classify(target);
        }

        public string FindAvatarName(GameObject selected)
        {
            if (selected == null) return null;
            foreach (var item in _items)
            {
                var name = item.FindAvatarName(selected);
                if (name != null) return name;
            }
            return null;
        }

        public ProjectKind DetectSceneKind()
        {
            bool avatar = false, world = false;
            foreach (var item in _items)
            {
                var kind = item.DetectSceneKind();
                avatar |= kind == ProjectKind.Avatar;
                world |= kind == ProjectKind.World;
            }
            // ワールドのシーンにアバターを置いて確認することはあるが、逆は通常ない。
            return world ? ProjectKind.World : avatar ? ProjectKind.Avatar : ProjectKind.Mixed;
        }
    }
}
