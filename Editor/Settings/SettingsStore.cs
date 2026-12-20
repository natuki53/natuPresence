using System;
using System.Collections.Generic;
using System.IO;
using Natu.Presence.Storage;

namespace Natu.Presence.Settings
{
    internal interface ISettingsView
    {
        T Get<T>(SettingKey<T> key);
    }

    /// <summary>1 つの設定ファイル。知らない項目は消さずに残し、新しい版の設定を壊さない。</summary>
    internal sealed class SettingsFile
    {
        private readonly string _path;
        private Dictionary<string, object> _values = new Dictionary<string, object>();
        private DateTime _loadedWriteTime;

        public SettingsFile(string path)
        {
            _path = path;
            Reload();
        }

        /// <summary>ファイルはあるが、内容を読み取れていない。</summary>
        public bool IsUnreadable { get; private set; }

        public bool TryGet(string name, out object value) => _values.TryGetValue(name, out value);

        /// <summary>別のエディターが保存した内容を取り込む。変化があれば true。</summary>
        public bool ReloadIfChanged() => WriteTime() != _loadedWriteTime && Reload();

        /// <summary>保存済みの最新の内容に、変更した項目だけを重ねて書き込む。</summary>
        public void Update(Action<Dictionary<string, object>> change)
        {
            using (AtomicFile.Lock(_path + ".lock"))
            {
                Reload();
                var next = new Dictionary<string, object>(_values);
                change(next);
                AtomicFile.WriteAllText(_path, Json.Serialize(new Dictionary<string, object> { ["version"] = 1, ["values"] = next }, true) + "\n");
                _values = next;
                IsUnreadable = false;
                _loadedWriteTime = WriteTime();
            }
        }

        private bool Reload()
        {
            _loadedWriteTime = WriteTime();
            try
            {
                _values = File.Exists(_path)
                    ? Json.ParseObject(File.ReadAllText(_path)).GetObject("values") ?? new Dictionary<string, object>()
                    : new Dictionary<string, object>();
                IsUnreadable = false;
                return true;
            }
            catch (JsonFormatException e)
            {
                // 読めない設定で共有を始めないように、既定値（未同意）に戻す。元のファイルは名前を変えて残す。
                PresenceLog.Warn("settings:" + Path.GetFileName(_path), "設定ファイルを読み取れないため、初期設定に戻しました。", e);
                _values = new Dictionary<string, object>();
                IsUnreadable = true;
                try { File.Copy(_path, _path + ".invalid", true); }
                catch (IOException) { }
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                PresenceLog.Warn("settings:" + Path.GetFileName(_path), "設定ファイルを開けませんでした。", e);
                IsUnreadable = true;
                _loadedWriteTime = DateTime.MinValue.AddTicks(1); // 次の確認で読み直す
                return false;
            }
        }

        private DateTime WriteTime() => File.Exists(_path) ? File.GetLastWriteTimeUtc(_path) : default;
    }

    /// <summary>グローバル設定にプロジェクト固有の設定を重ねる。メインスレッドから使う。</summary>
    internal sealed class SettingsStore : ISettingsView
    {
        private readonly DataDirectory _directory;
        private readonly SettingsFile _global;
        private SettingsFile _project;

        public SettingsStore(DataDirectory directory)
        {
            _directory = directory;
            _global = new SettingsFile(directory.SettingsFile);
        }

        public event Action Changed;

        public bool HasProject => _project != null;

        /// <summary>プロジェクトが識別できるまで、プロジェクト固有の非公開設定は分からない。</summary>
        public void OpenProject(string projectId)
        {
            _project = new SettingsFile(_directory.ProjectSettingsFile(projectId));
            Changed?.Invoke();
        }

        public T Get<T>(SettingKey<T> key) => TryGetProject(key, out var value) ? value : GetGlobal(key);

        public T GetGlobal<T>(SettingKey<T> key)
        {
            if (_global.TryGet(key.Name, out var stored) && key.TryRead(stored, out var value)) return value;
            // 旧版で共有に同意済みの場合、保存されていない項目を更新だけで新たに公開しない。
            if ((ReferenceEquals(key, SettingKeys.ShowProjectName) || ReferenceEquals(key, SettingKeys.ShowPlatform)) &&
                HasDecidedConsent) return default;
            return key.Default;
        }

