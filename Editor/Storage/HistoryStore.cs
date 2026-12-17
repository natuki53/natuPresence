using System;
using System.Collections.Generic;

namespace Natu.Presence.Storage
{
    /// <summary>
    /// 制作履歴へのアクセス。画面や計測からはこのクラスだけを使い、保存方式を外に出さない。
    /// 呼び出しは 1 つのスレッドに限る。
    /// </summary>
    internal sealed class HistoryStore : IDisposable
    {
        private const string InsertSlot =
            "INSERT INTO time_slots(session_id, slot, category, platform, work_ms, away_ms, processing_ms) VALUES(?, ?, ?, ?, ?, ?, ?)";
        private const string InsertEvent =
            "INSERT INTO events(id, session_id, kind, outcome, platform, utc, duration_ms) VALUES(?, ?, ?, ?, ?, ?, ?) ON CONFLICT(id) DO NOTHING";

        private readonly SqliteConnection _db;
        private readonly DataDirectory _directory;

        private HistoryStore(SqliteConnection db, DataDirectory directory)
        {
            _db = db;
            _directory = directory;
        }

        public static HistoryStore Open(DataDirectory directory, DateTime utcNow, out bool recovered, bool verify = true) =>
            new HistoryStore(HistoryDatabase.Open(directory, utcNow, out recovered, verify), directory);

        public void Dispose() => _db.Dispose();

        // ---- プロジェクト

