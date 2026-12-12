using System.Numerics;

namespace Blueprint.Rendering;

readonly record struct SourceCircleMark(Vector2 Center, float Radius, int FontSize = ViewCaption.DefaultSize)
{
    static readonly Vector2 direction = Vector2.Normalize(new(1, -1));
    public Vector2 Rim => Center + Radius * direction;
    public Box Letter => new((int)Rim.X + 24, (int)Rim.Y - 22 - FontSize, NativeText.MonoWidth(FontSize), FontSize + 4);
    public void PrintLetter(Canvas canvas, int id, int x, int y) =>
        canvas.Text(((char)('A' + id - 1)).ToString(), x, y, FontSize, 1);
    public float DragRadius(Vector2 press, Vector2 point) =>
        Math.Max(Math.Min(4, Radius), Radius + Vector2.Distance(point, Center) - Vector2.Distance(press, Center));

    // Emit only the pixels of the annulus, even for a large or partly off-page circle.
    public IEnumerable<(int Y, int Left, int Right)> KnockoutSpans(int width, int height)
    {
        if (!(Radius > 0) || !float.IsFinite(Radius + Center.X + Center.Y)) yield break;
        double gap = Math.Min(5, Radius * .35);
        double outer = Radius + gap, inner = Radius - gap;
        int Clip(double value, int limit) => (int)Math.Clamp(Math.Ceiling(value - .5), 0, limit);
        int bottom = Clip(Center.Y + outer, height);
        for (int y = Clip(Center.Y - outer, height); y < bottom; y++)
        {
            double dy = y + .5 - Center.Y;
            double dx = Math.Sqrt(Math.Max(0, outer * outer - dy * dy));
            int left = Clip(Center.X - dx, width), right = Clip(Center.X + dx, width);
            if (left >= right) continue;
            if (Math.Abs(dy) >= inner) { yield return (y, left, right); continue; }
            dx = Math.Sqrt(inner * inner - dy * dy);
            int a = Clip(Center.X - dx, width), b = Clip(Center.X + dx, width);
            if (left < a) yield return (y, left, a);
            if (b < right) yield return (y, b, right);
        }
    }

    public void PaintBoundary(Canvas canvas, SheetPaper paper)
    {
        foreach (var (y, left, right) in KnockoutSpans(paper.Width, paper.Height))
        {
            var row = paper.AtRow(y);
            for (int x = left; x < right; x++)
            {
                canvas.Color(x, y, Vector3.Clamp(row.At(x), Vector3.Zero, new(255)), 1);
                float distance = Vector2.Distance(Center, new(x + .5f, y + .5f));
                canvas.Ink(x, y, Math.Clamp(1.4f - Math.Abs(distance - Radius), 0, 1));
            }
        }
    }
}

// Store the feature in craft coordinates and its radius in metres. Page
// movement and parent scale changes can then project the same source circle.
sealed record CircularDetail(int Parent, Vector3 Center, float Radius)
{
    public bool HideBorder { get; init; }
    public Vector3? SourceNormal { get; init; }

    public int TileSide(float scale)
    {
        float diameter = MathF.Ceiling(2 * Radius * scale);
        if (!float.IsFinite(diameter) || diameter < 1 || diameter > 8192 - ExplodedPainting.CaptionSpace - 2)
            throw new InvalidOperationException("Reduce the circular detail scale to fit the render tile budget.");
        return Math.Max(40, (int)diameter + 2);
    }

    public static Vector3 Unproject(ViewRegion view, Vector2 point)
    {
        var frame = view.Frame!;
        var offset = (point - view.Bounds.Center) / frame.Scale;
        return frame.Center + frame.Right * offset.X - frame.Up * offset.Y;
    }

    public SourceCircleMark SourceMark(ViewRegion view, int fontSize)
    {
        var f = view.Frame!;
        var delta = Center - f.Center;
        var center = view.Bounds.Center + f.Scale * new Vector2(Vector3.Dot(delta, f.Right), -Vector3.Dot(delta, f.Up));
        return new(center, Radius * f.Scale, fontSize);
    }

    public CircularDetail MoveSource(ProjectionFrame parent, Vector2 offset) => this with
    {
        Center = Center + (parent.Right * offset.X - parent.Up * offset.Y) / parent.Scale,
        SourceNormal = null
    };

    // A click fixes two coordinates. Recover its third coordinate on the visible
    // triangle so a change of viewing direction still projects the selected feature.
    internal CircularDetail Anchor(ProjectionFrame parent, Mesh? mesh, CancellationToken token)
    {
        float depth = float.NegativeInfinity;
        if (mesh != null)
        {
            var dir = parent.Toward;
            var vertices = mesh.WorldVertices().ToArray();
            for (int i = 0; i < mesh.Indices.Length; i += 3)
            {
                if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
                var a = vertices[mesh.Indices[i]];
                var ab = vertices[mesh.Indices[i + 1]] - a;
                var ac = vertices[mesh.Indices[i + 2]] - a;
                var cross = Vector3.Cross(dir, ac);
                float det = Vector3.Dot(ab, cross);
                if (Math.Abs(det) < 1e-10f) continue;
                var from = Center - a;
                float u = Vector3.Dot(from, cross) / det;
                var second = Vector3.Cross(from, ab);
                float v = Vector3.Dot(dir, second) / det;
                if (u >= -.00001f && v >= -.00001f && u + v <= 1.00001f)
                    depth = Math.Max(depth, Vector3.Dot(ac, second) / det);
            }
        }
        return this with { Center = float.IsFinite(depth) ? Center + parent.Toward * depth : Center, SourceNormal = parent.Toward };
    }

