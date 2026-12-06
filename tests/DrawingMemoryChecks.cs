using Blueprint;
using Blueprint.Rendering;
using Blueprint.Storage;
using System.Diagnostics;
using System.Reflection;

static class DrawingMemoryChecks
{
    static Pressure Available(long bytes) => new(1000, 1000 + (128L << 20) + bytes);

    public static void Run(Action<bool, string> check)
    {
        const long needed = 1_428_206_448, available = 1_215_902_188;
        check(Enumerable.Range(0, 6).Select(i => RenderProgress.ScanLabel(i / 4.0)).SequenceEqual(
            new[] { "Scanning", "Scanning.", "Scanning..", "Scanning...", "Scanning....", "Scanning" }),
            "Scan indicator starts at zero, reaches four dots and repeats");
        var pressure = Available(available);
        var normal = new DrawingMemory("capture", Observe: () => pressure);
        var approved = normal with { ApprovedAdditional = needed, ApprovedShortfall = needed - available };
        bool Refused(DrawingMemory policy, long bytes, long retained = 0)
        {
            try { policy.Require("copy", bytes, retained); return false; }
            catch (MemoryRefusal) { return true; }
        }
        check(!Refused(approved, needed) && Refused(normal, needed) && Refused(approved, needed + 1) &&
            !Refused(approved, needed, 1L << 30), "Approval covers an equivalent risk without double-counting the previous sheet");
        pressure = Available(available - 1);
        check(Refused(approved, needed) && !Refused(approved, needed - 1), "Worsening shortfall requires a fresh decision");
        pressure = Available(needed);
        check(!Refused(normal, needed, 42), "Headroom equality passes without double counting retained data");
        check(normal.Evaluate("copy", 1, 1, default).Headroom == null &&
            normal.Evaluate("copy", 1, 0, new(100, 10)).Headroom == 0, "Unknown and exhausted headroom remain distinct");
        var unknown = new DrawingMemory("synthetic", Observe: () => default);
        check(!Refused(unknown with { AllowAutomaticMemoryWarning = true }, 3L << 30) &&
            Refused(unknown, 3L << 30), "Resumed live preview can proceed while ordinary operations still require confirmation");
        check(!Refused(unknown, 2L << 30) && Refused(unknown, (2L << 30) + 1),
            "Large estimates warn when available memory cannot be measured");
        var unknownApproved = unknown with { ApprovedUnknown = true, ApprovedAdditional = (2L << 30) + 1, ApprovedShortfall = 1 };
        check(!Refused(unknownApproved, (2L << 30) + 1) && Refused(unknownApproved, (2L << 30) + 1, 1),
            "Unknown-memory confirmation applies only through the reviewed estimate");
        check(!Refused(new("synthetic", Observe: () => Available(4L << 30)), 3L << 30, 1L << 30),
            "The retired preference ceiling cannot block work with sufficient headroom");
        check(!ReferenceEquals(approved, DrawingMemory.Current) &&
            approved.Run(() => Task.Run(() => DrawingMemory.Current == approved).Result) &&
            DrawingMemory.Current != approved, "Detached workers inherit only the issuing action's budget");
        using var lifetime = new CancellationTokenSource();
        var expired = approved with { Lifetime = lifetime.Token };
        lifetime.Cancel();
        try { expired.Require("copy", 1, 0); check(false, "Expired authority"); }
        catch (OperationCanceledException) { check(true, "A detached task cannot reuse authority after the action is retired"); }
        try { normal.Evaluate("copy", long.MaxValue, 1, default); check(false, "Overflow refused"); }
        catch (OverflowException) { check(true, "Overflow refused"); }

        string directory = Directory.CreateTempSubdirectory("pawprints-incident-check-").FullName;
        try
        {
            string logs = Path.Combine(directory, "logs");
            PrintDiagnostics.Start(logs, "test");
            CheckConsent(logs, check);
            CheckSlowSample(check);
            PrintDiagnostics.Stop();
            var child = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true };
            child.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
            child.ArgumentList.Add("--orphan-drawing");
            child.ArgumentList.Add(directory);
            using var proc = Process.Start(child)!;
            check(proc.WaitForExit(15000) && proc.ExitCode == 19, "Disposable child exited during an operation");
            var incidents = new DrawingIncidents(directory, "test");
            var interrupted = incidents.PendingNotice!;
            check(interrupted.Outcome == "interrupted" && interrupted.Stage == "encode" &&
                !DrawingIncidents.Report(interrupted, false).Contains("SecretCraft"), "Recovered durable stage without craft identifiers");
            string preview = DrawingIncidents.Report(interrupted, false);
            check(interrupted.LastCompletedStage == "Final pixels prepared" && preview.Contains("Last completed stage: Final pixels prepared"),
                "Recovery distinguishes completed pixel preparation from interrupted encoding");
            string destination = Path.Combine(directory, "report.zip");
            DrawingIncidents.SaveReport(destination, preview, false);
            check(ReadReport(destination) == preview, "Saved UTF-8 report matches the selected preview exactly");
            try { DrawingIncidents.SaveReport(destination, "replacement", false); check(false, "Save conflict"); }
            catch (IOException) { check(ReadReport(destination) == preview, "Failed save preserves the previous file for retry"); }
            using (var basicZip = System.IO.Compression.ZipFile.OpenRead(destination))
                check(basicZip.Entries.Count == 1, "A basic ZIP contains only the report");
            string vehicles = Path.Combine(directory, "Vehicles");
            string craft = Directory.CreateDirectory(Path.Combine(vehicles, "Saved craft")).FullName;
            File.WriteAllText(Path.Combine(craft, "vehicle.xml"), "<Vehicle/>");
            File.WriteAllText(Path.Combine(craft, "private.txt"), "unrelated");
            DrawingIncidents.SaveReport(destination, preview, true, vehicles, craft);
            using (var attachment = System.IO.Compression.ZipFile.OpenRead(destination))
            {
                using var reader = new StreamReader(attachment.GetEntry("vehicle.xml")!.Open());
                check(attachment.Entries.Count == 2 && reader.ReadToEnd() == "<Vehicle/>", "Only the selected vehicle XML accompanies the report");
            }
            File.Delete(Path.Combine(craft, "vehicle.xml"));
            try { DrawingIncidents.SaveReport(destination, "replacement", true, vehicles, craft); check(false, "Missing selected craft"); }
            catch (FileNotFoundException) { check(ReadReport(destination) == preview, "Missing attachment leaves the previous ZIP intact"); }
            incidents.Acknowledge(interrupted.Id);
            var waiting = incidents.Begin("export");
            incidents.Update(waiting, r => r with { Outcome = "waiting for confirmation" });
            incidents = new(directory, "test");
            check(incidents.PendingNotice?.Outcome == "ended while awaiting a decision", "Waiting for a player decision survives restart distinctly");
            incidents.Acknowledge(waiting);
            var failed = incidents.Begin("preview");
            incidents.CloseActive("terminating managed exception during operation", new Exception("secret message"));
            incidents.CloseActive("orderly shutdown");
            var observed = incidents.History().Single(r => r.Id == failed);
            check(observed.Outcome.StartsWith("terminating") && !observed.Evidence.Contains("secret"), "Teardown preserves stronger evidence and strips exception messages");
            File.WriteAllText(Path.Combine(directory, Guid.NewGuid().ToString("N") + ".json"), "{");
            incidents = new(directory, "test");
            foreach (var r in incidents.History()) incidents.Acknowledge(r.Id);
            check(new DrawingIncidents(directory, "test").PendingNotice == null, "Corrupt and acknowledged records do not repeatedly prompt");
            for (int i = 0; i < 8; i++) incidents.Update(incidents.Begin("preview"), r => r with { Outcome = "completed" });
            check(incidents.History().Length == 5, "Closed incident history remains bounded");
        }
        finally { PrintDiagnostics.Stop(); Directory.Delete(directory, true); }
    }

    public static void Orphan(string directory)
    {
        var records = new DrawingIncidents(directory, "test");
        records.Update(records.Begin("export"), r => r with { Stage = "encode", LastCompletedStage = "Final pixels prepared", Craft = "SecretCraft" });
        Environment.Exit(19);
    }

    sealed class Spy : IMachineReadings
    {
        public int Samples, Snapshots;
        public readonly ManualResetEventSlim Entered = new(), Release = new(), Returned = new();
        public PcSnapshot Snapshot()
        {
            Interlocked.Increment(ref Snapshots);
            Entered.Set();
            Release.Wait(5000);
            Returned.Set();
            return new("SentinelOS", "test", "test", 2, 123456789, "test", null);
        }
        public ProcessSample Sample() => new(DateTimeOffset.UtcNow, Interlocked.Increment(ref Samples), 222333444, null);
    }

    static string ReadReport(string path)
    {
        using var zip = System.IO.Compression.ZipFile.OpenRead(path);
        using var reader = new StreamReader(zip.GetEntry("report.txt")!.Open());
        return reader.ReadToEnd();
    }

    static string ReadSharedLog(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(file);
        return reader.ReadToEnd();
    }

    static void CheckConsent(string logs, Action<bool, string> check)
    {
        var spy = new Spy();
        var diagnostics = new OperationDiagnostics(spy, PrintDiagnostics.Record, () => PrintDiagnostics.CurrentPath);
        var id = Guid.NewGuid();
        diagnostics.Begin(id);
        diagnostics.Stage(id, "census");
        check(spy.Samples == 0 && spy.Snapshots == 0, "Unasked diagnostics never probe");
        diagnostics.Set(true, Guid.NewGuid());
        check(spy.Entered.Wait(5000), "Opt-in starts a bounded background discovery");
        diagnostics.Stage(id, "copy");
        diagnostics.Observe(id, Available(availableBytes));
        check(SpinWait.SpinUntil(() => diagnostics.Report(id, diagnostics.Session).Contains("222333444"), 5000),
            "Background sampling publishes the requested stage");
        var report = diagnostics.Report(id, diagnostics.Session);
        check(report.Contains("222333444") && report.Contains(availableBytes.ToString()), "Opted-in report shows allowlisted usage and derived headroom");
        var synthetic = new DrawingIncident(id, diagnostics.Session, "synthetic check", "export", DateTimeOffset.UtcNow,
            "encode", "completed") { Primitives = 120, Additional = 2048, Total = 2048, Ceiling = 2L << 30, Craft = "OmitMe", Reason = "allowed", Decision = "proceeded" };
        string reports = Path.Combine("tests", "output", "diagnostic-report-samples");
        Directory.CreateDirectory(reports);
        string basic = DrawingIncidents.Report(synthetic, false) + "Optional PC details omitted.";
        string optedIn = DrawingIncidents.Report(synthetic, false) + report;
        foreach (var (fileName, preview) in new[] { ("basic.zip", basic), ("opted-in.zip", optedIn) })
        {
            string path = Path.GetFullPath(Path.Combine(reports, fileName));
            DrawingIncidents.SaveReport(path, preview, true);
            check(ReadReport(path) == preview && !preview.Contains("OmitMe"), $"Synthetic {fileName} matches its preview and omits identifiers");
        }
        diagnostics.Set(false);
        PrintDiagnostics.BasicSegment();
        spy.Release.Set();
        check(spy.Returned.Wait(5000), "In-flight provider returned after opt-out");
        int samples = spy.Samples;
        diagnostics.Stage(id, "encode");
        diagnostics.Finish(id);
        check(diagnostics.Report(id, diagnostics.Session) == "" && spy.Samples == samples &&
            !ReadSharedLog(PrintDiagnostics.CurrentPath!).Contains("optional."), "Revocation blocks probes, writes and historical optional report fields");
        diagnostics.Set(true, Guid.NewGuid());
        check(!diagnostics.Report(id, diagnostics.Session).Contains("222333444"), "A subsequent grant cannot restore a revoked grant's usage");
        var newId = Guid.NewGuid();
        diagnostics.Begin(newId);
        diagnostics.Stage(newId, "encode");
        check(SpinWait.SpinUntil(() =>
        {
            var fields = diagnostics.Report(newId, diagnostics.Session);
            return fields.Contains("SentinelOS") && fields.Contains("222333444");
        }, 5000), "Fresh consent can record both synthetic PC details and process readings");
        string withSnapshot = DrawingIncidents.Report(synthetic with { Id = newId }, false) + diagnostics.Report(newId, diagnostics.Session);
        string optedFile = Path.GetFullPath(Path.Combine(reports, "opted-in.zip"));
        DrawingIncidents.SaveReport(optedFile, withSnapshot, true);
        check(ReadReport(optedFile) == withSnapshot && !withSnapshot.Contains("OmitMe"), "Saved report includes the selected PC fields and omits the craft name");
        diagnostics.Finish(newId);
        diagnostics.Set(false);
        check(!Directory.EnumerateFiles(logs).Select(ReadSharedLog).Any(s => s.Contains("secret message")), "Saved records omit raw exception messages");
    }

    sealed class SlowProcessCounter : IMachineReadings
    {
        public readonly ManualResetEventSlim Entered = new(), Release = new(), Returned = new();
        public PcSnapshot Snapshot() => new("Synthetic", "test", "test", 1, null, "test", null);
        public ProcessSample Sample()
        {
            Entered.Set();
            Release.Wait(5000);
            Returned.Set();
            return new(DateTimeOffset.UtcNow, 777888999, 123, null);
        }
    }

    static void CheckSlowSample(Action<bool, string> check)
    {
        var counter = new SlowProcessCounter();
        var log = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var diagnostics = new OperationDiagnostics(counter, log.Enqueue, () => null);
        var id = Guid.NewGuid();
        diagnostics.Set(true, Guid.NewGuid());
        diagnostics.Begin(id);
        var enter = Task.Run(() => diagnostics.Stage(id, "test copy"));
        check(counter.Entered.Wait(5000) && enter.Wait(1000), "Slow OS measurement does not hold the editor at a stage boundary");
        var revoke = Task.Run(() => diagnostics.Set(false));
        check(revoke.Wait(1000), "Consent can be revoked while a process counter is blocked");
        counter.Release.Set();
        check(counter.Returned.Wait(5000), "Revoked process counter returned");
        diagnostics.Finish(id);
        check(!log.Any(line => line.Contains("777888999")), "Revoked in-flight OS measurement never appears in output");
    }

    const long availableBytes = 12345678;
}
