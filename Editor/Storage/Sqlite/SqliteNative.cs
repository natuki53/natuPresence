using System;
using System.Runtime.InteropServices;

namespace Natu.Presence.Storage
{
    /// <summary>
    /// OS に付属する SQLite を呼び出す。ネイティブライブラリは同梱しない。
    /// Windows は winsqlite3.dll、macOS は libsqlite3.dylib、Linux はディストリビューションの libsqlite3.so.0 を使う。
    /// </summary>
    internal static class SqliteNative
    {
#if UNITY_EDITOR_WIN
        private const string Library = "winsqlite3";
        private const CallingConvention Convention = CallingConvention.StdCall;
#elif UNITY_EDITOR_OSX
        private const string Library = "/usr/lib/libsqlite3.dylib";
        private const CallingConvention Convention = CallingConvention.Cdecl;
#else
        private const string Library = "libsqlite3.so.0";
        private const CallingConvention Convention = CallingConvention.Cdecl;
#endif

        public const int Ok = 0;
        public const int Busy = 5;
        public const int Locked = 6;
        public const int Corrupt = 11;
        public const int NotADatabase = 26;
        public const int Row = 100;
        public const int Done = 101;

        public const int OpenReadOnly = 0x1;
        public const int OpenReadWrite = 0x2;
        public const int OpenCreate = 0x4;
        public const int OpenFullMutex = 0x10000;

        public const int TypeNull = 5;

        public static readonly IntPtr Transient = new IntPtr(-1);

        [DllImport(Library, CallingConvention = Convention)]
        public static extern int sqlite3_libversion_number();

        [DllImport(Library, CallingConvention = Convention)]
        public static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);

        [DllImport(Library, CallingConvention = Convention)]
        public static extern int sqlite3_close_v2(IntPtr db);

        [DllImport(Library, CallingConvention = Convention)]
        public static extern int sqlite3_busy_timeout(IntPtr db, int ms);

        [DllImport(Library, CallingConvention = Convention)]
        public static extern IntPtr sqlite3_errmsg(IntPtr db);

        [DllImport(Library, CallingConvention = Convention)]
        public static extern int sqlite3_changes(IntPtr db);

        [DllImport(Library, CallingConvention = Convention)]
        public static extern int sqlite3_prepare_v2(IntPtr db, IntPtr sql, int bytes, out IntPtr statement, out IntPtr tail);

        [DllImport(Library, CallingConvention = Convention)]
        public static extern int sqlite3_step(IntPtr statement);

        [DllImport(Library, CallingConvention = Convention)]
        public static extern int sqlite3_reset(IntPtr statement);

        [DllImport(Library, CallingConvention = Convention)]
        public static extern int sqlite3_finalize(IntPtr statement);

        [DllImport(Library, CallingConvention = Convention)]
        public static extern int sqlite3_bind_int64(IntPtr statement, int index, long value);

        [DllImport(Library, CallingConvention = Convention)]
        public static extern int sqlite3_bind_text(IntPtr statement, int index, byte[] value, int bytes, IntPtr destructor);

        [DllImport(Library, CallingConvention = Convention)]
        public static extern int sqlite3_bind_null(IntPtr statement, int index);

        [DllImport(Library, CallingConvention = Convention)]
        public static extern int sqlite3_column_type(IntPtr statement, int column);

        [DllImport(Library, CallingConvention = Convention)]
        public static extern long sqlite3_column_int64(IntPtr statement, int column);

        [DllImport(Library, CallingConvention = Convention)]
        public static extern IntPtr sqlite3_column_text(IntPtr statement, int column);

        [DllImport(Library, CallingConvention = Convention)]
        public static extern int sqlite3_column_bytes(IntPtr statement, int column);
    }
}
