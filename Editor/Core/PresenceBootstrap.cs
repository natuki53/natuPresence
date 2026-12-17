using System;
using System.IO;
using Natu.Presence.Discord;
using Natu.Presence.Storage;
using Natu.Presence.UI;
using UnityEditor;
using UnityEditor.MPE;
using UnityEngine;

namespace Natu.Presence
{
    /// <summary>エディターの起動と Domain Reload に合わせてランタイムを開始・終了する。</summary>
    [InitializeOnLoad]
    internal static class PresenceBootstrap
    {
        private const string IntroducedKey = Product.Name + ".introduced";
        private static string _pipeSessionSource;

        static PresenceBootstrap()
        {
            // バッチ処理、アセットのインポート用プロセス、補助プロセスでは動かさない。
            if (Application.isBatchMode || AssetDatabase.IsAssetImportWorkerProcess() || ProcessService.level != ProcessLevel.Main) return;
            // 起動を遅らせないように、エディターの準備が終わってから始める。
            // delayCall は Unity が前面に出るまで呼ばれないことがあるため使わない。
            EditorApplication.update += StartWhenReady;
        }

        private static void StartWhenReady()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            EditorApplication.update -= StartWhenReady;
            Start();
        }

        private static void Start()
        {
            try
            {
                var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(PresenceBootstrap).Assembly);
                if (package != null) _pipeSessionSource = Path.Combine(package.resolvedPath, "Editor", "Discord", "DiscordPipeSession.cs");
                var runtime = new PresenceRuntime(DataDirectory.Resolve(), SystemClock.Instance, new DiscordConnector(),
                    Path.GetDirectoryName(Application.dataPath));
                PresenceRuntime.Current = runtime;
                runtime.Start();
            }
            catch (Exception e)
            {
                PresenceLog.Warn("start", "起動できませんでした。", e);
                PresenceRuntime.Current = null;
                return;
            }
            EditorApplication.update += Update;
            EditorApplication.quitting += OnQuitting;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeReload;
            Introduce();
        }

        private static void Update()
        {
            try
            {
                PresenceRuntime.Current?.Update();
            }
            catch (Exception e)
            {
                PresenceLog.Warn("update:" + e.GetType().Name, "状態の更新に失敗しました。", e);
            }
        }

        private static void OnQuitting() => Stop(false);

        private static void OnBeforeReload() => Stop(true);

        private static void Stop(bool reloading)
        {
            EditorApplication.update -= Update;
            EditorApplication.quitting -= OnQuitting;
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeReload;
            try
            {
                // パッケージの取り外し時は、次のドメインに引き継ぐコードもなくなる。
                PresenceRuntime.Current?.Shutdown(reloading && File.Exists(_pipeSessionSource));
            }
            catch (Exception e)
            {
                PresenceLog.Warn("stop", "終了処理に失敗しました。", e);
            }
            PresenceRuntime.Current = null;
        }

        /// <summary>導入後に一度だけ説明と同意の画面を開く。閉じた場合は、次から自動では開かない。</summary>
        private static void Introduce()
        {
            if (PresenceRuntime.Current.Settings.HasDecidedConsent || EditorPrefs.GetBool(IntroducedKey, false)) return;
            EditorPrefs.SetBool(IntroducedKey, true);
            PresenceWindow.Open();
        }
    }
}
