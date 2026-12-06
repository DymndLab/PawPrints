namespace Blueprint.Rendering;

// Render jobs run synchronously on individual worker threads. Only immutable
// snapshots cross to the UI, and a cancelled worker owns its old reporter.
sealed class RenderProgress
{
    internal sealed record Snapshot(string Label, float? Fraction);
    [ThreadStatic] static RenderProgress? worker;
    Snapshot latest;
    public RenderProgress(string label) => latest = new(label, null);
    static readonly string[] scanFrames = ["Scanning", "Scanning.", "Scanning..", "Scanning...", "Scanning...."];
    public static string ScanLabel(double seconds) => scanFrames[(int)(seconds * 4 % scanFrames.Length)];

    public Snapshot Latest => Volatile.Read(ref latest);

    public T Run<T>(Func<T> render)
    {
        var previous = worker;
        worker = this;
        try { return render(); }
        finally { worker = previous; }
    }

    public static void Report(string label, float? fraction = null)
    {
        DrawingMemory.Current.StageChanged?.Invoke(label switch { "Encoding PNG" or "Preparing final pixels" or "Preparing preview" or "Analyzing geometry" => label, _ => "drawing views" });
        if (worker is { } active)
            Volatile.Write(ref active.latest, new(label, fraction));
    }
}
