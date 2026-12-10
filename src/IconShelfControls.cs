using Blueprint.Rendering;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using Vec = System.Numerics.Vector2;

namespace Blueprint;

public sealed partial class BlueprintMod
{
    static ShelfGrid shelfGrid = new();
    static readonly string[] IconSizeNames = ["Small icons", "Medium icons", "Large icons"];
    static readonly DesktopIcons[] ShelfPresets = [DesktopIcons.Small, DesktopIcons.Medium, DesktopIcons.Large];
    static string? iconMatchMessage;
    static int shelfIconPixels = 48;
    static int shelfStyle, shelfMode, shelfTitlePosition;
    static readonly string[] ShelfTitlePositions = ["Bottom", "Top"];

    static void CenterShelfDialog()
    {
        var viewport = ImGui.GetWindowViewport();
        ImGui.SetNextWindowViewport(viewport.ID);
        ImGui.SetNextWindowPos(viewport.Pos + viewport.Size * .5f, ImGuiCond.Always, new float2(.5f, .5f));
    }

    static bool shelfDefaults, requestShelfName, newShelfName;
    static readonly ImInputString shelfName = new(512);
    static Guid selectedShelf, requestedShelfDelete;
    static IconShelf? shelfDraft, shelfOriginal, namingShelf;
    static (int X, int Y) shelfPress;
    static bool resizeShelf;

    static void ResetShelfInteraction()
    {
        shelfDraft = shelfOriginal = namingShelf = null;
        selectedShelf = Guid.Empty;
        requestShelfName = false;
    }

    static void OpenShelfPicker()
    {
        CancelPlacement();
        var icons = Options.WallpaperIcons;
        shelfGrid = profileDefaults.IconGrid ?? icons?.Grid ??
            (OperatingSystem.IsWindows() ? DesktopIcons.Medium.GridFor(Options.ContentOutput) : DesktopIcons.Medium.Grid);
        shelfIconPixels = profileDefaults.IconGrid != null ? profileDefaults.ShelfIconPixels : icons?.IconPixels ?? 48;
        iconMatchMessage = null;
        shelfStyle = (int)profileDefaults.ShelfStyle;
        shelfMode = profileDefaults.ShelfTitleMode;
        shelfTitlePosition = profileDefaults.ShelfTitleOnTop ? 1 : 0;
        shelfDefaults = false;
        ImGui.OpenPopup("Place Desktop Icon Shelf###ShelfPicker");
    }

    static void DrawShelfPicker()
    {
        if (!ImGui.IsPopupOpen("Place Desktop Icon Shelf###ShelfPicker"))
            return;
        CenterShelfDialog();
        if (!ImGui.BeginPopupModal("Place Desktop Icon Shelf###ShelfPicker", ImGuiWindowFlags.AlwaysAutoResize))
            return;
        var draw = ImGui.GetWindowDrawList();
        for (int i = 0; i < ShelfPainting.Styles.Length; i++)
        {
            if (i != 0)
                ImGui.SameLine();
            ImGui.BeginGroup();
            var start = ImGui.GetCursorScreenPos();
            if (ImGui.InvisibleButton("##shelfStyle" + i, new float2(128, 78)))
                shelfStyle = i;
            draw.AddRectFilled(start, start + new float2(128, 78), 0xff513819);
            ShelfPainting.Lines((ShelfStyle)i, 3, 2, (x, y, r, b) => draw.AddLine(start + new float2(8 + x * .48f, 4 + y * .43f),
                start + new float2(8 + r * .48f, 4 + b * .43f), 0xffeaded1));
            if (i == shelfStyle)
                draw.AddRect(start, start + new float2(128, 78), 0xff55cdff);
            ImGui.Text(ShelfPainting.Styles[i]);
            ImGui.EndGroup();
        }
        ImGui.Combo("Shelf title", ref shelfMode, ShelfPainting.Titles, ShelfPainting.Titles.Length);
        ImGui.Combo("Title position", ref shelfTitlePosition, ShelfTitlePositions, ShelfTitlePositions.Length);
        PrintUiText.Wrapped("Drag from the first shortcut tile to the last. Right-click your shelf to change its style or title.");
        if (ImGui.CollapsingHeader("Personalize icon settings"))
            DrawShelfIconSettings();
        ImGui.Checkbox("Use these choices by default", ref shelfDefaults);
        if (ImGui.Button("Cancel"))
            ImGui.CloseCurrentPopup();
        ImGui.SameLine();
        if (PrintUiStyle.PrimaryButton("Place shelf"))
        {
            var capacity = shelfGrid.Capacity(Options);
            if (capacity.Columns < 1 || capacity.Rows < 1)
                status = "The selected grid needs more space than this sheet.";
            else if (!shelfDefaults || SaveProfileSettings(profileDefaults with
            {
                ShelfStyle = (ShelfStyle)shelfStyle,
                ShelfTitleMode = shelfMode,
                ShelfTitleOnTop = shelfTitlePosition == 1,
                IconGrid = shelfGrid,
                ShelfIconPixels = shelfIconPixels
            }))
            {
                activePlaceTool = PlaceTool.IconShelf;
                ImGui.CloseCurrentPopup();
            }
            else
                ReportFailure(profileMessage ?? "Could not save the icon shelf defaults.");
        }
        ImGui.EndPopup();
    }

