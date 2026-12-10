using System.Globalization;

namespace Blueprint.Rendering;

static class CompanyTitleBlock
{
    public const int SignoffRowHeight = 44;
    public const int TitleFont = 68;


    public static bool ContentSized(PrintOptions options) => options.TitleBlock != null && options.Page.Width > options.Page.Height;


    // Paper-space geometry is shared by painting, placement, export restamping and
    // thumbnails. Landscape grows leftwards from A1; other sheets keep their layout.
    public static (Box Bounds, int Split) Layout(PrintOptions options)
    {
        int width = PageLayout.InnerWidth(options), right = PageLayout.Right(options);
        if (!ContentSized(options))
            return (new(PageLayout.Margin, Top(options), width, PageLayout.Bottom(options) - Top(options)), PageLayout.Margin + (int)(width * .6f));
        var data = options.TitleBlock!;
        int Measure(string text, int size) => (int)Math.Ceiling(AnnotationText.Clean(text, 100).Length * Math.Max(size * .63f, NativeText.MonoWidth(size)));
        // Preserve the current fonts rather than stretching empty columns with paper.
        int left = Math.Max(164 + 28 + Measure(PrintIdentity.Credit(2), 22),
            60 + Math.Max(Measure(data.Title, 68), Math.Max(Measure(data.Subtitle, 27), Measure("SCALE   " + PrintScale.Text(data, "1:100") + "   /   " + PrintScale.Paper(options), 24))));
        int signing = Math.Max(840, Math.Max(Measure(data.Company, 26) + 239, Math.Max(Measure(data.Creator, 26), Measure(data.Approver, 26)) + 230));
        // Long text can consume the full page; retain the existing fit-to-cell
        // typography once there is physically no further room to expand.
        int total = Math.Min(width, left + signing);
        int actualLeft = left + signing <= width ? left : (int)(width * (double)left / (left + signing));
        actualLeft = Math.Clamp(actualLeft, Math.Min(300, total / 2), total - Math.Min(signing, Math.Max(500, (int)(total * .35f))));
        return (new(right - total, Top(options), total, PageLayout.Bottom(options) - Top(options)), right - total + actualLeft);
    }


    public static int Top(PrintOptions options) => SheetZones.RowBoundary(options, SheetZones.Count(options).Rows - 1);


    public static int BrandingHeight(PrintOptions options) => PageLayout.Bottom(options) - Top(options) - 4 * SignoffRowHeight;


    public static int FooterTop(PrintOptions options) => PageLayout.Bottom(options) - SignoffRowHeight;


    public static int CreditTop(PrintOptions options) => FooterTop(options) + 10;


    static int RevisionFont(TitleBlockData? data)
    {
        string revision = AnnotationText.Clean(data?.Revision ?? "0", 12);
        int font = 20;
        while (font > 8 && (3 * NativeText.MonoWidth(font) > 64 - 12 || revision.Length * NativeText.MonoWidth(font) > 100 - 12))
            font--;
        return font;
    }


    // REV remains centred in its 64px cell. All left-column text takes its
    // left edge from that centred label, including when a long revision shrinks it.
    static int TitleLeft(PrintOptions options) => (int)(Layout(options).Bounds.X + (64 - 3 * NativeText.MonoWidth(RevisionFont(options.TitleBlock))) / 2);

    public static Box ScaleLabelBounds(PrintOptions options) =>
        new(TitleLeft(options), PageLayout.Bottom(options) - 4 * SignoffRowHeight + 50, 5 * NativeText.MonoWidth(24), 27);


