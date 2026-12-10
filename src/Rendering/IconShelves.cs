using System.Numerics;

namespace Blueprint.Rendering;

enum ShelfStyle
{
    PalletRack, RegistrationGrid, SheetBorderBox, InstrumentPanel
}

sealed record DesktopIcons(ShelfGrid Grid, int IconPixels)
{
    // Reference presets in wallpaper pixels at 100% Windows display scale.
    public static readonly DesktopIcons Small = new(new(76, 85), 32);
    public static readonly DesktopIcons Medium = new(new(76, 98), 48);
    public static readonly DesktopIcons Large = new(new(107, 149), 96);

    public ShelfGrid GridFor(PageSize workArea)
    {
        // Column width follows the number of whole desktop slots. Row pitch
        // also depends on the work-area height. Use observed 100%-scale
        // presets where available; Explorer matching handles other desktops.
        int minWidth = IconPixels == 96 ? 106 : 75;
        int columns = Math.Max(1, workArea.Width / minWidth);
        int pitchY = (workArea.Height, IconPixels) switch
        {
            (1032, 32) => 84, (1032, 48) => 100, (1032, 96) => 164,
            (1408, 32) => 82, (1408, 48) => 99, (1408, 96) => 151,
            (1440, 32) => 83,
            _ => Grid.PitchY
        };
        return Grid with { PitchX = Math.Clamp(workArea.Width / columns, 32, 512), PitchY = pitchY };
    }

    public bool Valid => Grid is { Valid: true } && IconPixels is >= 16 and <= 256;
}

sealed record ShelfGrid(int PitchX = 75, int PitchY = 75, int OffsetX = 0, int OffsetY = 0)
{
    // A zero limit fills the available work area, including on older drawings.
    public int MaxColumns { get; init; }
    public int MaxRows { get; init; }
    public bool Valid => MaxColumns is >= 0 and <= 256 && MaxRows is >= 0 and <= 256 && PitchX is >= 32 and <= 512 && PitchY is >= 32 and <= 512 &&
        OffsetX >= 0 && OffsetX < PitchX && OffsetY >= 0 && OffsetY < PitchY;

    public (int Columns, int Rows) Capacity(PrintOptions o) =>
        Capacity(o.ContentOutput);

    public (int Columns, int Rows) Capacity(PageSize area) =>
        (Math.Min(MaxColumns == 0 ? 256 : MaxColumns, (area.Width - OffsetX) / PitchX),
         Math.Min(MaxRows == 0 ? 256 : MaxRows, (area.Height - OffsetY) / PitchY));

    public Box Cell(PrintOptions o, int col, int row, int columns = 1, int rows = 1)
    {
        float sx = (float)o.Page.Width / o.ContentOutput.Width, sy = (float)o.Page.Height / o.ContentOutput.Height;
        return new((OffsetX + col * PitchX) * sx, (OffsetY + row * PitchY) * sy, columns * PitchX * sx, rows * PitchY * sy);
    }

    public (int X, int Y) Slot(PrintOptions o, Vector2 point)
    {
        var cell = Cell(o, 0, 0);
        var (cols, rows) = Capacity(o);
        return (Math.Clamp((int)MathF.Floor((point.X - cell.X) / cell.Width), 0, Math.Max(0, cols - 1)),
            Math.Clamp((int)MathF.Floor((point.Y - cell.Y) / cell.Height), 0, Math.Max(0, rows - 1)));
    }
}

sealed record IconShelf(Guid Id, ShelfGrid Grid, ShelfStyle Style, int Column, int Row, int Columns, int Rows,
    string Title = "", int TitleSize = 20, bool TitleOnTop = false)
{
    public Box Bounds(PrintOptions o) => Grid.Cell(o, Column, Row, Columns, Rows);
    public IconShelf Fit(PrintOptions options)
    {
        var (cols, rows) = Grid.Capacity(options);
        if (cols < 1 || rows < 1)
            throw new InvalidOperationException("The new sheet is too small for the desktop icon grid.");
        int w = Math.Min(Columns, cols), h = Math.Min(Rows, rows);
        return this with
        {
            Columns = w,
            Rows = h,
            Column = Math.Clamp(Column, 0, cols - w),
            Row = Math.Clamp(Row, 0, rows - h)
        };
    }
    public bool Valid => Id != Guid.Empty && Grid is { Valid: true } && Enum.IsDefined(Style) &&
        Column is >= 0 and < 256 && Row is >= 0 and < 256 && Columns is >= 1 and <= 256 && Rows is >= 1 and <= 256 &&
        Title is { Length: <= 512 } && TitleSize is 15 or 20 or 26 or 32;
}

static class ShelfPainting
{
    public static readonly string[] Styles = ["Pallet Rack", "Registration Grid", "Sheet Border Box", "Instrument Panel"];
    public static readonly string[] Titles = ["No title", "Random title", "Ground Support Equipment", "Desktop Support Assembly",
        "Shortcut Stowage", "Non-Flight Hardware", "Payload Staging Area", "Personal Effects Locker", "Custom title…"];

