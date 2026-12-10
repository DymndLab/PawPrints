using System.Diagnostics;
using System.IO.Compression;
using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace Blueprint;

public sealed partial class BlueprintMod
{
    enum Lesson { Shelf, IconSize, Spacing, Offset, Detail, Primary, Secondary, Exploded, Scale, GroupSpacing, Grid, PartLabel, Flagnote, Height, Kitten, Pose, Orthographic }
    sealed record Tutorial(string Name, string File, params string[] Steps);
    static readonly Tutorial[] tutorials =
    [
        new("Shelf placement grid", "icon-grid-limits",
            "Set Grid columns and Grid rows to choose how much of the sheet is available for placing shelves. Use the plus and minus buttons for small changes, or click a number and type a new count. Enter 0 to fill the available space in that direction. Choose Place shelf, then drag across the cells your shelf should occupy."),
        new("Preview icon size", "preview-icon-size",
            "Drag Preview icon size to see how your desktop shortcuts will look on the sheet. The icons grow or shrink around their centers, so you can judge how much room their labels will have."),
        new("Column and row spacing", "icon-grid-spacing",
            "Adjust Column spacing to move neighboring icons closer together or farther apart across the sheet. Row spacing does the same from top to bottom. The first icon stays in place and the icons keep their size."),
        new("Left and top offset", "icon-grid-offset",
            "Adjust Left offset to move the entire icon grid right, or Top offset to move it down. Use these when the gaps between your shortcuts look right but the first shortcut sits a little off its shelf."),
        new("Place and edit a detail view", "detail-source",
            "Click Detail View, then drag from the center of the feature you want to magnify to draw a circle around it. Click the sheet where you want the magnified view to sit.",
            "After placement, drag the letter beside the source circle to move it to another feature, or drag the rim to change what it includes. Drag the caption beneath the magnified view to move that view. Right-click its caption and choose Adjust Scale to change the magnification."),
        new("Place a primary view", "01-primary",
            "Click Primary View to see the available viewing directions. Choose a direction to preview your craft on the drawing. Drag the preview into position, then click inside it or press Enter to place it."),
        new("Place a secondary view", "projections",
            "Click Secondary View and select the primary view you want to project from. You can also right-click its caption and choose Project view. Move the pointer around the primary view to preview the projection, then click to place it. While the views are linked, moving or scaling the primary view also moves or scales its secondary view."),
        new("Build an exploded view", "07-exploded-typed",
            "Click Exploded View to choose which parts of your craft to show. Right-click a part and choose Set as root to start with that part as the core of your exploded assembly. Clicking another part hides its branch, including every part attached through it on the way out from the root. Click it again to restore the branch.",
            "Place the view on your sheet, then drag its parts apart to show how they fit together. Hold Shift to move one part of a radial group, Alt to slide the group along its host, or both keys to slide just one part."),
        new("Scale orthographic and isometric views", "02-scale",
            "Right-click a view caption and choose Adjust Scale. Drag the slider or enter a drawing scale directly. Linked orthographic views change scale together. Isometric, three-quarter and other independent views each have their own scale."),
        new("Adjust projection group spacing", "10-spacing",
            "Click a linked view's caption to show the corner handles. Drag a corner to resize the views and spread their centers apart together. Hold Alt before dragging to change only the spacing, or Shift to resize the views around their existing centers."),
        new("Arrange views on a grid", "08-grid",
            "Choose a grid and check the views you want to include. Click the P on the view you want to use as the primary. Drag it to another cell and its linked views will follow.",
            "You can move a secondary view along its projection line to adjust its spacing. If you drag it out of alignment, PawPrints asks whether to break the link. Choose Start editing when the arrangement is ready."),
        new("Place and edit a part label", "03-label",
            "Click Part Label and move over the craft until the part you want highlights. Click where the leader should attach, then click the sheet where you want the part name. Drag the lettering to reposition it, or drag the handle on the part to adjust where the leader points."),
        new("Place a flagnote", "04-flagnote",
            "Click Flagnote, then click the feature you want to call out. Click where you want the note to sit, type your text and choose Confirm flagnote. Without a flagnote table, the text appears on the leader line. With a table, the leader shows a numbered flag and the matching table entry contains your text."),
        new("Place a craft height dimension", "05-height",
            "Click Dimension and select the view you want to measure. If a view is already selected, PawPrints uses it straight away. Move the height bracket to either side and click to place it. You can drag the measurement later to give it more room."),
        new("Place a kitten for scale", "06-kitten",
            "Click Kitten for Scale and choose Place in view. Click a view to match its orientation, then click where you want the kitten to stand. Try it once on a front view and again on an isometric view to see the kitten turn with the craft. You can also choose an orientation yourself. Banana for Scale works the same way."),
        new("Pose a part for the drawing", "09-pose",
            "Right-click the part you want to pose and choose Adjust Pose. If the part has more than one animation, select the one you want. Choose This view only to show a door open in one view and closed in another. Choose All views to share the pose. Drag Position to the point you want and click Done."),
        new("Understanding orthographic views", "orthographic-views",
            "Imagine looking straight at the front of the lander, then straight down from above, then straight at its right side. Each view shows the same craft at the same scale. Features farther from you keep their size.",
            "Follow a landing foot between views. Front and top show how far it sits to one side. Front and right side show its height. Top and right side show how far it reaches forward or back.")
    ];
    const string TutorialPopup = "PawPrints tutorials";
    static Lesson? tutorialTopic;
    static TutorialClip? tutorialClip;
    static PreviewTexture? tutorialTexture;
    static string? tutorialError;
    static long tutorialStarted;
    static float2 tutorialWindowSize = new(604, 540);

