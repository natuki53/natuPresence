using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Natu.Presence.Discord;
using NUnit.Framework;

namespace Natu.Presence.Tests
{
    internal sealed class DiscordTests
    {
        /// <summary>形式だけが正しい、テスト用の値。実在するアプリケーションの ID ではない。</summary>
        internal const string TestApplicationId = "000000000000000000";

        private FakeClock _clock;
        private FakeDiscord _discord;
        private DiscordRpcClient _client;

        [SetUp]
        public void SetUp()
        {
            _clock = new FakeClock();
            _discord = new FakeDiscord();
            _client = new DiscordRpcClient(_clock, _discord, 42);
            _client.Start();
        }

        [TearDown]
        public void TearDown() => _client.Dispose();

        private static PresenceActivity Activity(string details) => new PresenceActivity { Details = details };

        private void Connect()
        {
            _client.Configure(TestApplicationId, true);
            Wait.Until(() => _client.Status == RpcStatus.Connected, "connected");
        }

        /// <summary>時計を進めながら、通信スレッドに処理の機会を与える。</summary>
        private void Pump(long ms)
        {
            _clock.Advance(ms);
            Nudge();
            Thread.Sleep(50);
        }

        private void Nudge()
        {
            // 偽の時計では待ち時間が経過しないため、内容の変わらない受信で起こす。
            if (_client.Status == RpcStatus.Connected) _discord.Push(RpcOpcode.Frame, "{\"evt\":null}");
        }

        [Test]
        public void SendsActivityAfterHandshake()
        {
            _client.SetActivity(Activity("one"));
            Connect();
            Wait.Until(() => _discord.Payloads.Count == 1, "sent");
            var payload = Json.ParseObject(_discord.Payloads[0]);
            Assert.That(payload.GetString("cmd"), Is.EqualTo("SET_ACTIVITY"));
            Assert.That(payload.GetObject("args").GetLong("pid"), Is.EqualTo(42));
            Assert.That(payload.GetObject("args").GetObject("activity").GetString("details"), Is.EqualTo("one"));
            Assert.That(_discord.Sent[0].Body, Is.EqualTo("{\"v\":1,\"client_id\":\"" + TestApplicationId + "\"}"));
        }

        [Test]
        public void DoesNotConnectWithoutApplicationId()
        {
            _client.SetActivity(Activity("one"));
            foreach (var id in new[] { "", "abc", "123", "YOUR_APPLICATION_ID", "0000000000000000000000" })
            {
                _client.Configure(id, true);
                Wait.Until(() => _client.Status == RpcStatus.NotConfigured, "not configured");
            }
            Assert.That(_discord.Attempts, Is.Zero);
        }

        [Test]
        public void SendsNothingWhenContentIsUnchanged()
        {
            _client.SetActivity(Activity("one"));
            Connect();
            Wait.Until(() => _discord.Payloads.Count == 1, "sent");
            for (var i = 0; i < 5; i++)
            {
                _client.SetActivity(Activity("one"));
                Pump(20_000);
            }
            Assert.That(_discord.Payloads, Has.Count.EqualTo(1));
        }

        [Test]
        public void CombinesRapidChanges()
        {
            _client.SetActivity(Activity("0"));
            Connect();
            Wait.Until(() => _discord.Payloads.Count == 1, "sent");
            for (var i = 1; i <= 20; i++)
            {
                _client.SetActivity(Activity(i.ToString()));
                Pump(500);
            }
            Assert.That(_discord.Payloads, Has.Count.EqualTo(1));
            Pump(PresenceThrottle.MinIntervalMs);
            Wait.Until(() => _discord.Payloads.Count == 2, "second");
            Assert.That(_discord.Payloads[1], Does.Contain("\"details\":\"20\""));
        }

        [Test]
        public void ClearsImmediatelyWhenHidden()
        {
            _client.SetActivity(Activity("one"));
            Connect();
            Wait.Until(() => _discord.Payloads.Count == 1, "sent");
            _client.SetActivity(null);
            Wait.Until(() => _discord.Payloads.Count == 2, "cleared");
            Assert.That(Json.ParseObject(_discord.Payloads[1]).GetObject("args").ContainsKey("activity"), Is.False);
        }

