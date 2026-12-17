using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Natu.Presence.Storage
{
    internal sealed class ImportRejectedException : Exception
    {
        public ImportRejectedException(string message) : base(message) { }
    }

    /// <summary>
    /// 履歴の JSON / CSV 変換。プロジェクトのパスや端末の情報は書き出さない。
    /// 読み込むファイルは信頼せず、形式・件数・値の範囲を確かめてからデータベースに渡す。
    /// </summary>
    internal static class HistoryTransfer
    {
        private const string Format = "natuPresence.history";
        private const int FormatVersion = 1;
        private const int MaxNameLength = 200;
        private const int MaxRows = 2_000_000;
        private const long MaxSlotDurationMs = 24L * 60 * 60 * 1000;
        private const long MaxDurationMs = 366L * 24 * 60 * 60 * 1000;
        private static readonly long MinUtc = UnixTime.ToMs(new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        private static readonly long MaxUtc = UnixTime.ToMs(new DateTime(2200, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        public const long MaxFileBytes = 64L * 1024 * 1024;

        public static string ToJson(HistoryArchive archive, DateTime utcNow)
        {
            var slots = archive.Slots.ToLookup(s => s.SessionId);
            var events = archive.Events.ToLookup(e => e.SessionId);
            return Json.Serialize(new Dictionary<string, object>
            {
                ["format"] = Format,
                ["version"] = FormatVersion,
                ["exportedUtc"] = UnixTime.ToMs(utcNow),
                ["projects"] = archive.Projects.Select(p => (object)new Dictionary<string, object>
                {
                    ["id"] = p.Id, ["name"] = p.Name, ["customName"] = p.CustomName, ["kind"] = (int)p.Kind,
                    ["createdUtc"] = p.CreatedUtc, ["lastActiveUtc"] = p.LastActiveUtc, ["archived"] = p.Archived,
                }).ToList(),
                ["sessions"] = archive.Sessions.Select(s => (object)new Dictionary<string, object>
                {
                    ["id"] = s.Id, ["projectId"] = s.ProjectId, ["startedUtc"] = s.StartedUtc, ["lastSeenUtc"] = s.LastSeenUtc,
                    ["state"] = (int)s.State,
                    // [slot, category, platform, work, away, processing]
                    ["slots"] = slots[s.Id].Select(t => (object)new List<object>
                        { t.Slot, (int)t.Category, (int)t.Platform, t.WorkMs, t.AwayMs, t.ProcessingMs }).ToList(),
                    ["events"] = events[s.Id].Select(e => (object)new Dictionary<string, object>
                    {
                        ["id"] = e.Id, ["kind"] = (int)e.Kind, ["outcome"] = (int)e.Outcome, ["platform"] = (int)e.Platform,
                        ["utc"] = e.Utc, ["durationMs"] = e.DurationMs,
                    }).ToList(),
                }).ToList(),
            });
        }

        public static HistoryArchive FromJson(string json)
        {
            Dictionary<string, object> root;
            try
            {
                root = Json.ParseObject(json);
            }
            catch (JsonFormatException e)
            {
                throw new ImportRejectedException("invalid JSON: " + e.Message);
            }
            if (root.GetString("format") != Format) throw new ImportRejectedException("unknown format");
            if (root.GetLong("version") != FormatVersion) throw new ImportRejectedException("unsupported version");

            var archive = new HistoryArchive();
            var projectIds = new HashSet<string>();
            foreach (var item in Objects(root, "projects"))
            {
                var project = new ProjectRecord
                {
                    Id = Id(item, "id"),
                    Name = Name(item, "name") ?? throw new ImportRejectedException("project name is missing"),
                    CustomName = Name(item, "customName"),
                    Kind = Enum<ProjectKind>(item.GetLong("kind")),
                    CreatedUtc = Utc(item, "createdUtc"),
                    LastActiveUtc = Utc(item, "lastActiveUtc"),
                    Archived = item.TryGetValue("archived", out var archived) && archived is bool flag && flag,
                };
                if (!projectIds.Add(project.Id)) throw new ImportRejectedException("duplicate project");
                archive.Projects.Add(project);
            }

            var sessionIds = new HashSet<string>();
            foreach (var item in Objects(root, "sessions")) ReadSession(item, archive, projectIds, sessionIds);
            return archive;
        }

        private static void ReadSession(Dictionary<string, object> item, HistoryArchive archive, HashSet<string> projectIds, HashSet<string> sessionIds)
        {
            var session = new SessionRecord
            {
                Id = Id(item, "id"), ProjectId = Id(item, "projectId"),
                StartedUtc = Utc(item, "startedUtc"), LastSeenUtc = Utc(item, "lastSeenUtc"),
                State = Enum<SessionStatus>(item.GetLong("state")),
            };
            if (!sessionIds.Add(session.Id)) throw new ImportRejectedException("duplicate session");
            if (!projectIds.Contains(session.ProjectId)) throw new ImportRejectedException("session without project");
            if (session.LastSeenUtc < session.StartedUtc) throw new ImportRejectedException("invalid session period");

            var keys = new HashSet<(long, long, long)>();
            foreach (var entry in item.GetList("slots") ?? throw new ImportRejectedException("slots are missing"))
            {
                if (!(entry is List<object> values) || values.Count != 6 || values.Any(v => !(v is long)))
                    throw new ImportRejectedException("invalid slot");
                var n = values.Cast<long>().ToArray();
                if (!keys.Add((n[0], n[1], n[2]))) throw new ImportRejectedException("duplicate slot");
                if (n[0] < MinUtc / TimeSlot.LengthMs || n[0] > MaxUtc / TimeSlot.LengthMs) throw new ImportRejectedException("slot out of range");
                // 通常は 15 分以内。記録中に時計が戻された枠では超えることがあるため、1 日までは受け入れる。
                if (n.Skip(3).Any(v => v < 0 || v > MaxSlotDurationMs)) throw new ImportRejectedException("slot duration out of range");
                archive.Slots.Add(new TimeSlot
                {
                    SessionId = session.Id, Slot = n[0], Category = Enum<ActivityKind>(n[1]), Platform = Enum<PlatformKind>(n[2]),
                    WorkMs = n[3], AwayMs = n[4], ProcessingMs = n[5],
                });
                session.WorkMs += n[3];
                session.AwayMs += n[4];
                session.ProcessingMs += n[5];
                if (archive.Slots.Count > MaxRows) throw new ImportRejectedException("too many rows");
            }
            foreach (var entry in Objects(item, "events"))
            {
                var duration = entry.GetLong("durationMs") ?? -1;
                if (duration < 0 || duration > MaxDurationMs) throw new ImportRejectedException("event duration out of range");
                archive.Events.Add(new WorkEvent
                {
                    Id = Id(entry, "id"), SessionId = session.Id, Kind = Enum<WorkEventKind>(entry.GetLong("kind")),
                    Outcome = Enum<WorkEventOutcome>(entry.GetLong("outcome")), Platform = Enum<PlatformKind>(entry.GetLong("platform")),
                    Utc = Utc(entry, "utc"), DurationMs = duration,
                });
                if (archive.Events.Count > MaxRows) throw new ImportRejectedException("too many rows");
            }
            archive.Sessions.Add(session);
        }

        public static string ToCsv(HistoryArchive archive, TimeZoneInfo zone)
        {
            var projects = archive.Projects.ToDictionary(p => p.Id);
            var builder = new StringBuilder();
            builder.Append("project,kind,started,ended,work_minutes,away_minutes,processing_minutes,builds,uploads\r\n");
            foreach (var session in archive.Sessions)
            {
                var project = projects[session.ProjectId];
                builder.Append(Cell(project.DisplayName)).Append(',')
                    .Append(project.Kind).Append(',')
                    .Append(Local(session.StartedUtc, zone)).Append(',')
                    .Append(Local(session.LastSeenUtc, zone)).Append(',')
                    .Append(Minutes(session.WorkMs)).Append(',')
                    .Append(Minutes(session.AwayMs)).Append(',')
                    .Append(Minutes(session.ProcessingMs)).Append(',')
                    .Append(session.Builds.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(session.Uploads.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
            }
            return builder.ToString();
        }

        /// <summary>表計算ソフトで開いたときに数式として実行されないようにする。</summary>
        internal static string Cell(string value)
        {
            if (value.Length > 0 && "=+-@\t\r".IndexOf(value[0]) >= 0) value = "'" + value;
            return value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0 ? value : "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        public static string ReadImportFile(string path)
        {
            if (new FileInfo(path).Length > MaxFileBytes) throw new ImportRejectedException("file is too large");
            try
            {
                return new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path));
            }
            catch (ArgumentException)
            {
                throw new ImportRejectedException("file is not UTF-8");
            }
        }

        private static string Local(long utc, TimeZoneInfo zone) =>
            TimeZoneInfo.ConvertTimeFromUtc(UnixTime.FromMs(utc), zone).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

        private static string Minutes(long ms) => (ms / 60000.0).ToString("0.0", CultureInfo.InvariantCulture);

        private static IEnumerable<Dictionary<string, object>> Objects(Dictionary<string, object> map, string key)
        {
            var list = map.GetList(key) ?? throw new ImportRejectedException(key + " is missing");
            if (list.Count > MaxRows) throw new ImportRejectedException("too many rows");
            foreach (var item in list)
                yield return item as Dictionary<string, object> ?? throw new ImportRejectedException("invalid entry in " + key);
        }

        private static string Id(Dictionary<string, object> map, string key) =>
            Guid.TryParseExact(map.GetString(key), "D", out var id) ? id.ToString("D") : throw new ImportRejectedException("invalid " + key);

        private static string Name(Dictionary<string, object> map, string key)
        {
            var value = map.GetString(key);
            if (value == null) return null;
            if (value.Length == 0 || value.Length > MaxNameLength || value.Any(char.IsControl)) throw new ImportRejectedException("invalid " + key);
            return value;
        }

        private static long Utc(Dictionary<string, object> map, string key)
        {
            var value = map.GetLong(key) ?? 0;
            return value >= MinUtc && value <= MaxUtc ? value : throw new ImportRejectedException("invalid " + key);
        }

        private static T Enum<T>(long? value) where T : struct, Enum
        {
            if (value is long number && number >= 0 && number <= int.MaxValue && System.Enum.IsDefined(typeof(T), (int)number))
                return (T)System.Enum.ToObject(typeof(T), (int)number);
            throw new ImportRejectedException("invalid " + typeof(T).Name);
        }
    }
}
