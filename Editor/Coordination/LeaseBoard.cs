using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Natu.Presence.Storage;

namespace Natu.Presence.Coordination
{
    internal struct EditorInstance
    {
        public string Id;
        public int ProcessId;
        public long ProcessStartedUtc;
        public long Heartbeat;
    }

    internal struct LeaseState
    {
        public string Holder;
        public long Epoch;
        public long Acquired;
        public long Renewed;
        public long Claim;
    }

    internal struct LeaseClaim
    {
        public bool Owned;
        /// <summary>確認後の状態。</summary>
        public LeaseState Current;
        /// <summary>確認する前の状態。初回は Holder が null。</summary>
        public LeaseState Previous;
    }

    /// <summary>
    /// 起動中の Unity エディター同士で「いま作業しているプロジェクト」を 1 つに決める。
    /// 時刻は OS 全体で共通の単調増加クロックを使うため、時計の変更に影響されない。
    /// 再起動で意味を失う一時データなので、履歴とは別のファイルに置く。
    /// </summary>
    internal sealed class LeaseBoard : IDisposable
    {
        public const long LeaseTtlMs = 30_000;
        public const long HeartbeatTtlMs = 60_000;

        private readonly SqliteConnection _db;

        private LeaseBoard(string path, bool readOnly = false)
        {
            _db = readOnly ? SqliteConnection.Open(path, busyTimeoutMs: 0, readOnly: true) : OpenDatabase(path);
            // 別スレッドにはパスだけを渡す。既存の接続やトランザクションは共有しない。
            if (!readOnly) OpenReader = () => new LeaseBoard(path, readOnly: true);
        }

        public Func<LeaseBoard> OpenReader { get; }

        public static LeaseBoard Open(DataDirectory directory)
        {
            directory.Ensure();
            using (AtomicFile.Lock(Path.Combine(directory.Root, "runtime.lock")))
            {
                try
                {
                    return new LeaseBoard(directory.RuntimeFile);
                }
                catch (SqliteException e) when (e.IsCorrupt)
                {
                    foreach (var suffix in new[] { "", "-wal", "-shm" }) File.Delete(directory.RuntimeFile + suffix);
                    return new LeaseBoard(directory.RuntimeFile);
                }
            }
        }