    public CircularDetail FollowFront(RenderScene before, RenderScene after)
    {
        if (Parent >= 1000 || before.Views.FirstOrDefault(v => v.Id == Parent)?.Frame is not { } old) return this;
        var normal = SourceNormal ?? old.Toward;
        var candidates = after.Views.Where(v => v.Id < 1000 && v.Frame is { } f && Vector3.Dot(normal, f.Toward) > .99999f).ToArray();
        return candidates.Length == 1 ? this with { Parent = candidates[0].Id } : this;
    }

    public ExplodedDetail ResizeSource(RenderedDetail inset, float radius, PrintOptions options)
    {
        var lens = this with { Radius = radius };
        int side = lens.TileSide(inset.Frame.Scale);
        RenderMemory.RequireTilePixels((long)side * side, (long)options.Page.Width * options.Page.Height);
        var box = inset.Definition.Bounds;
        var bounds = new Box(box.X + (inset.Frame.Width - side) / 2f, box.Y + (inset.Frame.Height - side) / 2f,
            side + 24, side + ExplodedPainting.CaptionSpace);
        CanvasBounds.Require(bounds);
        return inset.Definition with { Magnification = lens, Bounds = bounds };
    }

    public void Mark(Canvas canvas, ViewRegion view, int id, SheetPaper paper, int fontSize)
    {
        var mark = SourceMark(view, fontSize);
        mark.PaintBoundary(canvas, paper);
        var start = mark.Rim;
        canvas.Line((int)start.X, (int)start.Y, (int)start.X + 22, (int)start.Y - 22, 1);
        mark.PrintLetter(canvas, id, (int)mark.Letter.X, (int)mark.Letter.Y);
    }

    public RenderedDetail Render(Sheet main, ViewRegion parent, RenderedDetail? explodedParent, ExplodedDetail definition, CancellationToken token, long remaining)
    {
        var source = main.PoseSource ?? throw new InvalidOperationException("Refresh the craft before placing a detail.");
        var frame = parent.Frame ?? throw new InvalidDataException("Missing source projection.");
        var ratio = definition.Sizing?.Ratio ?? throw new InvalidDataException("Missing detail scale.");
        float scale = PrintScale.Density(main.Options) / ratio;
        int side = TileSide(scale);
        if (!float.IsFinite(Center.LengthSquared()) || (long)side * side > (long)main.PixelWidth * main.PixelHeight)
            throw new InvalidDataException("The circular detail exceeds the render tile budget or has an invalid radius.");
        RenderMemory.RequireTilePixels((long)side * side, remaining);
        var bounds = new Box(definition.Bounds.Center.X - (side + 24) / 2f, definition.Bounds.Y,
            side + 24, side + ExplodedPainting.CaptionSpace);
        CanvasBounds.Require(bounds);
        var poses = PartPoses.InheritSourceView(main.Scene!.Poses, Parent, definition.ViewId);
        var posed = PartPoses.Apply(source, poses, definition.ViewId);
        Capture capture;
        int[] indices;
        uint[] groups;
        if (explodedParent != null)
        {
            var original = explodedParent.Definition;
            var geometry = ExplodedGeometry.Build(posed, original);
            if (main.Options.FreeLayout && explodedParent.Sizing != null)
                geometry = DetailPartSizing.Free(geometry, explodedParent.Sizing, original.View, main.Options).Geometry;
            capture = geometry.Capture;
            indices = geometry.OriginalMeshes;
            groups = geometry.GroupNodes;
        }
        else
        {
            capture = PartPoses.Exterior(source, posed);
            indices = Enumerable.Range(0, capture.Meshes.Length).ToArray();
            groups = posed.MeshNodes.Take(capture.Meshes.Length).ToArray();
        }
        var lens = this;
        if (SourceNormal == null)
        {
            var point = SourceMark(parent, 0).Center;
            int mesh = -1;
            if (explodedParent != null)
            {
                int x = (int)MathF.Floor(point.X - parent.Bounds.X), y = (int)MathF.Floor(point.Y - parent.Bounds.Y);
                var tile = explodedParent.Pixels;
                if ((uint)x < (uint)tile.Width && (uint)y < (uint)tile.Height) mesh = tile.MeshOwners[y * tile.Width + x];
            }
            else mesh = main.Scene.PickSurface(Parent, point)?.Mesh ?? -1;
            lens = Anchor(frame, (uint)mesh < (uint)capture.Meshes.Length ? capture.Meshes[mesh] : null, token);
        }
        var camera = new ProjectionFrame(side, side, scale, lens.Center, frame.Right, frame.Up, frame.Toward) { ContentExtent = new(2 * Radius * scale) };
        var pixels = DetailSampling.Render(NormalLinework.Prepare(capture, token), source.Maps, main.Title, explodedParent?.Definition.View ?? parent.CameraView, camera, token);
        float r = Radius * scale;
        for (int y = 0; y < side; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x < side; x++)
            {
                float dx = x + .5f - side / 2f, dy = y + .5f - side / 2f;
                float distance = MathF.Sqrt(dx * dx + dy * dy);
                int index = y * side + x;
                if (distance > r) { pixels.Ink[index] = 0; pixels.MeshOwners[index] = -1; }
                if (!HideBorder && Math.Abs(distance - r) < 1)
                    pixels.Ink[index] = Math.Max(pixels.Ink[index], (byte)((1 - Math.Abs(distance - r)) * 255));
            }
        }
        var sizing = new DetailSizing(ratio, scale, lens.Center, side, side);
        var result = definition with { Magnification = lens, View = parent.CameraView, Bounds = bounds, Camera = camera, Sizing = sizing };
        return new(result, camera, indices, groups, pixels) { Sizing = sizing };
    }
}
