using System.Numerics;
namespace Blueprint.Rendering;

sealed record PoseTrack(uint Node, int Depth, uint[] Descendants, Matrix4x4[] Deltas);
sealed record GimbalAngles(float Y, float Z);
sealed record GimbalPose(float LimitY, float LimitZ, bool Circular, GimbalAngles Captured,
    Matrix4x4 FromCaptured, Matrix4x4 ToWorld)
{
    public Matrix4x4 HelmFrame { get; init; } = Matrix4x4.Identity;
    public GimbalPose InHelmFrame() => this with { ToWorld = HelmFrame };

    public GimbalAngles Limit(GimbalAngles angles)
    {
        float y = Math.Clamp(angles.Y, -LimitY, LimitY), z = Math.Clamp(angles.Z, -LimitZ, LimitZ);
        float radius = Circular ? new Vector2(LimitY > 0 ? y / LimitY : 0, LimitZ > 0 ? z / LimitZ : 0).Length() : 0;
        return radius > 1 ? new(y / radius, z / radius) : new(y, z);
    }

    // Pad coordinates have +Y to the right and +Z up. For two independent
    // axes the rim follows the square's boundary, including its four corners.
    public GimbalAngles FromPad(Vector2 point)
    {
        if (LimitY == 0) point.X = 0;
        if (LimitZ == 0) point.Y = 0;
        float radius = point.Length();
        if (radius > 1) point /= radius;
        if (!Circular && LimitY > 0 && LimitZ > 0 && radius > 0)
            point *= Math.Min(radius, 1) / Math.Max(Math.Abs(point.X), Math.Abs(point.Y));
        return Limit(new(point.X * LimitY, point.Y * LimitZ));
    }

    public Vector2 ToPad(GimbalAngles angles)
    {
        var a = Limit(angles);
        var point = new Vector2(LimitY > 0 ? a.Y / LimitY : 0, LimitZ > 0 ? a.Z / LimitZ : 0);
        if (!Circular && LimitY > 0 && LimitZ > 0 && point != Vector2.Zero)
            point *= Math.Max(Math.Abs(point.X), Math.Abs(point.Y)) / point.Length();
        return point;
    }

    public GimbalAngles Follow(GimbalPose main, GimbalAngles command)
    {
        var normalized = new Vector3(main.LimitY > 0 ? command.Y / main.LimitY : 0,
            main.LimitZ > 0 ? command.Z / main.LimitZ : 0, 0);
        if (Matrix4x4.Decompose(main.ToWorld, out _, out var sourceRotation, out _) &&
            Matrix4x4.Decompose(ToWorld, out _, out var targetRotation, out _))
            normalized = Vector3.Transform(Vector3.Transform(normalized, sourceRotation), Quaternion.Inverse(targetRotation));
        return Limit(new(normalized.X * LimitY, normalized.Y * LimitZ));
    }

    public Matrix4x4 Delta(GimbalAngles requested)
    {
        var angle = Limit(requested);
        // Native Y and Z correspond to print X and Y. KSA applies Y first.
        return FromCaptured * Matrix4x4.CreateRotationX(angle.Y * MathF.PI / 180)
            * Matrix4x4.CreateRotationY(angle.Z * MathF.PI / 180) * ToWorld;
    }
}
sealed record PoseControl(uint Part, string Key, string Name, bool DeployRetract, int CapturedPercent, PoseTrack[] Tracks, uint[]? SymmetryParts = null)
{
    public GimbalPose? Gimbal { get; init; }
    public uint? Driver { get; init; }
    public uint[] PeerOwners { get; init; } = [];
    public uint? Owner { get; init; }
}
// View -1 is shared by all main views and details; a view ID overrides it.
sealed record PartPose(uint Part, string Key, int View, int Percent)
{
    public GimbalAngles? Angles { get; init; }
}
sealed record PoseSource(AssemblyCapture Assembly, PoseControl[] Controls, int ExteriorCount, LabelPart[] Parts, IReadOnlyDictionary<string, Texture> Maps, PerformanceData? Performance = null)
{
    public long DetachedGeometryBytes { get; init; }
}

static class PartPoses
{

    public static int? Value(PartPose[] poses, PoseControl control, int view) => Setting(poses, control, view)?.Percent;

    public static PartPose[] InheritSourceView(PartPose[] poses, int parent, int detail) =>
        [.. poses.Where(p => p.View == parent).Select(p => p with { View = detail }), .. poses];

