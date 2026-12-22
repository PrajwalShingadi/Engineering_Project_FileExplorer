using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace ProjectFileTracker.Core;

/// <summary>
/// Very small SQLite wrapper. Uses the SQLite that ships with Windows 10/11
/// (winsqlite3.dll), so the app needs no extra packages.
/// </summary>
public sealed class SqliteConnection : IDisposable
{
    private const string Lib = "pft_sqlite";
    private const int Ok = 0, Row = 100, Done = 101;
    private const int OpenReadOnly = 1, OpenReadWrite = 2, OpenCreate = 4, OpenFullMutex = 0x10000;
    private static readonly IntPtr Transient = new(-1);

    static SqliteConnection()
    {
        NativeLibrary.SetDllImportResolver(typeof(SqliteConnection).Assembly, Resolve);
    }

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? path)
    {
        if (name != Lib) return SystemLibraries.Load(name);
        return OperatingSystem.IsWindows() ? SystemLibraries.Load("winsqlite3.dll") : NativeLibrary.Load("libsqlite3.so.0", assembly, path);
    }

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_close_v2(IntPtr db);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_busy_timeout(IntPtr db, int ms);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr cb, IntPtr arg, IntPtr err);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int bytes, out IntPtr stmt, IntPtr tail);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_bind_int64(IntPtr stmt, int i, long v);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_bind_text(IntPtr stmt, int i, byte[] v, int bytes, IntPtr destructor);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_bind_null(IntPtr stmt, int i);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_column_count(IntPtr stmt);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr sqlite3_column_name(IntPtr stmt, int i);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_column_type(IntPtr stmt, int i);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern long sqlite3_column_int64(IntPtr stmt, int i);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr sqlite3_column_text(IntPtr stmt, int i);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_column_bytes(IntPtr stmt, int i);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr sqlite3_errmsg(IntPtr db);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_changes(IntPtr db);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern long sqlite3_last_insert_rowid(IntPtr db);

    private IntPtr _db;
    private int _depth;

    /// <summary>All access goes through this lock, so background scans and the screen can share one connection.</summary>
    public object Gate { get; } = new();

    /// <summary>
    /// Held only while file and folder records are being changed. Reading the disk happens outside it,
    /// so the screen never waits for a long check. Take this before Gate.
    /// </summary>
    public object FileGate { get; } = new();

    private readonly Dictionary<long, long> _fileChanges = new();

    /// <summary>How often a project's file records were changed by the user. Use only while holding FileGate.</summary>
    internal long FileChanges(long projectId) => _fileChanges.GetValueOrDefault(projectId);

    /// <summary>Tells a running scan of this project that what it read is out of date. Use only while holding FileGate.</summary>
    internal void NoteFileChange(long projectId) => _fileChanges[projectId] = FileChanges(projectId) + 1;

    private readonly string _file;
    private IntPtr _reader; // a second connection that only reads, for the window's thread; use only while holding _readerGate
    private readonly object _readerGate = new();
    private int _windowThread;

    public SqliteConnection(string file)
    {
        _file = file;
        var rc = sqlite3_open_v2(Utf8z(file), out _db, OpenReadWrite | OpenCreate | OpenFullMutex, IntPtr.Zero);
        if (rc != Ok) throw new InvalidOperationException($"Could not open the database: {file}");
        sqlite3_busy_timeout(_db, 5000);
        Script("PRAGMA foreign_keys = ON;");
        // A write-ahead log: saving needs one write to the disk instead of several, and nothing saved is lost.
        // Backups (VACUUM INTO) include what is in the log.
        Script("PRAGMA journal_mode = WAL; PRAGMA synchronous = FULL;");
    }

    public void Script(string sql)
    {
        lock (Gate) Check(sqlite3_exec(_db, Utf8z(sql), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero));
    }

    public int Execute(string sql, params object?[] args)
    {
        lock (Gate)
        {
            var stmt = Prepare(_db, sql, args);
            try
            {
                var rc = sqlite3_step(stmt);
                if (rc != Done && rc != Row) Check(rc);
                return sqlite3_changes(_db);
            }
            finally { sqlite3_finalize(stmt); }
        }
    }

    public long Insert(string sql, params object?[] args)
    {
        lock (Gate)
        {
            Execute(sql, args);
            return sqlite3_last_insert_rowid(_db);
        }
    }

    /// <summary>
    /// The window's thread calls this once. From then on a read on that thread never waits for a save running on
    /// another thread: it sees the records as they were last saved. Without this the window stops answering for as
    /// long as a big save takes, which on a slow disk is many seconds. Reads made as part of a change (inside a
    /// transaction, or while holding <see cref="FileGate"/>) still wait, so that they see the newest records.
    /// </summary>
    public void ReadWithoutWaiting()
    {
        lock (_readerGate)
        {
            if (_reader == IntPtr.Zero)
            {
                if (sqlite3_open_v2(Utf8z(_file), out var reader, OpenReadOnly | OpenFullMutex, IntPtr.Zero) != Ok)
                {
                    sqlite3_close_v2(reader);
                    return; // the window then waits, as every other thread does
                }
                sqlite3_busy_timeout(reader, 5000);
                _reader = reader;
            }
            _windowThread = Environment.CurrentManagedThreadId;
        }
    }

    public List<T> Query<T>(string sql, Func<DbRow, T> map, params object?[] args)
    {
        if (Environment.CurrentManagedThreadId != _windowThread || Monitor.IsEntered(FileGate))
            lock (Gate) return Read(_db, sql, map, args);

        // Free, or already held by this thread (its own transaction): read as usual. Otherwise read beside the save.
        if (Monitor.TryEnter(Gate))
        {
            try { return Read(_db, sql, map, args); }
            finally { Monitor.Exit(Gate); }
        }
        lock (_readerGate) return Read(_reader, sql, map, args);
    }

    private List<T> Read<T>(IntPtr db, string sql, Func<DbRow, T> map, object?[] args)
    {
        var stmt = Prepare(db, sql, args);
        try
        {
            var names = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var count = sqlite3_column_count(stmt);
            for (var i = 0; i < count; i++) names[Marshal.PtrToStringUTF8(sqlite3_column_name(stmt, i))!] = i;
            var result = new List<T>();
            var row = new DbRow(stmt, names);
            while (true)
            {
                var rc = sqlite3_step(stmt);
                if (rc == Done) return result;
                if (rc != Row) Check(rc, db);
                result.Add(map(row));
            }
        }
        finally { sqlite3_finalize(stmt); }
    }

    public void Transaction(Action action)
    {
        lock (Gate)
        {
            if (_depth > 0) { action(); return; }
            Script("BEGIN IMMEDIATE;");
            _depth++;
            try
            {
                action();
                Script("COMMIT;");
            }
            catch
            {
                Script("ROLLBACK;");
                throw;
            }
            finally { _depth--; }
        }
    }

    private IntPtr Prepare(IntPtr db, string sql, object?[] args)
    {
        var bytes = Utf8z(sql);
        Check(sqlite3_prepare_v2(db, bytes, bytes.Length, out var stmt, IntPtr.Zero), db);
        for (var i = 0; i < args.Length; i++)
        {
            var n = i + 1;
            var rc = args[i] switch
            {
                null => sqlite3_bind_null(stmt, n),
                long l => sqlite3_bind_int64(stmt, n, l),
                int x => sqlite3_bind_int64(stmt, n, x),
                bool b => sqlite3_bind_int64(stmt, n, b ? 1 : 0),
                Enum e => BindText(stmt, n, e.ToString()),
                DateTime d => BindText(stmt, n, Time.ToDb(d)),
                DateOnly d => BindText(stmt, n, Time.ToDb(d)),
                string s => BindText(stmt, n, s),
                _ => throw new ArgumentException($"Unsupported value type {args[i]!.GetType().Name}")
            };
            Check(rc, db);
        }
        return stmt;
    }

    private static int BindText(IntPtr stmt, int i, string s)
    {
        var bytes = Encoding.UTF8.GetBytes(s);
        // A one-byte buffer keeps the pointer valid for empty strings.
        return sqlite3_bind_text(stmt, i, bytes.Length == 0 ? new byte[1] : bytes, bytes.Length, Transient);
    }

    private static byte[] Utf8z(string s) => Encoding.UTF8.GetBytes(s + "\0");

    private void Check(int rc) => Check(rc, _db);

    private static void Check(int rc, IntPtr db)
    {
        if (rc != Ok) throw new InvalidOperationException("Database error: " + Marshal.PtrToStringUTF8(sqlite3_errmsg(db)));
    }

    public void Dispose()
    {
        lock (_readerGate)
        {
            if (_reader != IntPtr.Zero) sqlite3_close_v2(_reader);
            _reader = IntPtr.Zero;
            _windowThread = 0;
        }
        lock (Gate)
        {
            if (_db != IntPtr.Zero) sqlite3_close_v2(_db);
            _db = IntPtr.Zero;
        }
    }

    public sealed class DbRow
    {
        private readonly IntPtr _stmt;
        private readonly Dictionary<string, int> _names;
        internal DbRow(IntPtr stmt, Dictionary<string, int> names) { _stmt = stmt; _names = names; }

        public bool IsNull(string c) => sqlite3_column_type(_stmt, _names[c]) == 5;
        public long Long(string c) => sqlite3_column_int64(_stmt, _names[c]);
        public long? LongOrNull(string c) => IsNull(c) ? null : Long(c);
        public string? TextOrNull(string c)
        {
            if (IsNull(c)) return null;
            var i = _names[c];
            var p = sqlite3_column_text(_stmt, i);
            return Marshal.PtrToStringUTF8(p, sqlite3_column_bytes(_stmt, i));
        }
        public string Text(string c) => TextOrNull(c) ?? "";
        public T Enum<T>(string c) where T : struct => System.Enum.Parse<T>(Text(c));
        public T? EnumOrNull<T>(string c) where T : struct => IsNull(c) ? null : Enum<T>(c);
        public DateTime Utc(string c) => Time.FromDb(Text(c));
        public DateTime? UtcOrNull(string c) => IsNull(c) ? null : Utc(c);
        public DateOnly? DateOrNull(string c) => IsNull(c) ? null : Time.DateFromDb(Text(c));
    }
}