    static void TutorialGridSetting(string label, ref int value, Lesson lesson, string hint)
    {
        var start = ImGui.GetCursorScreenPos();
        ImGui.PushID(label);
        ImGui.SetNextItemWidth(Math.Max(ImGui.GetFrameHeight() * 3, ImGui.CalcItemWidth() - TutorialSegmentWidth));
        if (lesson == Lesson.IconSize)
            ImGui.SliderInt("##value", ref value, 16, 256, "%d px");
        else
            ImGui.InputInt("##value", ref value);
        PrintUiStyle.Help(hint);
        TutorialHelp(lesson, "help", start);
        ImGui.SameLine();
        ImGui.Text(label);
        PrintUiStyle.Help(hint);
        ImGui.PopID();
    }

    static void DrawShelfIconSettings()
    {
        var area = Options.ContentOutput;
        if (OperatingSystem.IsWindows())
        {
            int selected = Array.FindIndex(ShelfPresets, p => p.IconPixels == shelfIconPixels);
            if (ImGui.BeginCombo("Desktop icon size", selected >= 0 ? IconSizeNames[selected] : "Custom"))
            {
                for (int i = 0; i < ShelfPresets.Length; i++)
                    if (ImGui.Selectable(IconSizeNames[i], selected == i))
                    {
                        var preset = ShelfPresets[i];
                        shelfIconPixels = preset.IconPixels;
                        var grid = preset.GridFor(area);
                        shelfGrid = shelfGrid with { PitchX = grid.PitchX, PitchY = grid.PitchY,
                            OffsetX = Math.Min(shelfGrid.OffsetX, grid.PitchX - 1), OffsetY = Math.Min(shelfGrid.OffsetY, grid.PitchY - 1) };
                        iconMatchMessage = null;
                    }
                ImGui.EndCombo();
            }
            PrintUiText.Wrapped("Match reads the horizontal and vertical spacing from Windows Explorer once.");
            if (ImGui.Button("Match desktop spacing"))
            {
                if (DesktopCalibration.LiveGrid() is { } grid)
                {
                    shelfGrid = shelfGrid with { PitchX = grid.PitchX, PitchY = grid.PitchY,
                        OffsetX = Math.Min(shelfGrid.OffsetX, grid.PitchX - 1), OffsetY = Math.Min(shelfGrid.OffsetY, grid.PitchY - 1) };
                    iconMatchMessage = $"Read {grid.PitchX} x {grid.PitchY} px spacing.";
                }
                else iconMatchMessage = "Windows spacing unavailable. Choose a preset or enter spacing below.";
            }
            if (iconMatchMessage != null) PrintUiText.Wrapped(iconMatchMessage);
        }
        if (ImGui.TreeNode("Adjust grid"))
        {
            int x = shelfGrid.PitchX, y = shelfGrid.PitchY, ox = shelfGrid.OffsetX, oy = shelfGrid.OffsetY;
            TutorialGridSetting("Preview icon size", ref shelfIconPixels, Lesson.IconSize, "Size of the example shortcut square in the preview and placement guides.");
            TutorialGridSetting("Column spacing (px)", ref x, Lesson.Spacing, "Horizontal distance from one shortcut center to the next.");
            TutorialGridSetting("Row spacing (px)", ref y, Lesson.Spacing, "Vertical distance from one shortcut center to the next, including label space.");
            TutorialGridSetting("Left offset (px)", ref ox, Lesson.Offset, "Shift the first grid cell right from the left edge of the usable sheet.");
            TutorialGridSetting("Top offset (px)", ref oy, Lesson.Offset, "Shift the first grid cell down from the top edge of the usable sheet.");
            x = Math.Clamp(x, 32, 512);
            y = Math.Clamp(y, 32, 512);
            int cols = shelfGrid.MaxColumns, rows = shelfGrid.MaxRows;
            TutorialGridSetting("Grid columns (0 = fill)", ref cols, Lesson.Shelf, "Maximum columns available for placement. Zero uses every column that fits.");
            TutorialGridSetting("Grid rows (0 = fill)", ref rows, Lesson.Shelf, "Maximum rows available for placement. Zero uses every row that fits.");
            shelfGrid = new(x, y, Math.Clamp(ox, 0, x - 1), Math.Clamp(oy, 0, y - 1))
                { MaxColumns = Math.Clamp(cols, 0, 256), MaxRows = Math.Clamp(rows, 0, 256) };
            ImGui.TreePop();
        }
        var capacity = shelfGrid.Capacity(area);
        ImGui.Text($"{capacity.Columns} columns x {capacity.Rows} rows, spaced {shelfGrid.PitchX} x {shelfGrid.PitchY} px");
        DrawIconSpacingSample(shelfGrid, shelfIconPixels);
    }

