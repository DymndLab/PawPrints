using System.Diagnostics;
using System.Text.Json;
using Blueprint.Rendering;

namespace Blueprint.Storage;

// Consent, optional log appends and report filtering share one lock. A slow
// discovery cannot publish after revocation or a subsequent grant.
sealed class OperationDiagnostics(IMachineReadings machine, Action<string> write, Func<string?> logPath)
{
    readonly object gate = new();
    readonly Dictionary<Guid, Usage> active = [];
    readonly Queue<(Guid Id, Usage Usage, int Epoch, string Stage, long Queued)> samples = new();
    bool sampling;
    sealed class Usage
    {
        public readonly long Start = Stopwatch.GetTimestamp();
        public string Stage = "starting";
        public long? Baseline;
        public long Peak;
        public long PeakMs;
        public string PeakStage = "";
    }
    sealed record Reading(long Ms, string Stage, ProcessSample Sample, long Baseline, long Peak, long PeakMs, string PeakStage);
    sealed record Observation(long Load, long Threshold, long? Headroom);
    public Guid Session { get; } = Guid.NewGuid();
    int generation;
    Guid grantId;
    bool granted, discovering;
    Timer? timer;
    public bool Granted { get { lock (gate) return granted; } }

    public void Set(bool enable, Guid consent = default)
    {
        lock (gate)
        {
            if (granted == enable) return;
            granted = enable;
            grantId = consent;
            generation++;
            samples.Clear();
            timer?.Dispose();
            timer = null;
            foreach (var key in active.Keys.ToArray()) active[key] = new() { Stage = active[key].Stage };
            if (!enable) return;
            Discover();
            int epoch = generation;
            timer = new Timer(_ =>
            {
                lock (gate)
                {
                    if (!granted || generation != epoch) return;
                    foreach (var pair in active) if (pair.Value.Stage != "waiting for confirmation") QueueSample(pair.Key, pair.Value);
                }
            }, null, 1000, 1000);
        }
    }

    void Discover()
    {
        if (discovering) return;
        discovering = true;
        int epoch = generation;
        _ = Task.Run(() =>
        {
            long start = Stopwatch.GetTimestamp();
            try
            {
                lock (gate) if (!granted || generation != epoch) return;
                var pc = machine.Snapshot();
                lock (gate)
                    if (granted && generation == epoch && Stopwatch.GetElapsedTime(start).TotalSeconds <= 3)
                        Emit(Session, "pc", pc);
            }
            catch { }
            finally
            {
                lock (gate)
                {
                    discovering = false;
                    if (granted && generation != epoch) Discover();
                }
            }
        });
    }

    void Emit<T>(Guid id, string field, T value) =>
        write($"optional.{field} {id:N} {grantId:N} {JsonSerializer.Serialize(value)}");

    // All calls to QueueSample hold gate. Slow OS counters cannot stall the
    // editor or accumulate an unbounded number of background requests.
    void QueueSample(Guid id, Usage usage)
    {
        if (samples.Count >= 32) samples.Dequeue();
        samples.Enqueue((id, usage, generation, usage.Stage, Stopwatch.GetTimestamp()));
        if (sampling) return;
        sampling = true;
        _ = Task.Run(DrainSamples);
    }

    void DrainSamples()
    {
        while (true)
        {
            (Guid Id, Usage Usage, int Epoch, string Stage, long Queued) request;
            lock (gate)
            {
                if (!samples.TryDequeue(out request)) { sampling = false; return; }
                if (!granted || request.Epoch != generation || Stopwatch.GetElapsedTime(request.Queued).TotalSeconds > 1)
                    continue;
                // The process measurement starts here. Take a fresh stage label
                // if drawing advanced before the background worker ran.
                request.Stage = request.Usage.Stage;
            }
            try
            {
                var value = machine.Sample();
                lock (gate)
                {
                    if (!granted || generation != request.Epoch || Stopwatch.GetElapsedTime(request.Queued).TotalSeconds > 1) continue;
                    var usage = request.Usage;
                    long ms = (long)Stopwatch.GetElapsedTime(usage.Start).TotalMilliseconds;
                    usage.Baseline ??= value.Resident;
                    if (value.Resident > usage.Peak)
                    {
                        usage.Peak = value.Resident;
                        usage.PeakMs = ms;
                        usage.PeakStage = request.Stage;
                    }
                    Emit(request.Id, "usage", new Reading(ms, request.Stage, value, usage.Baseline.Value,
                        usage.Peak, usage.PeakMs, usage.PeakStage));
                }
            }
            catch { }
        }
    }

