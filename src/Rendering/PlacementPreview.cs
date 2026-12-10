using System.Numerics;
namespace Blueprint.Rendering;

sealed record PlacementPreview(int Width, int Height, byte[] Rgba, Box Bounds, Vector2? CaptionAnchor = null, CurvatureLines? DraftCurvature = null, float? PlacementRatio = null, PoseSource? DraftSource = null);
// The placement overlay adds caption and tint separately. Only the original
// monochrome pixels and mesh ownership can be adopted by the accepted sheet.
sealed record PreparedView(PoseSource Source, ViewRegion Region, ViewPixels Tile, CurvatureLines? Curvature)
{
    public long RetainedBytes(CurvatureLines? retained) => Tile.Ink.LongLength + 4L * Tile.MeshOwners.LongLength +
        (ReferenceEquals(retained, Curvature) ? 0 : Curvature?.EstimatedRetainedBytes ?? 0);

    public bool Matches(ViewRegion view) => Region.Id == view.Id && Region.CameraView == view.CameraView && Region.Frame == view.Frame;
}

static class PlacementPreviews
{
    // ImGui packs RGBA with red in the low byte.
    public static uint ViewColor(int theme) => theme is 1 or 2 ? 0xFFB55D14u : 0xFF44DDFFu;

    public static byte[] TintView(byte[] maskRgb, int theme)
    {
        uint color = ViewColor(theme);
        var rgba = new byte[checked(maskRgb.Length / 3 * 4)];
        for (int i = 0, j = 0; i < rgba.Length; i += 4, j += 3)
        {
            rgba[i] = (byte)color;
            rgba[i + 1] = (byte)(color >> 8);
            rgba[i + 2] = (byte)(color >> 16);
            rgba[i + 3] = maskRgb[j];
        }
        return rgba;
    }

    public static PlacementPreview View(PoseSource source, DrawingView view, float ratio, PrintOptions options, PartPose[] poses, CancellationToken token, CurvatureLines? unposedCurvature = null, Action<PreparedView>? prepared = null)
    {
        var capture = PartPoses.Exterior(source, PartPoses.Apply(source, poses, view.Id));
        var region = DrawingPlacements.Plan(capture, options, new(ratio, [view with { Parent = null }]))[0];
        var frame = region.Frame!;
        var renderer = new BlueprintRenderer(capture, source.Maps, "Placement", view.Camera, token, frame,
            sharedCurvature: poses.Length == 0 ? unposedCurvature : null);
        var tile = renderer.RenderView(_ => { });
        float textWidth = region.Name.Length * NativeText.MonoWidth(options.ViewCaptionFont) + 6;
        int pad = options.Captions ? Math.Max(0, (int)MathF.Ceiling((textWidth - tile.Width) / 2)) : 0;
        int h = tile.Height + (options.Captions ? ViewCaption.Band : 0), w = tile.Width + 2 * pad;
        var canvas = new Canvas(new byte[w * h * 3], w, h, new(255));
        for (int y = 0; y < tile.Height; y++)
            for (int x = 0; x < tile.Width; x++)
                canvas.Ink(x + pad, y, tile.Ink[y * tile.Width + x] / 255f);
        Vector2? captionAnchor = null;
        if (options.Captions)
        {
            int left = w, top = tile.Height, right = -1, bottom = -1;
            for (int y = 0; y < tile.Height; y++)
                for (int x = 0; x < tile.Width; x++)
                    if (tile.MeshOwners[y * tile.Width + x] >= 0)
                    {
                        left = Math.Min(left, x);
                        right = Math.Max(right, x);
                        top = Math.Min(top, y);
                        bottom = Math.Max(bottom, y);
                    }
            if (right >= left)
            {
                var mark = ViewCaption.Place(region with
                {
                    Bounds = new(pad, 0, tile.Width, tile.Height)
                }, new(left + pad, top, right - left + 1, bottom - top + 1), options.ViewCaptionFont);
                canvas.Text(region.Name, (int)mark.Bounds.X, (int)mark.Bounds.Y, mark.FontSize, 1);
                captionAnchor = ViewAlignment.Anchor(mark.Bounds, mark.FontSize);
            }
        }
        NativeText.Apply(canvas.Pixels, w, h, canvas.Runs);
        var rgba = TintView(canvas.Pixels, options.Theme);
        if (poses.Length == 0 && options.FreeLayout)
            prepared?.Invoke(new(source, region, tile, renderer.CacheableCurvature));
        return new(w, h, rgba, region.Bounds with
        {
            X = region.Bounds.X - pad, Width = w, Height = h
        }, captionAnchor, poses.Length == 0 ? renderer.CacheableCurvature : null, DraftSource: source);
    }

    public static PlacementPreview Panel(RenderScene scene, Box bounds, Action<Canvas> paint)
    {
        var colors = SheetLayout.Colors(scene.Options.Theme);
        int w = (int)MathF.Ceiling(bounds.Width), h = (int)MathF.Ceiling(bounds.Height);
        int x0 = (int)bounds.X, y0 = (int)bounds.Y;
        var pixels = new byte[checked(w * h * 3)];
        var canvas = new Canvas(pixels, scene.Width, scene.Height, colors.Ink, x0, y0, w);
        Canvas.PaintPaper(pixels, scene.Width, scene.Height, colors.Paper, colors.Ink, scene.Options,
            Math.Max(0, x0), Math.Max(0, y0), Math.Min(scene.Width, x0 + w), Math.Min(scene.Height, y0 + h), x0, y0, w);
        paint(canvas);
        NativeText.Apply(pixels, w, h, canvas.Runs.Select(r => r with { X = r.X - x0, Y = r.Y - y0 }).ToList());
        var rgba = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int xx = (int)bounds.X + x, yy = (int)bounds.Y + y;
                if (xx < 0 || yy < 0 || xx >= scene.Width || yy >= scene.Height)
                    continue;
                int q = (y * w + x) * 3, d = (y * w + x) * 4;
                rgba[d] = canvas.Pixels[q];
                rgba[d + 1] = canvas.Pixels[q + 1];
                rgba[d + 2] = canvas.Pixels[q + 2];
                rgba[d + 3] = 255;
            }
        return new(w, h, rgba, bounds);
    }
}
