using System;
using System.Collections.Generic;

namespace Natu.Presence.Storage
{
    internal sealed class ProjectRecord
    {
        public string Id;
        /// <summary>プロジェクトフォルダーの名前。</summary>
        public string Name;
        /// <summary>利用者がつけた表示名。未設定なら null。</summary>
        public string CustomName;
        public ProjectKind Kind;
        public long CreatedUtc;
        public long LastActiveUtc;
        public bool Archived;

        public string DisplayName => string.IsNullOrEmpty(CustomName) ? Name : CustomName;
    }

    internal sealed class ProjectSummary
    {
        public ProjectRecord Project;
        public long WorkMs;
        public long AwayMs;
        public long ProcessingMs;
        public int Sessions;
        public int Builds;
        public int Uploads;
    }

    internal enum SessionStatus
    {
        Open = 0,
        Closed = 1,
        /// <summary>異常終了したため、最後に確認できた時刻で閉じたセッション。</summary>
        Recovered = 2,
    }

    internal sealed class SessionRecord
    {
        public string Id;
        public string ProjectId;
        public string InstanceId;
        public long StartedUtc;
        public long LastSeenUtc;
        public SessionStatus State;
        public long WorkMs;
        public long AwayMs;
        public long ProcessingMs;
        public int Builds;
        public int Uploads;
    }

    /// <summary>15 分単位の作業時間。地方時との差が 30 分や 45 分の地域でも、日付ごとに正しく集計できる。</summary>
    internal struct TimeSlot
    {
        public const long LengthMs = 15 * 60 * 1000;

        public string SessionId;
        public string ProjectId;
        public long Slot;
        public ActivityKind Category;
        public PlatformKind Platform;
        public long WorkMs;
        public long AwayMs;
        public long ProcessingMs;

        public DateTime StartUtc => UnixTime.FromMs(Slot * LengthMs);
    }

    internal enum WorkEventKind
    {
        Build = 1,
        Upload = 2,
    }

    internal enum WorkEventOutcome
    {
        Success = 1,
        Failure = 2,
        /// <summary>成否が通知されないまま終わった処理。キャンセルを含む。</summary>
        Unfinished = 3,
    }

    internal sealed class WorkEvent
    {
        public string Id;
        public string SessionId;
        public WorkEventKind Kind;
        public WorkEventOutcome Outcome;
        public PlatformKind Platform;
        public long Utc;
        public long DurationMs;
    }

    internal sealed class HistoryTotals
    {
        public long WorkMs;
        public long AwayMs;
        public long ProcessingMs;
        public int Projects;
        public int Sessions;
        public int Builds;
        public int Uploads;
    }

    internal sealed class HistoryArchive
    {
        public List<ProjectRecord> Projects = new List<ProjectRecord>();
        public List<SessionRecord> Sessions = new List<SessionRecord>();
        public List<TimeSlot> Slots = new List<TimeSlot>();
        public List<WorkEvent> Events = new List<WorkEvent>();
    }

    internal struct ImportResult
    {
        public int AddedProjects;
        public int AddedSessions;
        public int SkippedSessions;
    }
}
