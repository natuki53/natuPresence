using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Natu.Presence.Storage;
using NUnit.Framework;

namespace Natu.Presence.Tests
{
    internal sealed class HistoryStoreTests : TemporaryDataTest
    {
        [Test]
        public void KeepsHistoryAcrossProjectsAndReopening()
        {
            var first = NewProject("アバター");
            var second = NewProject("World", ProjectKind.World);
            using (var store = OpenStore())
            {
                store.AddTime(first, NewSession(first), new[] { Work(60_000) }, Utc);
                store.AddTime(second, NewSession(second), new[] { Work(120_000) }, Utc);
            }
            using (var store = OpenStore())
            {
                var totals = store.GetTotals();
                Assert.That((totals.Projects, totals.Sessions, totals.WorkMs), Is.EqualTo((2, 2, 180_000L)));
                Assert.That(store.GetProjects().Single(p => p.Project.Id == first.Id).Project.Name, Is.EqualTo("アバター"));
                Assert.That(store.GetSlots(0, long.MaxValue, second.Id).Sum(s => s.WorkMs), Is.EqualTo(120_000));
            }
        }

        [Test]
        public void AccumulatesDifferencesIntoOneSession()
        {
            var project = NewProject();
            var session = NewSession(project);
            using (var store = OpenStore())
            {
                for (var i = 0; i < 5; i++) store.AddTime(project, session, new[] { Work(1000) }, Utc + i);
                store.AddEvent(project, session, Event(session, WorkEventKind.Build, WorkEventOutcome.Success));
                store.AddEvent(project, session, Event(session, WorkEventKind.Build, WorkEventOutcome.Failure));
                store.AddEvent(project, session, Event(session, WorkEventKind.Upload, WorkEventOutcome.Success));
                store.EndSession(session.Id, Utc + 10);
                var saved = store.GetSessions(null, 10, 0).Single();
                Assert.That((saved.WorkMs, saved.Builds, saved.Uploads, saved.State), Is.EqualTo((5000L, 1, 1, SessionStatus.Closed)));
                Assert.That(store.GetSlots(0, long.MaxValue).Single().WorkMs, Is.EqualTo(5000));
            }
        }

        private WorkEvent Event(SessionRecord session, WorkEventKind kind, WorkEventOutcome outcome) => new WorkEvent
        {
            Id = NewId(), SessionId = session.Id, Kind = kind, Outcome = outcome, Platform = PlatformKind.Windows, Utc = Utc, DurationMs = 10,
        };

        [Test]
        public void RecoversOnlySessionsOfDeadEditors()
        {
            var project = NewProject();
            using (var store = OpenStore())
            {
                store.AddTime(project, NewSession(project, "dead"), new[] { Work(1000) }, Utc + 500);
                store.AddTime(project, NewSession(project, "alive"), new[] { Work(1000) }, Utc);
                Assert.That(store.RecoverSessions(id => id == "alive"), Is.EqualTo(1));
                var sessions = store.GetSessions(null, 10, 0).ToDictionary(s => s.InstanceId);
                Assert.That(sessions["dead"].State, Is.EqualTo(SessionStatus.Recovered));
                Assert.That(sessions["dead"].LastSeenUtc, Is.EqualTo(Utc + 500));
                Assert.That(sessions["dead"].WorkMs, Is.EqualTo(1000));
                Assert.That(sessions["alive"].State, Is.EqualTo(SessionStatus.Open));
            }
        }

        [Test]
        public void DeletesOneProjectOrEverything()
        {
            var first = NewProject("SecretFirstName");
            var second = NewProject("Second");
            using (var store = OpenStore())
            {
                store.AddTime(first, NewSession(first), new[] { Work(1000) }, Utc);
                store.AddTime(second, NewSession(second), new[] { Work(2000) }, Utc);
                store.DeleteProject(first.Id);
                Assert.That(store.GetTotals().WorkMs, Is.EqualTo(2000));
                Assert.That(store.GetProjects().Single().Project.Id, Is.EqualTo(second.Id));
                store.DeleteAll();
                Assert.That(store.GetTotals().Projects, Is.Zero);
                Assert.That(store.GetSlots(0, long.MaxValue), Is.Empty);
            }
            foreach (var file in Directory.GetFiles(Data.Root, "history*", SearchOption.AllDirectories))
                Assert.That(Encoding.UTF8.GetString(File.ReadAllBytes(file)), Does.Not.Contain("SecretFirstName"), file);
        }

        [Test]
        public void MergesProjectsWithoutLosingTime()
        {
            var from = NewProject("Old");
            var into = NewProject("New");
            using (var store = OpenStore())
            {
                store.AddTime(from, NewSession(from), new[] { Work(1000) }, Utc);
                store.AddTime(into, NewSession(into), new[] { Work(2000) }, Utc);
                store.SetPath(from.Id, "/a", Utc);
                store.MergeProject(from.Id, into.Id);
                var project = store.GetProjects().Single();
                Assert.That((project.Project.Id, project.WorkMs, project.Sessions), Is.EqualTo((into.Id, 3000L, 2)));
                Assert.That(store.FindProjectByPath("/a"), Is.EqualTo(into.Id));
            }
        }

