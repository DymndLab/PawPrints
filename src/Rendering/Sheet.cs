using System.Numerics;
namespace Blueprint.Rendering;

sealed record TextSpan(string Text, bool Outline = false, float Scale = 1, int Stroke = 0);
sealed record TextRun(string Text, int X, int Y, int Height, Vector3 Color, bool Bold = false, bool Italic = false, bool Outline = false, string? Face = null, TextSpan[]? Spans = null, bool Underline = false);

sealed record PrintOptions(int View = 0, int Theme = 0, bool Grid = true, bool Archive = false, int Emphasis = 10, int Layout = 0, int VisibleViews = 15, bool Captions = true,
    bool PartsTable = false, bool FlagTable = false, int DrawingSize = 0, int Orientation = 0, int Aspect = 0, int Brand = 0, TitleBlockData? TitleBlock = null, int Arrangement = 0, FixedViewLayout? Boxes = null, DrawingPlacement? Drawing = null, bool Zones = true, int CustomWidth = 2560, int CustomHeight = 1440, int WearLevel = 3, DrawingOutput OutputTarget = DrawingOutput.Image, bool FreeLayout = false, bool TitleBlockVisible = true, uint WearSeed = 0, int? ProjectionAngle = null)
{
    public DesktopIcons? WallpaperIcons { get; init; }
    public DesktopInsets WallpaperInsets { get; init; }
    internal PageSize ContentOutput => Orientation == 3 && OutputTarget == DrawingOutput.DesktopBackground
        ? WallpaperInsets.Content(OutputPage) : OutputPage;
    public int FrontDirection { get; init; } = 1;
    public int LabelPercent { get; init; } = 100;
    public int CaptionPercent { get; init; } = 100;
    public int TitlePercent { get; init; } = 100;
    internal bool SamePaper(PrintOptions other) =>
        OutputPage == other.OutputPage && WallpaperInsets == other.WallpaperInsets;
    internal int ScaleFont => 15 * CaptionPercent / 100;
    internal int ViewCaptionFont => ViewCaption.DefaultSize * CaptionPercent / 100;
    // Saved drawings keep their original proportions until the user changes a size.
    internal static int PercentForHeight(int reference, int pixels) =>
        Math.Clamp((pixels * 100 + reference - 1) / reference, 75, 160);

    // Earlier editable drawings recorded the convention only on projected children.
    internal int DrawingAngle => ProjectionAngle ?? Drawing?.Views.FirstOrDefault(v => v.Parent != null && (v.RollDirection >= 0 || v.Alignment != 0))?.ProjectionAngle ?? 3;

    // Set only on the detached final render. Editable projects store Normal options.
    public PageSize Page => Orientation == 3 ? PageSize.Workspace(ContentOutput.Width, ContentOutput.Height) : PageSize.From(Orientation, Aspect);
    public PageSize OutputPage => Orientation == 3 ? PageSize.Custom(CustomWidth, CustomHeight) : Page;
}
sealed record ViewInk(Box Bounds, int Width, int Height, byte[] Pixels, int ViewId = -1, int[]? MeshOwners = null, int[]? MeshParts = null);
sealed record Sheet(string Title, PrintOptions Options, byte[] Rgb, byte[] PreviewRgba, string[] Warnings)
{
    public const int Width = 2400, Height = 3000, PreviewWidth = Width, PreviewHeight = Height;
    public int PixelWidth => Options.Page.Width;
    public int PixelHeight => Options.Page.Height;
    public RenderScene? Scene
    {
        get; init;
    }
    public IReadOnlyDictionary<DrawingObject, CanvasHitShape>? ObjectHits { get; init; }
    public WearMark[] AppliedWear { get; init; } = [];
    public ViewInk[]? MainInk
    {
        get; init;
    }
    public CurvatureLines? MainCurvature { get; init; }
    public PartLabel[] Labels { get; init; } = [];
    public ExplodedDetail[] Details { get; init; } = [];
    public ExplodedSource? DetailSource
    {
        get; init;
    }
    public string? Notice
    {
        get; init;
    }
    public CraftRefreshReview? Refresh { get; init; }
    public Sheet? RegeneratedBase
    {
        get; init;
    }
    public PoseSource? PoseSource
    {
        get; init;
    }
    public Sheet? PoseMain
    {
        get; init;
    }

    public Sheet WithPixels(byte[] pixels) => this with { Rgb = pixels, PreviewRgba = MakePreview(pixels) };

    public static byte[] MakePreview(byte[] rgb)
    {
        // Preserve every print pixel for zoomed inspection. The GPU's filtered
        // mip chain handles minification instead of baking in a half-size copy.
        var preview = new byte[rgb.Length / 3 * 4];
        for (int source = 0, dest = 0; source < rgb.Length; source += 3, dest += 4)
        {
            preview[dest] = rgb[source];
            preview[dest + 1] = rgb[source + 1];
            preview[dest + 2] = rgb[source + 2];
            preview[dest + 3] = 255;
        }
        return preview;
    }
}