        [Test]
        public void ClearsWhenDisabledOrStopped()
        {
            _client.SetActivity(Activity("one"));
            Connect();
            Wait.Until(() => _discord.Payloads.Count == 1, "sent");
            _client.Configure(TestApplicationId, false);
            Wait.Until(() => _client.Status == RpcStatus.Idle, "idle");
            Assert.That(_discord.Payloads, Has.Count.EqualTo(2));
            Assert.That(_discord.Sent.Last().Opcode, Is.EqualTo(RpcOpcode.Close));

            Connect();
            Pump(PresenceThrottle.MinIntervalMs); // 接続し直しても送信の間隔は守る
            Wait.Until(() => _discord.Payloads.Count == 3, "sent again");
            _client.Stop();
            Assert.That(_discord.Payloads, Has.Count.EqualTo(4));
        }

        [Test]
        public void WaitsForDiscordWithBackoffAndReconnects()
        {
            _discord.Running = false;
            _client.SetActivity(Activity("one"));
            _client.Configure(TestApplicationId, true);
            Wait.Until(() => _client.Status == RpcStatus.WaitingForDiscord, "waiting");
            Thread.Sleep(100);
            Assert.That(_discord.Attempts, Is.EqualTo(1), "すぐに何度も試さない");

            _discord.Running = true;
            _client.Reconnect();
            Wait.Until(() => _client.Status == RpcStatus.Connected && _discord.Payloads.Count == 1, "reconnected");
        }

        [Test]
        public void ResendsAfterDiscordRestarts()
        {
            _client.SetActivity(Activity("one"));
            Connect();
            Wait.Until(() => _discord.Payloads.Count == 1, "sent");
            _discord.Quit();
            Wait.Until(() => _client.Status == RpcStatus.WaitingForDiscord, "lost");
            _discord.Running = true;
            _client.Reconnect();
            Wait.Until(() => _client.Status == RpcStatus.Connected, "connected again");
            Pump(PresenceThrottle.MinIntervalMs);
            Wait.Until(() => _discord.Payloads.Count == 2, "sent again");
            Assert.That(_discord.Payloads[1], Does.Contain("one"));
        }

        [Test]
        public void StopsRetryingWhenApplicationIdIsRejected()
        {
            _discord.AcceptHandshake = false;
            _client.Configure(TestApplicationId, true);
            Wait.Until(() => _discord.Connections == 1 && _client.Status == RpcStatus.Connecting, "handshake");
            _discord.Push(RpcOpcode.Close, "{\"code\":4000,\"message\":\"Invalid Client ID\"}");
            Wait.Until(() => _client.Status == RpcStatus.Rejected, "rejected");
            Assert.That(_client.LastError, Is.EqualTo("4000"));
            _clock.Advance(3_600_000);
            _client.SetActivity(Activity("x"));
            Thread.Sleep(100);
            Assert.That(_discord.Attempts, Is.EqualTo(1));
        }

        [TestCase("not json")]
        [TestCase("[]")]
        [TestCase("{\"evt\":")]
        public void RecoversFromInvalidMessages(string body)
        {
            Connect();
            _discord.Push(RpcOpcode.Frame, body);
            Wait.Until(() => _client.Status == RpcStatus.WaitingForDiscord, "disconnected");
            _client.Reconnect();
            Wait.Until(() => _client.Status == RpcStatus.Connected, "reconnected");
        }

        [Test]
        public void AnswersPing()
        {
            Connect();
            _discord.Push(RpcOpcode.Ping, "{\"x\":1}");
            Wait.Until(() => _discord.Sent.Any(f => f.Opcode == RpcOpcode.Pong && f.Body == "{\"x\":1}"), "pong");
        }

