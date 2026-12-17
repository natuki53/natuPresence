using System;
using System.IO;

namespace Natu.Presence.Storage
{
    /// <summary>プロジェクトの外にある、OS のユーザーごとの保存先。</summary>
    internal sealed class DataDirectory
    {
        /// <summary>自動テストと動作確認で実データと分けるための環境変数。</summary>
        public const string OverrideVariable = "NATUPRESENCE_DATA_DIR";

#if UNITY_EDITOR_WIN
        private const string CurrentOs = "windows";
#elif UNITY_EDITOR_OSX
        private const string CurrentOs = "macos";
#else
        private const string CurrentOs = "linux";
#endif

        public string Root { get; }
        public string HistoryFile => Path.Combine(Root, "history.db");
        public string RuntimeFile => Path.Combine(Root, "runtime.db");
        public string SettingsFile => Path.Combine(Root, "settings.json");
        public string BackupDirectory => Path.Combine(Root, "backups");

        public DataDirectory(string root) => Root = Path.GetFullPath(root);

        public string ProjectSettingsFile(string projectId) => Path.Combine(Root, "project-settings", projectId + ".json");

        public static DataDirectory Resolve() =>
            new DataDirectory(ResolveRoot(CurrentOs, Environment.GetEnvironmentVariable, Environment.GetFolderPath));

        internal static string ResolveRoot(string os, Func<string, string> variable, Func<Environment.SpecialFolder, string> folder)
        {
            var custom = variable(OverrideVariable);
            if (!string.IsNullOrEmpty(custom) && Path.IsPathRooted(custom)) return custom;
            var home = folder(Environment.SpecialFolder.UserProfile);
            switch (os)
            {
                case "windows":
                    return Path.Combine(folder(Environment.SpecialFolder.LocalApplicationData), Product.Name);
                case "macos":
                    return Path.Combine(home, "Library", "Application Support", Product.Name);
                default:
                    // XDG Base Directory の仕様では、相対パスの指定は無視する。
                    var xdg = variable("XDG_DATA_HOME");
                    var data = !string.IsNullOrEmpty(xdg) && Path.IsPathRooted(xdg) ? xdg : Path.Combine(home, ".local", "share");
                    return Path.Combine(data, Product.Name);
            }
        }

        public void Ensure() => Directory.CreateDirectory(Root);
    }
}
