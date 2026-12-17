using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace Natu.Presence.Storage
{
    internal static class AtomicFile
    {
        /// <summary>途中で終了しても壊れたファイルを残さないように、一時ファイルから置き換える。</summary>
        public static void WriteAllText(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    var bytes = new UTF8Encoding(false).GetBytes(text);
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        /// <summary>プロセス間の排他。プロセスが異常終了しても OS がハンドルを閉じるため、ロックは残らない。</summary>
        public static IDisposable Lock(string path, int timeoutMs = 3000)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var watch = Stopwatch.StartNew();
            while (true)
            {
                try
                {
                    return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                }
                catch (IOException) when (watch.ElapsedMilliseconds < timeoutMs)
                {
                    Thread.Sleep(20);
                }
            }
        }
    }
}