    static string PickShelfTitle(int mode, string previous)
    {
        if (mode == 0 || mode == ShelfPainting.Titles.Length - 1)
            return "";
        if (mode != 1)
            return ShelfPainting.Titles[mode];
        var titles = ShelfPainting.Titles[2..^1].Where(t => t != previous).ToArray();
        return titles[Random.Shared.Next(titles.Length)];
    }

    static void ApplyShelf(IconShelf shelf, bool remove = false)
    {
        if (document == null || sheet == null || busy)
            return;
        var scene = document.Scene;
        var list = scene.Shelves.ToList();
        int i = list.FindIndex(s => s.Id == shelf.Id);
        if (remove)
        {
            if (i < 0)
                return;
            list.RemoveAt(i);
        }
        else if (i < 0)
            list.Add(shelf);
        else if (list[i] == shelf)
            return;
        else
            list[i] = shelf;
        QueueSceneAnnotation(scene.WithShelves(list.ToArray()), "Updating desktop shelf", remove ? "Shelf removed." : "Shelf updated.");
    }

    static void NameShelf(IconShelf shelf, bool creating)
    {
        namingShelf = shelf;
        newShelfName = creating;
        shelfName.SetValue(shelf.Title.AsSpan());
        requestShelfName = true;
    }

    static bool ShelfMenus(bool editable)
    {
        bool shown = false;
        if (ImGui.BeginPopup("Shelf actions"))
        {
            shown = true;
            var s = document?.Scene.Shelves.FirstOrDefault(v => v.Id == selectedShelf);
            if (s == null || !editable)
                ImGui.CloseCurrentPopup();
            else
            {
                if (ImGui.BeginMenu("Place title"))
                {
                    for (int i = 0; i < ShelfPainting.Titles.Length; i++)
                        if (ImGui.MenuItem(ShelfPainting.Titles[i]))
                        {
                            if (i == ShelfPainting.Titles.Length - 1)
                                NameShelf(s, false);
                            else
                                ApplyShelf(s with
                                {
                                    Title = PickShelfTitle(i, s.Title)
                                });
                        }
                    ImGui.EndMenu();
                }
                if (ImGui.BeginMenu("Title position"))
                {
                    for (int i = 0; i < ShelfTitlePositions.Length; i++)
                        if (ImGui.MenuItem(ShelfTitlePositions[i]))
                            ApplyShelf(s with { TitleOnTop = i == 1 });
                    ImGui.EndMenu();
                }
                if (ImGui.BeginMenu("Title size"))
                {
                    foreach (var (name, size) in new[] { ("Small", 15), ("Medium", 20), ("Large", 26), ("Extra large", 32) })
                        if (ImGui.MenuItem(name))
                            ApplyShelf(s with
                            {
                                TitleSize = size
                            });
                    ImGui.EndMenu();
                }
                if (ImGui.BeginMenu("Change style"))
                {
                    for (int i = 0; i < ShelfPainting.Styles.Length; i++)
                        if (ImGui.MenuItem(ShelfPainting.Styles[i]))
                            ApplyShelf(s with
                            {
                                Style = (ShelfStyle)i
                            });
                    ImGui.EndMenu();
                }
                if (ImGui.MenuItem("Remove shelf"))
                    ApplyShelf(s, true);
            }
            ImGui.EndPopup();
        }
        if (namingShelf is not { } item)
            return shown;
        bool focus = requestShelfName;
        if (focus)
        {
            ImGui.OpenPopup("Shelf title");
            requestShelfName = false;
        }
        CenterShelfDialog();
        if (ImGui.BeginPopupModal("Shelf title", ImGuiWindowFlags.AlwaysAutoResize))
        {
            if (focus)
                ImGui.SetKeyboardFocusHere();
            bool enter = ImGui.InputText("##ShelfTitle", shelfName, ImGuiInputTextFlags.EnterReturnsTrue);
            bool accept = PrintUiStyle.PrimaryButton("Accept") || enter;
            ImGui.SameLine();
            if (ImGui.Button("Cancel") || ImGui.IsKeyPressed(ImGuiKey.Escape) || accept)
            {
                shelfName.EvaluateLength();
                if (accept)
                    ApplyShelf(item with
                    {
                        Title = shelfName.ToString().Trim()
                    });
                else if (newShelfName)
                    ApplyShelf(item);
                namingShelf = null;
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
        return true;
    }

    static void DrawShelfGuides(ShelfGrid grid, PrintOptions options, float factor, float2 origin, uint color)
    {
        var draw = ImGui.GetWindowDrawList();
        var cell = grid.Cell(options, 0, 0);
        var (cols, rows) = grid.Capacity(options);
        var paper = PageLayout.Placement(options);
        var title = PageLayout.TitleBounds(options);
        const uint alpha = 102; // 40% of the 8-bit alpha channel.
        color = (color & 0x00ffffffu) | alpha << 24;
        var clip = ImGui.GetWindowPos();
        var end = clip + ImGui.GetWindowSize();
        float dx = cell.Width * factor, dy = cell.Height * factor;
        var start = origin + new float2(cell.X, cell.Y) * factor;
        int col = Math.Max(0, (int)MathF.Floor((clip.X - start.X) / dx)), row = Math.Max(0, (int)MathF.Floor((clip.Y - start.Y) / dy));
        for (int y = row; y < rows && start.Y + y * dy < end.Y; y++)
            for (int x = col; x < cols && start.X + x * dx < end.X; x++)
            {
                if (!ShelfPainting.ShowGuideTile(cell, x, y, paper, title)) continue;
                var at = start + new float2(x * dx, y * dy);
                float2 P(float a, float b) => at + new float2(a * dx / 75, b * dy / 75);
                draw.AddRect(P(8, 5), P(67, 66), color, 3);
                float iconWidth = 75f * shelfIconPixels / grid.PitchX;
                float iconHeight = 75f * shelfIconPixels / grid.PitchY;
                draw.AddRect(P((75 - iconWidth) / 2, 6), P((75 + iconWidth) / 2, 6 + iconHeight), color);
                draw.AddLine(P(14, 10 + iconHeight), P(61, 10 + iconHeight), color);
                draw.AddLine(P(23, 16 + iconHeight), P(52, 16 + iconHeight), color);
            }
    }

    static bool DrawShelfCanvas(Vec point, float factor, float2 origin, bool hovered, bool editable)
    {
        if (namingShelf is { } pending && newShelfName && sheet != null)
            DrawShelfOutline(pending, sheet.Options, factor, origin);
        if (ShelfMenus(editable))
            return true;
        bool placing = activePlaceTool == PlaceTool.IconShelf;
        if (document == null || !editable || (!placing && shelfDraft == null &&
            (activePlaceTool != PlaceTool.None || !CanEditAnnotations)))
            return false;
        var options = sheet!.Options;
        var shelves = document.Scene.Shelves;
        uint color = PlacementPreviews.ViewColor(options.Theme);
        var draw = ImGui.GetWindowDrawList();
        float2 Screen(float x, float y) => origin + new float2(x, y) * factor;
        var selected = shelves.FirstOrDefault(s => s.Id == selectedShelf);
        var hit = hovered ? shelves.LastOrDefault(s => s.Bounds(options).Contains(point) || s.Title.Length > 0 && ShelfPainting.TitleBounds(s, options).Contains(point)) : null;
        bool grip = false;
        if (selected != null && !placing)
        {
            var box = selected.Bounds(options);
            var corner = Screen(box.Right, box.Bottom);
            draw.AddRectFilled(corner - new float2(5), corner + new float2(5), color);
            grip = hovered && Vec.Distance(point, new(box.Right, box.Bottom)) * factor <= 10;
            if (grip)
                hit = selected;
        }
        if (placing && ImGui.IsKeyPressed(ImGuiKey.Escape))
        {
            activePlaceTool = PlaceTool.None;
            shelfDraft = shelfOriginal = null;
            return true;
        }
        if (placing || shelfDraft != null)
            DrawShelfGuides(shelfDraft?.Grid ?? shelfGrid, options, factor, origin, color);
        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            if (placing || shelfDraft != null)
            {
                shelfDraft = shelfOriginal = null;
                activePlaceTool = PlaceTool.None;
                return true;
            }
            if (hit != null)
            {
                SelectCanvasObject(null);
                selectedShelf = hit.Id;
                ImGui.OpenPopup("Shelf actions");
                return true;
            }
        }
        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            if (!placing && hit == null)
            {
                selectedShelf = Guid.Empty;
                return false;
            }
            SelectCanvasObject(null);
            shelfOriginal = placing ? null : hit;
            var grid = placing ? shelfGrid : hit!.Grid;
            shelfPress = grid.Slot(options, point);
            resizeShelf = grip;
            shelfDraft = placing ? new(Guid.NewGuid(), grid, (ShelfStyle)shelfStyle, shelfPress.X, shelfPress.Y, 1, 1, TitleOnTop: shelfTitlePosition == 1) : hit;
            selectedShelf = shelfDraft!.Id;
        }
        if (shelfDraft is not { } draft)
            return placing;
        if (ImGui.IsKeyPressed(ImGuiKey.Escape))
        {
            shelfDraft = shelfOriginal = null;
            activePlaceTool = PlaceTool.None;
            return true;
        }
        var p = draft.Grid.Slot(options, point);
        var (cols, rows) = draft.Grid.Capacity(options);
        if (shelfOriginal is { } old)
        {
            int dx = p.X - shelfPress.X, dy = p.Y - shelfPress.Y;
            draft = resizeShelf ? old with
            {
                Columns = Math.Clamp(old.Columns + dx, 1, cols - old.Column),
                Rows = Math.Clamp(old.Rows + dy, 1, rows - old.Row)
            }
                : old with
                {
                    Column = Math.Clamp(old.Column + dx, 0, cols - old.Columns),
                    Row = Math.Clamp(old.Row + dy, 0, rows - old.Rows)
                };
        }
        else
            draft = draft with
            {
                Column = Math.Min(p.X, shelfPress.X),
                Row = Math.Min(p.Y, shelfPress.Y),
                Columns = Math.Abs(p.X - shelfPress.X) + 1,
                Rows = Math.Abs(p.Y - shelfPress.Y) + 1
            };
        shelfDraft = draft;
        DrawShelfOutline(draft, options, factor, origin);
        if (ImGui.IsMouseReleased(ImGuiMouseButton.Left))
        {
            bool creating = shelfOriginal == null;
            shelfDraft = shelfOriginal = null;
            activePlaceTool = PlaceTool.None;
            if (creating && shelfMode == ShelfPainting.Titles.Length - 1)
                NameShelf(draft, true);
            else
                ApplyShelf(creating ? draft with
                {
                    Title = PickShelfTitle(shelfMode, shelves.LastOrDefault()?.Title ?? "")
                } : draft);
        }
        return true;
    }

    static void DrawShelfOutline(IconShelf draft, PrintOptions options, float factor, float2 origin)
    {
        var draw = ImGui.GetWindowDrawList();
        uint color = PlacementPreviews.ViewColor(options.Theme);
        float2 Screen(float x, float y) => origin + new float2(x, y) * factor;
        var b = draft.Bounds(options);
        var cell = draft.Grid.Cell(options, 0, 0);
        ShelfPainting.Lines(draft.Style, draft.Columns, draft.Rows, (x, y, r, bottom) =>
            draw.AddLine(Screen(b.X + x * cell.Width / 75, b.Y + y * cell.Height / 75), Screen(b.X + r * cell.Width / 75, b.Y + bottom * cell.Height / 75), color), (float)draft.Grid.PitchX / draft.Grid.PitchY);
    }
}
