using System;
using System.Collections.Generic;
using System.IO;
using Natu.Presence.Chatbox;
using Natu.Presence.Coordination;
using Natu.Presence.Detection;
using Natu.Presence.Discord;
using Natu.Presence.Integrations;
using Natu.Presence.Localization;
using Natu.Presence.Privacy;
using Natu.Presence.Projects;
using Natu.Presence.Settings;
using Natu.Presence.Storage;
using Natu.Presence.Tracking;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace Natu.Presence
{
    /// <summary>
    /// 各機能を組み立て、1 秒ごとに状態をまとめて送信と記録に渡す。
    /// 利用者の同意があるまで、検知・記録・通信のどれも始めない。
    /// </summary>
    internal sealed class PresenceRuntime : IDisposable, IIntegrationHost
    {
        private const long TickIntervalMs = 1000;
        private const long SettingsPollMs = 5000;
        private const long ActivateRetryMs = 30_000;
        private const string StatePrefix = Product.Name + ".";

        private readonly DataDirectory _directory;
        private readonly IRpcConnector _connector;
        private readonly ChatboxPublisher _chatbox;
        private readonly ChatboxKeyMonitor _chatboxKeys;
        private readonly ProjectIdentityService _identityService;
        private readonly string _projectName;
        private readonly MainThreadDispatcher _dispatcher = new MainThreadDispatcher();
        private readonly string _instanceId;
        private readonly long _sessionStartedUtc;
        private readonly bool _isEditorStartup;
        private readonly Dictionary<WorkEventKind, WorkEventOutcome> _outcomes = new Dictionary<WorkEventKind, WorkEventOutcome>();

        private bool _active;
        private bool _disposed;
        private bool _chatboxOwned;
        private bool _chatboxWasIdle;
        private long _nextTick;
        private long _nextSettingsPoll;
        private ProjectKind _sceneKind = ProjectKind.Mixed;
        private bool _sceneKindKnown;
        private int _avatarSelection;
        private string _avatarName;
        private bool _manualConnect;
        private long _reportedInteraction;
        private long? _retryActivateAt;
        private PresenceActivity _composed;
        private EditorSnapshot _composedFrom;
        private bool _composedValid;

        private UnityOperationDetector _unity;
        private InteractionMonitor _interaction;
        private EditingDetector _editing;
        private IntegrationSet _integrations;
        private EditorCoordinator _coordinator;
        private DiscordRpcClient _discord;
        private DiscordPipeSession _pendingPipe;
        private long _pipeDeadline;
        private WorkTracker _tracker;

        public PresenceRuntime(DataDirectory directory, IClock clock, IRpcConnector connector, string projectRoot,
            IChatboxSender chatboxSender = null, Func<ChatboxKeys> readChatKeys = null)
        {
            _directory = directory;
            _connector = connector;
            Clock = clock;
            _projectName = Path.GetFileName(projectRoot.TrimEnd('/', '\\'));
            _identityService = new ProjectIdentityService(projectRoot);
            Settings = new SettingsStore(directory);
            _chatbox = new ChatboxPublisher(Settings, clock, chatboxSender ?? new OscChatboxSender());
            _chatboxKeys = new ChatboxKeyMonitor(_chatbox.Pause, readChatKeys);
            History = new HistoryService(directory, clock, _dispatcher);
            Operations = new OperationTracker();
            Operations.Began += OnOperationsChanged;
            Operations.Ended += OnOperationEnded;

            _instanceId = SessionState.GetString(StatePrefix + "instance", "");
            _isEditorStartup = _instanceId == "";
            if (_isEditorStartup)
            {
                _instanceId = Guid.NewGuid().ToString("D");
                SessionState.SetString(StatePrefix + "instance", _instanceId);
                SessionState.SetString(StatePrefix + "startedUtc", UnixTime.ToMs(clock.UtcNow).ToString());
            }
            _sessionStartedUtc = long.TryParse(SessionState.GetString(StatePrefix + "startedUtc", ""), out var started)
                ? started
                : UnixTime.ToMs(clock.UtcNow);
            _manualConnect = SessionState.GetBool(StatePrefix + "manualConnect", false);
        }

        public static PresenceRuntime Current { get; internal set; }

        public IClock Clock { get; }
        public OperationTracker Operations { get; }
        public SettingsStore Settings { get; }
        public HistoryService History { get; }
        public ProjectRecord Project { get; private set; }
        public ProjectIdentity Identity { get; private set; }
        /// <summary>再取得したプロジェクトの続きと思われる履歴。なければ null。</summary>
        public ProjectSummary LinkCandidate { get; private set; }
        public EditorSnapshot Snapshot { get; private set; }
        public bool IsActive => _active;
        public bool IsTracking => _tracker != null;
        public bool IsActiveProject => _coordinator == null || _coordinator.Owned;
        public int EditorCount => _coordinator?.Instances ?? 1;
        public RpcStatus DiscordStatus => _discord?.Status ?? RpcStatus.Idle;
        public string DiscordError => _discord?.LastError;
        public DateTime? LastSentUtc => _discord?.LastSentUtc;
        public DateTime? LastChatboxSentUtc => _chatbox.LastSentUtc;
        public ChatboxStatus ChatboxState => _chatbox.Status(Snapshot, _chatboxOwned && _coordinator?.Owned == true);
        public long UnsavedWorkMs => _tracker?.UnsavedWorkMs ?? 0;

        /// <summary>プロジェクトの識別結果や候補が変わったときに通知する。</summary>
        public event Action ProjectChanged;

        // ---- 開始と終了

        public void Start()
        {
            if (!_isEditorStartup && Settings.MayUseChatbox)
            {
                _chatbox.Restore(SessionState.GetString(StatePrefix + "chatDelivery", ""));
                _chatboxWasIdle = SessionState.GetBool(StatePrefix + "chatWasIdle", false);
                if (long.TryParse(SessionState.GetString(StatePrefix + "chatPauseUntil", ""), out var until))
                    _chatbox.Pause.Restore(SessionState.GetBool(StatePrefix + "chatTyping", false), until);
            }
            SessionState.EraseString(StatePrefix + "chatDelivery");
            SessionState.EraseBool(StatePrefix + "chatWasIdle");
            SessionState.EraseString(StatePrefix + "chatPauseUntil");
            SessionState.EraseBool(StatePrefix + "chatTyping");
            if (_connector is DiscordConnector)
            {
                _pendingPipe = DiscordPipeSession.Take(_instanceId);
                _pipeDeadline = Clock.Stamp + 10_000;
            }
            Settings.Changed += ApplySettings;
            ApplySettings();
            Snapshot = TakeSnapshot();
        }

        /// <summary>毎フレーム呼ばれる。通常は時刻を比べるだけで戻る。</summary>
        public void Update()
        {
            if (_disposed) return;
            _dispatcher.Drain();
            var now = Clock.Stamp;
            if (now < _nextTick) return;
            _nextTick = now + TickIntervalMs;
            Tick(now);
        }

        /// <param name="reloading">Domain Reload なら true。セッションを閉じずに状態を引き継ぐ。</param>
        public void Shutdown(bool reloading)
        {
            if (_disposed) return;
            _disposed = true;
            _chatboxKeys.Dispose();
            if (reloading && Settings.MayUseChatbox)
            {
                SessionState.SetString(StatePrefix + "chatDelivery", _chatbox.Save());
                SessionState.SetBool(StatePrefix + "chatWasIdle", _chatboxWasIdle);
                var pause = _chatbox.Pause.Save();
                if (pause.Until > Clock.Stamp)
                {
                    SessionState.SetBool(StatePrefix + "chatTyping", pause.Typing);
                    SessionState.SetString(StatePrefix + "chatPauseUntil", pause.Until.ToString());
                }
            }
            _chatbox.Stop();
            Settings.Changed -= ApplySettings;
            if (_interaction != null) SessionState.SetString(StatePrefix + "lastInteraction", _interaction.Last.ToString());
            if (_tracker != null)
            {
                if (reloading)
                {
                    Tick(Clock.Stamp);
                    SessionState.SetString(StatePrefix + "tracker", Json.Serialize(_tracker.Save()));
                    _tracker.Flush();
                }
                else
                {
                    _interaction.Mark();
                    Tick(Clock.Stamp);
                    _tracker.Close();
                }
            }
            StopDetection();
            ReleasePendingPipe();
            _discord?.Stop(reloadInstance: reloading ? _instanceId : null);
            _coordinator?.Stop(!reloading);
            History.Close(3000);
        }

        public void Dispose() => Shutdown(false);

        private void ApplySettings()
        {
            if (_disposed) return;
            if (_pendingPipe != null && (!Settings.MayShare || Settings.GetGlobal(SettingKeys.PresencePaused) ||
                Settings.DiscordApplicationId != _pendingPipe.ApplicationId ||
                !(_manualConnect || Settings.GetGlobal(SettingKeys.AutoConnect)))) ReleasePendingPipe();
            _composedValid = false;
            if (!Settings.MayUseChatbox || Settings.Get(SettingKeys.Privacy) == PrivacyMode.Stopped) _chatbox.Stop();
            if (!_active && Settings.HasDecidedConsent &&
                (Settings.GetGlobal(SettingKeys.ConsentPresence) || Settings.GetGlobal(SettingKeys.ConsentTracking) ||
                 Settings.MayUseChatbox)) Activate();
            if (Project == null) return;
            UpdateTracker();
            UpdateDiscord();
            UpdateChatboxAccess();
        }

        private void Activate()
        {
            _active = true;
            // 全体の整合性の検査は履歴が増えるほど時間がかかるため、Domain Reload のたびには行わない。
            History.Open(_isEditorStartup);
            var kind = ProjectEnvironment.Kind;
            var utc = UnixTime.ToMs(Clock.UtcNow);
            History.Run(store =>
            {
                var identity = _identityService.Resolve(store, utc);
                var record = new ProjectRecord { Id = identity.Id, Name = _projectName, Kind = kind, CreatedUtc = utc, LastActiveUtc = utc };
                ProjectSummary candidate = null;
                if (store != null)
                {
                    store.UpsertProject(record.Id, record.Name, record.Kind, utc);
                    _identityService.RegisterPath(store, record.Id, utc);
                    var stored = store.GetProjects().Find(p => p.Project.Id == record.Id);
                    record.CustomName = stored?.Project.CustomName;
                    candidate = ProjectIdentityService.FindLinkCandidate(store, identity, _projectName);
                }
                return (identity, record, candidate);
            }, result => OpenProject(result.identity, result.record, result.candidate), error =>
            {
                PresenceLog.Warn("activate", "プロジェクトを識別できませんでした。しばらくしてから再試行します。", error);
                _retryActivateAt = Clock.Stamp + ActivateRetryMs;
            });
        }

        private void OpenProject(ProjectIdentity identity, ProjectRecord record, ProjectSummary candidate)
        {
            if (_disposed) return;
            Identity = identity;
            Project = record;
            LinkCandidate = candidate;
            StartDetection();
            // プロジェクト固有の非公開設定を読み込むまでは、送信も記録も始めない。
            Settings.OpenProject(identity.Id);
            ProjectChanged?.Invoke();
        }

        private void StartDetection()
        {
            if (_interaction != null) return;
            var last = long.TryParse(SessionState.GetString(StatePrefix + "lastInteraction", ""), out var saved) && saved <= Clock.Stamp
                ? saved
                : Clock.Stamp;
            _interaction = new InteractionMonitor(Clock, last);
            _integrations = new IntegrationSet(this);
            _editing = new EditingDetector(Clock, _integrations.Classify, _interaction.MarkIfFocused);
            _unity = new UnityOperationDetector(Operations, Clock, _isEditorStartup);
            _unity.PlayerBuildSucceeded += OnPlayerBuildSucceeded;
            EditorSceneManager.activeSceneChangedInEditMode += OnSceneChanged;

            _coordinator = new EditorCoordinator(Clock, _instanceId, () => LeaseBoard.Open(_directory), last,
                gone => History.Run(store =>
                {
                    store?.RecoverSessions(id => !Contains(gone, id));
                    return true;
                }, null), new SuspendDetector(Clock));
            _coordinator.Start();
            RecoverCrashedSessions();
        }

        private void StopDetection()
        {
            if (_interaction == null) return;
            EditorSceneManager.activeSceneChangedInEditMode -= OnSceneChanged;
            _unity.PlayerBuildSucceeded -= OnPlayerBuildSucceeded;
            _unity.Dispose();
            _editing.Dispose();
            _integrations.Dispose();
            _interaction.Dispose();
        }

        /// <summary>前回の異常終了で開いたままになったセッションを閉じる。起動中の他のエディターの分には触れない。</summary>
        private void RecoverCrashedSessions()
        {
            var now = Clock.Stamp;
            History.Run(store =>
            {
                if (store == null) return 0;
                var alive = new HashSet<string> { _instanceId };
                using (var board = LeaseBoard.Open(_directory))
                    foreach (var instance in board.GetInstances())
                        if (LeaseBoard.IsAlive(instance, now, EditorProcess.IsRunning)) alive.Add(instance.Id);
                return store.RecoverSessions(alive.Contains);
            }, null);
        }

        private static bool Contains(IReadOnlyCollection<string> items, string value)
        {
            foreach (var item in items)
                if (item == value) return true;
            return false;
        }

        private void UpdateTracker()
        {
            var wanted = Settings.MayTrack;
            if (wanted && _tracker == null)
            {
                var saved = SessionState.GetString(StatePrefix + "tracker", "");
                SessionState.EraseString(StatePrefix + "tracker");
                _tracker = saved == ""
                    ? new WorkTracker(History, Clock, Project, _instanceId, _interaction.Last)
                    : WorkTracker.Restore(History, Clock, Project, _instanceId, Json.ParseObject(saved), ProjectEnvironment.Platform);
            }
            else if (!wanted && _tracker != null)
            {
                _tracker.Close();
                _tracker = null;
            }
            if (_tracker != null) _tracker.IdleMinutes = Settings.Get(SettingKeys.IdleMinutes);
        }

        private void ReleasePendingPipe()
        {
            _pendingPipe?.Dispose();
            _pendingPipe = null;
        }

        private void UpdateDiscord()
        {
            // 別のプロジェクトで作業している間は切断し、Discord には作業中のプロジェクトだけを表示する。
            var share = Settings.MayShare && Settings.Get(SettingKeys.Privacy) != PrivacyMode.Stopped;
            var applicationId = Settings.DiscordApplicationId;
            if (_pendingPipe != null && (!share || (_coordinator.HasDecision && !_coordinator.Owned)))
                ReleasePendingPipe();
            var connect = share && (_manualConnect || Settings.GetGlobal(SettingKeys.AutoConnect)) && _coordinator.Owned &&
                          DiscordRpcClient.IsValidApplicationId(applicationId);
            var start = _discord == null;
            if (start)
            {
                if (!connect) return;
                _discord = new DiscordRpcClient(Clock, _connector, EditorProcess.CurrentId, _pendingPipe);
                _pendingPipe = null;
            }
            _discord.SetActivity(connect && !Settings.GetGlobal(SettingKeys.PresencePaused) ? ComposePreview() : null);
            _discord.Configure(applicationId, connect);
            if (start) _discord.Start();
        }

        // ---- 毎秒の処理

        private void Tick(long now)
        {
            // 履歴の復旧などでプロジェクトの判定が進まないときは、古い表示を残さない。
            if (_pendingPipe != null && now >= _pipeDeadline) ReleasePendingPipe();
            if (now >= _nextSettingsPoll)
            {
                _nextSettingsPoll = now + SettingsPollMs;
                Settings.PollExternalChanges();
            }
            if (Project == null)
            {
                if (_retryActivateAt is long retry && now >= retry)
                {
                    _retryActivateAt = null;
                    Activate();
                }
                Snapshot = TakeSnapshot();
                return;
            }

            _interaction.Tick();
            if (_interaction.Last != _reportedInteraction)
            {
                _reportedInteraction = _interaction.Last;
                _coordinator.NoteInteraction(_reportedInteraction);
            }
            _unity.Tick();
            Operations.Tick(now);
            _editing.Tick(_interaction.FocusedWindow, now - _interaction.Last < ActivityResolver.WaitingAfterMs);

            Snapshot = TakeSnapshot();
            TrackTime();
            UpdateDiscord();
            UpdateChatbox(tickStarted: now);
        }

        private void UpdateChatboxAccess(bool manual = false)
        {
            var allowed = Settings.MayUseChatbox && Settings.HasProject &&
                          Settings.Get(SettingKeys.Privacy) != PrivacyMode.Stopped;
            var automatic = allowed && Settings.Get(SettingKeys.ChatboxSending) != ChatboxMode.Manual;
            // 待機中や手動モードの定期更新では台帳を読まない。送信候補とキー監視には最新の権利を使う。
            var eligible = allowed && ChatboxPublisher.CanSend(_chatbox.Status(Snapshot, true));
            _chatboxOwned = eligible && (automatic || manual) ? _coordinator.CanSendChatbox() : _coordinator.Owned;
            if (!_chatboxKeys.Supported) return;
            if (!automatic)
            {
                _chatboxKeys.SetActive(false);
                _chatboxWasIdle = false;
                _chatbox.Pause.Restore(false, 0);
                return;
            }

            var activity = Snapshot.Activity.Kind;
            var watch = eligible && _chatboxOwned;
            if (activity == ActivityKind.Waiting || activity == ActivityKind.Away)
                _chatboxWasIdle = true;
            else if (watch && _chatboxWasIdle)
            {
                _chatbox.Pause.ResumeFromIdle();
                _chatboxWasIdle = false;
            }
            _chatboxKeys.SetActive(watch);
        }

        private bool UpdateChatbox(bool manual = false, long? tickStarted = null)
        {
            if (_disposed || Project == null) return false;
            // 別の Unity での公開停止を、定期確認の前やビルド終了時の送信にも反映する。
            if ((manual || Settings.MayUseChatbox) && Settings.PollExternalChanges())
                Snapshot = TakeSnapshot();
            // 再読み込み直後の判定待ちで、引き継いだ重複抑止の情報を消さない。
            if (!_coordinator.HasDecision) return false;
            UpdateChatboxAccess(manual);
            return _chatbox.Send(Snapshot, _chatboxOwned && _coordinator.Owned, manual, tickStarted);
        }

        public string ComposeChatboxPreview()
        {
            if (Project != null) return _chatbox.Preview(Snapshot);
            // 全機能がオフでも、検知を始めずにデザインを比較できる。送信には使わない。
            var world = PublicContext.ApplyWorkMode(Snapshot.Kind, Settings.Get(SettingKeys.Work)) == ProjectKind.World;
            var sample = new EditorSnapshot
            {
                Kind = world ? ProjectKind.World : ProjectKind.Avatar,
                Activity = new ActivitySignal(world ? ActivityKind.Lighting : ActivityKind.Material, Confidence.Certain),
                SessionStartedUtc = UnixTime.ToMs(Clock.UtcNow) - 5_025_000, // 表示例は 01:23:45
            };
            return _chatbox.Preview(sample);
        }

        public bool SendChatboxNow() => UpdateChatbox(true);

        private void TrackTime()
        {
            var gaps = _coordinator.Suspend.Take();
            _tracker?.Tick(CurrentContext(), _interaction.Last, gaps);
            while (_coordinator.TryTakeReport(out var report)) _tracker?.ApplyOwnership(report);
        }

        private WorkTimeContext CurrentContext()
        {
            var kind = Snapshot.Activity.Kind;
            var mode = kind == ActivityKind.LightmapBaking ? ProcessingMode.Background
                : ActivityKinds.IsOperation(kind) ? ProcessingMode.Foreground
                : ProcessingMode.None;
            if (kind == ActivityKind.Away || kind == ActivityKind.Waiting || !Settings.Get(SettingKeys.AutoDetect))
                kind = ActivityKinds.GenericFor(Snapshot.Kind);
            return new WorkTimeContext(kind, Snapshot.Platform, mode);
        }

        private EditorSnapshot TakeSnapshot()
        {
            var now = Clock.Stamp;
            var kind = CurrentKind();
            var snapshot = new EditorSnapshot
            {
                Kind = kind,
                Platform = ProjectEnvironment.Platform,
                ProjectName = Project?.DisplayName ?? _projectName,
                WorldName = Settings.Get(SettingKeys.WorldName),
                // 公開しない設定の名前は、そもそも読み取らない。
                SceneName = Settings.Get(SettingKeys.ShowSceneName) ? SceneManager.GetActiveScene().name : null,
                ObjectName = Settings.Get(SettingKeys.ShowObjectName) && Selection.activeGameObject != null ? Selection.activeGameObject.name : null,
                UnityVersion = ProjectEnvironment.UnityVersion,
                SdkVersion = ProjectEnvironment.SdkVersion,
                SessionStartedUtc = _sessionStartedUtc,
                Activity = new ActivitySignal(ActivityKinds.GenericFor(kind), Confidence.Certain),
            };
            if (Settings.Get(SettingKeys.ShowAvatarName))
            {
                var avatar = Settings.Get(SettingKeys.AvatarName);
                snapshot.AvatarName = avatar != "" ? avatar : FindAvatarName();
            }
            if (_interaction == null) return snapshot;

            var sinceInteraction = now - _interaction.Last;
            var idleMs = Settings.Get(SettingKeys.IdleMinutes) * 60_000L;
            snapshot.Activity = ActivityResolver.Resolve(new ActivityInputs
            {
                Operations = Operations,
                Project = kind,
                IsPlaying = EditorApplication.isPlaying,
                IsPaused = EditorApplication.isPaused,
                IsAway = idleMs > 0 && sinceInteraction > idleMs,
                MsSinceInteraction = sinceInteraction,
                Editing = _editing.Signal,
                MsSinceEditing = now - _editing.SignalStamp,
            });
            return snapshot;
        }

        private ProjectKind CurrentKind()
        {
            var kind = PublicContext.ApplyWorkMode(ProjectEnvironment.Kind, Settings.Get(SettingKeys.Work));
            if (kind != ProjectKind.Mixed || _integrations == null) return kind;
            if (!_sceneKindKnown)
            {
                _sceneKind = _integrations.DetectSceneKind();
                _sceneKindKnown = true;
            }
            return _sceneKind;
        }

        /// <summary>最後に選択したアバターの名前。選択が変わったときだけ調べる。</summary>
        private string FindAvatarName()
        {
            var selected = Selection.activeGameObject;
            if (selected == null || _integrations == null || selected.GetInstanceID() == _avatarSelection) return _avatarName;
            _avatarSelection = selected.GetInstanceID();
            return _avatarName = _integrations.FindAvatarName(selected) ?? _avatarName;
        }

        private void OnSceneChanged(Scene from, Scene to)
        {
            _sceneKindKnown = false;
            _avatarName = null;
            _avatarSelection = 0;
        }

        /// <summary>現在の設定で Discord に送る内容。共有を停止する設定なら null。</summary>
        public PresenceActivity ComposePreview()
        {
            var snapshot = Snapshot;
            if (_composedValid && snapshot.SameAs(_composedFrom)) return _composed;
            _composed = PresenceComposer.Compose(snapshot, Settings, Localizer.For(Settings.GetGlobal(SettingKeys.PresenceLanguage)));
            _composedFrom = snapshot;
            _composedValid = true;
            return _composed;
        }

        // ---- ビルドとアップロードの記録

        public void ReportOutcome(WorkEventKind kind, WorkEventOutcome outcome)
        {
            if (Operations.IsActive(ToActivity(kind))) _outcomes[kind] = outcome;
            else _tracker?.RecordEvent(kind, outcome, ProjectEnvironment.Platform, 0); // 開始の通知より前に失敗した場合
        }

        private void OnPlayerBuildSucceeded() => ReportOutcome(WorkEventKind.Build, WorkEventOutcome.Success);

        /// <summary>
        /// ビルドなどはメインスレッドを止めたまま進むため、毎秒の更新を待たずに、始まりと終わりの時点で反映する。
        /// </summary>
        private void OnOperationsChanged()
        {
            if (_disposed || Project == null || _coordinator == null) return;
            TrackTime(); // ここまでの時間は、変わる前の状態で数える
            Snapshot = TakeSnapshot();
            UpdateDiscord();
            UpdateChatbox();
        }

        private void OnOperationEnded(ActivityKind activity, long durationMs, bool timedOut)
        {
            OnOperationsChanged();
            WorkEventKind kind;
            if (activity == ActivityKind.Building) kind = WorkEventKind.Build;
            else if (activity == ActivityKind.Uploading) kind = WorkEventKind.Upload;
            else return;
            if (!_outcomes.TryGetValue(kind, out var outcome)) outcome = WorkEventOutcome.Unfinished;
            _outcomes.Remove(kind);
            _tracker?.RecordEvent(kind, outcome, ProjectEnvironment.Platform, durationMs);
        }

        private static ActivityKind ToActivity(WorkEventKind kind) => kind == WorkEventKind.Build ? ActivityKind.Building : ActivityKind.Uploading;

        // ---- 画面からの操作

        public void Reconnect()
        {
            _manualConnect = true;
            SessionState.SetBool(StatePrefix + "manualConnect", true);
            if (Project != null) UpdateDiscord();
            _discord?.Reconnect();
        }

        internal void MarkInteractionForTest() => _interaction?.Mark();

        public void SaveUnsavedTime() => _tracker?.Flush();

        public void RenameProject(string id, string name, Action<Exception> failed) => History.Change(store => store.SetCustomName(id, name), () =>
        {
            if (Project?.Id == id) Project.CustomName = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        }, failed);

        /// <param name="projectId">null なら全プロジェクト。</param>
        public void DeleteHistory(string projectId, Action<Exception> failed)
        {
            // 計測中の分が削除の後に書き込まれないように、先に新しいセッションへ切り替える。
            if (projectId == null || projectId == Project?.Id) _tracker?.Restart();
            History.Change(store =>
            {
                if (projectId == null) store.DeleteAll();
                else store.DeleteProject(projectId);
            }, ReRegisterProject, failed);
        }

        /// <summary>履歴の削除で消えた、現在のプロジェクトの識別情報だけを登録し直す。</summary>
        private void ReRegisterProject()
        {
            if (Project == null) return;
            var record = Project;
            record.CustomName = null;
            var utc = UnixTime.ToMs(Clock.UtcNow);
            History.Run(store =>
            {
                store?.UpsertProject(record.Id, record.Name, record.Kind, utc);
                if (store != null) _identityService.RegisterPath(store, record.Id, utc);
                return true;
            }, null);
        }

        /// <summary>複製したプロジェクトを、元とは別のプロジェクトとして扱う。</summary>
        public void KeepSeparate()
        {
            if (Identity?.CopiedFrom != null) Identity = _identityService.ConfirmSeparate(Identity);
            LinkCandidate = null;
            ProjectChanged?.Invoke();
        }

        /// <summary>現在のプロジェクトを、過去に記録した別のプロジェクトの続きとして扱う。</summary>
        public void LinkProject(string targetId, Action<Exception> failed)
        {
            if (Project == null || targetId == Project.Id) return;
            var identity = Identity;
            _tracker?.Close();
            _tracker = null;
            ProjectIdentity linked = null;
            ProjectRecord record = null;
            History.Change(store =>
            {
                linked = _identityService.LinkTo(store, identity, targetId);
                record = store.GetProjects().Find(p => p.Project.Id == targetId).Project;
                record.Name = _projectName;
                store.UpsertProject(record.Id, record.Name, ProjectEnvironment.Kind, record.CreatedUtc);
            }, () => OpenProject(linked, record, null), error =>
            {
                ApplySettings();
                failed?.Invoke(error);
            });
        }
    }
}