    public static PartPose? Setting(PartPose[] poses, PoseControl control, int view) =>
        poses.LastOrDefault(p => p.Part == control.Part && p.Key == control.Key && p.View == view)
        ?? poses.LastOrDefault(p => p.Part == control.Part && p.Key == control.Key && p.View == -1);

    public static PartPose[] Set(PartPose[] poses, PoseControl control, int view, int? percent, GimbalAngles? angles = null)
    {
        var kept = poses.Where(p => p.Part != control.Part || p.Key != control.Key || (view != -1 && p.View != view)).ToArray();
        return percent is { } value ? [.. kept, new PartPose(control.Part, control.Key, view, Math.Clamp(value, -1, 100))
            { Angles = angles == null ? null : control.Gimbal?.Limit(angles) }] : kept;
    }

    public static PoseControl[] Linked(PoseSource source, PoseControl control, bool symmetry) => control.Driver.HasValue
        ? source.Controls.Where(c => c.Driver == control.Driver || symmetry && c.Driver.HasValue &&
            c.Owner is { } owner && control.PeerOwners.Contains(owner) &&
            source.Controls.Any(main => main.Part == c.Driver && main.Key == control.Key && main.Driver == main.Part)).ToArray()
        : symmetry ? source.Controls.Where(c => c.Key == control.Key && (c.Part == control.Part || (control.SymmetryParts ?? []).Contains(c.Part))).ToArray() : [control];

    public static PartPose[] SetLinked(PoseSource source, PartPose[] poses, PoseControl control, int view, int? percent, bool symmetry)
    {
        foreach (var c in Linked(source, control, symmetry))
            poses = Set(poses, c, view, percent);
        return poses;
    }

    public static void Validate(PoseSource source, PartPose[] poses, IEnumerable<int> views)
    {
        var available = views.ToHashSet();
        foreach (var p in poses)
            if (p.Percent is < -1 or > 100 || p.View != -1 && !available.Contains(p.View) || !source.Controls.Any(c => c.Part == p.Part && c.Key == p.Key &&
                (p.Angles == null ? c.Gimbal == null || p.Percent == -1 : c.Gimbal != null && p.Percent >= 0 && float.IsFinite(p.Angles.Y) && float.IsFinite(p.Angles.Z))))
                throw new InvalidOperationException("A posed part or view is no longer available. Restore it or reset its pose before generating. The previous print is unchanged.");
    }

    public static AssemblyCapture Apply(PoseSource source, PartPose[] poses, int view)
    {
        var transforms = new Dictionary<uint, Matrix4x4>();
        // Children first: each captured world-space delta is then carried by
        // the parent's delta. No live KSA transforms or states are written.
        foreach (var item in source.Controls.Select(c => (Control: c, Percent: Value(poses, c, view))).Where(x => x.Percent is >= 0)
            .SelectMany(x => x.Control.Tracks.Select(t => (Track: t, Percent: x.Percent!.Value))).OrderByDescending(x => x.Track.Depth))
            foreach (uint node in item.Track.Descendants)
                transforms[node] = (transforms.TryGetValue(node, out var previous) ? previous : Matrix4x4.Identity) * item.Track.Deltas[item.Percent];
        var gimbals = new Dictionary<uint, Matrix4x4>();
        foreach (var c in source.Controls)
            if (c.Gimbal is { } gimbal && Setting(poses, c, view)?.Angles is { } angles)
                gimbals[c.Part] = gimbal.Delta(angles);
        if (transforms.Count == 0 && gimbals.Count == 0)
            return source.Assembly;
        var a = source.Assembly;
        foreach (var mesh in a.Geometry.Meshes.Where(m => m.ConnectedParts.Length > 1))
        {
            var movements = mesh.ConnectedParts.Select(id => transforms.GetValueOrDefault(id, Matrix4x4.Identity)).ToArray();
            if (movements.Skip(1).Any(m => m != movements[0]))
                throw new InvalidOperationException("A fuel hose connects parts with different print poses. Reset those poses, or pose the craft in the editor and generate again. The previous print is unchanged.");
        }
        var meshes = a.Geometry.Meshes.Select((m, i) =>
        {
            bool animated = transforms.TryGetValue(a.MeshNodes[i], out var matrix);
            if (m.GimbalNode is { } node && gimbals.TryGetValue(node, out var rotation))
                return m.ApplyPose(animated ? rotation * matrix : rotation);
            return animated ? m.ApplyPose(matrix) : m;
        }).ToArray();
        var nodes = a.Nodes.Select(n =>
        {
            if (n.Pose is not { } p || !transforms.TryGetValue(n.Id, out var matrix))
                return n;
            Vector3 Axis(Vector3 v) => Vector3.Normalize(Vector3.TransformNormal(v, matrix));
            return n with
            {
                Pose = new(Vector3.Transform(p.Origin, matrix), Axis(p.X), Axis(p.Y), Axis(p.Z))
            };
        }).ToArray();
        return a with
        {
            Geometry = new(meshes),
            Nodes = nodes,
            PosedMounts = a.Mounts?.ToDictionary(p => p.Key, p =>
            {
                var mount = p.Value;
                if (!transforms.TryGetValue(mount.Host, out var matrix)) return mount;
                return mount with
                {
                    Point = Vector3.Transform(mount.Point, matrix),
                    Normal = Vector3.Normalize(Vector3.TransformNormal(mount.Normal, matrix)),
                    Slide = mount.Slide == Vector3.Zero ? Vector3.Zero : Vector3.Normalize(Vector3.TransformNormal(mount.Slide, matrix))
                };
            })
        };
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PoseSource, Capture> exterior = new();
    internal static Capture? CachedExterior(PoseSource source) => exterior.TryGetValue(source, out var capture) ? capture : null;

    public static Capture Exterior(PoseSource source, AssemblyCapture assembly) =>
        ReferenceEquals(source.Assembly, assembly)
            ? exterior.GetValue(source, s => Slice(s.Assembly, s.ExteriorCount))
            : Slice(assembly, source.ExteriorCount);

    static Capture Slice(AssemblyCapture assembly, int count) => count == assembly.Geometry.Meshes.Length
        ? assembly.Geometry : new(assembly.Geometry.Meshes.Take(count).ToArray());
}

static class PosePainting
{