    static void ReleaseTutorial()
    {
        tutorialTexture?.Dispose();
        tutorialTexture = null;
        tutorialClip = null;
        tutorialError = null;
    }

    static void SelectTutorial(Lesson? lesson)
    {
        if (lesson != tutorialTopic) ReleaseTutorial();
        tutorialTopic = lesson;
        tutorialStarted = Stopwatch.GetTimestamp();
    }

    static void OpenTutorials(Lesson? lesson = null)
    {
        SelectTutorial(lesson);
        ImGui.OpenPopup(TutorialPopup);
    }

    static float TutorialSegmentWidth => MathF.Ceiling(ImGui.GetFrameHeight() * 1.08f);

    static bool TutorialToolButton(string label, Lesson lesson, bool active, bool disabled)
    {
        var start = ImGui.GetCursorScreenPos();
        float width = Math.Max(1, ImGui.GetContentRegionAvail().X - 1 - TutorialSegmentWidth);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 0f);
        ImGui.BeginDisabled(disabled);
        var size = new float2(width, 0);
        bool clicked = active ? PrintUiStyle.YellowButton(label, size) : ImGui.Button(label, size);
        SquareTutorialJoin(rightEdge: true, active);
        PrintUiStyle.ShowUnavailableCursor(disabled);
        ImGui.EndDisabled();
        ImGui.PopStyleVar();
        TutorialHelp(lesson, label, start, active);
        return clicked;
    }

    // Keep the native rounding at the outside edges. Fill just the corners at the divider.
    static void SquareTutorialJoin(bool rightEdge, bool active)
    {
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        float radius = Math.Min(ImGui.GetStyle().FrameRounding, Math.Min(max.X - min.X, max.Y - min.Y) * .5f);
        if (radius <= 0) return;
        uint fill = active ? ImGui.GetColorU32(KSA.ConsoleStyle.Pending) :
            ImGui.GetColorU32(ImGui.IsItemHovered() ? ImGui.IsItemActive() ? ImGuiCol.ButtonActive : ImGuiCol.ButtonHovered : ImGuiCol.Button);
        float x = rightEdge ? max.X - radius : min.X;
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(new float2(x, min.Y), new float2(x + radius, min.Y + radius), fill);
        draw.AddRectFilled(new float2(x, max.Y - radius), new float2(x + radius, max.Y), fill);
    }

    static void TutorialHelp(Lesson lesson, string id, float2 start, bool active = false)
    {
        ImGui.SameLine(0, 0);
        ImGui.PushID(id);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 0f);
        ImGui.PushStyleColor(ImGuiCol.Text, 0xFFDFC1A8u);
        if (lesson == Lesson.IconSize)
            ImGui.PushStyleColor(ImGuiCol.Button, ImGui.GetColorU32(ImGuiCol.FrameBg));
        var size = new float2(TutorialSegmentWidth, ImGui.GetFrameHeight());
        bool open = active ? PrintUiStyle.YellowButton("?##Tutorial", size) : ImGui.Button("?##Tutorial", size);
        SquareTutorialJoin(rightEdge: false, active);
        ImGui.PopStyleColor(lesson == Lesson.IconSize ? 2 : 1);
        ImGui.PopStyleVar();

        var seam = ImGui.GetItemRectMin();
        var end = ImGui.GetItemRectMax();
        var draw = ImGui.GetWindowDrawList();
        uint border = ImGui.GetColorU32(ImGuiCol.Border);
        var style = ImGui.GetStyle();
        if (style.FrameBorderSize > 0)
        {
            var shadowOffset = new float2(1, 1);
            draw.AddRect(start + shadowOffset, end + shadowOffset, ImGui.GetColorU32(ImGuiCol.BorderShadow),
                style.FrameRounding, ImDrawFlags.None, style.FrameBorderSize);
            draw.AddRect(start, end, border, style.FrameRounding, ImDrawFlags.None, style.FrameBorderSize);
        }
        draw.AddLine(seam, new float2(seam.X, end.Y), border);
        PrintUiStyle.Help("Watch: " + tutorials[(int)lesson].Name);
        if (open) OpenTutorials(lesson);
        DrawTutorialWindow();
        ImGui.PopID();
    }

    static void DrawTutorialWindow()
    {
        if (!ImGui.IsPopupOpen(TutorialPopup)) return;
        var viewport = ImGui.GetWindowViewport();
        ImGui.SetNextWindowViewport(viewport.ID);
        ImGui.SetNextWindowPos(viewport.Pos + viewport.Size * .5f, ImGuiCond.Appearing, new float2(.5f, .5f));
        ImGui.SetNextWindowSize(new float2(Math.Min(tutorialWindowSize.X, viewport.Size.X - 12),
            Math.Min(tutorialWindowSize.Y, viewport.Size.Y - 12)), ImGuiCond.Appearing);
        if (!ImGui.BeginPopupModal(TutorialPopup)) return;
        tutorialWindowSize = ImGui.GetWindowSize();
        try
        {
            if (tutorialTopic.HasValue)
            {
                if (ImGui.Button("All tutorials")) SelectTutorial(null);
                ImGui.SameLine();
                if (ImGui.Button("Replay")) tutorialStarted = Stopwatch.GetTimestamp();
                ImGui.SameLine();
            }
            if (ImGui.Button("Close##Tutorials") || ImGui.IsKeyPressed(ImGuiKey.Escape))
            {
                SelectTutorial(null);
                ImGui.CloseCurrentPopup();
                return;
            }
            ImGui.Separator();
            if (tutorialTopic is not { } lesson)
            {
                ImGui.Text("Desktop icon shelves");
                for (int i = 0; i < tutorials.Length; i++)
                {
                    if ((Lesson)i == Lesson.Detail)
                    {
                        ImGui.Separator();
                        ImGui.Text("Drawing tools");
                    }
                    if ((Lesson)i == Lesson.Orthographic)
                    {
                        ImGui.Separator();
                        ImGui.Text("Projection concepts");
                    }
                    if (ImGui.Selectable(tutorials[i].Name, false, ImGuiSelectableFlags.NoAutoClosePopups))
                        SelectTutorial((Lesson)i);
                }
                return;
            }
            var entry = tutorials[(int)lesson];
            if (tutorialClip == null && tutorialError == null)
            {
                try
                {
                    using var stream = typeof(BlueprintMod).Assembly.GetManifestResourceStream("PawPrints.Tutorials." + entry.File + ".clip")
                        ?? throw new InvalidDataException("Missing tutorial: " + entry.File);
                    var clip = TutorialClip.Load(stream, out var pixels);
                    tutorialTexture = new PreviewTexture(clip.Width, clip.Height, pixels);
                    tutorialClip = clip;
                    tutorialStarted = Stopwatch.GetTimestamp();
                }
                catch (Exception e)
                {
                    PrintDiagnostics.Error("tutorial.load", e);
                    tutorialError = "This tutorial could not be displayed.";
                }
            }
            if (tutorialError != null) PrintUiText.Wrapped($"{entry.Name}: {tutorialError}");
            else if (tutorialTexture?.Image is { } texture && tutorialClip is { } animation)
            {
                float width = Math.Max(1, tutorialWindowSize.X - 2 * ImGui.GetStyle().WindowPadding.X);
                var style = ImGui.GetStyle();
                // One item gap after the animation and two around each paragraph break.
                float captionHeight = (2 * entry.Steps.Length - 1) * style.ItemSpacing.Y;
                foreach (string paragraph in entry.Steps)
                    captionHeight += LayoutTutorialParagraph(paragraph, width, drawText: false);
                var position = ImGui.GetWindowPos();
                float fixedHeight = ImGui.GetCursorScreenPos().Y - position.Y + ImGui.GetScrollY()
                    + captionHeight + style.WindowPadding.Y + 1;
                float height = Math.Min(MathF.Ceiling(fixedHeight + width / animation.AspectRatio),
                    viewport.WorkSize.Y - 12);
                ImGui.SetWindowSize(new float2(tutorialWindowSize.X, height));
                float top = Math.Clamp(position.Y, viewport.WorkPos.Y + 6,
                    Math.Max(viewport.WorkPos.Y + 6, viewport.WorkPos.Y + viewport.WorkSize.Y - height - 6));
                if (top != position.Y) ImGui.SetWindowPos(new float2(position.X, top));
                float imageWidth = Math.Clamp((height - fixedHeight) * animation.AspectRatio, 0, width);
                if (imageWidth > 0)
                {
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (width - imageWidth) / 2);
                    animation.Draw(texture, Stopwatch.GetElapsedTime(tutorialStarted).TotalSeconds, imageWidth);
                }
                for (int i = 0; i < entry.Steps.Length; i++)
                {
                    if (i > 0) ImGui.Spacing();
                    LayoutTutorialParagraph(entry.Steps[i], width, drawText: true);
                }
            }
        }
        finally { ImGui.EndPopup(); }
    }

    static float LayoutTutorialParagraph(string text, float width, bool drawText)
    {
        var origin = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        uint color = ImGui.GetColorU32(0xff70caffu); // Warm yellow (#FFCA70) for lesson guidance.
        float height = 0;
        int start = 0;
        while (start < text.Length)
        {
            int end = start;
            float lineWidth = 0;
            do
            {
                int next = text.IndexOf(' ', end == start ? start : end + 1);
                if (next < 0) next = text.Length;
                float measured = ImGui.CalcTextSize(text[start..next]).X;
                if (end > start && measured > width) break;
                end = next;
                lineWidth = measured;
            } while (end < text.Length);
            if (drawText)
                draw.AddText(origin + new float2(Math.Max(0, (width - lineWidth) / 2), height),
                    color, text[start..end]);
            height += ImGui.GetTextLineHeight();
            start = end + 1;
        }
        if (drawText) ImGui.Dummy(new float2(width, height));
        return height;
    }
}