    public static string LocalDate() => DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);


    static void Text(Canvas c, string text, int x, int y, int width, int max, bool bold = false, string face = "Consolas")
    {
        text = AnnotationText.Clean(text, Math.Max(1, Math.Min(100, width / 7)));
        int size = Math.Clamp((int)(width / Math.Max(1, text.Length * .63)), 10, max);
        c.Text(text, x, y, size, 1, bold, false, false, face);
    }


    public static void Draw(Canvas c, string title, PrintOptions options, string? exported = null, bool sideBySide = false)
    {
        var data = options.TitleBlock!;
        int left = PageLayout.Margin, right = PageLayout.Right(options), bottom = PageLayout.Bottom(options), top = bottom - 600;
        int split = left + (int)((right - left) * .60f), col = right - split, footer = bottom - 52, brand = top + 240, creator = brand + 60, approver = creator + 124;
        void Line(int x, int y, int x2, int y2) => c.Line(x, y, x2, y2, .65f);
        Line(left, top, right, top);
        Line(split, top, split, footer);
        Line(left, footer, right, footer);
        Text(c, title, left + 35, top + 75, split - left - 70, 72, true);
        Text(c, "GENERAL ARRANGEMENT", left + 35, top + 175, split - left - 70, 27);
        Text(c, SheetLayout.ViewSummary(options), left + 35, top + 405, split - left - 70, 24);
        Text(c, "NOT TO SCALE", left + 35, top + 455, split - left - 70, 24);
        if (sideBySide)
            SideBySide(c, data, split, top, col);
        else
        {
            Text(c, data.Company, split + 24, top + 16, col - 48, 32, true);
            if (data.Logo != null)
                CompanyLogo.Draw(c, data.Logo, new(split + 24, top + 64, col - 48, 156));
            Line(split, brand, right, brand);
            Maker(c, split, brand, col, data.Paws);
        }
        Line(split, creator, right, creator);
        for (int person = 0; person < 2; person++)
        {
            int y = person == 0 ? creator : approver, initial = split + (int)(col * .64f);
            Text(c, person == 0 ? "DRAWN BY" : "APPROVED BY", split + 20, y + 7, col - 40, 15);
            Text(c, person == 0 ? data.Creator : data.Approver, split + 20, y + 29, col - 40, 28);
            Line(split, y + 64, right, y + 64);
            Line(initial, y + 64, initial, y + 124);
            Text(c, "DATE", split + 20, y + 70, initial - split - 40, 14);
            Text(c, person == 0 ? data.DrawingDate : data.ApprovalDate, split + 20, y + 91, initial - split - 40, 23);
            Text(c, "INITIAL", initial + 15, y + 70, right - initial - 30, 14);
            InitialsFont.Draw(c, person == 0 ? data.CreatorInitials : data.ApproverInitials, new(initial + 4, y + 66, right - initial - 8, 56), person == 0 ? data.InitialsStyle : InitialsFont.Normalize(data.ApproverInitialsStyle, InitialsFont.ApproverFace),
                pixelHeight: person == 0 ? data.CreatorInitialsPixels : data.ApproverInitialsPixels);
            if (person == 0)
                Line(split, y + 124, right, y + 124);
        }
        var spans = PrintIdentity.CreditSpans(2);
        int creditWidth = PageLayout.InnerWidth(options) - 300, font = Math.Clamp((int)(creditWidth / (spans.Sum(s => s.Text.Length * s.Scale) * .64)), 12, 23);
        c.InlineText(spans, left + 20, footer + 18, font);
        ExportDate(c, options, exported ?? LocalDate());
    }


    static void SideBySide(Canvas c, TitleBlockData data, int x, int y, int width)
    {
        int half = width / 2, divider = x + half;
        c.Line(divider, y, divider, y + 300, .65f);
        Text(c, data.Company, x + 20, y + 22, half - 40, 30, true);
        if (data.Logo != null)
            CompanyLogo.Draw(c, data.Logo, new(x + 24, y + 83, half - 48, 185));
        float scale = Math.Min(1, (half - 48) / 300f);
        int center = divider + half / 2;
        int pawFont = (int)(48 * scale), dymndFont = (int)(52 * scale);
        c.Text("PawPrints", center - (int)(9 * pawFont * .55f / 2), y + 60, pawFont, 1, true, true, false, "Consolas");
        c.Text("DYMND", center - (int)(5 * dymndFont * .55f / 2), y + 200, dymndFont, 1, true, true, true, "Consolas");
        // The selected 4D arc fits tightly between the two wordmarks.
        for (int i = 0; i < 4; i++)
        {
            float t = i / 3f, px = center + (-87.5f + 175 * t) * scale, py = y + 157 + (17 - 33 * MathF.Sin(t * MathF.PI)) * scale;
            PawMark.Draw(c, new(px, py), .82f * scale, 10 + 80 * t, true);
        }
    }


    // With the end view on the right, the adjacent end is wide in first angle.
    internal static void Conventions(Canvas c, int angle, int x, int y, int width)
    {
        int projectionWidth = Math.Min(140, width * 38 / 100);
        int axis = y + 33, radius = Math.Min(23, projectionWidth / 6);
        int left = x + (projectionWidth - 5 * radius) / 2;
        int right = left + 2 * radius, center = right + 2 * radius;
        int a = angle == 1 ? radius / 2 : radius, b = angle == 1 ? radius : radius / 2;
        void Outline(int x1, int y1, int x2, int y2)
        {
            c.Line(x1, y1, x2, y2, 1);
            if (Math.Abs(x2 - x1) >= Math.Abs(y2 - y1)) c.Line(x1, y1 + 1, x2, y2 + 1, .85f);
            else c.Line(x1 + 1, y1, x2 + 1, y2, .85f);
        }
        Outline(left, axis - a, right, axis - b);
        Outline(right, axis - b, right, axis + b);
        Outline(right, axis + b, left, axis + a);
        Outline(left, axis + a, left, axis - a);
        for (int dy = -radius - 1; dy <= radius + 1; dy++)
            for (int dx = -radius - 1; dx <= radius + 1; dx++)
            {
                double distance = Math.Sqrt(dx * dx + dy * dy);
                double edge = Math.Min(Math.Abs(distance - radius), Math.Abs(distance - radius / 2));
                if (edge < 1.5) c.Ink(center + dx, axis + dy, (float)Math.Min(1, 1.5 - edge));
            }
        for (int i = left - 5; i <= center + radius + 5; i += 17)
        {
            c.Line(i, axis, Math.Min(i + 9, center + radius + 5), axis, .65f);
            if (i + 13 <= center + radius + 5) c.Ink(i + 13, axis, .65f);
        }
        for (int i = axis - radius - 5; i <= axis + radius + 5; i += 17)
        {
            c.Line(center, i, center, Math.Min(i + 9, axis + radius + 5), .65f);
            if (i + 13 <= axis + radius + 5) c.Ink(center, i + 13, .65f);
        }
        string name = angle == 1 ? "FIRST ANGLE" : "THIRD ANGLE";
        int font = Math.Min(17, (int)(projectionWidth / (name.Length * .63f)));
        c.Text(name, x + (int)((projectionWidth - name.Length * NativeText.MonoWidth(font)) / 2), y + 60, font, 1);
        int tx = x + projectionWidth + 10, tw = width - projectionWidth - 18;
        Text(c, "GENERAL TOLERANCES", tx, y + 3, tw, 18);
        Text(c, "DECIMAL  ±.0001", tx, y + 26, tw, 24);
        Text(c, "ANGLES   ±1°", tx, y + 54, tw, 24);
    }


    // Compact layout: title/branding share the top band; the generation credit
    // occupies only the lower-left cell beside the signing block.
    public static void DrawCompact(Canvas c, string title, PrintOptions options, string? exported = null, Action<Canvas, Box>? maker = null, int? makerWidth = null, int topBand = 210, Action<Canvas, string, Box>? initials = null, string? calculatedScale = null)
    {
        var layout = Layout(options);
        var data = options.TitleBlock!;
        int left = (int)layout.Bounds.X, right = PageLayout.Right(options), bottom = PageLayout.Bottom(options), top = bottom - (topBand + 4 * SignoffRowHeight);
        int split = layout.Split, col = right - split, logoSplit = makerWidth.HasValue ? right - makerWidth.Value : split + col / 2, middle = top + topBand, footer = FooterTop(options);
        void Line(int x, int y, int x2, int y2) => c.Line(x, y, x2, y2, .65f);
        Line(left, top, right, top);
        Line(left, bottom, right, bottom);
        Line(left, top, left, bottom);
        Line(right, top, right, bottom);
        Line(split, top, split, bottom);
        Line(logoSplit, top, logoSplit, middle);
        Line(left, middle, right, middle);
        Line(left, footer, split, footer);
        void Field(string text, int x, int y, int width, int size, bool bold = false)
        {
            int available = y < middle ? (x >= split ? (data.Logo == null ? topBand : 40) - (y - top) : y < top + 94 ? top + 94 - y : middle - y) :
                SignoffRowHeight - (y - middle) % SignoffRowHeight;
            Text(c, text, x, y, width, Math.Clamp(size * options.TitlePercent / 100, 10, Math.Max(10, available - 2)), bold);
        }
        int textLeft = TitleLeft(options), textWidth = split - textLeft - 30;
        Field(PrintScale.Title(title, data), textLeft, top + 14, textWidth, TitleFont, true);
        Field(data.Subtitle, textLeft, top + 94, textWidth, 27);
        int conventionWidth = Math.Min(385, (split - textLeft) / 2), divider = split - conventionWidth;
        Line(divider, middle, divider, middle + 2 * SignoffRowHeight - 1);
        Conventions(c, options.DrawingAngle, divider + 4, middle, conventionWidth - 4);
        int metadataWidth = divider - textLeft - 12;
        Field(SheetLayout.ViewSummary(options), textLeft, middle + 10, metadataWidth, 21);
        string scaleText = PrintScale.Text(data, calculatedScale);
        if (scaleText.Length > 0)
            Field("SCALE   " + scaleText + "   /   " + PrintScale.Paper(options).ToUpperInvariant(), textLeft, middle + 50, metadataWidth, 24);
        ExportDate(c, options, exported ?? LocalDate());
        Field(data.Company, split + 20, top + 8, logoSplit - split - 40, 26, true);
        if (data.Logo != null)
            CompanyLogo.Draw(c, data.Logo, new(split + 24, top + 40, logoSplit - split - 48, topBand - 48));
        if (maker != null)
            maker(c, new(logoSplit, top, right - logoSplit, topBand));
        else
        {
            float scale = Math.Min(1, (right - logoSplit - 48) / 300f);
            int center = (right + logoSplit) / 2, pawFont = (int)(36 * scale), dymndFont = (int)(38 * scale);
            c.Text("PawPrints", center - (int)(9 * pawFont * .55f / 2), top + 18, pawFont, 1, true, true, false, "Consolas");
            for (int i = 0; i < 4; i++)
            {
                float t = i / 3f;
                PawMark.Draw(c, new(center + (-70 + 140 * t) * scale, top + 105 + (14 - 27 * MathF.Sin(t * MathF.PI)) * scale), .64f * scale, 10 + 80 * t, true);
            }
            c.Text("DYMND", center - (int)(5 * dymndFont * .55f / 2), top + 153, dymndFont, 1, true, true, true, "Consolas");
        }
        for (int person = 0; person < 2; person++)
        {
            int y = middle + person * 2 * SignoffRowHeight, dateTop = y + SignoffRowHeight, rowBottom = dateTop + SignoffRowHeight;
            int initial = split + (int)(col * .64f), value = split + Math.Min(210, (int)(col * .25f));
            Field(person == 0 ? "DRAWN BY" : "APPROVED", split + 20, y + 9, value - split - 40, 22);
            Field(person == 0 ? data.Creator : data.Approver, value, y + 9, right - value - 20, 26);
            Line(split, dateTop, right, dateTop);
            Line(initial, dateTop, initial, rowBottom);
            Field("DATE", value - 110, dateTop + 9, 90, 22);
            Field(person == 0 ? data.DrawingDate : data.ApprovalDate, value, dateTop + 9, initial - value - 20, 23);
            Field("INITIAL", initial + 15, dateTop + 5, right - initial - 30, 13);
            if (initials != null)
                initials(c, person == 0 ? data.CreatorInitials : data.ApproverInitials, new(initial + 4, dateTop + 1, right - initial - 8, SignoffRowHeight - 2));
            else
                InitialsFont.Draw(c, person == 0 ? data.CreatorInitials : data.ApproverInitials, InitialsBox(initial, right, dateTop),
                    person == 0 ? data.InitialsStyle : InitialsFont.Normalize(data.ApproverInitialsStyle, InitialsFont.ApproverFace),
                    person == 0 ? data.CreatorInitialsSize : data.ApproverInitialsSize, leftAligned: true,
                    pixelHeight: person == 0 ? data.CreatorInitialsPixels : data.ApproverInitialsPixels);
            if (person == 0)
                Line(split, rowBottom, right, rowBottom);
        }
        int revLabel = left + 64, revEnd = left + 164;
        Line(revLabel, footer, revLabel, bottom);
        Line(revEnd, footer, revEnd, bottom);
        string revision = AnnotationText.Clean(data.Revision, 12);
        int revFont = RevisionFont(data);
        int revY = footer + (bottom - footer - revFont) / 2;
        c.Text("REV", (int)(left + (revLabel - left - 3 * NativeText.MonoWidth(revFont)) / 2), revY, revFont, 1);
        c.Text(revision, (int)(revLabel + (revEnd - revLabel - revision.Length * NativeText.MonoWidth(revFont)) / 2), revY, revFont, 1);
        var spans = PrintIdentity.CreditSpans(2);
        int font = Math.Clamp((int)((split - revEnd - 28) / (spans.Sum(s => s.Text.Length * s.Scale) * .64)), 9, 22);
        c.InlineText(spans, revEnd + 14, CreditTop(options), font);
    }


    static void Maker(Canvas c, int x, int y, int width, int count)
    {
        float s = Math.Min(1, (width - 36) / 500f);
        int start = x + (int)((width - 460 * s) / 2), font = (int)(28 * s);
        c.Text("PawPrints", start, y + 17, font, 1, true, true, false, "Consolas");
        c.Text("DYMND", start + (int)(335 * s), y + 17, font + 2, 1, true, true, true, "Consolas");
        int paws = count == 4 ? 4 : 3;
        for (int i = 0; i < paws; i++)
        {
            float t = i / (float)(paws - 1), px = start + (200 + 100 * t) * s, py = y + 30 + (paws == 3 ? (i % 2 == 0 ? 9 : -9) : 11 - 22 * MathF.Sin(t * MathF.PI)) * s;
            float angle = paws == 3 ? new[] { 55, 85, 65 }[i] : 10 + 80 * t;
            PawMark.Draw(c, new(px, py), .4f * s, angle, true);
        }
    }


    static Box InitialsBox(int initial, int right, int dateTop)
    {
        int left = initial + 12 + (int)("INITIAL".Length * NativeText.MonoWidth(13));
        return new(left, dateTop + 1, right - left - 8, SignoffRowHeight - 2);
    }

    public static Box InitialsSizingBox(PrintOptions options)
    {
        int right = PageLayout.Right(options), split = Layout(options).Split;
        return InitialsBox(split + (int)((right - split) * .64f), right, 0);
    }

    public static Box DateArea(PrintOptions options) => new(TitleLeft(options), PageLayout.Bottom(options) - 2 * SignoffRowHeight, Layout(options).Split - TitleLeft(options) - 20, SignoffRowHeight - 1);


    static void ExportDate(Canvas c, PrintOptions options, string date)
    {
        var b = DateArea(options);
        Text(c, "EXPORTED " + date, (int)b.X, (int)b.Y + 11, (int)b.Width, 19);
    }


    public static byte[] StampExportDate(Sheet sheet, string date, CancellationToken token = default)
    {
        if (!sheet.Options.TitleBlockVisible || sheet.Options.TitleBlock == null)
            return sheet.Rgb;
        var colors = SheetLayout.Colors(sheet.Options.Theme);
        var output = (byte[])sheet.Rgb.Clone();
        var b = DateArea(sheet.Options);
        Canvas.PaintPaper(output, sheet.PixelWidth, sheet.PixelHeight, colors.Paper, colors.Ink, sheet.Options,
            (int)b.X, (int)b.Y, (int)b.Right, (int)b.Bottom);
        var c = new Canvas(output, sheet.PixelWidth, sheet.PixelHeight, colors.Ink);
        ExportDate(c, sheet.Options, date);
        NativeText.Apply(output, sheet.PixelWidth, sheet.PixelHeight, c.Runs);
        WearPainting.Apply(output, sheet.PixelWidth, sheet.PixelHeight, sheet.Options.Theme, sheet.AppliedWear, token, b);
        return output;
    }
}
