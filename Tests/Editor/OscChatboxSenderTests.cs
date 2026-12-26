using System.Net;
using System.Net.Sockets;
using System.Text;
using Natu.Presence.Chatbox;
using Natu.Presence.Detection;
using Natu.Presence.Privacy;
using Natu.Presence.Settings;
using NUnit.Framework;

namespace Natu.Presence.Tests
{
    internal sealed class OscChatboxSenderTests : TemporaryDataTest
    {
        private UdpClient _receiver;
        private OscChatboxSender _sender;

        [SetUp]
        public void SetUp()
        {
            _receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            _receiver.Client.ReceiveTimeout = 1000;
            _sender = new OscChatboxSender(((IPEndPoint)_receiver.Client.LocalEndPoint).Port);
        }

        [TearDown]
        public void TearDown() => _receiver?.Close();

        [TestCase("日\nUnity", 3)]
        [TestCase("改変", 2)]
        [TestCase("改", 1)]
        [TestCase("🌏", 4)]
        public void SendsImmediateSilentOscMessageWithUtf8Padding(string message, int padding)
        {
            Assert.That(_sender.TrySend(message), Is.True);
            var source = new IPEndPoint(IPAddress.Any, 0);
            var bytes = _receiver.Receive(ref source);
            Assert.That(source.Address, Is.EqualTo(IPAddress.Loopback));
            Assert.That(Encoding.ASCII.GetString(bytes, 0, 16), Is.EqualTo("/chatbox/input\0\0"));
            Assert.That(Encoding.ASCII.GetString(bytes, 16, 8), Is.EqualTo(",sTF\0\0\0\0"));
            Assert.That(bytes.Length, Is.EqualTo(24 + Encoding.UTF8.GetByteCount(message) + padding));
            Assert.That(Encoding.UTF8.GetString(bytes, 24, bytes.Length - 24 - padding), Is.EqualTo(message));
            for (var i = bytes.Length - padding; i < bytes.Length; i++) Assert.That(bytes[i], Is.Zero, "NUL padding");
        }

        [Test]
        public void OneSecondIntervalSendsOneLoopbackPacketPerSecond()
        {
            var settings = new SettingsStore(Data);
            settings.SaveConsent(false, false, chatbox: true);
            settings.SetGlobal(SettingKeys.ChatboxIntervalSeconds, 1);
            settings.OpenProject(NewId());
            var publisher = new ChatboxPublisher(settings, Clock, _sender);
            var snapshot = new EditorSnapshot
            {
                Kind = ProjectKind.Avatar,
                Activity = new ActivitySignal(ActivityKind.Material, Confidence.Certain),
                SessionStartedUtc = Utc,
            };
            var source = new IPEndPoint(IPAddress.Any, 0);
            for (var second = 0; second < 3; second++)
            {
                Assert.That(publisher.Send(snapshot, true, false), Is.True);
                var packet = _receiver.Receive(ref source);
                var message = Encoding.UTF8.GetString(packet, 24, packet.Length - 24).TrimEnd('\0');
                Assert.That(message, Is.EqualTo(publisher.Preview(snapshot)));
                Assert.That(message, Does.EndWith($"00:00:{second:00}"));
                Clock.Advance(500);
                Assert.That(publisher.Send(snapshot, true, false), Is.False);
                Assert.That(_receiver.Available, Is.Zero);
                Clock.Advance(500);
            }
        }

        [Test]
        public void AcceptsNineLinesAnd144CharactersEvenWhenUtf8UsesMoreBytes()
        {
            var message = new string('改', 128) + "\n1\n2\n3\n4\n5\n6\n7\n8";
            Assert.That(_sender.TrySend(message), Is.True);
        }

        [Test]
        public void RejectsInvalidInputWithoutSending()
        {
            foreach (var invalid in new[]
            {
                null, "", " \n ", "a\0b", "a\rb", "a\u2028b", "a\u2029b", "a\ud800", "\udc00b",
                new string('a', 145), "0\n1\n2\n3\n4\n5\n6\n7\n8\n9",
            })
                Assert.That(_sender.TrySend(invalid), Is.False);
            Assert.That(_receiver.Available, Is.Zero);
        }
    }
}