    public void Suspend(Guid id)
    {
        lock (gate) if (active.TryGetValue(id, out var usage)) usage.Stage = "waiting for confirmation";
    }

    public void Begin(Guid id)
    {
        lock (gate) active[id] = new();
    }

    public void Stage(Guid id, string stage)
    {
        lock (gate)
        {
            if (!active.TryGetValue(id, out var usage)) return;
            usage.Stage = stage;
            if (granted) QueueSample(id, usage);
        }
    }

    public void Finish(Guid id)
    {
        lock (gate)
            if (active.Remove(id, out var usage) && granted)
            {
                usage.Stage = "termination";
                QueueSample(id, usage);
            }
    }

    public void Observe(Guid id, Pressure pressure)
    {
        lock (gate) if (granted && active.ContainsKey(id)) Emit(id, "pressure", new Observation(pressure.Load, pressure.Threshold, pressure.Headroom));
    }

    // Decode only our typed records. Unknown properties and unrelated log text
    // never become report content.
    public string Report(Guid id, Guid session)
    {
        lock (gate)
        {
            if (!granted || logPath() is not { } log) return "";
            PcSnapshot? pc = null;
            Reading? last = null;
            Observation? pressure = null;
            try
            {
                foreach (var path in Directory.EnumerateFiles(Path.GetDirectoryName(log)!, "PawPrints_*.log")
                    .OrderByDescending(File.GetLastWriteTimeUtc).Take(6).Reverse())
                {
                    if (new FileInfo(path).Length > 530000) continue;
                    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var reader = new StreamReader(stream);
                    while (reader.ReadLine() is { } line)
                    {
                        if (line.Length > 4500) continue;
                        var fields = line.Split(' ', 6);
                        if (fields.Length != 6 || !Guid.TryParseExact(fields[4], "N", out var epoch) || epoch != grantId || !fields[1].StartsWith("tid=") || !Guid.TryParseExact(fields[3], "N", out var key)) continue;
                        if (key == session && fields[2] == "optional.pc") pc = JsonSerializer.Deserialize<PcSnapshot>(fields[5]);
                        if (key == id && fields[2] == "optional.usage") last = JsonSerializer.Deserialize<Reading>(fields[5]);
                        if (key == id && fields[2] == "optional.pressure") pressure = JsonSerializer.Deserialize<Observation>(fields[5]);
                    }
                }
            }
            catch { }
            string result = pc == null ? "PC snapshot unavailable." :
                $"OS {DrawingIncidents.Clean(pc.OS)} ({DrawingIncidents.Clean(pc.Architecture)})   CPU {DrawingIncidents.Clean(pc.CPU)} ({pc.LogicalCores} logical cores available to KSA)\nInstalled RAM bytes: {pc.InstalledBytes?.ToString() ?? "unavailable"}   GPU: {DrawingIncidents.Clean(pc.GPU)}   Dedicated VRAM bytes: {pc.DedicatedVideoBytes?.ToString() ?? "unavailable or shared"}";
            if (last?.Sample != null) result += $"\nKSA process (includes other mods), OS resident bytes: baseline {last.Baseline}, peak sampled {last.Peak} at {last.PeakMs} ms ({DrawingIncidents.Clean(last.PeakStage)}), last {last.Sample.Resident} at {last.Sample.Utc:u}. Managed heap (GC.GetTotalMemory): {last.Sample.Managed}. Private committed bytes: {last.Sample.Private?.ToString() ?? "unavailable"}.";
            if (pressure != null) result += $"\nLatest GC observation, bytes: system load {pressure.Load}, high-memory threshold {pressure.Threshold}, derived headroom {pressure.Headroom?.ToString() ?? "unknown"}.";
            if (last == null) result += "\nRecorded usage unavailable or expired.";
            return result;
        }
    }
}
