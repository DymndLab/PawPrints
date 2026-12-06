using System.Diagnostics;
using System.Text;

namespace Blueprint;

/// <summary>
/// Small local breadcrumbs, flushed after each event. Do not pass drawing text,
/// paths or exception messages. Capture records include the escaped craft name. Native fail-fast crashes bypass
/// managed handlers; Windows crash dumps remain the source of native stacks.
/// </summary>
static class PrintDiagnostics
{
    public static string? CurrentPath { get { lock (Gate) return file; } }
    const long FileLimit = 512 * 1024;
    const int HistoryCount = 5;
    static readonly object Gate = new();
    static readonly Dictionary<string, string> States = new();
    static readonly HashSet<string> Seen = new();
    static StreamWriter? writer;
    static string? file;
    static bool hooksInstalled;

    public static void Start(string directory, string version)
    {
        lock (Gate)
        {
            if (writer != null)
                return;
            file = null;
            try
            {
                Directory.CreateDirectory(directory);
                Open(directory);
                States.Clear();
                Seen.Clear();
                if (!hooksInstalled)
                {
                    AppDomain.CurrentDomain.UnhandledException += OnUnhandled;
                    hooksInstalled = true;
                }
                Record($"session.start version={version} pid={Environment.ProcessId}");
            }
            catch { DisableWriter(); }
        }
    }

    static void Open(string directory)
    {
        string stamp = DateTime.UtcNow.ToString("dd-MM_HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture);
        string path;
        for (int copy = 1; ; copy++)
        {
            string suffix = copy == 1 ? "" : $"_{copy}";
            path = Path.Combine(directory, $"PawPrints_{stamp}{suffix}.log");
            try
            {
                writer = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite),
                    new UTF8Encoding(false)) { AutoFlush = true };
                break;
            }
            catch (IOException) when (File.Exists(path)) { }
        }
        file = path;
        // Only rotate files matching our generated names in the shared logs folder.
        foreach (string prior in Directory.EnumerateFiles(directory, "PawPrints*.log")
            .Where(p => p != path && System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(p),
                @"^PawPrints(?:_[0-9]{2}-[0-9]{2}_[0-9]{2}-[0-9]{2}-[0-9]{2}(?:_[0-9]+)?|-[0-9]{8}-[0-9]{6}-[0-9]{7}Z-[0-9a-f]{8})\.log\z"))
            .OrderByDescending(File.GetLastWriteTimeUtc).ThenByDescending(p => p.Length).ThenByDescending(p => p, StringComparer.Ordinal).Skip(HistoryCount).ToArray())
        {
            try { File.Delete(prior); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public static void Record(string code)
    {
        lock (Gate)
        {
            if (writer == null)
                return;
            try
            {
                if (writer.BaseStream.Length >= FileLimit)
                {
                    writer.Dispose();
                    writer = null;
                    Open(Path.GetDirectoryName(file!)!);
                }
                code = code.Replace('\r', ' ').Replace('\n', ' ');
                if (code.Length > 4096)
                    code = code[..4096];
                writer!.WriteLine($"{DateTimeOffset.UtcNow:O} tid={Environment.CurrentManagedThreadId} {code}");
            }
            catch { DisableWriter(); }
        }
    }

    public static void State(string key, string value)
    {
        lock (Gate)
        {
            if (writer == null || States.GetValueOrDefault(key) == value)
                return;
            States[key] = value;
            Record(key + "=" + value);
        }
    }

    public static void Once(string code)
    {
        lock (Gate)
        {
            if (writer != null && Seen.Count < 128 && Seen.Add(code))
                Record(code);
        }
    }

    public static void Error(string operation, Exception error)
    {
        // Stack frames contain method names only: no message, source file,
        // arguments or user-provided text that may appear in exceptions.
        try
        {
            Record($"error operation={operation} type={error.GetType().FullName} hresult=0x{error.HResult:X8}");
            foreach (var frame in new StackTrace(error, false).GetFrames().Take(24))
            {
                var method = frame.GetMethod();
                Record($"stack {method?.DeclaringType?.FullName}.{method?.Name}");
            }
            if (error.InnerException is { } inner)
                Record($"inner type={inner.GetType().FullName} hresult=0x{inner.HResult:X8}");
        }
        catch { /* Diagnostics must never become a second failure. */ }
    }

    public static bool HasOperationLog(Guid id)
    {
        if (CurrentPath is not { } current) return false;
        string needle = " id=" + id.ToString("N") + " ";
        try
        {
            foreach (var path in Directory.EnumerateFiles(Path.GetDirectoryName(current)!, "PawPrints_*.log")
                .OrderByDescending(File.GetLastWriteTimeUtc).Take(6))
            {
                if (new FileInfo(path).Length > 530000) continue;
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(file);
                while (reader.ReadLine() is { } line)
                    if (line.Contains(" operation.") && line.Contains(needle, StringComparison.Ordinal)) return true;
            }
        }
        catch { }
        return false;
    }

    public static Action<Exception>? Terminating { get; set; }
    public static void BasicSegment()
    {
        lock (Gate)
        {
            if (file == null) return;
            try { DisableWriter(); Open(Path.GetDirectoryName(file)!); }
            catch { DisableWriter(); }
        }
    }

    static void OnUnhandled(object sender, UnhandledExceptionEventArgs args)
    {
        if (args.ExceptionObject is Exception error)
        {
            if (args.IsTerminating) Terminating?.Invoke(error);
            Error("unhandled-managed", error);
        }
    }

    public static void Stop()
    {
        lock (Gate)
        {
            Record("session.stop");
            DisableWriter();
            if (hooksInstalled)
            {
                AppDomain.CurrentDomain.UnhandledException -= OnUnhandled;
                hooksInstalled = false;
            }
        }
    }

    static void DisableWriter()
    {
        try { writer?.Dispose(); }
        catch { }
        writer = null;
    }
}
