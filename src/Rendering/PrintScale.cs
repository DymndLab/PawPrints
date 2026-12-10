using System.Globalization;
namespace Blueprint.Rendering;

static class PrintScale
{
    public const int Dpi = 300;
    // PNG pHYs expresses integer pixels per metre. KSA assembly coordinates are metres.
    public const int PixelsPerMetre = 11811;

    // Round the larger number in the printed ratio, including magnifications such as 12:1.
    public static float RoundedRatio(float ratio, int step)
    {
        float magnitude = ratio < 1 ? 1 / ratio : ratio;
        float rounded = Math.Max(step, MathF.Round(magnitude / step, MidpointRounding.AwayFromZero) * step);
        return ratio < 1 ? 1 / rounded : rounded;
    }

    public static int Density(PrintOptions options)
    {
        // Fit the PNG uniformly inside 8 x 11 inch paper (rotated for landscape).
        bool landscape = options.Page.Width > options.Page.Height;
        double width = landscape ? 11 : 8, height = landscape ? 8 : 11;
        return (int)Math.Round(Math.Max(options.Page.Width / width, options.Page.Height / height) / .0254);
    }

    public static string Paper(PrintOptions options) => options.Page.Width > options.Page.Height ? "11 x 8 in" : "8 x 11 in";

    public static float PlacementRatio(double minimumRatio)
    {
        double ratio = Math.Max(10, 5 * Math.Ceiling(minimumRatio / 5));
        if (!double.IsFinite(ratio) || ratio > 1000000)
            throw new InvalidOperationException("This view is too large for its placement cell.");
        return (float)ratio;
    }

    public static float PlacementRatio(System.Numerics.Vector2 extent, float width, float height, PrintOptions options)
    {
        // Projection tiles include 16 paper pixels of padding on each side.
        double minimum = Density(options) * Math.Max(extent.X / Math.Max(1d, Math.Floor(width) - 32),
            extent.Y / Math.Max(1d, Math.Floor(height) - 32));
        return PlacementRatio(minimum);
    }

    public static float FitScale(float maximum, PrintOptions options)
    {
        if (!float.IsFinite(maximum) || maximum <= 0)
            return maximum;
        double density = Density(options), ratio = density / maximum;
        // Choose the next clean denominator that fits, then change projection,
        // not just its caption. Smaller objects retain useful fine steps.
        double step = ratio >= 100 ? 10 : ratio >= 5 ? 5 : Math.Pow(10, Math.Floor(Math.Log10(ratio)));
        double rounded = Math.Ceiling(ratio / step - 1e-6) * step;
        return (float)(density / rounded);
    }

    public static string Ratio(ProjectionFrame? frame, PrintOptions? options = null)
    {
        if (frame == null || !float.IsFinite(frame.Scale) || frame.Scale <= 0)
            return "NOT TO SCALE";
        double denominator = (options == null ? PixelsPerMetre : Density(options)) / (double)frame.Scale;
        string Number(double n) => n.ToString("0.##", CultureInfo.InvariantCulture);
        return denominator >= 1 ? "1:" + Number(denominator) : Number(1 / denominator) + ":1";
    }

    public static ViewRegion[] TitleScaleViews(IEnumerable<ViewRegion> views, PrintOptions? options)
    {
        var main = views.Where(v => v.Id < 1000).ToArray();
        if (main.Length == 0 || main.Any(v => v.Frame == null))
            return [];
        var scales = main.ToDictionary(v => v.Id, v => Ratio(v.Frame, options));
        if (scales.Values.Distinct().Count() == 1)
            return main;
        if (options is { FreeLayout: true, Drawing: { } drawing })
        {
            // When several groups use different scales, use the largest linked
            // orthographic set. The other ratios remain on their view captions.
            var primary = drawing.Views.Where(v => !DrawingPlacements.Oblique(v.Camera) && scales.ContainsKey(v.Id))
                .GroupBy(v => ProjectionGroups.Root(drawing, v.Id))
                .Where(group => group.Count() > 1 && group.Any(v => v.Id == group.Key))
                .OrderByDescending(group => group.Count()).FirstOrDefault();
            if (primary != null && primary.Select(v => scales[v.Id]).Distinct().Count() == 1)
            {
                var members = primary.Select(v => v.Id).ToHashSet();
                return main.Where(v => members.Contains(v.Id)).ToArray();
            }
        }
        return [];
    }

    public static string Summary(IEnumerable<ViewRegion> views, PrintOptions? options = null)
    {
        var main = views.Where(v => v.Id < 1000).ToArray();
        if (main.Length == 0 || main.Any(v => v.Frame == null)) return "NOT TO SCALE";
        var represented = TitleScaleViews(main, options);
        return represented.Length == 0 ? "" : Ratio(represented[0].Frame, options);
    }

    public static string? PrintedTitleScale(IEnumerable<ViewRegion> views, PrintOptions options) =>
        options is { FreeLayout: true, TitleBlockVisible: true, TitleBlock: { } title }
            ? Text(title, Summary(views, options)) : null;

    public static string Title(string craft, TitleBlockData? data) => string.IsNullOrWhiteSpace(data?.Title) ? craft : AnnotationText.Clean(data.Title, 100);

    public static string Text(TitleBlockData data, string? calculated) => string.IsNullOrWhiteSpace(data.Scale) ? calculated ?? "NOT TO SCALE" : AnnotationText.Clean(data.Scale, 100);
}
