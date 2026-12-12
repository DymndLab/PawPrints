using Blueprint.Rendering;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using Vec = System.Numerics.Vector2;

namespace Blueprint;

public sealed partial class BlueprintMod
{
    enum PlaceTool { None, Text, Label, Flagnote, Dimension, VehicleSpecs, PartSpecs, Kitten, Banana, Wear, IconShelf, Detail }
    static ViewRegion? detailParent;
    static bool CircularGesture => circleResize != null || activePlaceTool == PlaceTool.Detail && detailParent != null;
    sealed record CircleResize(RenderScene Scene, RenderedDetail Inset, SourceCircleMark Mark, ProjectionFrame Parent, Vec Press, bool Moving,
        (int X, int Y, int Width, byte Alpha)[] LetterInk);
    static CircleResize? circleResize;
    static Vec detailCenter;
    static float detailRadius;

    static (int, int, int, byte)[] SourceLetterInk(SourceCircleMark mark, int id)
    {
        // Render the same caption glyph once at press time, including its native antialiasing.
        int w = (int)Math.Ceiling(mark.Letter.Width) + 2, h = (int)mark.Letter.Height;
        var glyph = new Canvas(new byte[w * h * 3], w, h, new(255));
        mark.PrintLetter(glyph, id, 0, 0);
        NativeText.Apply(glyph.Pixels, w, h, glyph.Runs);
        var runs = new List<(int, int, int, byte)>();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w;)
            {
                byte alpha = glyph.Pixels[(y * w + x) * 3];
                int end = x + 1;
                while (end < w && glyph.Pixels[(y * w + end) * 3] == alpha) end++;
                if (alpha > 0) runs.Add((x, y, end - x, alpha));
                x = end;
            }
        return runs.ToArray();
    }

    static (PrintOptions Options, SheetPaper Paper)? circlePaper;

    static void DrawSourceBoundary(SourceCircleMark mark, float scale, float2 origin, uint ink)
    {
        var options = document!.Scene.Options;
        if (circlePaper == null || !ReferenceEquals(circlePaper.Value.Options, options))
        {
            var colors = SheetLayout.Colors(options.Theme);
            circlePaper = (options, new(options.Page.Width, options.Page.Height, colors.Paper, colors.Ink, options));
        }
        var paper = circlePaper.Value.Paper;
        var draw = ImGui.GetWindowDrawList();
        foreach (var (y, left, right) in mark.KnockoutSpans(paper.Width, paper.Height))
        {
            var row = paper.AtRow(y);
            // A single quad per strip of paper or grid ink avoids submitting individual grain pixels.
            for (int x = left; x < right;)
            {
                int end = x + 1, grid = row.Grid(x);
                while (end < right && row.Grid(end) == grid) end++;
                var rgb = System.Numerics.Vector3.Clamp(row.At((x + end) / 2), System.Numerics.Vector3.Zero, new(255));
                uint color = 0xff000000 | (uint)rgb.X | (uint)rgb.Y << 8 | (uint)rgb.Z << 16;
                draw.AddRectFilled(origin + new float2(x, y) * scale, origin + new float2(end, y + 1) * scale, color);
                x = end;
            }
        }
        draw.AddCircle(origin + new float2(mark.Center.X, mark.Center.Y) * scale, Math.Max(1, mark.Radius * scale), ink, 0,
            Math.Max(1, 1.8f * scale));
    }

    static bool DrawSourceCircleResize(Vec point, float scale, float2 origin, bool hovered, bool editable)
    {
        float2 Screen(Vec p) => origin + new float2(p.X, p.Y) * scale;
        var scene = document?.Scene;
        if (ImGui.BeginPopup("Detail source letter"u8))
        {
            try
            {
                partMenuOpen = true;
                if (editable && document?.Details.FirstOrDefault(d => d.Id == detailCaptionMenuId) is { Magnification: not null } target)
                    DrawDetailFontSize(target, sourceLetter: true);
                else ImGui.CloseCurrentPopup();
            }
            finally { ImGui.EndPopup(); }
            return true;
        }
        if (circleResize is not { } drag)
        {
            circlePaper = null;
            if (!editable || !hovered || scene == null || ControlsLocked || activePlaceTool != PlaceTool.None || pickingPartTool || partMenuOpen)
                return false;
            for (int i = scene.Details.Length - 1; i >= 0; i--)
            {
                var inset = scene.Details[i];
                if (inset.Definition.SourceIssue != DetailSourceIssue.None || inset.Definition.Magnification is not { } lens ||
                    scene.Views.FirstOrDefault(v => v.Id == lens.Parent) is not { Frame: { } frame } parent) continue;
                var mark = lens.SourceMark(parent, inset.Definition.LetterFont(scene.Options));
                var box = mark.Letter;
                float pad = 3 / scale;
                bool letter = new Box(box.X - pad, box.Y - pad, box.Width + 2 * pad, box.Height + 2 * pad).Contains(point);
                if (!letter && Math.Abs(Vec.Distance(point, mark.Center) - mark.Radius) > 5 / scale) continue;
                ImGui.SetMouseCursor(letter ? ImGuiMouseCursor.ResizeAll : ImGuiMouseCursor.Hand);
                if (ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                {
                    if (!letter) return false;
                    detailCaptionMenuId = inset.Definition.Id;
                    detailFontSize = inset.Definition.LetterFont(scene.Options);
                    ImGui.OpenPopup("Detail source letter"u8);
                    return true;
                }
                if (!ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                {
                    PrintUiText.Tooltip(letter ? "Drag to move the source circle. Right-click to change the letter size."
                        : "Drag the rim inward or outward to resize the source circle.");
                    return true;
                }
                SelectCanvasObject(new(DrawingObjectKind.View, inset.Definition.ViewId));
                circleResize = new(scene, inset, mark, frame, point, letter, SourceLetterInk(mark, inset.Definition.Id));
                return true;
            }
            return false;
        }
        if (!editable || !ReferenceEquals(scene, drag.Scene) || ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            circleResize = null;
            return true;
        }
        ImGui.SetMouseCursor(drag.Moving ? ImGuiMouseCursor.ResizeAll : ImGuiMouseCursor.Hand);
        var offset = point - drag.Press;
        float radius = drag.Moving ? drag.Mark.Radius : drag.Mark.DragRadius(drag.Press, point);
        var previewMark = drag.Mark with { Center = drag.Moving ? drag.Mark.Center + offset : drag.Mark.Center, Radius = radius };
        var draw = ImGui.GetWindowDrawList();
        uint color = PlacementPreviews.ViewColor(scene!.Options.Theme);
        DrawSourceBoundary(previewMark, scale, origin, color);
        draw.AddLine(Screen(previewMark.Rim), Screen(previewMark.Rim + new Vec(22, -22)), color, 2);
        var letterOrigin = Screen(new(previewMark.Letter.X, previewMark.Letter.Y));
        foreach (var run in drag.LetterInk)
            draw.AddRectFilled(letterOrigin + new float2(run.X, run.Y) * scale,
                letterOrigin + new float2(run.X + run.Width, run.Y + 1) * scale, (color & 0xffffff) | (uint)run.Alpha << 24);
        var lensToResize = drag.Inset.Definition.Magnification!;
        float metres = radius / drag.Parent.Scale;
        var boxOrigin = drag.Inset.Definition.Bounds;
        var insetCenter = new Vec(boxOrigin.X + 12 + drag.Inset.Frame.Width / 2f, boxOrigin.Y + 12 + drag.Inset.Frame.Height / 2f);
        if (!drag.Moving) draw.AddCircle(Screen(insetCenter), metres * drag.Inset.Frame.Scale * scale, color, 72, 2);
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            circleResize = null;
            if (ImGui.IsMouseReleased(ImGuiMouseButton.Left) && (drag.Moving ? offset.Length() : Math.Abs(radius - drag.Mark.Radius)) * scale >= 1)
            {
                try
                {
                    QueueDetail(drag.Moving ? drag.Inset.Definition with { Magnification = lensToResize.MoveSource(drag.Parent, offset) }
                        : lensToResize.ResizeSource(drag.Inset, metres, scene.Options));
                }
                catch (InvalidOperationException error) { ReportFailure(error.Message); }
            }
        }
        return true;
    }

    static bool DrawCircularPlacement(Vec point, float scale, float2 origin, bool hovered, bool editable)
    {
        if (activePlaceTool != PlaceTool.Detail) return false;
        if (!editable || (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right)))
        {
            activePlaceTool = PlaceTool.None;
            detailParent = null;
            return true;
        }
        if (detailParent == null)
        {
            if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left) && document != null &&
                CanvasObjects.Pick(sheet!, document.Scene, document.Labels, point, 4 / scale) is { Kind: DrawingObjectKind.View } hit &&
                CanSourceDetail(hit.Id))
            {
                detailParent = document.Scene.Views.Single(v => v.Id == hit.Id);
                detailCenter = point;
                detailRadius = 0;
            }
            return true;
        }
        float radius = detailRadius > 0 ? detailRadius : Vec.Distance(detailCenter, point);
        void Circle(Vec center, float r) => ImGui.GetWindowDrawList().AddCircle(origin + new float2(center.X, center.Y) * scale,
            Math.Max(1, r * scale), 0xff55dbff, 72, 1.5f);
        DrawSourceBoundary(new(detailCenter, radius), scale, origin, 0xff55dbff);
        if (detailRadius == 0)
        {
            if (ImGui.IsMouseReleased(ImGuiMouseButton.Left))
            {
                if (hovered && radius >= 4) detailRadius = radius;
                else detailParent = null;
            }
        }
        else
        {
            Circle(point, 2 * radius);
            if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                var parent = detailParent;
                var frame = parent.Frame!;
                var root = document!.Details.FirstOrDefault(d => d.ViewId == parent.Id)?.Scope ?? sheet!.PoseSource!.Assembly.Nodes.First(n => n.Parent == null).Id;
                var draft = NewDetail(root, root, "");
                float side = Math.Max(40, MathF.Ceiling(4 * radius) + 2);
                var bounds = new Box(point.X - side / 2 - 12, point.Y - side / 2 - 12, side + 24, side + ExplodedPainting.CaptionSpace);
                QueueDetail(draft with { Bounds = bounds, View = parent.CameraView, Guides = false,
                    Magnification = new(parent.Id, CircularDetail.Unproject(parent, detailCenter), radius / frame.Scale),
                    Sizing = new(PrintScale.Density(Options) / (2 * frame.Scale)) });
                activePlaceTool = PlaceTool.None;
                detailParent = null;
            }
        }
        return true;
    }

    static bool CanSourceDetail(int id) => !document!.Details.Any(d => d.ViewId == id &&
        (d.Magnification != null || d.SourceIssue != DetailSourceIssue.None));

    static PlaceTool activePlaceTool;
    static PlaceTool? sourceViewPick;

    static void LeavePlaceTab()
    {
        if (activePlaceTool == PlaceTool.IconShelf) ResetShelfInteraction();
        selectedPlacedWear = null;
        if (activePlaceTool == PlaceTool.None)
            return;
        if (placingText || textDraft != null || pendingLabel != null || flagnotePlacement != null || specDraft != null || GhostActive)
            CancelPlacement();
        activePlaceTool = PlaceTool.None;
        sourceViewPick = null;
        pickingPartTool = false;
    }

    static void FinishLabelPlacement()
    {
        var tool = activePlaceTool;
        CancelPlacement();
        activePlaceTool = tool;
    }

    static bool BeginRepeatedCanvasPlacement(bool hovered, bool editable)
    {
        if (!hovered || !editable || !CanEditAnnotationState(true))
            return false;
        if (activePlaceTool != PlaceTool.VehicleSpecs)
            return false;
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            activePlaceTool = PlaceTool.None;
            status = "Placement cancelled.";
            return true;
        }
        if (!ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            return false;
        BeginSpec(-1, 0, true);
        return true;
    }

    static void DrawPlaceControls()
    {
        if (placingText)
        {
            PrintUiText.Wrapped("Drag on the paper to draw a text box.");
            if (ImGui.Button("Cancel text box"u8))
                CancelTextPlacement();
        }
        bool canSwitchTool = CanEditAnnotationState(true);
        bool ready = canSwitchTool && sheet?.PoseSource != null;
        var scene = document?.Scene;
        bool hasView = scene?.Views.Length > 0;
        bool Button(string label, bool available = true, bool active = false, bool captureRequired = true, PlaceTool tool = PlaceTool.None, Lesson? tutorial = null)
        {
            bool disabled = !(captureRequired ? ready : canSwitchTool) || !available;
            bool selected = active || (tool != PlaceTool.None && activePlaceTool == tool);
            bool clicked;
            if (tutorial is { } lesson)
                clicked = TutorialToolButton(label, lesson, selected, disabled);
            else
            {
                ImGui.BeginDisabled(disabled);
                clicked = selected ? PrintUiStyle.YellowButton(label, new float2(-1, 0)) : ImGui.Button(label, new float2(-1, 0));
                PrintUiStyle.ShowUnavailableCursor(disabled);
                ImGui.EndDisabled();
            }
            if (clicked)
            {
                if (placingText) CancelTextPlacement();
                pickingPartTool = false;
                selectedPlacedWear = null;
                activePlaceTool = tool;
            }
            return clicked;
        }

        if (Button("Primary View", active: viewDraft is { Parent: null }, captureRequired: false, tutorial: Lesson.Primary))
            BeginView();
        if (choosingProjectionSource)
        {
            PrintUiText.Wrapped("Click a primary view in the drawing to project from it.");
            if (ImGui.Button("Cancel source selection"))
                choosingProjectionSource = false;
        }
        if (viewDraft != null)
            DrawDrawingControls();
        bool hasPrimary = scene?.Drawing?.Views.Any(v => v.Parent == null && v.Id < 1000)
            ?? scene?.Views.Any(v => v.Id < 1000) == true;
        if (Button("Secondary View", hasPrimary, choosingProjectionSource || viewDraft?.Parent != null, tutorial: Lesson.Secondary))
            BeginProjectionSource();
        if (Button("Exploded View", active: detailScopeOpen, captureRequired: false, tutorial: Lesson.Exploded))
            BeginExplodedPlacement();
        if (Button("Detail", scene?.Views.Any(v => v.Frame != null && CanSourceDetail(v.Id)) == true && document!.Details.Length < ExplodedPainting.Limit, tool: PlaceTool.Detail, tutorial: Lesson.Detail))
            detailParent = null;
        if (activePlaceTool == PlaceTool.Detail)
            PrintUiText.Wrapped(detailRadius > 0 && detailParent != null ? "Click to place the magnified detail. Right-click cancels." :
                "Drag a circle from a feature on a drawing view. Right-click cancels.");

        ImGui.Separator();
        if (Button("Text Box", captureRequired: false, tool: PlaceTool.Text))
            BeginTextBox();
        Button("Part Label", hasView, tool: PlaceTool.Label, tutorial: Lesson.PartLabel);
        Button("Flagnote", hasView, tool: PlaceTool.Flagnote, tutorial: Lesson.Flagnote);
        if (Button("Dimension", scene?.Views.Any(HeightDimensions.Eligible) == true, tool: PlaceTool.Dimension, tutorial: Lesson.Height))
            BeginDirectDimension();
        if (Button("Vehicle Specs", document?.Scene.Performance != null, tool: PlaceTool.VehicleSpecs))
            BeginSpec(-1, 0, true);
        Button("Part Specs", hasView && scene?.Performance != null, tool: PlaceTool.PartSpecs);
        if (ImGui.IsItemHovered())
            PrintUiText.Tooltip("Select an engine, tank, parachute or communications-equipped part in a view.");

        ImGui.Separator();
        if (Button("Kitten for Scale", document?.Scene.Kittens.Length < 4, tool: PlaceTool.Kitten, tutorial: Lesson.Kitten))
            OpenReferencePlacement(ScaleReferenceKind.Kitten);
        if (Button("Banana for Scale", document?.Scene.Kittens.Length < 4, tool: PlaceTool.Banana, tutorial: Lesson.Kitten))
            OpenReferencePlacement(ScaleReferenceKind.Banana);

        if (Button("Desktop Icon Shelf", captureRequired: false))
            OpenShelfPicker();
        DrawShelfPicker();
        Button("Place wear", document?.Scene.WearMarks.Length < WearPlacement.Limit, captureRequired: false, tool: PlaceTool.Wear);
        if (activePlaceTool == PlaceTool.Wear) DrawWearControls();
        DrawPlacedWearControls();
        DrawGroupControls();
        DrawPlacementSettings();
        if (sourceViewPick != null)
        {
            PrintUiText.Wrapped(sourceViewPick == PlaceTool.Dimension ? "Click the view to dimension." : "Click the drawing or caption of a view to match its scale and orientation.");
            if (ImGui.Button("Cancel view selection"u8))
                CancelSourceViewPick();
        }

        if (!CanEditAnnotationState(false))
            return;
        if (activePlaceTool == PlaceTool.Text && document!.Scene.FreeText.Length < FreeTextPainting.Limit)
            BeginTextBox();
        else if (sheet?.PoseSource != null && activePlaceTool is (PlaceTool.Label or PlaceTool.Flagnote or PlaceTool.PartSpecs))
        {
            placeKind = activePlaceTool switch { PlaceTool.Flagnote => 1, PlaceTool.PartSpecs => 3, _ => 0 };
            pickingPartTool = true;
        }
        else if (activePlaceTool is PlaceTool.Dimension or PlaceTool.VehicleSpecs)
            PrintUiText.Wrapped("Click the drawing to place another. Right-click cancels.");
    }

    static void OpenReferencePlacement(ScaleReferenceKind kind)
    {
        referenceKind = (int)kind;
        kittenStyle = 1;
        ImGui.OpenPopup("Place reference settings"u8);
    }

    static void DrawPlacementSettings()
    {
        if (ImGui.BeginPopup("Place reference settings"u8))
        {
            ImGui.Text(referenceKind == 0 ? "Kitten for Scale" : "Banana for Scale");
            var kind = (ScaleReferenceKind)referenceKind;
            ImGui.SetNextItemWidth(240);
            ImGui.Combo("Style"u8, ref kittenStyle, new[] { "Solid silhouette", "Blueprint outline" }, 2);
            bool canMatch = document?.Scene.Views.Any(v => CanMatchReferenceView(document.Scene, v)) == true;
            ImGui.BeginDisabled(!canMatch);
            if (PrintUiStyle.PrimaryButton("Place in view"))
            {
                SelectReferenceView(kind);
                ImGui.CloseCurrentPopup();
            }
            ImGui.SetItemDefaultFocus();
            ImGui.EndDisabled();
            PrintUiText.Wrapped(canMatch ? "Match a view's scale and orientation." : "Add a view to match its scale and orientation.");
            if (ImGui.CollapsingHeader("Choose orientation manually"))
            {
                ImGui.SetNextItemWidth(240);
                ImGui.Combo("Orientation"u8, ref kittenView, DrawingPlacements.Names, DrawingPlacements.Names.Length);
                if (ImGui.Button("Place on sheet"u8))
                {
                    BeginScaleReference(kind);
                    ImGui.CloseCurrentPopup();
                }
            }
            if (ImGui.Button("Cancel"u8))
            {
                activePlaceTool = PlaceTool.None;
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
    }

    static bool CanMatchReferenceView(RenderScene scene, ViewRegion view) =>
        view.Frame != null && !scene.Details.Any(d => d.Definition.ViewId == view.Id && d.Definition.SourceIssue != DetailSourceIssue.None);

    static void SelectReferenceView(ScaleReferenceKind kind)
    {
        sourceViewPick = kind == ScaleReferenceKind.Kitten ? PlaceTool.Kitten : PlaceTool.Banana;
        status = "Click a view to match it. Right-click cancels.";
    }

    static void CancelSourceViewPick()
    {
        sourceViewPick = null;
        activePlaceTool = PlaceTool.None;
        status = "Placement cancelled.";
    }

    static bool DrawPlacementSource(Vec point, float factor, float2 origin, bool hovered, bool editable)
    {
        var tool = sourceViewPick;
        // Repeated dimensions also begin on the clicked view after the previous placement completes.
        if (tool == null && activePlaceTool == PlaceTool.Dimension && CanEditAnnotationState(true))
            tool = PlaceTool.Dimension;
        if (tool == null) return false;
        if (!editable || document == null || hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            CancelSourceViewPick();
            return true;
        }
        if (!hovered) return true;

        var scene = document.Scene;
        var hit = CanvasObjects.Pick(sheet!, scene, document.Labels, point, 5 / factor);
        if (hit is not { Kind: DrawingObjectKind.View } item ||
            scene.Views.FirstOrDefault(v => v.Id == item.Id) is not { } view ||
            !(tool == PlaceTool.Dimension ? HeightDimensions.Eligible(view) : CanMatchReferenceView(scene, view)))
            return true;

        var bounds = CanvasObjects.ContentBounds(scene, document.Labels, item);
        ImGui.GetWindowDrawList().AddRect(origin + new float2(bounds.X, bounds.Y) * factor,
            origin + new float2(bounds.Right, bounds.Bottom) * factor, 0xFF44DDFF, 0, ImDrawFlags.None, 2);
        PrintUiText.Tooltip((tool == PlaceTool.Dimension ? "Dimension " : "Match ") + view.Name);
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            sourceViewPick = null;
            if (tool == PlaceTool.Dimension) BeginHeight(new(view.Id));
            else BeginScaleReference(tool == PlaceTool.Kitten ? ScaleReferenceKind.Kitten : ScaleReferenceKind.Banana, view.Id);
        }
        return true;
    }

    static void BeginScaleReference(ScaleReferenceKind kind, int? viewId = null)
    {
        if (document == null || document.Scene.Kittens.Length >= 4)
            return;
        var kittens = document.Scene.Kittens;
        var area = FrameLayout.Area(document.Scene.Options);
        int id = kittens.Select(k => k.Id).DefaultIfEmpty(0).Max() + 1;
        BeginKitten(viewId is { } view
            ? KittenReferences.FromView(document.Scene, id, view, kittenStyle == 1, kind)
            : new(id, kittenView, area.X + 80, area.Bottom - 160, kittenStyle == 1, kind));
    }
}