    // Local units are one 75 × 75 desktop slot. The guide tile occupies x=8..67, y=5..66.
    public static void Lines(ShelfStyle style, int columns, int rows, Action<float, float, float, float> line, float pitchRatio = 1)
    {
        int w = columns * 75, h = rows * 75;
        void Rect(float x, float y, float right, float bottom)
        {
            line(x, y, right, y);
            line(right, y, right, bottom);
            line(right, bottom, x, bottom);
            line(x, bottom, x, y);
        }
        if (style == ShelfStyle.PalletRack)
        {
            int bays = (columns + 2) / 3, previous = 0;
            for (int i = 0; i <= bays; i++)
            {
                int x = (int)MathF.Round((float)i * columns / bays) * 75;
                Rect(x - 5, 15, x + 5, h + 7);
                for (int y = 19; y < h + 3; y += 9)
                    foreach (int dx in new[] { -2, 2 })
                    {
                        line(x + dx - 1, y, x + dx + 1, y);
                        line(x + dx + 1, y, x + dx, y + 3);
                        line(x + dx, y + 3, x + dx - 1, y);
                    }
                Rect(x - 8, h + 7, x + 8, h + 9);
                if (i > 0)
                for (int row = 1; row <= rows; row++)
                {
                    int y = row * 75 - 5;
                    Rect(previous + 4, y, x - 4, y + 8);
                    line(previous + 4, y + 2, x - 4, y + 2);
                    Rect(previous - 3, y - 2, previous + 4, y + 10);
                    Rect(x - 4, y - 2, x + 3, y + 10);
                }
                previous = x;
            }
            return;
        }
        // Nearest ink is four units from the tiles on every outer face.
        float padX = 4 * Math.Min(1, 1 / pitchRatio), padY = 4 * Math.Min(1, pitchRatio);
        float l = 8 - padX, t = 5 - padY, r = w - 8 + padX, b = h - 9 + padY;
        if (style == ShelfStyle.RegistrationGrid)
        {
            for (int i = 0; i <= columns; i++)
            for (int j = 0; j <= rows; j++)
            {
                float x = Math.Clamp(i * 75, l, r), y = Math.Clamp(j * 75 - 2, t, b);
                line(Math.Max(l, x - 7), y, Math.Min(r, x + 7), y);
                line(x, Math.Max(t, y - 7), x, Math.Min(b, y + 7));
            }
            return;
        }
        Rect(l, t, r, b);
        if (style == ShelfStyle.InstrumentPanel)
        {
            Rect(l - 5, t - 5, r + 5, b + 5);
            foreach (float x in new[] { l - 2.5f, r + 2.5f })
                foreach (float y in new[] { t - 2.5f, b + 2.5f })
                    Rect(x - 1, y - 1, x + 1, y + 1);
        }
    }

    internal static bool ShowGuideTile(Box cell, int column, int row, Box frame, Box title)
    {
        var tile = new Box(cell.X + (column + 8f / 75) * cell.Width, cell.Y + (row + 5f / 75) * cell.Height,
            cell.Width * 59 / 75, cell.Height * 61 / 75);
        return tile.X > frame.X && tile.Y > frame.Y && tile.Right < frame.Right && tile.Bottom < frame.Bottom &&
            (title.Width == 0 || !tile.Overlaps(title, 1));
    }

    public static void Paint(Canvas canvas, IconShelf[] shelves, PrintOptions options)
    {
        foreach (var shelf in shelves)
        {
            var box = shelf.Bounds(options);
            var cell = shelf.Grid.Cell(options, 0, 0);
            int X(float x) => (int)MathF.Round(box.X + x * cell.Width / 75);
            int Y(float y) => (int)MathF.Round(box.Y + y * cell.Height / 75);
            Lines(shelf.Style, shelf.Columns, shelf.Rows, (x, y, r, b) => canvas.Line(X(x), Y(y), X(r), Y(b), .9f), (float)shelf.Grid.PitchX / shelf.Grid.PitchY);
            if (shelf.Title.Length == 0)
                continue;
            var label = TitleBounds(shelf, options);
            canvas.Text(shelf.Title, (int)label.X, (int)label.Y, (int)label.Height, .95f);
        }
    }

    internal static Box TitleBounds(IconShelf shelf, PrintOptions options)
    {
        var box = shelf.Bounds(options);
        float scale = shelf.Grid.Cell(options, 0, 0).Height / 75;
        int font = Math.Max(1, (int)MathF.Round(shelf.TitleSize * scale));
        int y = (int)MathF.Round(box.Bottom + (shelf.Style == ShelfStyle.PalletRack ? 13 : 3) * scale);
        int above = (int)MathF.Round(box.Y - 3 * scale) - font;
        if (shelf.TitleOnTop && above >= 0 || y + font > options.Page.Height)
            y = Math.Max(0, above);
        int width = (int)MathF.Ceiling(shelf.Title.Length * NativeText.MonoWidth(font));
        return new(Math.Clamp((int)box.Center.X - width / 2, 0, Math.Max(0, options.Page.Width - width)), y, width, font);
    }
}