sealed partial class BlueprintRenderer
{

    void DrawCraftInk(Action<int, int, float> put)
    {
        int rowStep = W * sampleRate;
        ReadOnlySpan<int> neighbors = stackalloc[] { -sampleRate, sampleRate, -rowStep, rowStep };
        for (int y = sampleRate; y < H - sampleRate; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (int x = sampleRate; x < W - sampleRate; x++)
            {
                int q = y * W + x, id = face[q];
                float line = 0;
                if (id >= 0)
                {
                    var t = Triangles[id];
                    var m = capture.Meshes[t.Mesh];
                    line = structuralLines[q];
                    if (!m.FeatureInk)
                    {
                        foreach (int offset in neighbors)
                        {
                            int j = q + offset;
                            if (face[j] < 0)
                                line = 1;
                            else if (t.Mesh != Triangles[face[j]].Mesh)
                                line = Math.Max(line, .72f);
                        }
                        if (m.Surface == "solar")
                            line = Math.Max(line, solarInk?[q] ?? 0);
                        line = Math.Max(line, HatchInk(q, x, y, 5));
                    }
                }
                float neighbor = Math.Max(Math.Max(structuralLines[q - sampleRate], structuralLines[q + sampleRate]), Math.Max(structuralLines[q - rowStep], structuralLines[q + rowStep]));
                put(x, y, Math.Max(line, neighbor * .3f));
            }
        }
    }


    internal ViewPixels RenderView(Action<string> progress)
    {
        progress("Drawing view");
        Rasterize();
        PrepareStructure(22);
        PreservePanelCorners();
        PrepareHatching();
        var ink = new byte[W * H];
        var owners = new int[W * H];
        DrawCraftInk((x, y, a) => ink[y * W + x] = (byte)Math.Clamp((int)(a * 255), 0, 255));
        for (int q = 0; q < owners.Length; q++)
            owners[q] = face[q] < 0 ? -1 : Triangles[face[q]].Mesh;
        return new(W, H, ink, owners);
    }

    internal Vector2[] Lettering { get; private set; } = [];

    internal int[] MeshOwners() => face.Select(id => id < 0 ? -1 : Triangles[id].Mesh).ToArray();

    public Sheet Render(PrintOptions options, string[] warnings, Action<string> progress)
    {
        progress("Drawing the craft");
        Rasterize();
        cancellation.ThrowIfCancellationRequested();
        progress("Tracing panel edges");
        PrepareStructure(22);
        PreservePanelCorners();
        cancellation.ThrowIfCancellationRequested();
        progress("Drawing crosshatching");
        PrepareHatching();
        cancellation.ThrowIfCancellationRequested();
        progress("Preparing the print");
        var (paper, ink) = options.Theme switch
        {
            1 => (new Vector3(240, 241, 239), new Vector3(48, 56, 64)),
            2 => (new Vector3(243, 235, 216), new Vector3(68, 60, 50)),
            3 => (new Vector3(43, 47, 51), new Vector3(233, 234, 226)),
            _ => (new Vector3(19, 51, 87), new Vector3(214, 232, 242))
        };
        var canvas = new Canvas(W, H, paper, ink, options);
        DrawCraftInk(canvas.Ink);
        PageLayout.Decorate(canvas, title, options);
        Lettering = WearPlacement.Lettering(canvas.Runs, options.Page);
        NativeText.Apply(canvas.Pixels, W, H, canvas.Runs);
        var preview = Sheet.MakePreview(canvas.Pixels);
        cancellation.ThrowIfCancellationRequested();
        return new(title, options, canvas.Pixels, preview, warnings);
    }
}

sealed class Canvas
{
    readonly int width, height;
    readonly int originX, originY, stride, rows;
    readonly Vector3 ink;
    public readonly byte[] Pixels;
    public readonly List<TextRun> Runs = [];
    public Dictionary<DrawingObject, CanvasHitShape>? HitShapes { get; set; }
    public DrawingObject? HitTarget { get; set; }
    bool tracingLine;
    CanvasHitShape? HitShape
    {
        get
        {
            if (HitShapes == null || HitTarget is not { } target) return null;
            if (!HitShapes.TryGetValue(target, out var shape)) HitShapes[target] = shape = new();
            return shape;
        }
    }

    public Canvas(int width, int height, Vector3 paper, Vector3 ink, PrintOptions options)
    {
        this.width = width;
        this.height = height;
        stride = width;
        rows = height;
        this.ink = ink;
        Pixels = new byte[width * height * 3];
        PaintPaper(Pixels, width, height, paper, ink, options, 0, 0, width, height);
    }