        [Test]
        public void KeepsConnectionAfterRejectedActivity()
        {
            _client.SetActivity(Activity("one"));
            Connect();
            Wait.Until(() => _discord.Payloads.Count == 1, "sent");
            _discord.Push(RpcOpcode.Frame, "{\"evt\":\"ERROR\",\"data\":{\"code\":4000,\"message\":\"child fails\"}}");
            Wait.Until(() => _client.LastError == "4000", "error");
            Assert.That(_client.Status, Is.EqualTo(RpcStatus.Connected));
            Assert.That(_discord.Payloads, Has.Count.EqualTo(1), "同じ内容を送り直さない");
        }

        [Test]
        public void DecodesSplitAndJoinedFrames()
        {
            var bytes = new RpcFrame(RpcOpcode.Frame, "日本語").Encode().Concat(new RpcFrame(RpcOpcode.Ping, "{}").Encode()).ToArray();
            var decoder = new RpcFrameDecoder();
            var frames = 0;
            foreach (var b in bytes)
            {
                decoder.Append(new[] { b }, 1);
                while (decoder.TryTake(out var frame))
                    Assert.That((frame.Opcode, frame.Body), Is.EqualTo(frames++ == 0 ? (RpcOpcode.Frame, "日本語") : (RpcOpcode.Ping, "{}")));
            }
            Assert.That(frames, Is.EqualTo(2));
        }

        [TestCase(new byte[] { 9, 0, 0, 0, 0, 0, 0, 0 })]
        [TestCase(new byte[] { 1, 0, 0, 0, 255, 255, 255, 127 })]
        [TestCase(new byte[] { 1, 0, 0, 0, 255, 255, 255, 255 })]
        [TestCase(new byte[] { 1, 0, 0, 0, 1, 0, 0, 0, 255 })]
        public void RejectsInvalidFrames(byte[] bytes)
        {
            var decoder = new RpcFrameDecoder();
            decoder.Append(bytes, bytes.Length);
            Assert.Throws<RpcProtocolException>(() => decoder.TryTake(out _));
        }

        [Test]
        public void FindsSocketDirectoryInDocumentedOrder()
        {
            string First(params (string, string)[] values) => DiscordConnector
                .SocketDirectories(name => values.FirstOrDefault(v => v.Item1 == name).Item2).First();
            Assert.That(First(("TMPDIR", "/t"), ("XDG_RUNTIME_DIR", "/run/user/1000")), Is.EqualTo("/run/user/1000"));
            Assert.That(First(("TEMP", "/x"), ("TMPDIR", "/t")), Is.EqualTo("/t"));
            Assert.That(First(), Is.EqualTo("/tmp"));
        }

        [TestCase(false, 108)]
        [TestCase(true, 104)]
        public void EncodesUnixSocketAddress(bool darwin, int capacity)
        {
            const string path = "/tmp/テスト/discord-ipc-0";
            var address = DiscordConnector.UnixAddress(path, darwin);
            var prefix = darwin ? new[] { (byte)address.Length, (byte)1 } : BitConverter.GetBytes((short)1);
            Assert.That(address.Take(2), Is.EqualTo(prefix));
            Assert.That(Encoding.UTF8.GetString(address, 2, address.Length - 3), Is.EqualTo(path));
            Assert.That(address.Last(), Is.Zero);
            Assert.That(DiscordConnector.UnixAddress(new string('a', capacity - 1), darwin), Is.Not.Null);
            Assert.That(DiscordConnector.UnixAddress(new string('a', capacity - 3) + "あ", darwin), Is.Null);
            Assert.That(DiscordConnector.UnixAddress("abc\0def", darwin), Is.Null);
        }

