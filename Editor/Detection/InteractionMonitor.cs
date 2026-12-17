using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Natu.Presence.Detection
{
    /// <summary>
    /// Unity エディター内で操作があった時刻だけを調べる。
    /// キーの種類、入力した文字、マウスの位置は読み取らない。エディターの外の操作は対象にしない。
    /// </summary>
    internal sealed class InteractionMonitor : IDisposable
    {
        private readonly IClock _clock;
        private readonly EventCallback<PointerDownEvent> _pointerDown;
        private readonly EventCallback<PointerMoveEvent> _pointerMove;
        private readonly EventCallback<WheelEvent> _wheel;
        private readonly EventCallback<KeyDownEvent> _keyDown;
        private VisualElement _watched;
        private EditorWindow _focused;
        private bool _wasFocused;
        private Vector3 _pivot;
        private Quaternion _rotation;
        private float _size;
        private Vector3 _playMouse;
        private bool _inputUnavailable;

        public InteractionMonitor(IClock clock, long lastInteraction)
        {
            _clock = clock;
            Last = lastInteraction;
            _pointerDown = _ => Mark();
            _pointerMove = _ => Mark();
            _wheel = _ => Mark();
            _keyDown = _ => Mark();
            Selection.selectionChanged += MarkIfFocused;
        }

        public long Last { get; private set; }
        public EditorWindow FocusedWindow => _focused;

        public void Dispose()
        {
            Selection.selectionChanged -= MarkIfFocused;
            Watch(null);
        }

        public void Mark() => Last = _clock.Stamp;

        /// <summary>スクリプトからの変更を利用者の操作と区別するため、Unity が前面にあるときだけ数える。</summary>
        public void MarkIfFocused()
        {
            if (EditorApplication.isFocused) Mark();
        }

        public void Tick()
        {
            var isFocused = EditorApplication.isFocused;
            if (isFocused && !_wasFocused) Mark();
            _wasFocused = isFocused;

            var window = isFocused ? EditorWindow.focusedWindow : null;
            if (window != _focused)
            {
                if (window != null && _focused != null) Mark();
                _focused = window;
                Watch(window == null ? null : window.rootVisualElement);
            }
            if (!isFocused) return;
            CheckSceneCamera();
            if (EditorApplication.isPlaying && !EditorApplication.isPaused) CheckPlayInput();
        }

        private void Watch(VisualElement root)
        {
            if (_watched == root) return;
            if (_watched != null)
            {
                _watched.UnregisterCallback(_pointerDown, TrickleDown.TrickleDown);
                _watched.UnregisterCallback(_pointerMove, TrickleDown.TrickleDown);
                _watched.UnregisterCallback(_wheel, TrickleDown.TrickleDown);
                _watched.UnregisterCallback(_keyDown, TrickleDown.TrickleDown);
            }
            _watched = root;
            if (root == null) return;
            root.RegisterCallback(_pointerDown, TrickleDown.TrickleDown);
            root.RegisterCallback(_pointerMove, TrickleDown.TrickleDown);
            root.RegisterCallback(_wheel, TrickleDown.TrickleDown);
            root.RegisterCallback(_keyDown, TrickleDown.TrickleDown);
        }

        private void CheckSceneCamera()
        {
            var view = SceneView.lastActiveSceneView;
            if (view == null) return;
            if (view.pivot == _pivot && view.rotation == _rotation && Mathf.Approximately(view.size, _size)) return;
            _pivot = view.pivot;
            _rotation = view.rotation;
            _size = view.size;
            if (_focused == view) Mark();
        }

        /// <summary>Game ビューでのテスト中は、入力があったかどうかだけを調べる。</summary>
        private void CheckPlayInput()
        {
            if (_inputUnavailable) return;
            try
            {
                var mouse = Input.mousePosition;
                if (Input.anyKey || mouse != _playMouse) Mark();
                _playMouse = mouse;
            }
            catch (InvalidOperationException)
            {
                // 旧 Input Manager が無効なプロジェクト。ウィンドウ側のイベントだけで判定する。
                _inputUnavailable = true;
            }
        }
    }
}