// Every frame addresses tiles in one immutable texture. Playback uploads only on lesson changes.
sealed class TutorialClip
{
    const int Tile = 24, Stride = Tile + 2;
    readonly ushort[] tiles;
    readonly int frames, fps, atlasColumns;
    readonly int frameWidth, frameHeight, tileColumns, tileRows;
    public float AspectRatio => (float)frameWidth / frameHeight;
    public int Width => atlasColumns * Stride;
    public int Height { get; }

    TutorialClip(int frames, int fps, int columns, int rows, int frameWidth, int frameHeight, ushort[] tiles)
    {
        this.frames = frames;
        this.fps = fps;
        this.frameWidth = frameWidth;
        this.frameHeight = frameHeight;
        tileColumns = (frameWidth + Tile - 1) / Tile;
        tileRows = (frameHeight + Tile - 1) / Tile;
        atlasColumns = columns;
        Height = rows * Stride;
        this.tiles = tiles;
    }

    public static TutorialClip Load(Stream source, out byte[] pixels)
    {
        using var inflated = new ZLibStream(source, CompressionMode.Decompress);
        using var reader = new BinaryReader(inflated);
        uint header = reader.ReadUInt32();
        if (header is not (0x31545050 or 0x32545050 or 0x33545050)) throw new InvalidDataException("Invalid tutorial header.");
        int frames = reader.ReadInt32(), fps = reader.ReadInt32(), cols = reader.ReadInt32(), rows = reader.ReadInt32();
        int frameWidth = header == 0x33545050 ? reader.ReadInt32() : 432;
        int frameHeight = header == 0x31545050 ? 312 : reader.ReadInt32();
        if (frames is < 1 or > 1200 || fps is < 1 or > 60 || cols is < 1 or > 64 || rows is < 1 or > 128 || frameWidth is < 1 or > 864 || frameHeight is < 1 or > 432)
            throw new InvalidDataException("Invalid tutorial dimensions.");
        var tiles = new ushort[frames * ((frameWidth + Tile - 1) / Tile) * ((frameHeight + Tile - 1) / Tile)];
        for (int i = 0; i < tiles.Length; i++)
        {
            tiles[i] = reader.ReadUInt16();
            if (tiles[i] >= cols * rows) throw new InvalidDataException("Invalid tutorial tile.");
        }
        var clip = new TutorialClip(frames, fps, cols, rows, frameWidth, frameHeight, tiles);
        pixels = new byte[clip.Width * clip.Height * 4];
        inflated.ReadExactly(pixels);
        return clip;
    }

    public void Draw(ImTextureRef texture, double seconds, float maxWidth)
    {
        float scale = maxWidth / frameWidth;
        if (scale <= 0) return;
        int index = (int)(seconds * fps % frames) * tileColumns * tileRows;
        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        for (int row = 0; row < tileRows; row++)
            for (int col = 0; col < tileColumns; col++)
            {
                int tile = tiles[index++];
                float x = tile % atlasColumns * Stride + 1, y = tile / atlasColumns * Stride + 1;
                int width = Math.Min(Tile, frameWidth - col * Tile);
                int height = Math.Min(Tile, frameHeight - row * Tile);
                draw.AddImage(texture, start + new float2(col, row) * (Tile * scale),
                    start + new float2(col * Tile + width, row * Tile + height) * scale,
                    new float2(x / Width, y / Height), new float2((x + width) / Width, (y + height) / Height));
            }
        ImGui.Dummy(new float2(frameWidth, frameHeight) * scale);
    }
}