        [Test]
        public void ReloadKeepsTheSameConnectionUntilSharingStops()
        {
            var instance = Guid.NewGuid().ToString("N");
            using (var server = new FakeDiscordPipe())
            {
                var connector = new DiscordConnector(server.Name);
                using (var first = new DiscordRpcClient(_clock, connector, 7))
                {
                    first.SetActivity(Activity("before"));
                    first.Configure(TestApplicationId, true);
                    first.Start();
                    Wait.Until(() => server.Received.Count >= 2, "first activity");
                    first.Stop(reloadInstance: instance);
                }
                var session = DiscordPipeSession.Take(instance);
                Assert.That(session, Is.Not.Null);
                Assert.That(DiscordPipeSession.Take(instance), Is.Null, "引き継ぎは一度限り");
                _clock.Advance(5000);
                using (var second = new DiscordRpcClient(_clock, connector, 7, session))
                {
                    second.Configure(TestApplicationId, true);
                    second.SetActivity(Activity("after"));
                    second.Start();
                    Assert.That(second.Status, Is.EqualTo(RpcStatus.Connected));
                    Assert.That(server.Received.Count, Is.EqualTo(2), "リロード中は解除も再接続もしない: " +
                        string.Join(", ", server.Received.Select(f => f.Opcode + " " + f.Body)));
                    server.Ping();
                    Wait.Until(() => server.Received.Any(f => f.Opcode == RpcOpcode.Pong), "ping after reload");
                    _clock.Advance(11000);
                    Wait.Until(() => server.Received.Any(f => f.Body.Contains("after")), "resumed activity");
                    Assert.That(server.Connections, Is.EqualTo(1));
                    second.SetActivity(null);
                    Wait.Until(() => server.Received.Any(f => f.Opcode == RpcOpcode.Frame && !f.Body.Contains("\"activity\"")), "pause");
                }
                Wait.Until(() => server.Received.Last().Opcode == RpcOpcode.Close, "close");
            }
        }

        [Test]
        public void ReconnectsWhenDiscordExitsDuringReload()
        {
            var instance = Guid.NewGuid().ToString("N");
            using (var server = new FakeDiscordPipe())
            {
                var connector = new DiscordConnector(server.Name);
                using (var first = new DiscordRpcClient(_clock, connector, 7))
                {
                    first.SetActivity(Activity("before"));
                    first.Configure(TestApplicationId, true);
                    first.Start();
                    Wait.Until(() => server.Received.Count >= 2, "first activity");
                    first.Stop(reloadInstance: instance);
                }
                server.Disconnect();
                Wait.Until(() => server.Disconnections == 1, "server disconnect");
                var session = DiscordPipeSession.Take(instance);
                Assert.That(session, Is.Not.Null);
                using (var resumed = new DiscordRpcClient(_clock, connector, 7, session))
                {
                    resumed.Configure(TestApplicationId, true);
                    resumed.SetActivity(Activity("after"));
                    resumed.Start();
                    Wait.Until(() =>
                    {
                        _clock.Advance(250);
                        return server.Received.Any(f => f.Body.Contains("after"));
                    }, "fresh connection after losing the socket");
                    Assert.That(server.Connections, Is.EqualTo(2));
                }
            }
        }

        [Test]
        public void CommunicatesOverLocalIpc()
        {
            using (var server = new FakeDiscordPipe())
            using (var client = new DiscordRpcClient(SystemClock.Instance, new DiscordConnector(server.Name), 7))
            {
                client.SetActivity(Activity("パイプ"));
                client.Configure(TestApplicationId, true);
                client.Start();
                Wait.Until(() => server.Received.Count >= 2, "handshake and activity");
                Assert.That(server.Received[0].Opcode, Is.EqualTo(RpcOpcode.Handshake));
                Assert.That(server.Received[1].Body, Does.Contain("パイプ"));
                client.Stop();
                Wait.Until(() => server.Received.Count >= 4, "clear and close");
                Assert.That(server.Received[2].Body, Does.Not.Contain("activity\":"));
                Assert.That(server.Received[3].Opcode, Is.EqualTo(RpcOpcode.Close));
                Assert.That(server.Connections, Is.EqualTo(1), "有無の確認だけで接続しない");
            }
        }

        [Test]
        public void ReturnsQuicklyWhenDiscordIsNotRunning()
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Assert.That(new DiscordConnector("natupresence-missing-" + Guid.NewGuid().ToString("N")).Connect(), Is.Null);
            Assert.That(watch.ElapsedMilliseconds, Is.LessThan(1000));
        }
    }
}
