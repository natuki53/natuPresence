using System;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Natu.Presence.Storage
{
    internal sealed class HistoryUnavailableException : Exception
    {
        /// <summary>画面に表示する説明のローカライズキー。</summary>
        public string MessageKey { get; }

        public HistoryUnavailableException(string messageKey, Exception inner = null)
            : base(messageKey + (inner == null ? "" : ": " + inner.Message), inner) => MessageKey = messageKey;
    }

    /// <summary>履歴データベースを開き、移行・バックアップ・破損時の復旧を行う。</summary>
    internal static class HistoryDatabase
    {
        private const int MinimumLibraryVersion = 3024000; // UPSERT
        private const int VacuumIntoVersion = 3027000;
        private const int BackupGenerations = 3;
        private static readonly TimeSpan BackupInterval = TimeSpan.FromDays(7);
        private static readonly string[] FileSuffixes = { "", "-wal", "-shm" };

        // 公開した版のスキーマは書き換えず、末尾に移行を追加する。
        private static readonly string[] Migrations =
        {
            @"
CREATE TABLE projects(
    id TEXT PRIMARY KEY NOT NULL,
    name TEXT NOT NULL,
    custom_name TEXT,
    kind INTEGER NOT NULL,
    created_utc INTEGER NOT NULL,
    last_active_utc INTEGER NOT NULL,
    archived INTEGER NOT NULL DEFAULT 0
) WITHOUT ROWID;
CREATE TABLE project_locations(
    path TEXT PRIMARY KEY NOT NULL,
    project_id TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
    seen_utc INTEGER NOT NULL
) WITHOUT ROWID;
CREATE INDEX project_locations_project ON project_locations(project_id);
CREATE TABLE sessions(
    id TEXT PRIMARY KEY NOT NULL,
    project_id TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
    instance_id TEXT NOT NULL,
    started_utc INTEGER NOT NULL,
    last_seen_utc INTEGER NOT NULL,
    state INTEGER NOT NULL,
    work_ms INTEGER NOT NULL DEFAULT 0,
    away_ms INTEGER NOT NULL DEFAULT 0,
    processing_ms INTEGER NOT NULL DEFAULT 0
) WITHOUT ROWID;
CREATE INDEX sessions_project ON sessions(project_id, started_utc);
CREATE INDEX sessions_started ON sessions(started_utc);
CREATE TABLE time_slots(
    session_id TEXT NOT NULL REFERENCES sessions(id) ON DELETE CASCADE,
    slot INTEGER NOT NULL,
    category INTEGER NOT NULL,
    platform INTEGER NOT NULL,
    work_ms INTEGER NOT NULL,
    away_ms INTEGER NOT NULL,
    processing_ms INTEGER NOT NULL,
    PRIMARY KEY(session_id, slot, category, platform)
) WITHOUT ROWID;
CREATE INDEX time_slots_slot ON time_slots(slot);
CREATE TABLE events(
    id TEXT PRIMARY KEY NOT NULL,
    session_id TEXT NOT NULL REFERENCES sessions(id) ON DELETE CASCADE,
    kind INTEGER NOT NULL,
    outcome INTEGER NOT NULL,
    platform INTEGER NOT NULL,
    utc INTEGER NOT NULL,
    duration_ms INTEGER NOT NULL
) WITHOUT ROWID;
CREATE INDEX events_session ON events(session_id);
",
        };

        public static int SchemaVersion => Migrations.Length;

        public static SqliteConnection Open(DataDirectory directory, DateTime utcNow, out bool recovered, bool verify = true) =>
            Open(directory, utcNow, Migrations, out recovered, verify);

        /// <summary>移行の一覧を差し替えられる入口。将来のスキーマ更新の手順をテストするために使う。</summary>
        internal static SqliteConnection Open(DataDirectory directory, DateTime utcNow, string[] migrations, out bool recovered, bool verify = true)
        {
            recovered = false;
            CheckLibrary();
            try
            {
                directory.Ensure();
                using (AtomicFile.Lock(Path.Combine(directory.Root, "history.lock"), 10000))
                {
                    var connection = OpenOrRecover(directory, utcNow, verify, ref recovered);
                    try
                    {
                        Migrate(connection, directory, utcNow, migrations);
                        BackupIfDue(connection, directory, utcNow);
                        return connection;
                    }
                    catch
                    {
                        connection.Dispose();
                        throw;
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is SqliteException)
            {
                throw new HistoryUnavailableException("storage.error.open", e);
            }
        }

        /// <summary>利用者が履歴を削除したとき、同じ内容を含むバックアップも消す。</summary>
        public static void DeleteBackups(DataDirectory directory)
        {
            foreach (var file in ListBackups(directory)) file.Delete();
        }

        private static void CheckLibrary()
        {
            int version;
            try
            {
                version = SqliteConnection.LibraryVersion;
            }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException || e is BadImageFormatException)
            {
                throw new HistoryUnavailableException("storage.error.library", e);
            }
            if (version < MinimumLibraryVersion) throw new HistoryUnavailableException("storage.error.library");
        }

        private static SqliteConnection OpenOrRecover(DataDirectory directory, DateTime utcNow, bool verify, ref bool recovered)
        {
            try
            {
                return OpenConnection(directory.HistoryFile, verify);
            }
            catch (SqliteException e) when (e.IsCorrupt)
            {
                Recover(directory, utcNow);
                recovered = true;
                return OpenConnection(directory.HistoryFile, true);
            }
        }

        private static SqliteConnection OpenConnection(string path, bool verify)
        {
            var connection = SqliteConnection.Open(path);
            try
            {
                connection.Execute("PRAGMA foreign_keys=ON");
                connection.Execute("PRAGMA secure_delete=ON");
                connection.Execute("PRAGMA journal_mode=WAL");
                // WAL では NORMAL でも整合性が保たれる。停電時に失う可能性があるのは直前の書き込みだけ。
                connection.Execute("PRAGMA synchronous=NORMAL");
                if (!verify) return connection;
                var check = connection.ScalarText("PRAGMA quick_check(1)");
                if (check != "ok") throw new SqliteException(SqliteNative.Corrupt, check);
                return connection;
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }

        private static void Migrate(SqliteConnection connection, DataDirectory directory, DateTime utcNow, string[] migrations)
        {
            var version = (int)connection.ScalarLong("PRAGMA user_version");
            if (version > migrations.Length) throw new HistoryUnavailableException("storage.error.newer");
            if (version == migrations.Length) return;
            if (version > 0) Backup(connection, directory, utcNow, $"schema{version}");
            connection.InTransaction(() =>
            {
                for (var i = version; i < migrations.Length; i++) connection.ExecuteScript(migrations[i]);
                connection.Execute("PRAGMA user_version=" + migrations.Length.ToString(CultureInfo.InvariantCulture));
            });
        }

        private static void BackupIfDue(SqliteConnection connection, DataDirectory directory, DateTime utcNow)
        {
            if (connection.ScalarLong("SELECT EXISTS(SELECT 1 FROM sessions)") == 0) return;
            var latest = ListBackups(directory).FirstOrDefault();
            if (latest != null && utcNow - latest.LastWriteTimeUtc < BackupInterval) return;
            Backup(connection, directory, utcNow, "weekly");
        }

        private static void Backup(SqliteConnection connection, DataDirectory directory, DateTime utcNow, string label)
        {
            if (SqliteConnection.LibraryVersion < VacuumIntoVersion) return;
            Directory.CreateDirectory(directory.BackupDirectory);
            var path = Path.Combine(directory.BackupDirectory,
                $"history-{utcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}-{label}.db");
            if (File.Exists(path)) return;
            connection.Execute("VACUUM INTO ?", path);
            foreach (var old in ListBackups(directory).Skip(BackupGenerations)) old.Delete();
        }

        private static FileInfo[] ListBackups(DataDirectory directory)
        {
            var info = new DirectoryInfo(directory.BackupDirectory);
            return info.Exists
                ? info.GetFiles("history-*.db").OrderByDescending(f => f.Name, StringComparer.Ordinal).ToArray()
                : Array.Empty<FileInfo>();
        }

        /// <summary>壊れたファイルは消さずに名前を変えて残し、読める最新のバックアップから戻す。</summary>
        private static void Recover(DataDirectory directory, DateTime utcNow)
        {
            var mark = ".corrupt-" + utcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
            foreach (var suffix in FileSuffixes)
            {
                var path = directory.HistoryFile + suffix;
                if (File.Exists(path)) File.Move(path, directory.HistoryFile + mark + suffix);
            }
            foreach (var backup in ListBackups(directory))
            {
                try
                {
                    backup.CopyTo(directory.HistoryFile, true);
                    OpenConnection(directory.HistoryFile, true).Dispose();
                    return;
                }
                catch (SqliteException)
                {
                    foreach (var suffix in FileSuffixes) File.Delete(directory.HistoryFile + suffix);
                }
            }
        }
    }
}
