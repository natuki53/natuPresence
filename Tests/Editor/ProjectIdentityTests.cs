using System.IO;
using System.Linq;
using Natu.Presence.Projects;
using Natu.Presence.Storage;
using NUnit.Framework;

namespace Natu.Presence.Tests
{
    internal sealed class ProjectIdentityTests : TemporaryDataTest
    {
        private HistoryStore _store;

        [SetUp]
        public void OpenHistory() => _store = OpenStore();

        [TearDown]
        public void CloseHistory() => _store.Dispose();

        private string Root(string name)
        {
            var path = Path.Combine(Folder, name);
            Directory.CreateDirectory(path);
            return path;
        }

        /// <summary>プロジェクトを開き、少し作業した状態にする。</summary>
        private ProjectIdentity Open(string root)
        {
            var service = new ProjectIdentityService(root);
            var identity = service.Resolve(_store, Utc);
            var project = new ProjectRecord { Id = identity.Id, Name = Path.GetFileName(root), Kind = ProjectKind.Avatar };
            _store.AddTime(project, NewSession(project), new[] { Work(1000) }, Utc);
            service.RegisterPath(_store, identity.Id, Utc);
            return identity;
        }

        [Test]
        public void KeepsIdWhenReopened()
        {
            var root = Root("a");
            var first = Open(root);
            var second = Open(root);
            Assert.That(first.Origin, Is.EqualTo(IdentityOrigin.New));
            Assert.That((second.Id, second.Origin), Is.EqualTo((first.Id, IdentityOrigin.Known)));
        }

        [Test]
        public void KeepsIdWhenRenamedOrMoved()
        {
            var first = Open(Root("before"));
            Directory.Move(Path.Combine(Folder, "before"), Path.Combine(Folder, "after"));
            var moved = Open(Path.Combine(Folder, "after"));
            Assert.That((moved.Id, moved.Origin), Is.EqualTo((first.Id, IdentityOrigin.Moved)));
            Assert.That(_store.GetPaths(first.Id), Has.Count.EqualTo(1));
            Assert.That(_store.GetProjects().Single().Project.Name, Is.EqualTo("after"));
        }

        [Test]
        public void GivesCopyNewIdUntilUserDecides()
        {
            var original = Open(Root("original"));
            var copyRoot = CopyOf("original");
            var copy = Open(copyRoot);
            Assert.That(copy.Id, Is.Not.EqualTo(original.Id));
            Assert.That(copy.CopiedFrom, Is.EqualTo(original.Id));
            Assert.That(Open(copyRoot).CopiedFrom, Is.EqualTo(original.Id), "選ぶまで確認を続ける");
            Assert.That(Open(Path.Combine(Folder, "original")).Id, Is.EqualTo(original.Id));

            var service = new ProjectIdentityService(copyRoot);
            Assert.That(service.ConfirmSeparate(copy).CopiedFrom, Is.Null);
            Assert.That(Open(copyRoot).CopiedFrom, Is.Null);
        }

        [Test]
        public void MergesCopyWhenUserSaysItIsTheSame()
        {
            var original = Open(Root("original"));
            var copyRoot = CopyOf("original");
            var copy = Open(copyRoot);
            var service = new ProjectIdentityService(copyRoot);
            var linked = service.LinkTo(_store, copy, original.Id);
            service.RegisterPath(_store, linked.Id, Utc);
            Assert.That(Open(copyRoot).Id, Is.EqualTo(original.Id));
            Assert.That(Open(Path.Combine(Folder, "original")).Id, Is.EqualTo(original.Id));
            Assert.That(_store.GetProjects(), Has.Count.EqualTo(1));
        }

        [Test]
        public void SuggestsHistoryOfDeletedProjectWithSameName()
        {
            var old = Open(Root("MyAvatar"));
            Directory.Delete(Path.Combine(Folder, "MyAvatar"), true);
            var again = Path.Combine(Root("other"), "MyAvatar");
            Directory.CreateDirectory(again);
            var service = new ProjectIdentityService(again);
            var identity = service.Resolve(_store, Utc);
            Assert.That(identity.Origin, Is.EqualTo(IdentityOrigin.New));
            Assert.That(ProjectIdentityService.FindLinkCandidate(_store, identity, "MyAvatar").Project.Id, Is.EqualTo(old.Id));
            Assert.That(_store.GetTotals().WorkMs, Is.EqualTo(1000), "プロジェクトを消しても履歴は残る");
        }

        [Test]
        public void RestoresIdWhenMarkerIsDeleted()
        {
            var root = Root("a");
            var first = Open(root);
            File.Delete(ProjectIdentityService.MarkerFile(root));
            var restored = Open(root);
            Assert.That((restored.Id, restored.Origin), Is.EqualTo((first.Id, IdentityOrigin.Restored)));
        }

        [Test]
        public void MarkerContainsOnlyTheId()
        {
            var root = Root("a");
            var identity = Open(root);
            var values = Json.ParseObject(File.ReadAllText(ProjectIdentityService.MarkerFile(root)));
            Assert.That(values.Keys, Is.EqualTo(new[] { "id" }));
            Assert.That(values.GetString("id"), Is.EqualTo(identity.Id));
        }

        private string CopyOf(string name)
        {
            var root = Root(name + " copy");
            Directory.CreateDirectory(Path.Combine(root, "UserSettings"));
            File.Copy(ProjectIdentityService.MarkerFile(Path.Combine(Folder, name)), ProjectIdentityService.MarkerFile(root));
            return root;
        }
    }
}