        public void UpsertProject(string id, string name, ProjectKind kind, long utc) => _db.Execute(
            @"INSERT INTO projects(id, name, kind, created_utc, last_active_utc) VALUES(?1, ?2, ?3, ?4, ?4)
              ON CONFLICT(id) DO UPDATE SET name = excluded.name, kind = excluded.kind
              WHERE name <> excluded.name OR kind <> excluded.kind", id, name, (int)kind, utc);

        public void SetCustomName(string id, string name) => _db.Execute(
            "UPDATE projects SET custom_name = ? WHERE id = ?", string.IsNullOrWhiteSpace(name) ? null : name.Trim(), id);

        public void SetArchived(string id, bool archived) =>
            _db.Execute("UPDATE projects SET archived = ? WHERE id = ?", archived, id);

        public void DeleteProject(string id)
        {
            _db.InTransaction(() => _db.Execute("DELETE FROM projects WHERE id = ?", id));
            PurgeDeletedData();
        }

        public void DeleteAll()
        {
            _db.InTransaction(() => _db.Execute("DELETE FROM projects"));
            PurgeDeletedData();
        }

        private void PurgeDeletedData()
        {
            HistoryDatabase.DeleteBackups(_directory);
            try
            {
                _db.Execute("PRAGMA wal_checkpoint(TRUNCATE)");
            }
            catch (SqliteException e) when (e.IsBusy)
            {
                // 別のプロジェクトが読み取り中。次回のチェックポイントで WAL から消える。
            }
        }

        /// <summary>別の ID で記録した履歴を 1 つのプロジェクトにまとめる。</summary>
        public void MergeProject(string fromId, string intoId)
        {
            if (fromId == intoId) return;
            _db.InTransaction(() =>
            {
                if (_db.ScalarLong("SELECT COUNT(*) FROM projects WHERE id IN (?, ?)", fromId, intoId) != 2)
                    throw new InvalidOperationException("project not found");
                _db.Execute("UPDATE sessions SET project_id = ? WHERE project_id = ?", intoId, fromId);
                _db.Execute("UPDATE project_locations SET project_id = ? WHERE project_id = ?", intoId, fromId);
                _db.Execute(
                    @"UPDATE projects SET
                        created_utc = MIN(created_utc, (SELECT created_utc FROM projects WHERE id = ?1)),
                        last_active_utc = MAX(last_active_utc, (SELECT last_active_utc FROM projects WHERE id = ?1))
                      WHERE id = ?2", fromId, intoId);
                _db.Execute("DELETE FROM projects WHERE id = ?", fromId);
            });
        }

        public List<ProjectSummary> GetProjects()
        {
            var list = new List<ProjectSummary>();
            using (var rows = _db.Query(
                       @"SELECT p.id, p.name, p.custom_name, p.kind, p.created_utc, p.last_active_utc, p.archived,
                           IFNULL(s.work, 0), IFNULL(s.away, 0), IFNULL(s.processing, 0), IFNULL(s.count, 0),
                           IFNULL(e.builds, 0), IFNULL(e.uploads, 0)
                         FROM projects p
                         LEFT JOIN (SELECT project_id, SUM(work_ms) work, SUM(away_ms) away, SUM(processing_ms) processing,
                             COUNT(*) count FROM sessions GROUP BY project_id) s ON s.project_id = p.id
                         LEFT JOIN (SELECT x.project_id, SUM(v.kind = 1) builds, SUM(v.kind = 2) uploads
                             FROM events v JOIN sessions x ON x.id = v.session_id WHERE v.outcome = 1 GROUP BY x.project_id) e
                             ON e.project_id = p.id
                         ORDER BY p.last_active_utc DESC, p.id"))
            {
                while (rows.Read())
                {
                    list.Add(new ProjectSummary
                    {
                        Project = new ProjectRecord
                        {
                            Id = rows.GetText(0), Name = rows.GetText(1), CustomName = rows.GetText(2),
                            Kind = (ProjectKind)rows.GetInt(3), CreatedUtc = rows.GetLong(4),
                            LastActiveUtc = rows.GetLong(5), Archived = rows.GetLong(6) != 0,
                        },
                        WorkMs = rows.GetLong(7), AwayMs = rows.GetLong(8), ProcessingMs = rows.GetLong(9),
                        Sessions = rows.GetInt(10), Builds = rows.GetInt(11), Uploads = rows.GetInt(12),
                    });
                }
            }
            return list;
        }

        // ---- プロジェクトの場所（この端末での移動と複製の判定だけに使い、書き出さない）

        public string FindProjectByPath(string path) =>
            _db.ScalarText("SELECT project_id FROM project_locations WHERE path = ?", path);

        public List<string> GetPaths(string projectId)
        {
            var list = new List<string>();
            using (var rows = _db.Query("SELECT path FROM project_locations WHERE project_id = ? ORDER BY seen_utc DESC", projectId))
                while (rows.Read()) list.Add(rows.GetText(0));
            return list;
        }

        public void SetPath(string projectId, string path, long utc) => _db.Execute(
            @"INSERT INTO project_locations(path, project_id, seen_utc) VALUES(?1, ?2, ?3)
              ON CONFLICT(path) DO UPDATE SET project_id = excluded.project_id, seen_utc = excluded.seen_utc", path, projectId, utc);

        public void RemovePath(string path) => _db.Execute("DELETE FROM project_locations WHERE path = ?", path);

        // ---- セッション

        /// <summary>
        /// 計測した差分を加算する。履歴が別のプロセスから削除されていても、以後の分を記録できるように行を作り直す。
        /// </summary>
        public void AddTime(ProjectRecord project, SessionRecord session, IReadOnlyCollection<TimeSlot> slots, long utc)
        {
            _db.InTransaction(() =>
            {
                EnsureSession(project, session);
                long work = 0, away = 0, processing = 0;
                foreach (var slot in slots)
                {
                    work += slot.WorkMs;
                    away += slot.AwayMs;
                    processing += slot.ProcessingMs;
                    _db.Execute(InsertSlot +
                                @" ON CONFLICT(session_id, slot, category, platform) DO UPDATE SET
                                    work_ms = work_ms + excluded.work_ms, away_ms = away_ms + excluded.away_ms,
                                    processing_ms = processing_ms + excluded.processing_ms",
                        session.Id, slot.Slot, (int)slot.Category, (int)slot.Platform, slot.WorkMs, slot.AwayMs, slot.ProcessingMs);
                }
                _db.Execute(
                    @"UPDATE sessions SET work_ms = work_ms + ?, away_ms = away_ms + ?, processing_ms = processing_ms + ?,
                        last_seen_utc = MAX(last_seen_utc, ?), state = 0 WHERE id = ?", work, away, processing, utc, session.Id);
                if (work > 0)
                    _db.Execute("UPDATE projects SET last_active_utc = MAX(last_active_utc, ?) WHERE id = ?", utc, project.Id);
            });
        }

        public void AddEvent(ProjectRecord project, SessionRecord session, WorkEvent item)
        {
            _db.InTransaction(() =>
            {
                EnsureSession(project, session);
                _db.Execute(InsertEvent, item.Id, session.Id, (int)item.Kind, (int)item.Outcome, (int)item.Platform, item.Utc, item.DurationMs);
            });
        }

        private void EnsureSession(ProjectRecord project, SessionRecord session)
        {
            UpsertProject(project.Id, project.Name, project.Kind, session.StartedUtc);
            _db.Execute(
                @"INSERT INTO sessions(id, project_id, instance_id, started_utc, last_seen_utc, state) VALUES(?1, ?2, ?3, ?4, ?4, 0)
                  ON CONFLICT(id) DO NOTHING", session.Id, project.Id, session.InstanceId, session.StartedUtc);
        }

        public void EndSession(string sessionId, long utc) => _db.Execute(
            "UPDATE sessions SET state = 1, last_seen_utc = MAX(last_seen_utc, ?) WHERE id = ?", utc, sessionId);

        /// <summary>終了処理を通らずに終わったセッションを、最後に記録できた時刻で閉じる。</summary>
        public int RecoverSessions(Func<string, bool> isInstanceAlive)
        {
            var stale = new List<string>();
            using (var rows = _db.Query("SELECT id, instance_id FROM sessions WHERE state = 0"))
                while (rows.Read())
                    if (!isInstanceAlive(rows.GetText(1))) stale.Add(rows.GetText(0));
            if (stale.Count == 0) return 0;
            _db.InTransaction(() =>
            {
                foreach (var id in stale) _db.Execute("UPDATE sessions SET state = 2 WHERE id = ? AND state = 0", id);
            });
            return stale.Count;
        }

        public List<SessionRecord> GetSessions(string projectId, int limit, int offset)
        {
            var list = new List<SessionRecord>();
            using (var rows = _db.Query(
                       @"SELECT s.id, s.project_id, s.instance_id, s.started_utc, s.last_seen_utc, s.state, s.work_ms, s.away_ms, s.processing_ms,
                           (SELECT COUNT(*) FROM events e WHERE e.session_id = s.id AND e.kind = 1 AND e.outcome = 1),
                           (SELECT COUNT(*) FROM events e WHERE e.session_id = s.id AND e.kind = 2 AND e.outcome = 1)
                         FROM sessions s WHERE ?1 IS NULL OR s.project_id = ?1
                         ORDER BY s.started_utc DESC, s.id LIMIT ?2 OFFSET ?3", projectId, limit, offset))
            {
                while (rows.Read())
                {
                    list.Add(new SessionRecord
                    {
                        Id = rows.GetText(0), ProjectId = rows.GetText(1), InstanceId = rows.GetText(2),
                        StartedUtc = rows.GetLong(3), LastSeenUtc = rows.GetLong(4), State = (SessionStatus)rows.GetInt(5),
                        WorkMs = rows.GetLong(6), AwayMs = rows.GetLong(7), ProcessingMs = rows.GetLong(8),
                        Builds = rows.GetInt(9), Uploads = rows.GetInt(10),
                    });
                }
            }
            return list;
        }

        // ---- 集計

        public HistoryTotals GetTotals()
        {
            var totals = new HistoryTotals();
            using (var rows = _db.Query(
                       "SELECT IFNULL(SUM(work_ms), 0), IFNULL(SUM(away_ms), 0), IFNULL(SUM(processing_ms), 0), COUNT(*) FROM sessions"))
            {
                rows.Read();
                totals.WorkMs = rows.GetLong(0);
                totals.AwayMs = rows.GetLong(1);
                totals.ProcessingMs = rows.GetLong(2);
                totals.Sessions = rows.GetInt(3);
            }
            using (var rows = _db.Query("SELECT IFNULL(SUM(kind = 1), 0), IFNULL(SUM(kind = 2), 0) FROM events WHERE outcome = 1"))
            {
                rows.Read();
                totals.Builds = rows.GetInt(0);
                totals.Uploads = rows.GetInt(1);
            }
            totals.Projects = (int)_db.ScalarLong("SELECT COUNT(*) FROM projects");
            return totals;
        }

        /// <summary>期間内の時間をプロジェクトと作業内容ごとに返す。SessionId は含まない。</summary>
        public List<TimeSlot> GetSlots(long fromSlot, long toSlotExclusive, string projectId = null)
        {
            var list = new List<TimeSlot>();
            using (var rows = _db.Query(
                       @"SELECT s.project_id, t.slot, t.category, t.platform, SUM(t.work_ms), SUM(t.away_ms), SUM(t.processing_ms)
                         FROM time_slots t JOIN sessions s ON s.id = t.session_id
                         WHERE t.slot >= ?1 AND t.slot < ?2 AND (?3 IS NULL OR s.project_id = ?3)
                         GROUP BY s.project_id, t.slot, t.category, t.platform ORDER BY t.slot", fromSlot, toSlotExclusive, projectId))
                while (rows.Read()) list.Add(ReadSlot(rows, null, rows.GetText(0)));
            return list;
        }

        private static TimeSlot ReadSlot(SqliteStatement rows, string sessionId, string projectId) => new TimeSlot
        {
            SessionId = sessionId, ProjectId = projectId, Slot = rows.GetLong(1),
            Category = (ActivityKind)rows.GetInt(2), Platform = (PlatformKind)rows.GetInt(3),
            WorkMs = rows.GetLong(4), AwayMs = rows.GetLong(5), ProcessingMs = rows.GetLong(6),
        };

        // ---- 書き出しと読み込み

        public HistoryArchive ReadArchive()
        {
            var archive = new HistoryArchive();
            _db.InTransaction(() =>
            {
                foreach (var summary in GetProjects()) archive.Projects.Add(summary.Project);
                archive.Sessions = GetSessions(null, int.MaxValue, 0);
                using (var rows = _db.Query("SELECT session_id, slot, category, platform, work_ms, away_ms, processing_ms FROM time_slots"))
                    while (rows.Read()) archive.Slots.Add(ReadSlot(rows, rows.GetText(0), null));
                using (var rows = _db.Query("SELECT id, session_id, kind, outcome, platform, utc, duration_ms FROM events"))
                    while (rows.Read())
                        archive.Events.Add(new WorkEvent
                        {
                            Id = rows.GetText(0), SessionId = rows.GetText(1), Kind = (WorkEventKind)rows.GetInt(2),
                            Outcome = (WorkEventOutcome)rows.GetInt(3), Platform = (PlatformKind)rows.GetInt(4),
                            Utc = rows.GetLong(5), DurationMs = rows.GetLong(6),
                        });
            });
            return archive;
        }

        /// <summary>検証済みのデータを取り込む。同じ ID のセッションは既存の記録を残し、重ねて加算しない。</summary>
        public ImportResult Import(HistoryArchive archive)
        {
            var result = new ImportResult();
            _db.InTransaction(() =>
            {
                foreach (var project in archive.Projects)
                {
                    result.AddedProjects += _db.Execute(
                        @"INSERT INTO projects(id, name, custom_name, kind, created_utc, last_active_utc, archived)
                          VALUES(?, ?, ?, ?, ?, ?, ?) ON CONFLICT(id) DO NOTHING",
                        project.Id, project.Name, project.CustomName, (int)project.Kind, project.CreatedUtc, project.LastActiveUtc, project.Archived);
                }
                var added = new HashSet<string>();
                foreach (var session in archive.Sessions)
                {
                    // 書き出した時点で作業中だったセッションは、読み込み先では終了済みとして扱う。
                    var state = session.State == SessionStatus.Open ? SessionStatus.Closed : session.State;
                    var inserted = _db.Execute(
                        @"INSERT INTO sessions(id, project_id, instance_id, started_utc, last_seen_utc, state, work_ms, away_ms, processing_ms)
                          VALUES(?, ?, 'import', ?, ?, ?, ?, ?, ?) ON CONFLICT(id) DO NOTHING",
                        session.Id, session.ProjectId, session.StartedUtc, session.LastSeenUtc, (int)state,
                        session.WorkMs, session.AwayMs, session.ProcessingMs);
                    if (inserted > 0) added.Add(session.Id);
                    else result.SkippedSessions++;
                }
                result.AddedSessions = added.Count;
                foreach (var slot in archive.Slots)
                    if (added.Contains(slot.SessionId))
                        _db.Execute(InsertSlot, slot.SessionId, slot.Slot, (int)slot.Category, (int)slot.Platform,
                            slot.WorkMs, slot.AwayMs, slot.ProcessingMs);
                foreach (var item in archive.Events)
                    if (added.Contains(item.SessionId))
                        _db.Execute(InsertEvent, item.Id, item.SessionId, (int)item.Kind, (int)item.Outcome, (int)item.Platform,
                            item.Utc, item.DurationMs);
                _db.Execute(
                    @"UPDATE projects SET last_active_utc = MAX(last_active_utc,
                        IFNULL((SELECT MAX(last_seen_utc) FROM sessions WHERE project_id = projects.id AND work_ms > 0), 0))");
            });
            return result;
        }
    }
}
