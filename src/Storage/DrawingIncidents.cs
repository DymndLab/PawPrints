using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace Blueprint.Storage;

sealed record DrawingIncident(Guid Id, Guid Session, string Version, string Operation, DateTimeOffset Started,
    string Stage = "starting", string Outcome = "running", bool Acknowledged = false)
{
    public int Schema { get; init; } = 1;
    public string? LastCompletedStage { get; init; }
    public DateTimeOffset Updated { get; init; } = Started;
    public long ElapsedMs { get; init; }
    public string Reason { get; init; } = "";
    public long Additional { get; init; }
    public long Retained { get; init; }
    public long Total { get; init; }
    public long Ceiling { get; init; }
    public string Evidence { get; init; } = "";
    public string Decision { get; init; } = "";
    public long? ResourceUsed { get; init; }
    public long? ResourceLimit { get; init; }
    public long Primitives { get; init; }
    public string Craft { get; init; } = "";
    public string Templates { get; init; } = "";
}

sealed class DrawingIncidents
{
    readonly object gate = new();
    readonly string directory;
    readonly string version;
    readonly Guid session;
    readonly Dictionary<Guid, DrawingIncident> records = [];
    readonly Dictionary<Guid, long> started = [];
    public string? StorageIssue { get; private set; }

    public DrawingIncidents(string directory, string version, Guid? sessionId = null)
    {
        session = sessionId ?? Guid.NewGuid();
        this.directory = directory;
        this.version = version;
        try
        {
            Directory.CreateDirectory(directory);
            foreach (string path in Directory.EnumerateFiles(directory, "*.json"))
            {
                if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var id)) continue;
                DrawingIncident record;
                try
                {
                    if (new FileInfo(path).Length > 32768) throw new InvalidDataException();
                    record = JsonSerializer.Deserialize<DrawingIncident>(File.ReadAllBytes(path)) ?? throw new InvalidDataException();
                    if (record.Schema != 1 || record.Id != id) throw new InvalidDataException();
                }
                catch { record = new(id, Guid.Empty, "unknown", "drawing", File.GetLastWriteTimeUtc(path),
                    "details unavailable", "details unavailable"); }
                records[id] = record;
                if (record.Outcome is "running" or "waiting for confirmation")
                    Save(record with { Outcome = record.Outcome == "running" ? "interrupted" : "ended while awaiting a decision" });
            }
            Trim();
            RefreshNotice();
        }
        catch { StorageIssue = "Some local incident details are unavailable."; }
    }

    public DrawingIncident? PendingNotice { get; private set; }
    void RefreshNotice() => PendingNotice = records.Values.Where(r => !r.Acknowledged && r.Outcome is "interrupted"
        or "terminating managed exception during operation" or "details unavailable" or "ended while awaiting a decision")
        .OrderByDescending(r => r.Updated).FirstOrDefault();

    public DrawingIncident[] History()
    {
        lock (gate) return records.Values.OrderByDescending(r => r.Updated).ToArray();
    }

    public Guid Begin(string operation)
    {
        lock (gate)
        {
            var id = Guid.NewGuid();
            started.Add(id, Stopwatch.GetTimestamp());
            Save(new(id, session, version, operation, DateTimeOffset.UtcNow));
            return id;
        }
    }

    public void Update(Guid id, Func<DrawingIncident, DrawingIncident> change)
    {
        lock (gate)
        {
            if (!started.TryGetValue(id, out long start) || !records.TryGetValue(id, out var old)) return;
            var updated = change(old);
            if (updated == old) return;
            Save(updated with { Updated = DateTimeOffset.UtcNow, ElapsedMs = (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds });
            if (updated.Outcome is "running" or "waiting for confirmation") return;
            started.Remove(id);
            Trim();
        }
    }

    public void Acknowledge(Guid id)
    {
        lock (gate) if (records.TryGetValue(id, out var record)) { Save(record with { Acknowledged = true }); RefreshNotice(); }
    }

    public void CloseActive(string outcome, Exception? error = null)
    {
        lock (gate)
            foreach (var id in started.Keys.ToArray())
                Update(id, r => r with { Outcome = outcome, Evidence = Frames(error) });
    }

    internal static string Clean(string? text, int limit = 160) =>
        new((text ?? "").Take(limit).Select(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format ? ' ' : c).ToArray());

    public static string Frames(Exception? error)
    {
        if (error == null) return "";
        var frames = new StackTrace(error, false).GetFrames().Take(16).Select(f => f.GetMethod())
            .Select(m => Clean(m?.DeclaringType?.FullName + "." + m?.Name));
        return Clean($"{error.GetType().Name} HRESULT 0x{error.HResult:X8}  " + string.Join(" > ", frames), 2500);
    }

    void Save(DrawingIncident record)
    {
        records[record.Id] = record;
        string path = Path.Combine(directory, record.Id.ToString("N") + ".json");
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(record);
            if (bytes.Length > 32768) throw new InvalidDataException();
            using (var file = new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None))
            {
                file.Write(bytes);
                file.Flush(true);
            }
            File.Move(path + ".tmp", path, true);
        }
        catch { StorageIssue = "Could not persist the latest drawing incident."; }
    }

    void Trim()
    {
        foreach (var r in records.Values.Where(r => !started.ContainsKey(r.Id)).OrderByDescending(r => r.Updated).Skip(5).ToArray())
        {
            records.Remove(r.Id);
            try { File.Delete(Path.Combine(directory, r.Id.ToString("N") + ".json")); }
            catch { StorageIssue = "Could not rotate a previous incident."; }
        }
    }
    internal static string? SavedVehicleFile(string vehicles, string directory)
    {
        var folder = new DirectoryInfo(directory);
        var file = new FileInfo(Path.Combine(folder.FullName, "vehicle.xml"));
        if (folder.Parent == null || Path.GetRelativePath(vehicles, folder.Parent.FullName) != "." ||
            !file.Exists || folder.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
            file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
        return file.FullName;
    }

    public static void SaveReport(string path, string preview, bool overwrite, string? vehicles = null, string? craftDirectory = null)
    {
        if (!Path.IsPathFullyQualified(path)) throw new IOException();
        if (!Path.HasExtension(path)) { path += ".zip"; overwrite = false; }
        if (!string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase)) throw new IOException();
        string temp = Path.Combine(Path.GetDirectoryName(path)!, ".pawprints-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(zip.CreateEntry("report.txt").Open(), new UTF8Encoding(false)))
                    writer.Write(preview);
                if (craftDirectory != null)
                {
                    var file = vehicles == null ? null : SavedVehicleFile(vehicles, craftDirectory);
                    if (file == null) throw new FileNotFoundException();
                    zip.CreateEntryFromFile(file, "vehicle.xml", CompressionLevel.Fastest);
                }
            }
            File.Move(temp, path, overwrite);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public static string Report(DrawingIncident r, bool includeNames)
    {
        var text = new StringBuilder();
        text.AppendLine($"PawPrints {Clean(r.Version)}   {Clean(r.Operation)}");
        text.AppendLine($"Session {r.Session}   Operation {r.Id}");
        text.AppendLine($"Outcome: {Clean(r.Outcome)}   Last recorded stage: {Clean(r.Stage)}");
        text.AppendLine($"Last completed stage: {Clean(r.LastCompletedStage ?? "None recorded")}");
        text.AppendLine($"Updated {r.Updated:u}   Elapsed {r.ElapsedMs} ms");
        text.AppendLine($"Mesh primitives observed: {r.Primitives}");
        text.AppendLine($"Estimated additional / retained / total: {r.Additional} / {r.Retained} / {r.Total} bytes");
        if (r.Ceiling > 0) text.AppendLine($"Selected ceiling: {r.Ceiling} bytes");
        text.AppendLine($"Reason: {Clean(r.Reason)}   Decision: {Clean(r.Decision)}");
        if (r.ResourceLimit.HasValue) text.AppendLine($"Resource usage / limit ({Clean(r.Reason)}): {r.ResourceUsed} / {r.ResourceLimit}");
        if (includeNames) text.AppendLine($"Craft: {Clean(r.Craft)}   Template IDs: {Clean(r.Templates, 1000)}");
        if (!string.IsNullOrEmpty(r.Evidence)) text.AppendLine(Clean(r.Evidence, 2500));
        return text.ToString();
    }
}
