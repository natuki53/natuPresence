using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Natu.Presence.Storage;

namespace Natu.Presence.Projects
{
    internal enum IdentityOrigin
    {
        /// <summary>登録済みの場所で開いた。</summary>
        Known,
        /// <summary>初めて開いた。</summary>
        New,
        /// <summary>プロジェクトが移動した、または名前が変わった。</summary>
        Moved,
        /// <summary>目印のファイルが消えていたため、場所から復元した。</summary>
        Restored,
        /// <summary>別の場所に同じ ID の元プロジェクトがある。新しい ID を割り当て、利用者の選択を待つ。</summary>
        Copied,
    }

    internal sealed class ProjectIdentity
    {
        public string Id;
        public IdentityOrigin Origin;
        /// <summary>複製元の ID。利用者が「別のプロジェクト」か「同じプロジェクト」かを選ぶまで残る。</summary>
        public string CopiedFrom;
    }

    /// <summary>
    /// プロジェクトに UUID を割り当てる。UUID は UserSettings（Unity がユーザーごとの設定に使い、通常は Git で管理しない場所）に置く。
    /// ・移動と名前変更: ファイルも一緒に動くため同じ ID のまま
    /// ・複製: 元の場所に同じ ID が残っていれば、新しい ID に切り替えて履歴の混ざりを防ぐ
    /// ・再取得（git clone など）: 新しい ID になる。利用者が以前の履歴とまとめられる
    /// </summary>
    internal sealed class ProjectIdentityService
    {
        private readonly string _root;

        public ProjectIdentityService(string projectRoot) => _root = projectRoot;

        private string MarkerPath => MarkerFile(_root);

        public ProjectIdentity Resolve(HistoryStore store, long utc)
        {
            var marker = ReadMarker(_root);
            if (store == null)
            {
                // 履歴を使えない環境では場所を照合できないため、目印だけで識別する。
                if (marker != null) return marker;
                return Save(new ProjectIdentity { Id = NewId(), Origin = IdentityOrigin.New });
            }

            var path = NormalizePath(_root);
            var registered = store.FindProjectByPath(path);
            if (marker == null)
            {
                return Save(registered != null
                    ? new ProjectIdentity { Id = registered, Origin = IdentityOrigin.Restored }
                    : new ProjectIdentity { Id = NewId(), Origin = IdentityOrigin.New });
            }
            if (registered == marker.Id) return marker;

            var others = store.GetPaths(marker.Id).Where(p => p != path).ToList();
            if (others.Any(p => ReadMarker(p)?.Id == marker.Id))
                return Save(new ProjectIdentity { Id = NewId(), CopiedFrom = marker.Id, Origin = IdentityOrigin.Copied });

            foreach (var old in others) store.RemovePath(old);
            marker.Origin = others.Count > 0 ? IdentityOrigin.Moved : IdentityOrigin.Known;
            return marker;
        }

        /// <summary>プロジェクトの行を作った後に呼ぶ。</summary>
        public void RegisterPath(HistoryStore store, string projectId, long utc) => store.SetPath(projectId, NormalizePath(_root), utc);

        /// <summary>複製を別のプロジェクトとして確定する。</summary>
        public ProjectIdentity ConfirmSeparate(ProjectIdentity identity) =>
            Save(new ProjectIdentity { Id = identity.Id, Origin = IdentityOrigin.Known });

        /// <summary>現在の ID で記録した分を targetId に移し、以後は同じプロジェクトとして扱う。</summary>
        public ProjectIdentity LinkTo(HistoryStore store, ProjectIdentity identity, string targetId)
        {
            store.MergeProject(identity.Id, targetId);
            return Save(new ProjectIdentity { Id = targetId, Origin = IdentityOrigin.Known });
        }

        /// <summary>再取得したプロジェクトの続きと思われる履歴を探す。元の場所が残っているものは候補にしない。</summary>
        public static ProjectSummary FindLinkCandidate(HistoryStore store, ProjectIdentity identity, string name)
        {
            if (identity.Origin != IdentityOrigin.New) return null;
            return store.GetProjects().FirstOrDefault(p =>
                p.Project.Id != identity.Id && p.Sessions > 0 &&
                string.Equals(p.Project.Name, name, StringComparison.OrdinalIgnoreCase) &&
                !store.GetPaths(p.Project.Id).Any(Directory.Exists));
        }

        internal static string NormalizePath(string path)
        {
            var full = Path.GetFullPath(path).Replace('\\', '/').TrimEnd('/');
#if UNITY_EDITOR_WIN
            full = full.ToLowerInvariant();
#endif
            return full;
        }

        internal static string MarkerFile(string root) => Path.Combine(root, "UserSettings", Product.Name + ".json");

        private static string NewId() => Guid.NewGuid().ToString("D");

        private ProjectIdentity Save(ProjectIdentity identity)
        {
            var values = new Dictionary<string, object> { ["id"] = identity.Id };
            if (identity.CopiedFrom != null) values["copiedFrom"] = identity.CopiedFrom;
            try
            {
                AtomicFile.WriteAllText(MarkerPath, Json.Serialize(values, true) + "\n");
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                PresenceLog.Warn("identity", "プロジェクトの識別子を UserSettings に保存できませんでした。", e);
            }
            return identity;
        }

        internal static ProjectIdentity ReadMarker(string root)
        {
            try
            {
                var file = MarkerFile(root);
                if (!File.Exists(file)) return null;
                var values = Json.ParseObject(File.ReadAllText(file));
                if (!Guid.TryParseExact(values.GetString("id"), "D", out var id)) return null;
                return new ProjectIdentity
                {
                    Id = id.ToString("D"),
                    CopiedFrom = Guid.TryParseExact(values.GetString("copiedFrom"), "D", out var source) ? source.ToString("D") : null,
                    Origin = IdentityOrigin.Known,
                };
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is JsonFormatException || e is ArgumentException)
            {
                return null;
            }
        }
    }
}
