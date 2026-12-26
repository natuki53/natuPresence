using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace Natu.Presence.Storage
{
    internal sealed class SqliteException : Exception
    {
        public int Code { get; }
        public bool IsBusy => (Code & 0xff) == SqliteNative.Busy || (Code & 0xff) == SqliteNative.Locked;
        public bool IsCorrupt => (Code & 0xff) == SqliteNative.Corrupt || (Code & 0xff) == SqliteNative.NotADatabase;

        public SqliteException(int code, string message) : base($"SQLite {code}: {message}") => Code = code;
    }

    /// <summary>SQLite 接続の薄いラッパー。1 つの接続は 1 つのスレッドから使う。</summary>
    internal sealed class SqliteConnection : IDisposable
    {
        private readonly Dictionary<string, SqliteStatement> _statements = new Dictionary<string, SqliteStatement>();
        private IntPtr _db;
        private bool _inTransaction;

        private SqliteConnection(IntPtr db) => _db = db;

        public static int LibraryVersion => SqliteNative.sqlite3_libversion_number();

        public static SqliteConnection Open(string path, int busyTimeoutMs = 5000, bool readOnly = false)
        {
            var access = readOnly ? SqliteNative.OpenReadOnly : SqliteNative.OpenReadWrite | SqliteNative.OpenCreate;
            var code = SqliteNative.sqlite3_open_v2(ToUtf8(path), out var db,
                access | SqliteNative.OpenFullMutex, IntPtr.Zero);
            var connection = new SqliteConnection(db);
            if (code != SqliteNative.Ok)
            {
                var error = connection.CreateError(code);
                connection.Dispose();
                throw error;
            }
            SqliteNative.sqlite3_busy_timeout(db, busyTimeoutMs);
            return connection;
        }

        public int Changes => SqliteNative.sqlite3_changes(_db);

        /// <summary>結果を使わない SQL を 1 文だけ実行し、変更した行数を返す。</summary>
        public int Execute(string sql, params object[] args)
        {
            using (var rows = Query(sql, args))
            {
                while (rows.Read()) { }
                return Changes;
            }
        }

        /// <summary>セミコロンで区切った複数の文を実行する（スキーマ定義用）。</summary>
        public void ExecuteScript(string sql)
        {
            var handle = GCHandle.Alloc(ToUtf8(sql), GCHandleType.Pinned);
            try
            {
                var cursor = handle.AddrOfPinnedObject();
                while (Marshal.ReadByte(cursor) != 0)
                {
                    Check(SqliteNative.sqlite3_prepare_v2(_db, cursor, -1, out var statement, out cursor));
                    if (statement == IntPtr.Zero) continue;
                    int code;
                    do code = SqliteNative.sqlite3_step(statement);
                    while (code == SqliteNative.Row);
                    var error = code == SqliteNative.Done ? null : CreateError(code);
                    SqliteNative.sqlite3_finalize(statement);
                    if (error != null) throw error;
                }
            }
            finally
            {
                handle.Free();
            }
        }

        public long ScalarLong(string sql, params object[] args)
        {
            using (var rows = Query(sql, args)) return rows.Read() ? rows.GetLong(0) : 0;
        }

        public string ScalarText(string sql, params object[] args)
        {
            using (var rows = Query(sql, args)) return rows.Read() ? rows.GetText(0) : null;
        }

        /// <summary>準備済みの文を再利用して問い合わせる。戻り値は必ず Dispose する。</summary>
        public SqliteStatement Query(string sql, params object[] args)
        {
            if (_db == IntPtr.Zero) throw new ObjectDisposedException(nameof(SqliteConnection));
            if (!_statements.TryGetValue(sql, out var statement))
            {
                statement = Prepare(sql, true);
                _statements[sql] = statement;
            }
            else if (statement.InUse)
            {
                statement = Prepare(sql, false);
            }
            // params に null を 1 つだけ渡すと配列自体が null になる。
            statement.Begin(args ?? new object[] { null });
            return statement;
        }

        public void InTransaction(Action action)
        {
            if (_inTransaction)
            {
                action();
                return;
            }
            Execute("BEGIN IMMEDIATE");
            _inTransaction = true;
            try
            {
                action();
                Execute("COMMIT");
            }
            catch
            {
                try { Execute("ROLLBACK"); }
                catch (SqliteException) { /* 元の例外を優先する */ }
                throw;
            }
            finally
            {
                _inTransaction = false;
            }
        }

        public void Dispose()
        {
            foreach (var statement in _statements.Values) statement.Release();
            _statements.Clear();
            if (_db == IntPtr.Zero) return;
            SqliteNative.sqlite3_close_v2(_db);
            _db = IntPtr.Zero;
        }

        internal SqliteException CreateError(int code)
        {
            var message = _db == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(SqliteNative.sqlite3_errmsg(_db));
            return new SqliteException(code, message);
        }

        private void Check(int code)
        {
            if (code != SqliteNative.Ok) throw CreateError(code);
        }

        private SqliteStatement Prepare(string sql, bool reusable)
        {
            var handle = GCHandle.Alloc(ToUtf8(sql), GCHandleType.Pinned);
            try
            {
                Check(SqliteNative.sqlite3_prepare_v2(_db, handle.AddrOfPinnedObject(), -1, out var statement, out _));
                return new SqliteStatement(this, statement, reusable);
            }
            finally
            {
                handle.Free();
            }
        }

        private static byte[] ToUtf8(string text) => Encoding.UTF8.GetBytes(text + "\0");
    }

    internal sealed class SqliteStatement : IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly bool _reusable;
        private IntPtr _statement;

        public SqliteStatement(SqliteConnection connection, IntPtr statement, bool reusable)
        {
            _connection = connection;
            _statement = statement;
            _reusable = reusable;
        }

        public bool InUse { get; private set; }

        public void Begin(object[] args)
        {
            InUse = true;
            for (var i = 0; i < args.Length; i++)
            {
                var code = Bind(i + 1, args[i]);
                if (code == SqliteNative.Ok) continue;
                var error = _connection.CreateError(code);
                Dispose();
                throw error;
            }
        }

        private int Bind(int index, object value)
        {
            switch (value)
            {
                case null:
                    return SqliteNative.sqlite3_bind_null(_statement, index);
                case string text:
                    // 空の配列を渡すと NULL 扱いになるため、空文字列は 1 バイトの領域と長さ 0 で渡す。
                    var bytes = Encoding.UTF8.GetBytes(text);
                    return SqliteNative.sqlite3_bind_text(_statement, index,
                        bytes.Length == 0 ? new byte[1] : bytes, bytes.Length, SqliteNative.Transient);
                default:
                    return SqliteNative.sqlite3_bind_int64(_statement, index, Convert.ToInt64(value));
            }
        }

        public bool Read()
        {
            var code = SqliteNative.sqlite3_step(_statement);
            if (code == SqliteNative.Row) return true;
            if (code == SqliteNative.Done) return false;
            throw _connection.CreateError(code);
        }

        public bool IsNull(int column) => SqliteNative.sqlite3_column_type(_statement, column) == SqliteNative.TypeNull;

        public long GetLong(int column) => SqliteNative.sqlite3_column_int64(_statement, column);

        public int GetInt(int column) => (int)GetLong(column);

        public string GetText(int column)
        {
            var pointer = SqliteNative.sqlite3_column_text(_statement, column);
            if (pointer == IntPtr.Zero) return null;
            var length = SqliteNative.sqlite3_column_bytes(_statement, column);
            if (length == 0) return "";
            var bytes = new byte[length];
            Marshal.Copy(pointer, bytes, 0, length);
            return Encoding.UTF8.GetString(bytes);
        }

        public void Dispose()
        {
            if (!InUse) return;
            InUse = false;
            if (_reusable) SqliteNative.sqlite3_reset(_statement);
            else Release();
        }

        public void Release()
        {
            if (_statement == IntPtr.Zero) return;
            SqliteNative.sqlite3_finalize(_statement);
            _statement = IntPtr.Zero;
            InUse = false;
        }
    }
}
