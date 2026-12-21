using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace SmartVehicleAccess.Core.Storage
{
    internal static class WinSqliteNative
    {
        private const string DllName = "winsqlite3.dll";

        public const int SQLITE_OK = 0;
        public const int SQLITE_ROW = 100;
        public const int SQLITE_DONE = 101;

        public const int SQLITE_OPEN_READWRITE = 0x00000002;
        public const int SQLITE_OPEN_CREATE = 0x00000004;
        public const int SQLITE_OPEN_FULLMUTEX = 0x00010000;

        public const int SQLITE_INTEGER = 1;
        public const int SQLITE_FLOAT = 2;
        public const int SQLITE_TEXT = 3;
        public const int SQLITE_NULL = 5;

        public static readonly IntPtr SQLITE_TRANSIENT = new IntPtr(-1);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_open_v2(byte[] filename, out IntPtr ppDb, int flags, IntPtr zVfs);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_close_v2(IntPtr db);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_busy_timeout(IntPtr db, int ms);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr callback, IntPtr arg, out IntPtr errMsg);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern void sqlite3_free(IntPtr ptr);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_prepare_v2(IntPtr db, byte[] zSql, int nByte, out IntPtr ppStmt, out IntPtr pzTail);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_step(IntPtr stmt);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_finalize(IntPtr stmt);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_bind_null(IntPtr stmt, int index);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_bind_int64(IntPtr stmt, int index, long value);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_bind_double(IntPtr stmt, int index, double value);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_bind_text(IntPtr stmt, int index, byte[] value, int nBytes, IntPtr freeCallback);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_column_count(IntPtr stmt);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_column_type(IntPtr stmt, int iCol);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern long sqlite3_column_int64(IntPtr stmt, int iCol);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern double sqlite3_column_double(IntPtr stmt, int iCol);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr sqlite3_column_text(IntPtr stmt, int iCol);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr sqlite3_column_name(IntPtr stmt, int iCol);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_changes(IntPtr db);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr sqlite3_errmsg(IntPtr db);
    }

    public sealed class SqliteRow
    {
        private readonly Dictionary<string, object?> _values;

        public SqliteRow(Dictionary<string, object?> values)
        {
            _values = values;
        }

        internal IEnumerable<string> ColumnNames => _values.Keys;

        public string GetString(string name, string fallback = "")
        {
            if (!_values.TryGetValue(name, out object? val) || val is null) return fallback;
            return Convert.ToString(val) ?? fallback;
        }

        public string? GetNullableString(string name)
        {
            if (!_values.TryGetValue(name, out object? val) || val is null) return null;
            return Convert.ToString(val);
        }

        public int GetInt(string name, int fallback = 0)
        {
            if (!_values.TryGetValue(name, out object? val) || val is null) return fallback;
            return Convert.ToInt32(val);
        }

        public long GetLong(string name, long fallback = 0)
        {
            if (!_values.TryGetValue(name, out object? val) || val is null) return fallback;
            return Convert.ToInt64(val);
        }

        public double GetDouble(string name, double fallback = 0)
        {
            if (!_values.TryGetValue(name, out object? val) || val is null) return fallback;
            return Convert.ToDouble(val);
        }

        public bool GetBool(string name, bool fallback = false)
        {
            return GetLong(name, fallback ? 1 : 0) != 0;
        }

        public DateTime GetDateTimeUtc(string name)
        {
            string raw = GetString(name);
            if (DateTime.TryParse(raw, null, System.Globalization.DateTimeStyles.RoundtripKind, out var dt))
            {
                return dt.Kind == DateTimeKind.Utc ? dt : dt.ToUniversalTime();
            }
            return DateTime.UtcNow;
        }

        public DateTime? GetNullableDateTimeUtc(string name)
        {
            string? raw = GetNullableString(name);
            if (string.IsNullOrWhiteSpace(raw)) return null;
            if (DateTime.TryParse(raw, null, System.Globalization.DateTimeStyles.RoundtripKind, out var dt))
            {
                return dt.Kind == DateTimeKind.Utc ? dt : dt.ToUniversalTime();
            }
            return null;
        }
    }

    public sealed class SqliteDatabase : IDisposable
    {
        private readonly object _gate = new object();
        private IntPtr _db;
        private bool _disposed;

        public string DatabasePath { get; }

        public SqliteDatabase(string databasePath)
        {
            DatabasePath = databasePath ?? throw new ArgumentNullException(nameof(databasePath));
            string? dir = Path.GetDirectoryName(databasePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            byte[] pathBytes = ToUtf8Z(databasePath);
            int flags = WinSqliteNative.SQLITE_OPEN_READWRITE
                        | WinSqliteNative.SQLITE_OPEN_CREATE
                        | WinSqliteNative.SQLITE_OPEN_FULLMUTEX;

            int rc = WinSqliteNative.sqlite3_open_v2(pathBytes, out _db, flags, IntPtr.Zero);
            if (rc != WinSqliteNative.SQLITE_OK || _db == IntPtr.Zero)
            {
                string err = _db != IntPtr.Zero ? GetLastErrorUnsafe() : $"SQLite open error {rc}";
                if (_db != IntPtr.Zero)
                {
                    WinSqliteNative.sqlite3_close_v2(_db);
                    _db = IntPtr.Zero;
                }
                throw new InvalidOperationException($"Failed to open SQLite database '{databasePath}': {err}");
            }

            try
            {
                WinSqliteNative.sqlite3_busy_timeout(_db, 5000);
                Exec("PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON; PRAGMA synchronous=NORMAL;");
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Exec(string sql)
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                int rc = WinSqliteNative.sqlite3_exec(_db, ToUtf8Z(sql), IntPtr.Zero, IntPtr.Zero, out IntPtr errPtr);
                if (rc != WinSqliteNative.SQLITE_OK)
                {
                    string msg = errPtr != IntPtr.Zero
                        ? Marshal.PtrToStringUTF8(errPtr) ?? $"SQLite error {rc}"
                        : GetLastErrorUnsafe();
                    if (errPtr != IntPtr.Zero) WinSqliteNative.sqlite3_free(errPtr);
                    throw new InvalidOperationException($"SQLite error ({rc}): {msg}");
                }
            }
        }

        public int Execute(string sql, params object?[] parameters)
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                IntPtr stmt = PrepareAndBindUnsafe(sql, parameters);
                try
                {
                    int rc = WinSqliteNative.sqlite3_step(stmt);
                    if (rc != WinSqliteNative.SQLITE_DONE && rc != WinSqliteNative.SQLITE_ROW)
                    {
                        throw new InvalidOperationException($"SQLite step error ({rc}): {GetLastErrorUnsafe()}");
                    }
                    return WinSqliteNative.sqlite3_changes(_db);
                }
                finally
                {
                    WinSqliteNative.sqlite3_finalize(stmt);
                }
            }
        }

        public T? QueryScalar<T>(string sql, params object?[] parameters)
        {
            var rows = Query(sql, parameters);
            if (rows.Count == 0) return default;
            var first = rows[0];
            foreach (string key in first.ColumnNames)
            {
                if (typeof(T) == typeof(long)) return (T)(object)first.GetLong(key);
                if (typeof(T) == typeof(int)) return (T)(object)first.GetInt(key);
                if (typeof(T) == typeof(string)) return (T)(object)first.GetString(key);
                if (typeof(T) == typeof(double)) return (T)(object)first.GetDouble(key);
                break;
            }
            return default;
        }

        public List<SqliteRow> Query(string sql, params object?[] parameters)
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                IntPtr stmt = PrepareAndBindUnsafe(sql, parameters);
                try
                {
                    var results = new List<SqliteRow>();
                    int colCount = WinSqliteNative.sqlite3_column_count(stmt);
                    string[] names = new string[colCount];
                    for (int i = 0; i < colCount; i++)
                    {
                        names[i] = Marshal.PtrToStringUTF8(WinSqliteNative.sqlite3_column_name(stmt, i)) ?? $"col{i}";
                    }

                    while (true)
                    {
                        int rc = WinSqliteNative.sqlite3_step(stmt);
                        if (rc == WinSqliteNative.SQLITE_DONE) break;
                        if (rc != WinSqliteNative.SQLITE_ROW)
                        {
                            throw new InvalidOperationException($"SQLite query error ({rc}): {GetLastErrorUnsafe()}");
                        }

                        var row = new Dictionary<string, object?>(colCount, StringComparer.OrdinalIgnoreCase);
                        for (int i = 0; i < colCount; i++)
                        {
                            int type = WinSqliteNative.sqlite3_column_type(stmt, i);
                            object? val = type switch
                            {
                                WinSqliteNative.SQLITE_NULL => null,
                                WinSqliteNative.SQLITE_INTEGER => WinSqliteNative.sqlite3_column_int64(stmt, i),
                                WinSqliteNative.SQLITE_FLOAT => WinSqliteNative.sqlite3_column_double(stmt, i),
                                _ => Marshal.PtrToStringUTF8(WinSqliteNative.sqlite3_column_text(stmt, i)) ?? string.Empty
                            };
                            row[names[i]] = val;
                        }
                        results.Add(new SqliteRow(row));
                    }

                    return results;
                }
                finally
                {
                    WinSqliteNative.sqlite3_finalize(stmt);
                }
            }
        }

        public void RunInTransaction(Action<SqliteDatabase> action)
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                Exec("BEGIN IMMEDIATE;");
                try
                {
                    action(this);
                    Exec("COMMIT;");
                }
                catch
                {
                    try { Exec("ROLLBACK;"); } catch { /* ignore rollback error */ }
                    throw;
                }
            }
        }

        public T RunInTransaction<T>(Func<SqliteDatabase, T> func)
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                Exec("BEGIN IMMEDIATE;");
                try
                {
                    T result = func(this);
                    Exec("COMMIT;");
                    return result;
                }
                catch
                {
                    try { Exec("ROLLBACK;"); } catch { /* ignore rollback error */ }
                    throw;
                }
            }
        }

        public void CreateBackup(string destinationFilePath)
        {
            string? dir = Path.GetDirectoryName(destinationFilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            if (File.Exists(destinationFilePath)) File.Delete(destinationFilePath);
            string escaped = destinationFilePath.Replace("'", "''");
            Exec($"VACUUM INTO '{escaped}';");
        }

        private IntPtr PrepareAndBindUnsafe(string sql, object?[] parameters)
        {
            byte[] sqlBytes = Encoding.UTF8.GetBytes(sql);
            int rc = WinSqliteNative.sqlite3_prepare_v2(_db, sqlBytes, sqlBytes.Length, out IntPtr stmt, out _);
            if (rc != WinSqliteNative.SQLITE_OK || stmt == IntPtr.Zero)
            {
                throw new InvalidOperationException($"SQLite prepare error ({rc}): {GetLastErrorUnsafe()}");
            }

            try
            {
                for (int i = 0; i < parameters.Length; i++)
                {
                    int idx = i + 1;
                    object? val = parameters[i];
                    int bindRc;
                    if (val is null)
                    {
                        bindRc = WinSqliteNative.sqlite3_bind_null(stmt, idx);
                    }
                    else if (val is bool b)
                    {
                        bindRc = WinSqliteNative.sqlite3_bind_int64(stmt, idx, b ? 1 : 0);
                    }
                    else if (val is int n)
                    {
                        bindRc = WinSqliteNative.sqlite3_bind_int64(stmt, idx, n);
                    }
                    else if (val is long l)
                    {
                        bindRc = WinSqliteNative.sqlite3_bind_int64(stmt, idx, l);
                    }
                    else if (val is double d)
                    {
                        bindRc = WinSqliteNative.sqlite3_bind_double(stmt, idx, d);
                    }
                    else if (val is float f)
                    {
                        bindRc = WinSqliteNative.sqlite3_bind_double(stmt, idx, f);
                    }
                    else if (val is DateTime dt)
                    {
                        string iso = (dt.Kind == DateTimeKind.Utc ? dt : dt.ToUniversalTime()).ToString("O");
                        byte[] bytes = Encoding.UTF8.GetBytes(iso);
                        bindRc = WinSqliteNative.sqlite3_bind_text(stmt, idx, bytes, bytes.Length, WinSqliteNative.SQLITE_TRANSIENT);
                    }
                    else
                    {
                        string s = Convert.ToString(val) ?? string.Empty;
                        byte[] bytes = s.Length == 0 ? new byte[] { 0 } : Encoding.UTF8.GetBytes(s);
                        bindRc = WinSqliteNative.sqlite3_bind_text(stmt, idx, bytes, s.Length == 0 ? 0 : bytes.Length, WinSqliteNative.SQLITE_TRANSIENT);
                    }

                    if (bindRc != WinSqliteNative.SQLITE_OK)
                    {
                        throw new InvalidOperationException($"SQLite bind error ({bindRc}) at index {idx}: {GetLastErrorUnsafe()}");
                    }
                }
                return stmt;
            }
            catch
            {
                WinSqliteNative.sqlite3_finalize(stmt);
                throw;
            }
        }

        private string GetLastErrorUnsafe()
        {
            IntPtr ptr = WinSqliteNative.sqlite3_errmsg(_db);
            return Marshal.PtrToStringUTF8(ptr) ?? "Unknown SQLite error";
        }

        private static byte[] ToUtf8Z(string text)
        {
            int count = Encoding.UTF8.GetByteCount(text);
            byte[] buf = new byte[count + 1];
            Encoding.UTF8.GetBytes(text, 0, text.Length, buf, 0);
            buf[count] = 0;
            return buf;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed || _db == IntPtr.Zero) throw new ObjectDisposedException(nameof(SqliteDatabase));
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                if (_db != IntPtr.Zero)
                {
                    WinSqliteNative.sqlite3_close_v2(_db);
                    _db = IntPtr.Zero;
                }
            }
        }
    }
}
