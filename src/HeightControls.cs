using Blueprint.Rendering;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using Vec = System.Numerics.Vector2;
namespace Blueprint;

public sealed partial class BlueprintMod
{
    static void BeginDirectDimension()
    {
        if (document == null)
            return;
        var views = document.Scene.Views.Where(HeightDimensions.Eligible).ToArray();
        if (views.Length == 0)
        {
            activePlaceTool = PlaceTool.None;
            ReportFailure("Add a front, side or isometric view for a height dimension.");
            return;
        }
        if (views.FirstOrDefault(v => v.Id == selectedCanvasView) is { } selected)
            BeginHeight(new(selected.Id));
        else
        {
            sourceViewPick = PlaceTool.Dimension;
            status = "Click the view to dimension. Right-click cancels.";
        }
    }

    static int selectedHeight = -1;
    static HeightDimension? dragHeight;
    static float heightGrabOffset;


    static void SelectHeight(int viewId)
    {
        SelectLabel(-1);
        SelectDetail(-1);
        selectedCanvasView = selectedText = selectedKitten = selectedSpec = selectedTable = -1;
        selectedHeight = viewId;
    }

    static void DeleteHeight(int viewId)
    {
        if (!CanEditAnnotations || document?.Scene.Dimensions.Any(d => d.ViewId == viewId) != true)
            return;
        QueueHeight(null, viewId);
        selectedHeight = -1;
    }


    static void QueueHeight(HeightDimension? dimension, int viewId)
    {
        if (ControlsLocked || sheet == null || document == null)
            return;
        var current = sheet;
        var labels = document.Labels.Select(l => l with { ManualPlacement = true }).ToArray();
        var dimensions = document.Scene.Dimensions.Where(d => d.ViewId != viewId).ToList();
        if (dimension != null)
            dimensions.Add(dimension);
        var scene = document.Scene.WithDimensions(dimensions.ToArray());
        renderKeepsDocument = true;
        composingLabels = true;
        progress = "Updating craft height";
        StartRender(token => AnnotationPainting.Compose(current with { Scene = scene }, labels, token) with { Notice = "Height dimension updated. Ctrl+Z undoes this change." });
    }


    static bool DrawHeightCanvas(Vec point, float factor, float2 origin, bool hovered, bool editable)
    {
        if (!editable)
        {
            dragHeight = null;
            return false;
        }
        var scene = document!.Scene;
        float2 Screen(float x, float y) => origin + new float2(x * factor, y * factor);
        void DrawMark(HeightMark mark, uint color)
        {
            var draw = ImGui.GetWindowDrawList();
            draw.AddLine(Screen(mark.X, mark.Top), Screen(mark.X, mark.TextBounds.Y - 10), color, 1.5f);
            draw.AddLine(Screen(mark.X, mark.TextBounds.Bottom + 10), Screen(mark.X, mark.Bottom), color, 1.5f);
            draw.AddLine(Screen(mark.X - 22, mark.Top), Screen(mark.X + 22, mark.Top), color, 1.5f);
            draw.AddLine(Screen(mark.X - 22, mark.Bottom), Screen(mark.X + 22, mark.Bottom), color, 1.5f);
            draw.AddRect(Screen(mark.TextBounds.X - 3, mark.TextBounds.Y - 3), Screen(mark.TextBounds.Right + 3, mark.TextBounds.Bottom + 3), color);
        }
        if (scene.Dimensions.FirstOrDefault(d => d.ViewId == selectedHeight) is { } selected)
            DrawMark(HeightDimensions.Place(scene, selected), 0xFF88D8FF);
        if (dragHeight is { } dragging)
        {
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            {
                dragHeight = null;
                return true;
            }
            var proposed = HeightDimensions.Move(scene, dragging, point.X + heightGrabOffset);
            var mark = HeightDimensions.Place(scene, proposed);
            proposed = HeightDimensions.Move(scene, proposed, mark.X + CanvasMotion.Limit(mark.Bounds, Vec.Zero, Options.Page).X);
            mark = HeightDimensions.Place(scene, proposed);
            bool clear = scene.Options.FreeLayout || !scene.Specs.Any(b => b.Bounds.Overlaps(mark.Bounds)) && !scene.Details.Any(d => d.Definition.Bounds.Overlaps(mark.Bounds)) && !PrintTables.Panels(scene, document.Labels).Any(t => t.Bounds.Overlaps(mark.Bounds));
            DrawMark(mark, clear ? 0xFF8EDD8E : 0xFF7777FF);
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeEW);
            if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                dragHeight = null;
                if (clear)
                {
                    if (Math.Abs(mark.X - HeightDimensions.Place(scene, dragging).X) > .01f)
                        QueueHeight(proposed, proposed.ViewId);
                }
                else
                    ReportFailure("Height unchanged: place it clear of tables and exploded details.");
            }
            return true;
        }
        if (!hovered || ControlsLocked || partMenuOpen)
            return false;
        var hit = scene.Dimensions.FirstOrDefault(d => canvasTarget?.Id == d.ViewId);
        if (hit == null)
            return false;
        var current = HeightDimensions.Place(scene, hit);
        DrawMark(current, 0xFFFFDD99);
        ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeEW);
        PrintUiText.Tooltip("Click to select; Delete removes. Drag height left/right - " + scene.Views.Single(v => v.Id == hit.ViewId).Name);
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            dragHeight = hit;
            heightGrabOffset = current.X - point.X;
            SelectHeight(hit.ViewId);
        }
        return true;
    }
}