        public bool TryGetProject<T>(SettingKey<T> key, out T value)
        {
            value = key.Default;
            if (_project != null && _project.IsUnreadable && ReferenceEquals(key, SettingKeys.Privacy))
            {
                // 「表示しない」と設定されていた可能性があるため、読み取れるまで共有しない。
                value = (T)(object)PrivacyMode.Stopped;
                return true;
            }
            return key.ProjectScoped && _project != null && _project.TryGet(key.Name, out var stored) && key.TryRead(stored, out value);
        }

        public void SetGlobal<T>(SettingKey<T> key, T value) => Update(_global, values => values[key.Name] = key.ToStored(value));

        /// <summary>定期送信への切り替えと秒数を一度に保存し、古い間隔での送信を防ぐ。</summary>
        public void SetChatboxInterval(int seconds) => Update(_global, values =>
        {
            values[SettingKeys.ChatboxSending.Name] = SettingKeys.ChatboxSending.ToStored(ChatboxMode.Periodic);
            values[SettingKeys.ChatboxIntervalSeconds.Name] = SettingKeys.ChatboxIntervalSeconds.ToStored(seconds);
        });

        public void SetProject<T>(SettingKey<T> key, T value)
        {
            if (!key.ProjectScoped || _project == null) throw new InvalidOperationException(key.Name);
            Update(_project, values => values[key.Name] = key.ToStored(value));
        }

        public void ClearProject(SettingKey key)
        {
            if (_project != null) Update(_project, values => values.Remove(key.Name));
        }

        public void SaveConsent(bool presence, bool tracking, bool? showProjectName = null, bool? chatbox = null) => Update(_global, values =>
        {
            if (!values.ContainsKey(SettingKeys.ConsentVersion.Name))
            {
                values.TryAdd(SettingKeys.ShowProjectName.Name, SettingKeys.ShowProjectName.Default);
                values.TryAdd(SettingKeys.ShowPlatform.Name, SettingKeys.ShowPlatform.Default);
            }
            values[SettingKeys.ConsentVersion.Name] = SettingKeys.CurrentConsentVersion;
            values[SettingKeys.ConsentPresence.Name] = presence;
            values[SettingKeys.ConsentTracking.Name] = tracking;
            if (chatbox.HasValue) values[SettingKeys.ConsentChatbox.Name] = chatbox.Value;
            values[SettingKeys.PresenceEnabled.Name] = presence;
            values[SettingKeys.TrackingEnabled.Name] = tracking;
            if (presence && showProjectName.HasValue) values[SettingKeys.ShowProjectName.Name] = showProjectName.Value;
        });

        public bool HasDecidedConsent => GetGlobal(SettingKeys.ConsentVersion) >= SettingKeys.CurrentConsentVersion;

        public bool MayShare => HasDecidedConsent && GetGlobal(SettingKeys.ConsentPresence) && GetGlobal(SettingKeys.PresenceEnabled);

        public bool MayUseChatbox => !_global.IsUnreadable && HasDecidedConsent && GetGlobal(SettingKeys.ConsentChatbox);

        /// <summary>空欄のときだけ共通 ID を使う。入力ミスの場合は別のアプリで共有しない。</summary>
        public string DiscordApplicationId
        {
            get
            {
                var id = GetGlobal(SettingKeys.ApplicationId);
                return id == "" ? Product.DiscordApplicationId : id;
            }
        }

        public bool MayTrack => HasDecidedConsent && GetGlobal(SettingKeys.ConsentTracking) && Get(SettingKeys.TrackingEnabled);

        public bool PollExternalChanges()
        {
            var changed = _global.ReloadIfChanged();
            if (_project != null) changed |= _project.ReloadIfChanged();
            if (changed) Changed?.Invoke();
            return changed;
        }

        private void Update(SettingsFile file, Action<Dictionary<string, object>> change)
        {
            file.Update(change);
            Changed?.Invoke();
        }
    }
}