    public static Sheet RenderMain(PoseSource source, string title, PrintOptions options, string[] warnings, PartPose[] poses, CancellationToken token, bool composeAnnotations = true, Sheet? previous = null, PreparedView? preparedView = null, bool deferPreview = false)
    {
        var unposed = PartPoses.Exterior(source, source.Assembly);
        Dictionary<int, Capture>? captures = null;
        Capture fit = unposed;
        if (poses.Length != 0)
        {
            var ids = options.Drawing?.Views.Select(v => v.Id) ?? SheetLayout.Plan(unposed, options).Select(v => v.Id);
            captures = ids.ToDictionary(id => id, id => PartPoses.Exterior(source, PartPoses.Apply(source, poses, id)));
            // Fit to all selected poses; render only the assigned pose in each view.
            if (captures.Count != 0)
                fit = new(captures.Values.SelectMany(c => c.Meshes).ToArray());
        }
        // Scope reuse to the accepted snapshot. New captures and pose changes
        // go through the ordinary render path.
        var reusable = options.FreeLayout && previous is { Options.FreeLayout: true, Scene: { } old } &&
            ReferenceEquals(previous.PoseSource, source) && old.Poses.SequenceEqual(poses) ? previous : null;
        if (poses.Length != 0 || !ReferenceEquals(preparedView?.Source, source) || !options.FreeLayout)
            preparedView = null;
        var result = SheetLayout.Render(unposed, source.Maps, title, source.Parts, options, warnings, token, _ => { }, captures, fit, composeAnnotations, reusable, preparedView, deferPreview);
        result.Scene!.MeshNodes = source.Assembly.MeshNodes;
        return result with
        {
            PoseSource = source,
            DetailSource = new(source.Assembly, source.Maps),
            Scene = result.Scene.WithPoses(poses).WithPerformance(source.Performance)
        };
    }

    public static Sheet Rebuild(Sheet previous, PartPose[] poses, CancellationToken token, bool history = false)
    {
        var source = previous.PoseSource ?? throw new InvalidOperationException("Generate PawPrint to capture part animations first.");
        PartPoses.Validate(source, poses, (previous.Scene!.Drawing?.Views.Select(v => v.Id) ?? previous.Scene.Views.Where(v => v.Id < 1000).Select(v => v.Id)).Concat(previous.Details.Select(d => d.ViewId)));
        var main = RenderMain(source, previous.Title, previous.Options with
        {
            Drawing = previous.Scene.Drawing
        }, previous.Warnings, poses, token, composeAnnotations: false);
        var result = CompositionRegeneration.Rebuild(main, previous with
        {
            Scene = previous.Scene.WithoutDetailCache()
        }, token, history);
        return result with
        {
            RegeneratedBase = null,
            PoseMain = main,
            Notice = "Print updated. Ctrl+Z undoes the change; the craft in KSA is unchanged."
        };
    }
}
