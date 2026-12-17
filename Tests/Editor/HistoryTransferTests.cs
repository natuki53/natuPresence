using System;
using System.IO;
using System.Linq;
using Natu.Presence.Storage;
using NUnit.Framework;

namespace Natu.Presence.Tests
{
    internal sealed class HistoryTransferTests : TemporaryDataTest
    {
        private HistoryArchive Sample()
        {
            var project = NewProject("=HYPERLINK(\"x\"), 名前");
            var session = NewSession(project);
            using (var store = OpenStore())
            {
                store.AddTime(project, session, new[] { Work(60_000) }, Utc + 1000);
                store.AddEvent(project, session, new WorkEvent
                {
                    Id = NewId(), SessionId = session.Id, Kind = WorkEventKind.Upload, Outcome = WorkEventOutcome.Success,
                    Platform = PlatformKind.Android, Utc = Utc, DurationMs = 5,
                });
                return store.ReadArchive();
            }
        }

        [TestCase(ActivityKind.MaterialSwitch)]
        [TestCase(ActivityKind.MenuSetup)]
        [TestCase(ActivityKind.PoiyomiMaterial)]
        [TestCase(ActivityKind.LilToonMaterial)]
        public void PreservesExternalToolCategories(ActivityKind kind)
        {
            var archive = Sample();
            var slot = archive.Slots.Single();
            slot.Category = kind;
            archive.Slots[0] = slot;
            var copy = HistoryTransfer.FromJson(HistoryTransfer.ToJson(archive, Clock.UtcNow));
            Assert.That(copy.Slots.Single().Category, Is.EqualTo(kind));
        }

        [Test]
        public void ImportsIntoAnotherDatabaseWithoutDuplicates()
        {
            var json = HistoryTransfer.ToJson(Sample(), Clock.UtcNow);
            using (var store = HistoryStore.Open(new DataDirectory(Path.Combine(Folder, "other")), Clock.UtcNow, out _))
            {
                var first = store.Import(HistoryTransfer.FromJson(json));
                var second = store.Import(HistoryTransfer.FromJson(json));
                Assert.That((first.AddedProjects, first.AddedSessions, first.SkippedSessions), Is.EqualTo((1, 1, 0)));
                Assert.That((second.AddedProjects, second.AddedSessions, second.SkippedSessions), Is.EqualTo((0, 0, 1)));
                var totals = store.GetTotals();
                Assert.That((totals.WorkMs, totals.Uploads, totals.Sessions), Is.EqualTo((60_000L, 1, 1)));
                Assert.That(store.GetSessions(null, 10, 0).Single().State, Is.EqualTo(SessionStatus.Closed));
            }
        }

        [Test]
        public void RejectsBrokenFilesWithoutChangingHistory()
        {
            var json = HistoryTransfer.ToJson(Sample(), Clock.UtcNow);
            var broken = new[]
            {
                "", "{}", json.Substring(0, json.Length / 2),
                json.Replace("\"version\":1", "\"version\":99"),
                json.Replace("60000", "-1"),
                json.Replace("60000", "99999999999"),
                json.Replace("\"projectId\":\"", "\"projectId\":\"../"),
                json.Replace("\"startedUtc\":", "\"startedUtc\":9"),
            };
            foreach (var text in broken) Assert.Throws<ImportRejectedException>(() => HistoryTransfer.FromJson(text), text);
            using (var store = OpenStore()) Assert.That(store.GetTotals().WorkMs, Is.EqualTo(60_000));
        }

        [Test]
        public void RejectsFilesThatAreNotUtf8()
        {
            var path = Path.Combine(Folder, "bad.json");
            Directory.CreateDirectory(Folder);
            File.WriteAllBytes(path, new byte[] { 0xff, 0xfe, 0x00 });
            Assert.Throws<ImportRejectedException>(() => HistoryTransfer.ReadImportFile(path));
        }

        [Test]
        public void CsvNeutralizesFormulas()
        {
            var csv = HistoryTransfer.ToCsv(Sample(), TimeZoneInfo.Utc);
            var line = csv.Split(new[] { "\r\n" }, StringSplitOptions.None)[1];
            Assert.That(line, Does.StartWith("\"'=HYPERLINK(\"\"x\"\"), 名前\",Avatar,2026-03-02 10:00:00,2026-03-02 10:00:01,1.0,0.0,0.0,0,1"));
        }

        [Test]
        public void ExportContainsNoFolderPaths()
        {
            var project = NewProject();
            using (var store = OpenStore())
            {
                store.AddTime(project, NewSession(project), new[] { Work(1) }, Utc);
                store.SetPath(project.Id, "c:/users/someone/secret", Utc);
                Assert.That(HistoryTransfer.ToJson(store.ReadArchive(), Clock.UtcNow), Does.Not.Contain("secret"));
            }
        }
    }
}
