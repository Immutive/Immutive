using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Immutive.StateMachines;

// Minimal Linux binding for the indexed storage experiment. Callers serialize access
// to a connection and its statements, including disposal and copying column data.
internal sealed class Sqlite : IDisposable
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly Database db;

    // The host creates new files exclusively. Opening a missing path must never
    // silently initialize a new resource or a new freshness witness.
    internal Sqlite(string path)
    {
        const int readWrite = 2, privateCache = 0x40000;
        CheckCString(path);
        int result = Native.sqlite3_open_v2(path, out db, readWrite | privateCache, 0);
        try
        {
            Check(result);
            // SQLite can fall back to a read-only connection even with OPEN_READWRITE.
            if (Native.sqlite3_db_readonly(db, "main") != 0)
                throw new IOException("The SQLite database is not writable.");
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    internal static string Version => Marshal.PtrToStringUTF8(Native.sqlite3_libversion())!;
    internal long Changes => Native.sqlite3_changes64(db);

    internal void Exec(string sql)
    {
        CheckCString(sql);
        Check(Native.sqlite3_exec(db, sql, 0, 0, 0));
    }

    internal Statement Prepare(string sql) => new(this, sql);

    private static void CheckCString(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (value.Contains('\0')) throw new ArgumentException("Embedded NUL in C string.");
        _ = Utf8.GetByteCount(value);
    }

    private void Check(int result)
    {
        if (result == 0) return;
        string? message = db.IsInvalid ? null : Marshal.PtrToStringUTF8(Native.sqlite3_errmsg(db));
        GC.KeepAlive(db);
        throw new IOException($"SQLite error {result}: {message ?? "no database handle"}");
    }

    public void Dispose() => db.Dispose();

    internal sealed class Statement : IDisposable
    {
        private static readonly nint Transient = -1; // SQLite copies bytes before returning.
        private static readonly byte[] Empty = [0];  // NULL pointers mean SQL NULL, even for size zero.
        private readonly Sqlite owner;
        private readonly Prepared statement;
        private bool started, row;

        internal Statement(Sqlite owner, string sql)
        {
            this.owner = owner;
            CheckCString(sql);
            owner.Check(Native.sqlite3_prepare_v2(owner.db, sql, -1, out statement, 0));
            if (statement.IsInvalid) throw new ArgumentException("Expected a statement.", nameof(sql));
        }

        internal int FullScans => Native.sqlite3_stmt_status(statement, 1, 0);
        internal int VmSteps => Native.sqlite3_stmt_status(statement, 4, 0);

        internal void Bind(int position, long value) =>
            owner.Check(Native.sqlite3_bind_int64(statement, position, value));

        internal void Bind(int position, string value)
        {
            byte[] bytes = Utf8.GetBytes(value);
            owner.Check(Native.sqlite3_bind_text(statement, position,
                bytes.Length == 0 ? Empty : bytes, bytes.Length, Transient));
        }

        internal void Bind(int position, byte[] value)
        {
            ArgumentNullException.ThrowIfNull(value);
            owner.Check(Native.sqlite3_bind_blob(statement, position,
                value.Length == 0 ? Empty : value, value.Length, Transient));
        }

        internal bool Step()
        {
            ObjectDisposedException.ThrowIf(owner.db.IsClosed, owner);
            if (started && !row) throw new InvalidOperationException("Reset before reusing a statement.");
            started = true;
            row = false;
            int result = Native.sqlite3_step(statement);
            if (result == 100) return row = true;
            if (result != 101) owner.Check(result);
            return false;
        }

        internal void Reset()
        {
            int result = Native.sqlite3_reset(statement);
            started = row = false;
            owner.Check(Native.sqlite3_clear_bindings(statement));
            owner.Check(result);
        }

        private void Require(int column, int type)
        {
            if (!row || column < 0 || column >= Native.sqlite3_column_count(statement))
                throw new InvalidOperationException("No such column in the current row.");
            if (Native.sqlite3_column_type(statement, column) != type)
                throw new InvalidDataException($"Unexpected SQLite type at column {column}.");
        }

        internal long Long(int column)
        {
            Require(column, 1);
            return Native.sqlite3_column_int64(statement, column);
        }

        internal string Text(int column)
        {
            Require(column, 3);
            return Utf8.GetString(Copy(column, Native.sqlite3_column_text(statement, column)));
        }

        internal byte[] Blob(int column)
        {
            Require(column, 4);
            return Copy(column, Native.sqlite3_column_blob(statement, column));
        }

        private byte[] Copy(int column, nint pointer)
        {
            int count = Native.sqlite3_column_bytes(statement, column);
            if (pointer == 0)
            {
                if (count != 0 || Native.sqlite3_errcode(owner.db) == 7)
                    throw new IOException("SQLite could not materialize column data.");
                return [];
            }
            byte[] copy = new byte[count];
            Marshal.Copy(pointer, copy, 0, count);
            GC.KeepAlive(statement);
            return copy;
        }

        public void Dispose() => statement.Dispose();
    }

    private sealed class Database : SafeHandleZeroOrMinusOneIsInvalid
    {
        public Database() : base(true) { }
        protected override bool ReleaseHandle() => Native.sqlite3_close_v2(handle) == 0;
    }

    private sealed class Prepared : SafeHandleZeroOrMinusOneIsInvalid
    {
        public Prepared() : base(true) { }
        protected override bool ReleaseHandle()
        {
            // Finalize always destroys the statement, even when returning an earlier step error.
            _ = Native.sqlite3_finalize(handle);
            return true;
        }
    }

    private static class Native
    {
        private const string Lib = "libsqlite3.so.0";
        private const CallingConvention C = CallingConvention.Cdecl;

        [DllImport(Lib, CallingConvention = C)] internal static extern nint sqlite3_libversion();
        [DllImport(Lib, CallingConvention = C)] internal static extern int sqlite3_open_v2(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string path, out Database db, int flags, nint vfs);
        [DllImport(Lib, CallingConvention = C)] internal static extern int sqlite3_db_readonly(
            Database db, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
        [DllImport(Lib, CallingConvention = C)] internal static extern int sqlite3_close_v2(nint db);
        [DllImport(Lib, CallingConvention = C)] internal static extern nint sqlite3_errmsg(Database db);
        [DllImport(Lib, CallingConvention = C)] internal static extern int sqlite3_errcode(Database db);
        [DllImport(Lib, CallingConvention = C)] internal static extern long sqlite3_changes64(Database db);
        [DllImport(Lib, CallingConvention = C)] internal static extern int sqlite3_exec(
            Database db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, nint callback, nint arg, nint message);
        [DllImport(Lib, CallingConvention = C)] internal static extern int sqlite3_prepare_v2(
            Database db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int length, out Prepared stmt, nint tail);
        [DllImport(Lib, CallingConvention = C)] internal static extern int sqlite3_finalize(nint stmt);
        [DllImport(Lib, CallingConvention = C)] internal static extern int sqlite3_reset(Prepared stmt);
        [DllImport(Lib, CallingConvention = C)] internal static extern int sqlite3_clear_bindings(Prepared stmt);
        [DllImport(Lib, CallingConvention = C)] internal static extern int sqlite3_step(Prepared stmt);
        [DllImport(Lib, CallingConvention = C)] internal static extern int sqlite3_bind_int64(Prepared stmt, int i, long n);
        [DllImport(Lib, CallingConvention = C)] internal static extern int sqlite3_bind_text(
            Prepared stmt, int i, byte[] text, int size, nint destructor);
        [DllImport(Lib, CallingConvention = C)] internal static extern int sqlite3_bind_blob(
            Prepared stmt, int i, byte[] blob, int size, nint destructor);
        [DllImport(Lib, CallingConvention = C)] internal static extern int sqlite3_stmt_status(Prepared stmt, int op, int reset);
        [DllImport(Lib, CallingConvention = C)] internal static extern int sqlite3_column_count(Prepared stmt);
        [DllImport(Lib, CallingConvention = C)] internal static extern int sqlite3_column_type(Prepared stmt, int i);
        [DllImport(Lib, CallingConvention = C)] internal static extern long sqlite3_column_int64(Prepared stmt, int i);
        [DllImport(Lib, CallingConvention = C)] internal static extern nint sqlite3_column_text(Prepared stmt, int i);
        [DllImport(Lib, CallingConvention = C)] internal static extern nint sqlite3_column_blob(Prepared stmt, int i);
        [DllImport(Lib, CallingConvention = C)] internal static extern int sqlite3_column_bytes(Prepared stmt, int i);
    }
}