        private static SqliteConnection OpenDatabase(string path)
        {
            var db = SqliteConnection.Open(path, 2000);
            try
            {
                db.Execute("PRAGMA journal_mode=WAL");
                // 失われても困らないデータなので、ディスクへの同期を待たない。
                db.Execute("PRAGMA synchronous=OFF");
                db.ExecuteScript(@"
CREATE TABLE IF NOT EXISTS instances(
    id TEXT PRIMARY KEY NOT NULL, pid INTEGER NOT NULL, process_started_utc INTEGER NOT NULL, heartbeat INTEGER NOT NULL) WITHOUT ROWID;
CREATE TABLE IF NOT EXISTS lease(
    id INTEGER PRIMARY KEY CHECK(id = 1), holder TEXT, epoch INTEGER NOT NULL,
    acquired INTEGER NOT NULL, renewed INTEGER NOT NULL, claim INTEGER NOT NULL);");
                return db;
            }
            catch
            {
                db.Dispose();
                throw;
            }
        }

        public void Dispose() => _db.Dispose();

        public void Heartbeat(EditorInstance me) => _db.Execute(
            @"INSERT INTO instances(id, pid, process_started_utc, heartbeat) VALUES(?, ?, ?, ?)
              ON CONFLICT(id) DO UPDATE SET heartbeat = excluded.heartbeat", me.Id, me.ProcessId, me.ProcessStartedUtc, me.Heartbeat);

        private static bool Expired(LeaseState lease, long now) =>
            lease.Holder == null || now - lease.Renewed > LeaseTtlMs || lease.Renewed > now + 1000;

        /// <summary>権利を更新せずに、現在の保持者と有効期限を確認する。</summary>
        public bool IsHolder(string instanceId, long now)
        {
            var lease = ReadLease();
            return lease.Holder == instanceId && !Expired(lease, now);
        }

        /// <summary>
        /// 最後に操作された時刻（claim）が新しいプロセスに権利を渡す。
        /// 保持者の期限が切れている場合と、再起動前の値が残っている場合は、誰でも引き継げる。
        /// </summary>
        public LeaseClaim Claim(string instanceId, long claim, long now)
        {
            var result = new LeaseClaim();
            _db.InTransaction(() =>
            {
                var previous = ReadLease();
                result.Previous = previous;
                var mine = previous.Holder == instanceId;
                if (!mine && !Expired(previous, now) && claim <= previous.Claim)
                {
                    result.Current = previous;
                    return;
                }
                result.Owned = true;
                result.Current = new LeaseState
                {
                    Holder = instanceId,
                    Epoch = mine ? previous.Epoch : previous.Epoch + 1,
                    Acquired = mine ? previous.Acquired : now,
                    Renewed = now,
                    Claim = claim,
                };
                WriteLease(result.Current);
            });
            return result;
        }

        /// <summary>終了するプロセスが権利と登録を手放す。</summary>
        public void Leave(string instanceId, long now)
        {
            _db.InTransaction(() =>
            {
                var lease = ReadLease();
                if (lease.Holder == instanceId)
                {
                    lease.Holder = null;
                    lease.Epoch++;
                    lease.Acquired = now;
                    WriteLease(lease);
                }
                _db.Execute("DELETE FROM instances WHERE id = ?", instanceId);
            });
        }

        public List<EditorInstance> GetInstances()
        {
            var list = new List<EditorInstance>();
            using (var rows = _db.Query("SELECT id, pid, process_started_utc, heartbeat FROM instances"))
                while (rows.Read())
                    list.Add(new EditorInstance
                    {
                        Id = rows.GetText(0), ProcessId = rows.GetInt(1), ProcessStartedUtc = rows.GetLong(2), Heartbeat = rows.GetLong(3),
                    });
            return list;
        }

        public void RemoveInstance(string instanceId) => _db.Execute("DELETE FROM instances WHERE id = ?", instanceId);

        /// <summary>更新が途絶えていても、プロセスが残っていれば（応答待ちや復帰直後なら）生存とみなす。</summary>
        public static bool IsAlive(EditorInstance instance, long now, Func<int, long, bool> isProcessRunning)
        {
            var age = now - instance.Heartbeat;
            if (age >= -1000 && age <= HeartbeatTtlMs) return true;
            return isProcessRunning(instance.ProcessId, instance.ProcessStartedUtc);
        }

        private LeaseState ReadLease()
        {
            using (var rows = _db.Query("SELECT holder, epoch, acquired, renewed, claim FROM lease WHERE id = 1"))
            {
                if (!rows.Read()) return default;
                return new LeaseState
                {
                    Holder = rows.GetText(0), Epoch = rows.GetLong(1), Acquired = rows.GetLong(2), Renewed = rows.GetLong(3), Claim = rows.GetLong(4),
                };
            }
        }

        private void WriteLease(LeaseState lease) => _db.Execute(
            @"INSERT INTO lease(id, holder, epoch, acquired, renewed, claim) VALUES(1, ?, ?, ?, ?, ?)
              ON CONFLICT(id) DO UPDATE SET holder = excluded.holder, epoch = excluded.epoch, acquired = excluded.acquired,
                renewed = excluded.renewed, claim = excluded.claim", lease.Holder, lease.Epoch, lease.Acquired, lease.Renewed, lease.Claim);
    }

    internal static class EditorProcess
    {
        private const long StartTimeToleranceMs = 10_000;

        public static int CurrentId
        {
            get { using (var process = Process.GetCurrentProcess()) return process.Id; }
        }

        public static long CurrentStartedUtc
        {
            get { using (var process = Process.GetCurrentProcess()) return UnixTime.ToMs(process.StartTime.ToUniversalTime()); }
        }

        /// <summary>プロセス ID は再利用されるため、開始時刻も照合する。</summary>
        public static bool IsRunning(int processId, long startedUtc)
        {
            try
            {
                using (var process = Process.GetProcessById(processId))
                    return !process.HasExited &&
                           Math.Abs(UnixTime.ToMs(process.StartTime.ToUniversalTime()) - startedUtc) <= StartTimeToleranceMs;
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException || e is System.ComponentModel.Win32Exception)
            {
                return false;
            }
        }
    }
}
