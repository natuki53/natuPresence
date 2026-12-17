using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Natu.Presence.Discord;

namespace Natu.Presence.Tests
{
    /// <summary>Discord の代わりに応答する、メモリ上の接続先。</summary>
    internal sealed class FakeDiscord : IRpcConnector
    {
        private readonly object _lock = new object();
        private readonly List<string> _payloads = new List<string>();
        private Transport _current;

        public volatile bool Running = true;
        public volatile bool AcceptHandshake = true;
        private int _attempts;
        private int _connections;

        public int Attempts => Volatile.Read(ref _attempts);
        public int Connections => Volatile.Read(ref _connections);

        /// <summary>受信した SET_ACTIVITY。</summary>
        public List<string> Payloads
        {
            get { lock (_lock) return _payloads.ToList(); }
        }

        public IRpcTransport Connect()
        {
            Interlocked.Increment(ref _attempts);
            if (!Running) return null;
            Interlocked.Increment(ref _connections);
            lock (_lock) return _current = new Transport(this);
        }

        public void Quit()
        {
            Running = false;
            lock (_lock) _current?.Break();
        }

        public void Push(RpcOpcode opcode, string body)
        {
            lock (_lock) _current.Receive(new RpcFrame(opcode, body));
        }

        public List<RpcFrame> Sent
        {
            get { lock (_lock) return _current.Sent.ToList(); }
        }

        private sealed class Transport : IRpcTransport
        {
            private readonly FakeDiscord _owner;
            private readonly AutoResetEvent _activity = new AutoResetEvent(false);
            private readonly Queue<RpcFrame> _incoming = new Queue<RpcFrame>();
            private bool _broken;

            public readonly List<RpcFrame> Sent = new List<RpcFrame>();

            public Transport(FakeDiscord owner) => _owner = owner;

            public WaitHandle Activity => _activity;

            public void Send(RpcFrame frame)
            {
                lock (_owner._lock)
                {
                    if (_broken) throw new IOException("broken");
                    Sent.Add(frame);
                    if (frame.Opcode == RpcOpcode.Handshake && _owner.AcceptHandshake)
                        Receive(new RpcFrame(RpcOpcode.Frame, "{\"cmd\":\"DISPATCH\",\"evt\":\"READY\",\"data\":{\"v\":1}}"));
                    if (frame.Opcode == RpcOpcode.Frame) _owner._payloads.Add(frame.Body);
                }
            }

            public bool TryReceive(out RpcFrame frame)
            {
                lock (_owner._lock)
                {
                    frame = default;
                    if (_incoming.Count > 0)
                    {
                        frame = _incoming.Dequeue();
                        return true;
                    }
                    if (_broken) throw new EndOfStreamException();
                    return false;
                }
            }

            public void Receive(RpcFrame frame)
            {
                lock (_owner._lock) _incoming.Enqueue(frame);
                _activity.Set();
            }

            public void Break()
            {
                lock (_owner._lock) _broken = true;
                _activity.Set();
            }

            public void Dispose() { }
        }
    }

    /// <summary>OS の実際の通信経路を使う。本物の Discord とは別の名前を使う。</summary>
    internal sealed class FakeDiscordPipe : IDisposable
    {
        private readonly List<RpcFrame> _received = new List<RpcFrame>();
        private readonly Thread _thread;
        private Stream _server;
#if !UNITY_EDITOR_WIN
        private readonly Socket _listener;

        private sealed class TestEndPoint : EndPoint
        {
            private readonly string _path;
            public TestEndPoint(string path) => _path = path;
            public override AddressFamily AddressFamily => AddressFamily.Unix;
            public override EndPoint Create(SocketAddress address) => this;
            public override SocketAddress Serialize()
            {
                var bytes = System.Text.Encoding.UTF8.GetBytes(_path);
                var address = new SocketAddress(AddressFamily.Unix, bytes.Length + 3);
                for (var i = 0; i < bytes.Length; i++) address[2 + i] = bytes[i];
                return address;
            }
        }
#endif
        private volatile bool _stopping;

        public FakeDiscordPipe()
        {
            Name = "natupresence-test-" + Guid.NewGuid().ToString("N") + "-";
#if UNITY_EDITOR_WIN
            _server = Create();
#else
            Name = Path.Combine("/tmp", Name);
            _listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            _listener.Bind(new TestEndPoint(Name + "0"));
            _listener.Listen(1);
#endif
            _thread = new Thread(Run) { IsBackground = true };
            _thread.Start();
        }

        public string Name { get; }
        public volatile int Connections;
        public volatile int Disconnections;

        public void Disconnect() => _server.Dispose();

        public void Ping()
        {
            var bytes = new RpcFrame(RpcOpcode.Ping, "{}").Encode();
            _server.Write(bytes, 0, bytes.Length);
            _server.Flush();
        }

        public List<RpcFrame> Received
        {
            get { lock (_received) return _received.ToList(); }
        }

#if UNITY_EDITOR_WIN
        private NamedPipeServerStream Create() =>
            new NamedPipeServerStream(Name + "0", PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
#endif

        private void Run()
        {
            while (!_stopping)
            {
                try
                {
#if UNITY_EDITOR_WIN
                    var pipe = (NamedPipeServerStream)_server;
                    pipe.EndWaitForConnection(pipe.BeginWaitForConnection(null, null));
#else
                    _server = new NetworkStream(_listener.Accept(), true);
#endif
                    Connections++;
                    Serve();
                }
                catch (Exception e) when (e is IOException || e is ObjectDisposedException || e is InvalidOperationException ||
                                          e is OperationCanceledException || e is SocketException)
                {
                }
                _server?.Dispose();
                Disconnections++;
#if UNITY_EDITOR_WIN
                if (!_stopping) _server = Create();
#endif
            }
        }

        private void Serve()
        {
            var decoder = new RpcFrameDecoder();
            var buffer = new byte[1024];
            while (true)
            {
                var count = _server.EndRead(_server.BeginRead(buffer, 0, buffer.Length, null, null));
                if (count <= 0) return;
                decoder.Append(buffer, count);
                while (decoder.TryTake(out var frame))
                {
                    lock (_received) _received.Add(frame);
                    if (frame.Opcode != RpcOpcode.Handshake) continue;
                    var ready = new RpcFrame(RpcOpcode.Frame, "{\"cmd\":\"DISPATCH\",\"evt\":\"READY\",\"data\":{\"user\":{\"username\":\"利用者\"}}}").Encode();
                    // 分割されて届く場合も確認する。
                    _server.Write(ready, 0, 5);
                    _server.Flush();
                    _server.Write(ready, 5, ready.Length - 5);
                    _server.Flush();
                }
            }
        }

        public void Dispose()
        {
            _stopping = true;
#if !UNITY_EDITOR_WIN
            _listener.Dispose();
#endif
            _server?.Dispose();
            _thread.Join(2000);
#if !UNITY_EDITOR_WIN
            File.Delete(Name + "0");
#endif
        }
    }
}