        [Test]
        public void RecordsAgainAfterHistoryIsDeletedElsewhere()
        {
            var project = NewProject();
            var session = NewSession(project);
            using (var store = OpenStore())
            using (var other = OpenStore())
            {
                store.AddTime(project, session, new[] { Work(1000) }, Utc);
                other.DeleteAll();
                store.AddTime(project, session, new[] { Work(500) }, Utc);
                Assert.That(other.GetTotals().WorkMs, Is.EqualTo(500));
            }
        }

        [Test]
        public void HandlesConcurrentWriters()
        {
            var project = NewProject();
            OpenStore().Dispose();
            var tasks = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
            {
                var session = NewSession(project);
                using (var store = OpenStore())
                    for (var i = 0; i < 50; i++) store.AddTime(project, session, new[] { Work(10) }, Utc);
            })).ToArray();
            Assert.That(Task.WaitAll(tasks, 60_000), Is.True);
            using (var store = OpenStore()) Assert.That(store.GetTotals().WorkMs, Is.EqualTo(4 * 50 * 10));
        }

        [Test]
        public void RestoresBackupWhenDatabaseIsCorrupt()
        {
            var project = NewProject();
            using (var store = OpenStore()) store.AddTime(project, NewSession(project), new[] { Work(1000) }, Utc);
            OpenStore().Dispose(); // 記録のある状態で開くと、最初のバックアップが作られる
            Assert.That(Directory.GetFiles(Data.BackupDirectory, "*.db"), Has.Length.EqualTo(1));

            File.WriteAllText(Data.HistoryFile, new string('x', 8192));
            using (var store = HistoryStore.Open(Data, Clock.UtcNow, out var recovered))
            {
                Assert.That(recovered, Is.True);
                Assert.That(store.GetTotals().WorkMs, Is.EqualTo(1000));
            }
            Assert.That(Directory.GetFiles(Data.Root, "history.db.corrupt-*"), Is.Not.Empty);
        }

        [Test]
        public void StartsEmptyWhenCorruptWithoutBackup()
        {
            Data.Ensure();
            File.WriteAllText(Data.HistoryFile, new string('x', 8192));
            using (var store = HistoryStore.Open(Data, Clock.UtcNow, out var recovered))
            {
                Assert.That(recovered, Is.True);
                Assert.That(store.GetTotals().Projects, Is.Zero);
            }
        }

        [Test]
        public void MigratesExistingDataAndKeepsBackup()
        {
            string[] V(params string[] sql) => sql;
            const string v1 = "CREATE TABLE sessions(id TEXT); INSERT INTO sessions VALUES('a');";
            HistoryDatabase.Open(Data, Clock.UtcNow, V(v1), out _).Dispose();
            using (var db = HistoryDatabase.Open(Data, Clock.UtcNow, V(v1, "ALTER TABLE sessions ADD COLUMN note TEXT DEFAULT 'n';"), out _))
            {
                Assert.That(db.ScalarText("SELECT id || note FROM sessions"), Is.EqualTo("an"));
                Assert.That(db.ScalarLong("PRAGMA user_version"), Is.EqualTo(2));
            }
            Assert.That(Directory.GetFiles(Data.BackupDirectory, "*-schema1.db"), Has.Length.EqualTo(1));
        }

        [Test]
        public void RollsBackFailedMigration()
        {
            const string v1 = "CREATE TABLE sessions(id TEXT);";
            HistoryDatabase.Open(Data, Clock.UtcNow, new[] { v1 }, out _).Dispose();
            Assert.Throws<HistoryUnavailableException>(() =>
                HistoryDatabase.Open(Data, Clock.UtcNow, new[] { v1, "CREATE TABLE extra(id TEXT); BROKEN;" }, out _));
            using (var db = HistoryDatabase.Open(Data, Clock.UtcNow, new[] { v1 }, out _))
                Assert.That(db.ScalarLong("SELECT COUNT(*) FROM sqlite_master WHERE name = 'extra'"), Is.Zero);
        }

        [Test]
        public void RefusesDatabaseFromNewerVersion()
        {
            HistoryDatabase.Open(Data, Clock.UtcNow, new[] { "CREATE TABLE sessions(id TEXT);", "CREATE TABLE b(id TEXT);" }, out _).Dispose();
            var error = Assert.Throws<HistoryUnavailableException>(() =>
                HistoryDatabase.Open(Data, Clock.UtcNow, new[] { "CREATE TABLE sessions(id TEXT);" }, out _));
            Assert.That(error.MessageKey, Is.EqualTo("storage.error.newer"));
        }

        [TestCase("windows", "C:\\Local", "", "C:\\Local", "natuPresence")]
        [TestCase("linux", "", "/data", "/data", "natuPresence")]
        public void UsesUserDataDirectory(string os, string local, string xdg, string expectedParent, string expectedName)
        {
            var root = DataDirectory.ResolveRoot(os, name => name == "XDG_DATA_HOME" ? xdg : null,
                folder => folder == Environment.SpecialFolder.LocalApplicationData ? local : "/home/user");
            Assert.That(root, Is.EqualTo(Path.Combine(expectedParent, expectedName)));
        }
    }
}