    internal static void PaintPaper(byte[] pixels, int width, int height, Vector3 paper, Vector3 ink, PrintOptions options,
        int left, int top, int right, int bottom, int originX = 0, int originY = 0, int stride = 0)
    {
        if (stride == 0) stride = width;
        var surface = new SheetPaper(width, height, paper, ink, options);
        for (int y = top; y < bottom; y++)
        {
            var row = surface.AtRow(y);
            for (int x = left; x < right; x++)
            {
                var color = row.At(x);
                int q = ((y - originY) * stride + x - originX) * 3;
                pixels[q] = (byte)Math.Clamp(color.X, 0, 255);
                pixels[q + 1] = (byte)Math.Clamp(color.Y, 0, 255);
                pixels[q + 2] = (byte)Math.Clamp(color.Z, 0, 255);
            }
        }
    }

    public Canvas(byte[] pixels, int width, int height, Vector3 ink, int originX = 0, int originY = 0, int? cropWidth = null)
    {
        this.width = width;
        this.height = height;
        this.ink = ink;
        Pixels = pixels;
        this.originX = originX;
        this.originY = originY;
        stride = cropWidth ?? width;
        rows = pixels.Length / 3 / stride;
    }

    public void Ink(int x, int y, float alpha)
        => Color(x, y, ink, alpha);

    public void Color(int x, int y, Vector3 color, float alpha)
    {
        if (x < 0 || y < 0 || x >= width || y >= height || alpha <= 0)
            return;
        if (!tracingLine) HitShape?.Pixel(x, y);
        if (x < originX || y < originY || x - originX >= stride || y - originY >= rows) return;
        int q = ((y - originY) * stride + x - originX) * 3;
        var mixed = Vector3.Lerp(new(Pixels[q], Pixels[q + 1], Pixels[q + 2]), color, Math.Clamp(alpha, 0, 1));
        Pixels[q] = (byte)mixed.X;
        Pixels[q + 1] = (byte)mixed.Y;
        Pixels[q + 2] = (byte)mixed.Z;
    }

    public void Line(int x0, int y0, int x1, int y1, float alpha)
    {
        if (x0 < 0 || y0 < 0 || x1 < 0 || y1 < 0 || x0 >= width || x1 >= width || y0 >= height || y1 >= height)
        {
            double lo = 0, hi = 1, dx = (double)x1 - x0, dy = (double)y1 - y0;
            bool Edge(double p, double q)
            {
                if (p == 0) return q >= 0;
                double t = q / p;
                if (p < 0) lo = Math.Max(lo, t); else hi = Math.Min(hi, t);
                return lo <= hi;
            }
            if (!Edge(-dx, x0) || !Edge(dx, width - 1d - x0) || !Edge(-dy, y0) || !Edge(dy, height - 1d - y0)) return;
            int endX = (int)Math.Round(x0 + hi * dx), endY = (int)Math.Round(y0 + hi * dy);
            x0 = (int)Math.Round(x0 + lo * dx); y0 = (int)Math.Round(y0 + lo * dy);
            x1 = endX; y1 = endY;
        }
        if (alpha > 0) HitShape?.Line(x0, y0, x1, y1);
        tracingLine = true;
        int n = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
        for (int i = 0; i <= n; i++)
            Ink(x0 + (x1 - x0) * i / Math.Max(n, 1), y0 + (y1 - y0) * i / Math.Max(n, 1), alpha);
        tracingLine = false;
    }

    public void InlineText(TextSpan[] spans, int x, int y, int size) => Runs.Add(new(string.Concat(spans.Select(s => s.Text)), x, y, size, ink, true, true, false, "Consolas", spans));

    public void Text(string text, int x, int y, int size, float alpha, bool bold = false, bool italic = false, bool outline = false, string? face = null, bool underline = false)
    {
        if (alpha > 0) HitShape?.Text(text, x, y, size);
        Runs.Add(new(text, x, y, size, ink, bold, italic, outline, face, Underline: underline));
    }
}

static class PrintFiles
{

    public static string SafeStem(string title)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var stem = new string(title.Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray()).Trim(' ', '.');
        if (stem.Length > 70)
            stem = stem[..70];
        return string.IsNullOrWhiteSpace(stem) ? "Craft" : stem;
    }

    public static string Save(Sheet sheet, string folder, bool requireExistingFolder = false)
    {
        if (sheet.Details.Any(d => d.SourceIssue != DetailSourceIssue.None))
            throw new InvalidOperationException("Resolve the affected exploded views before exporting.");
        if (requireExistingFolder)
            Blueprint.Storage.ExportPreferences.RequireExistingFolder(folder);
        else
            Directory.CreateDirectory(folder);
        var png = FinalPng.Prepare(sheet, CompanyTitleBlock.LocalDate(), RenderMemory.Retained(sheet), default);
        using var pending = png.Stage(folder, sheet.Title, default);
        return pending.Publish();
    }
}
