using System.Numerics;
using System.Runtime.CompilerServices;
namespace Blueprint.Rendering;

// Captures own immutable detached mesh data. A new pose or capture gets independent measurements.
sealed class CaptureMeasurements
{
    static readonly ConditionalWeakTable<Capture, CaptureMeasurements> measurements = new();
    readonly Dictionary<(Vector3 Right, Vector3 Up), (Vector2 Span, Vector2 Half)> projections = new();
    public Vector3 Min { get; }
    public Vector3 Max { get; }
    public Vector3 Center => (Min + Max) * .5f;
    public static CaptureMeasurements For(Capture capture, CancellationToken token = default) =>
        measurements.GetValue(capture, c => new(c, token));

    CaptureMeasurements(Capture capture, CancellationToken token)
    {
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        foreach (var mesh in capture.Meshes)
        {
            token.ThrowIfCancellationRequested();
            foreach (var p in mesh.WorldVertices())
            {
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
        }
        if (float.IsPositiveInfinity(min.X)) throw new InvalidOperationException("No geometry available for a view.");
        Min = min;
        Max = max;
    }

    public (Vector2 Span, Vector2 Half) Project(Capture capture, Vector3 right, Vector3 up, CancellationToken token = default)
    {
        lock (projections)
        {
            if (projections.TryGetValue((right, up), out var saved)) return saved;
            var min = new Vector2(float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity);
            var half = Vector2.Zero;
            var center = Center;
            foreach (var mesh in capture.Meshes)
            {
                token.ThrowIfCancellationRequested();
                foreach (var p in mesh.WorldVertices())
                {
                    var point = new Vector2(Vector3.Dot(p, right), Vector3.Dot(p, up));
                    min = Vector2.Min(min, point);
                    max = Vector2.Max(max, point);
                    var d = p - center;
                    half = Vector2.Max(half, Vector2.Abs(new(Vector3.Dot(d, right), Vector3.Dot(d, up))));
                }
            }
            if (projections.Count >= 32) projections.Clear();
            return projections[(right, up)] = (max - min, half);
        }
    }
}
