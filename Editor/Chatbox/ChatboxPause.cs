using System;

namespace Natu.Presence.Chatbox
{
    [Flags]
    internal enum ChatboxKeys { None = 0, Y = 1, Enter = 2, Escape = 4, Outside = 8 }

    /// <summary>VRChat のチャット操作だけで自動更新を保留する。本文やキーの履歴は保持しない。</summary>
    internal sealed class ChatboxPause
    {
        private const long TypingLimitMs = 120_000;
        private const long MessageDurationMs = 10_000;
        private readonly object _gate = new object();
        private readonly IClock _clock;
        private ChatboxKeys _down;
        private bool _typing;
        private long _until;

        public ChatboxPause(IClock clock) => _clock = clock;

        public ChatboxStatus Status
        {
            get
            {
                lock (_gate)
                {
                    if (_clock.Stamp >= _until) return ChatboxStatus.Ready;
                    return _typing ? ChatboxStatus.Typing : ChatboxStatus.Grace;
                }
            }
        }

        // 待機中はキーを確認しない。作業に戻った時点から、直前に送られたかもしれないチャットを保護する。
        public void ResumeFromIdle()
        {
            lock (_gate)
            {
                _down = ChatboxKeys.None;
                var now = _clock.Stamp;
                if (_typing && _until > now + MessageDurationMs) return;
                _typing = false;
                _until = now + MessageDurationMs;
            }
        }

        public void Update(ChatboxKeys keys)
        {
            lock (_gate)
            {
                if ((keys & ChatboxKeys.Outside) != 0)
                {
                    _down = ChatboxKeys.Outside;
                    return;
                }

                // フォーカスを戻したときにすでに押されているキーと、長押しは新しい操作に数えない。
                var pressed = _down == ChatboxKeys.Outside ? ChatboxKeys.None : keys & ~_down;
                _down = keys;
                if (pressed == ChatboxKeys.None) return;
                var now = _clock.Stamp;
                if (_typing && now < _until)
                {
                    if ((pressed & ChatboxKeys.Escape) != 0) _until = 0;
                    else if ((pressed & ChatboxKeys.Enter) != 0)
                    {
                        _typing = false;
                        _until = now + MessageDurationMs;
                    }
                }
                else if ((pressed & ChatboxKeys.Y) != 0)
                {
                    _typing = true;
                    _until = now + TypingLimitMs;
                }
            }
        }

        // スクリプト再読み込み中には保留の種類と期限だけを引き継ぐ。
        public (bool Typing, long Until) Save()
        {
            lock (_gate) return (_typing, _until);
        }

        public void Restore(bool typing, long until)
        {
            lock (_gate)
            {
                _down = ChatboxKeys.None;
                _typing = typing;
                _until = until;
            }
        }
    }
}
