namespace Blueprint.Rendering;

enum AdmissionKind { Allowed, HardLimit, Headroom }

sealed record MemoryAdmission(string Operation, string Stage, AdmissionKind Kind, string Reason, long Additional,
    long Retained, long Total, long? Headroom, long? ResourceUsed = null, long? ResourceLimit = null)
{
    public long Shortfall => Headroom.HasValue ? Math.Max(0, Additional - Headroom.Value) : Math.Max(0, Total - DrawingMemory.UnknownPressureThreshold);
    public static string Size(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.##} GiB" :
        $"{bytes / (double)(1L << 20):0.##} MiB";
}

sealed class MemoryRefusal(MemoryAdmission decision, string? message = null) : InvalidOperationException(message ??
    (decision.Headroom.HasValue ? "This drawing may need more memory than is available." :
    "PawPrints could not check available memory for this large drawing."))
{
    public MemoryAdmission Decision { get; } = decision;
}

readonly record struct Pressure(long Load, long Threshold)
{
    public long? Headroom => Load > 0 && Threshold > 0 ? Math.Max(0, Math.Max(0, Threshold - Load) - (128L << 20)) : null;
    public static Pressure Read()
    {
        var gc = GC.GetGCMemoryInfo();
        return new(gc.MemoryLoadBytes, gc.HighMemoryLoadThresholdBytes);
    }
}

sealed record DrawingMemory(string Operation, long ApprovedAdditional = -1,
    long ApprovedShortfall = -1, bool ApprovedUnknown = false, Func<Pressure>? Observe = null)
{
    static readonly AsyncLocal<DrawingMemory?> context = new();
    static readonly DrawingMemory fallback = new("drawing");
    public static DrawingMemory Current => context.Value ?? fallback;
    internal const long UnknownPressureThreshold = 2L << 30;

    public T Run<T>(Func<T> work)
    {
        var previous = context.Value;
        context.Value = this;
        try { return work(); }
        finally { context.Value = previous; }
    }

    public MemoryAdmission Evaluate(string stage, long additional, long retained, Pressure pressure)
    {
        long total = checked(additional + retained);
        ArgumentOutOfRangeException.ThrowIfNegative(additional);
        ArgumentOutOfRangeException.ThrowIfNegative(retained);
        var amount = pressure.Headroom;
        bool warn = amount.HasValue ? additional > amount.Value : total > UnknownPressureThreshold;
        return new(Operation, stage, warn ? AdmissionKind.Headroom : AdmissionKind.Allowed,
            warn ? (amount.HasValue ? "low-headroom" : "unknown-headroom") : "allowed", additional, retained, total, amount);
    }

    public void Require(string stage, long additional, long retained)
    {
        Lifetime.ThrowIfCancellationRequested();
        var pressure = Observe?.Invoke() ?? Pressure.Read();
        var decision = Evaluate(stage, additional, retained, pressure);
        Observer?.Invoke(decision, pressure);
        if (decision.Kind == AdmissionKind.Allowed || (decision.Kind == AdmissionKind.Headroom &&
            (AllowAutomaticMemoryWarning || ApprovedUnknown == (decision.Headroom == null) && additional <= ApprovedAdditional && decision.Shortfall <= ApprovedShortfall))) return;
        throw new MemoryRefusal(decision);
    }

    // Set by the game integration. Portable renderers also run independently.
    public Guid Id { get; init; }
    public bool AllowAutomaticMemoryWarning { get; init; }
    public CancellationToken Lifetime { get; init; }
    public Action<string>? StageChanged { get; init; }
    public Action<string>? StageCompleted { get; init; }
    public Action<long, string, string>? Census { get; init; }
    public Action<MemoryAdmission, Pressure>? Observer { get; init; }
    public MemoryRefusal Hard(string stage, string reason, long used, long limit, string message) =>
        new(new(Operation, stage, AdmissionKind.HardLimit, reason, 0, 0, 0, null, used, limit), message);
}
