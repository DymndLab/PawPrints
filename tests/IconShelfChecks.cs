using Blueprint.Rendering;

static class IconShelfChecks
{
    public static void Run(Action<bool, string> check)
    {
        var options = new PrintOptions(Orientation: 3, CustomWidth: 1920, CustomHeight: 1080, FreeLayout: true);
        var sheet = BlankDrawing.Create("Workbench", options, default);
        options = sheet.Options;
        var desktop = options with { OutputTarget = DrawingOutput.DesktopBackground, CustomWidth = 3440, CustomHeight = 1440,
            WallpaperInsets = new(0, 0, 0, 48) };
        var measured = new ShelfGrid(76, 98);
        check(desktop.OutputPage == new PageSize(3440, 1440) && desktop.ContentOutput == new PageSize(3440, 1392) &&
            measured.Capacity(desktop) == (45, 14) &&
            Math.Abs(measured.Cell(desktop, 0, 1).Y * desktop.ContentOutput.Height / desktop.Page.Height - 98) < .01f,
            "Desktop shelves use the Explorer pitch inside the monitor work area");
        var small = desktop with { CustomWidth = 1024, CustomHeight = 800, WallpaperInsets = new(40, 8, 20, 48) };
        var work = BlankDrawing.Create("Wallpaper", small, default);
        var stamp = FinalPng.Prepare(work, "2026-12-07", 0, default);
        var noInset = small with { CustomWidth = small.ContentOutput.Width, CustomHeight = small.ContentOutput.Height, WallpaperInsets = default };
        var reference = FinalPng.Prepare(BlankDrawing.Create("Wallpaper", noInset, default), "2026-12-07", 0, default);
        check(stamp.Size == small.OutputPage && Enumerable.Range(0, reference.Size.Height).All(y =>
            stamp.Rgb.AsSpan(((y + 8) * 1024 + 40) * 3, reference.Size.Width * 3).SequenceEqual(
            reference.Rgb.AsSpan(y * reference.Size.Width * 3, reference.Size.Width * 3))),
            "Desktop export preserves every work-area pixel and pads all four taskbar edges");
        var restored = DrawingProjectCodec.Read(DrawingProjectCodec.Write(DrawingProject.Capture(work, new AnnotationDocument(work.Scene!), null)));
        check(restored.Content.Options.WallpaperInsets == small.WallpaperInsets &&
            (small with { OutputTarget = DrawingOutput.Image }).ContentOutput == small.OutputPage,
            "Taskbar settings survive drawing save and apply only to desktop output");
        var configured = measured with { MaxColumns = 6, MaxRows = 3 };
        var limited = desktop with { WallpaperIcons = new(configured, 96) };
        var shelf = new IconShelf(Guid.NewGuid(), measured, ShelfStyle.PalletRack, 8, 6, 4, 2);
        check(configured.Capacity(limited) == (6, 3) && shelf.Fit(limited) == shelf &&
            (shelf with { Grid = configured }).Fit(limited) is { Column: 2, Row: 1 },
            "Each shelf keeps its placement grid when the drawing is regenerated");
        foreach (var page in new PageSize[] { new(1920, 1080), new(2560, 1440), new(3440, 1440), new(3840, 2160), new(5120, 1440) })
        foreach (var edge in Enum.GetValues<TaskbarEdge>())
        foreach (bool compact in new[] { false, true })
        foreach (bool reserve in new[] { false, true })
        foreach (var preset in new[] { DesktopIcons.Small, DesktopIcons.Medium, DesktopIcons.Large })
        {
            var inset = reserve ? DesktopInsets.Taskbar(edge, compact) : default;
            var current = desktop with { CustomWidth = page.Width, CustomHeight = page.Height, WallpaperInsets = inset };
            var area = current.ContentOutput;
            var gridPreset = preset.GridFor(area);
            var (cols, rows) = gridPreset.Capacity(current);
            int thickness = reserve ? (compact && edge is (TaskbarEdge.Bottom or TaskbarEdge.Top) ? 32 : 48) : 0;
            var corner = gridPreset.Cell(current, cols - 1, rows - 1);
            check(inset.Left == (edge == TaskbarEdge.Left ? thickness : 0) && inset.Top == (edge == TaskbarEdge.Top ? thickness : 0) &&
                inset.Right == (edge == TaskbarEdge.Right ? thickness : 0) && inset.Bottom == (edge == TaskbarEdge.Bottom ? thickness : 0) &&
                area == new PageSize(page.Width - inset.Left - inset.Right, page.Height - inset.Top - inset.Bottom) &&
                gridPreset.Valid && gridPreset.Slot(current, corner.Center) == (cols - 1, rows - 1) &&
                corner.Right <= current.Page.Width + .01 && corner.Bottom <= current.Page.Height + .01,
                $"Shelf snap and work area at {page.Width}x{page.Height}, {edge}, compact={compact}, reserve={reserve}, icons={preset.IconPixels}");
        }
        check(DesktopIcons.Large.GridFor(new(3440, 1392)) == new ShelfGrid(107, 149) &&
            DesktopIcons.Medium.GridFor(new(3440, 1392)) == measured &&
            DesktopIcons.Small.GridFor(new(3440, 1392)) == new ShelfGrid(76, 85) &&
            DesktopIcons.Small.GridFor(new(3392, 1440)) == new ShelfGrid(75, 83),
            "Reference desktop presets match the observed ultrawide icon columns and rows");

        check(DesktopIcons.Small.GridFor(new(1920, 1032)) == new ShelfGrid(76, 84) &&
            DesktopIcons.Medium.GridFor(new(1920, 1032)) == new ShelfGrid(76, 100) &&
            DesktopIcons.Large.GridFor(new(1920, 1032)) == new ShelfGrid(106, 164) &&
            DesktopIcons.Large.GridFor(new(2560, 1392)) == new ShelfGrid(106, 149),
            "Default taskbar shelf pitches match Windows measurements at Full HD and QHD");
        var limitedSheet = BlankDrawing.Create("Custom desktop", limited, default);
        var savedOptions = DrawingProjectCodec.Read(DrawingProjectCodec.Write(DrawingProject.Capture(
            limitedSheet, new AnnotationDocument(limitedSheet.Scene!), null))).Content.Options;
        check(savedOptions.WallpaperIcons == limited.WallpaperIcons && savedOptions.WallpaperInsets.Bottom == 48 &&
            (configured with { MaxColumns = -1 }).Valid == false, "Desktop icon size, grid limits and taskbar height survive a project round trip");
        var doc = new AnnotationDocument(sheet.Scene!);
        var grid = new ShelfGrid(75, 80, 4, 7);
        var rack = new IconShelf(Guid.NewGuid(), grid, ShelfStyle.PalletRack, 2, 1, 5, 3, "Ground Support Equipment", 26);
        var cell = grid.Cell(options, 2, 1);
        check(grid.Slot(options, cell.Center) == (2, 1), "Shelf snapping uses output pixels on the larger working canvas");
        foreach (var style in new[] { ShelfStyle.RegistrationGrid, ShelfStyle.SheetBorderBox, ShelfStyle.InstrumentPanel })
        {
            List<(float X, float Y, float R, float B)> lines = [];
            ShelfPainting.Lines(style, 2, 2, (x, y, r, b) => lines.Add((x, y, r, b)));
            float Distance(float lo, float hi, float a, float b) => Math.Max(0, Math.Max(a - hi, lo - b));
            foreach (int row in new[] { 0, 1 })
            foreach (int col in new[] { 0, 1 })
            {
                float left = col * 75 + 8, top = row * 75 + 5, right = left + 59, bottom = top + 61;
                check(lines.All(l => Math.Max(Distance(Math.Min(l.X, l.R), Math.Max(l.X, l.R), left, right),
                    Distance(Math.Min(l.Y, l.B), Math.Max(l.Y, l.B), top, bottom)) >= 4),
                    $"{style} clears tile {col},{row} by at least four units");
            }
            check(lines.Any(l => l.X == 4 && l.R == 4) && lines.Any(l => l.X == 146 && l.R == 146) &&
                lines.Any(l => l.Y == 1 && l.B == 1) && lines.Any(l => l.Y == 145 && l.B == 145),
                $"{style} has equal nearest outer ink on all four sides");
        }
        var normal = new Box(0,0,75,75);
        var frame = new Box(20,20,710,410);
        var block = new Box(400,290,330,140);
        check(!ShelfPainting.ShowGuideTile(normal,0,1,frame,block) &&
            !ShelfPainting.ShowGuideTile(normal,4,0,frame,block) &&
            !ShelfPainting.ShowGuideTile(normal,5,4,frame,block) &&
            ShelfPainting.ShowGuideTile(normal,3,4,frame,block) &&
            ShelfPainting.ShowGuideTile(normal,5,4,frame,default),
            "Shortcut guides exclude the border and visible title block while using the space beside or beneath a hidden block");
        var bounds = rack.Bounds(options);
        check(ShelfPainting.TitleBounds(rack,options).Y >= bounds.Bottom &&
            ShelfPainting.TitleBounds(rack with { TitleOnTop=true },options).Bottom <= bounds.Y,
            "Bottom and top shelf titles clear the selected face");
        rack = rack with { TitleOnTop=true };
        var scene = sheet.Scene!.WithShelves([rack]);
        doc.Rebind(scene, [], [], true);
        doc.Undo();
        check(doc.Scene.Shelves.Length == 0, "Undo removes the placed shelf");
        doc.Redo();
        check(doc.Scene.Shelves.Single() == rack, "Redo restores shelf style, dimensions and title");
        var composed = AnnotationPainting.Compose(sheet with
        {
            Scene = scene
        }, [], default);
        var project = DrawingProjectCodec.Read(DrawingProjectCodec.Write(DrawingProject.Capture(composed, doc, null)));
        var reopened = project.Render(null, null, null, default);
        check(reopened.Scene!.Shelves.Single() == rack && reopened.Rgb.AsSpan().SequenceEqual(composed.Rgb) &&
            !sheet.Rgb.AsSpan().SequenceEqual(composed.Rgb), "Saved shelf reopens with identical printed ink and title");
        var final = FinalPng.Prepare(reopened, "2026-12-06", 0, default);
        check(final.Size == options.OutputPage && final.Encoded.Count > 0, "Shelf drawing exports at the chosen desktop resolution");
    }
}
