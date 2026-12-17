using System.Runtime.InteropServices;
using System.Text.Json;
using VictoryLauncher.Application;

namespace VictoryLauncher.Infrastructure.Services;

// Windows ships SQLite. Store one immutable measurement per row without recording file paths.
internal sealed class BenchmarkHistory(string path)
{
    private const string Library = "winsqlite3.dll";
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_open16([MarshalAs(UnmanagedType.LPWStr)] string path, out IntPtr db);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close(IntPtr db);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_busy_timeout(IntPtr db, int ms);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_prepare_v2(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int length,
        out IntPtr statement, IntPtr tail);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_bind_text(IntPtr statement, int index,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string text, int length, IntPtr destructor);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_step(IntPtr statement);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_column_text(IntPtr statement, int column);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_finalize(IntPtr statement);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_errmsg(IntPtr db);

    public void Save(BenchmarkRun run) => Query("INSERT INTO runs(id,payload) VALUES(?,?)",
        run.Id.ToString("N"), JsonSerializer.Serialize(run));
    public BenchmarkRun[] Recent() => Query("SELECT payload FROM runs ORDER BY rowid DESC LIMIT 200");

    private BenchmarkRun[] Query(string sql, params string[] parameters)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        LocalPath.RejectLinks(Path.GetDirectoryName(Path.GetFullPath(path))!);
        if (File.Exists(path)) LocalPath.RejectLinks(path);
        var results = new List<BenchmarkRun>();
        var open = sqlite3_open16(path, out var db);
        try
        {
            Check(open);
            Check(sqlite3_busy_timeout(db, 3000));
            Execute("CREATE TABLE IF NOT EXISTS runs(id TEXT PRIMARY KEY,payload TEXT NOT NULL)");
            Execute(sql, parameters);
            return results.ToArray();
        }
        finally { if (db != IntPtr.Zero) sqlite3_close(db); }

        void Check(int status)
        {
            if (status != 0) throw new IOException("SQLite: " + Marshal.PtrToStringUTF8(sqlite3_errmsg(db)));
        }

        void Execute(string command, params string[] args)
        {
            Check(sqlite3_prepare_v2(db, command, -1, out var statement, IntPtr.Zero));
            try
            {
                for (var i = 0; i < args.Length; i++)
                    Check(sqlite3_bind_text(statement, i + 1, args[i], -1, new IntPtr(-1)));
                int status;
                while ((status = sqlite3_step(statement)) == 100)
                {
                    var text = Marshal.PtrToStringUTF8(sqlite3_column_text(statement, 0));
                    var run = JsonSerializer.Deserialize<BenchmarkRun>(text ?? "");
                    if (run?.Metrics == null) throw new InvalidDataException("Invalid benchmark row.");
                    results.Add(run);
                }
                if (status != 101) Check(status);
            }
            finally { sqlite3_finalize(statement); }
        }
    }
}
