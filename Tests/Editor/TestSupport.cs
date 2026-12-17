using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Natu.Presence.Settings;
using Natu.Presence.Storage;
using NUnit.Framework;

namespace Natu.Presence.Tests
{
    internal sealed class FakeClock : IClock
    {
        private long _stamp = 1_000_000;
        private long _utc = UnixTime.ToMs(new DateTime(2026, 3, 2, 10, 0, 0, DateTimeKind.Utc));

        public long Stamp => Interlocked.Read(ref _stamp);
        public DateTime UtcNow => UnixTime.FromMs(Interlocked.Read(ref _utc));

        public void Advance(long ms)
        {
            Interlocked.Add(ref _stamp, ms);
            Interlocked.Add(ref _utc, ms);
        }

        public void ShiftWallClock(long ms) => Interlocked.Add(ref _utc, ms);
    }

    /// <summary>設定ファイルを使わない設定。</summary>
    internal sealed class FakeSettings : ISettingsView
    {
        private readonly Dictionary<string, object> _values = new Dictionary<string, object>();

        public T Get<T>(SettingKey<T> key) => _values.TryGetValue(key.Name, out var value) ? (T)value : key.Default;

        public FakeSettings With<T>(SettingKey<T> key, T value)
        {
            _values[key.Name] = value;
            return this;
        }
    }

    /// <summary>利用者のデータに触れないように、テストごとに一時フォルダーを使う。</summary>
    internal abstract class TemporaryDataTest
    {
        protected string Folder { get; private set; }
        protected DataDirectory Data { get; private set; }
        protected FakeClock Clock { get; private set; }

        [SetUp]
        public void CreateFolder()
        {
            Folder = Path.Combine(Path.GetTempPath(), "natuPresence-tests", Guid.NewGuid().ToString("N"));
            Data = new DataDirectory(Path.Combine(Folder, "データ data"));
            Clock = new FakeClock();
        }

        [TearDown]
        public void DeleteFolder()
        {
            if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
        }

        protected HistoryStore OpenStore() => HistoryStore.Open(Data, Clock.UtcNow, out _);

        protected long Utc => UnixTime.ToMs(Clock.UtcNow);

        protected static string NewId() => Guid.NewGuid().ToString("D");

        protected ProjectRecord NewProject(string name = "Project", ProjectKind kind = ProjectKind.Avatar) =>
            new ProjectRecord { Id = NewId(), Name = name, Kind = kind };

        protected SessionRecord NewSession(ProjectRecord project, string instance = "instance") =>
            new SessionRecord { Id = NewId(), ProjectId = project.Id, InstanceId = instance, StartedUtc = Utc };

        protected TimeSlot Work(long ms, ActivityKind category = ActivityKind.Material) =>
            new TimeSlot { Slot = Utc / TimeSlot.LengthMs, Category = category, Platform = PlatformKind.Windows, WorkMs = ms };
    }

    internal static class Wait
    {
        public static void Until(Func<bool> condition, string message, int timeoutMs = 10_000)
        {
            var watch = Stopwatch.StartNew();
            while (!condition())
            {
                if (watch.ElapsedMilliseconds > timeoutMs) Assert.Fail("timed out: " + message);
                Thread.Sleep(10);
            }
        }
    }
}
