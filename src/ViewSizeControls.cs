using Blueprint.Rendering;
using Brutal.ImGuiApi;
using Brutal.Numerics;
namespace Blueprint;

public sealed partial class BlueprintMod
{
    static bool viewSizeDialog, viewSizeUpdating;
    static int sizeView;
    static float sizeStartRatio, sizeRatio, sizePercent = 100;
    static int[] scaleMenuViews = [], sizeViews = [];
    static string sizeMessage = "";
    static Task<ScaleFit?>? sizeFitTask;
    static ScaleFit? sizeFit;

    static float? ViewSizeRatio(int view) => view < 1000 ? document?.Scene.Drawing is { } d ? ProjectionGroups.Ratio(d, view) : null :
        sheet?.Scene?.Details.FirstOrDefault(d => d.Definition.ViewId == view)?.Sizing?.Ratio;

    static void BeginViewSize(int view, int[]? linkedTargets = null)
    {
        if (busy || ViewSizeRatio(view) is not { } ratio)
            return;
        sizeView = view;
        sizeViews = linkedTargets ?? [view];
        sizeStartRatio = sizeRatio = ratio;
        sizePercent = 100;
        sizeMessage = "";
        sizeFit = null;
        var scene = document!.Scene;
        var source = sheet!.PoseSource;
        var detailSource = sheet.DetailSource;
        var drawing = CurrentDrawing();
        var detail = scene.Details.FirstOrDefault(d => d.Definition.ViewId == view);
        var obstacles = document.Details.Select(d => d.Bounds).Concat(PrintTables.Panels(scene, document.Labels).Select(t => t.Bounds)).Concat(scene.Specs.Select(b => b.Bounds)).ToArray();
        sizeFitTask = Task.Run(() =>
        {
            try
            {
                if (view < 1000 && source != null)
                    return ScaleAdjustment.ForMain(source, scene, drawing, obstacles, view);
                if (detail?.Sizing is { } sizing && detailSource != null)
                {
                    var assembly = source == null ? detailSource.Assembly : PartPoses.Apply(source, scene.Poses, view);
                    if (scene.Options.FreeLayout)
                        return ScaleAdjustment.FindMaximum(percent =>
                        {
                            try
                            {
                                DetailFrames.Resize(detail, percent / 100, scene.Options);
                                return null;
                            }
                            catch (InvalidOperationException e) { return e.Message; }
                        });
                    return ScaleAdjustment.Detail(ExplodedGeometry.Build(assembly, detail.Definition), sizing, detail.Definition.View, scene.Options);
                }
            }
            catch (Exception e) { Console.WriteLine("[Paw Prints] Scale fit: " + e.Message); }
            return null;
        });
        viewSizeUpdating = false;
        viewSizeDialog = true;
        PrintDiagnostics.Record("view.scale.open");
    }

    // Own the popup outside the canvas so it survives asynchronous preview work.
    static void DrawViewSizeDialog()
    {
        if (viewSizeDialog && !ImGui.IsPopupOpen("Adjust Scale"u8))
            ImGui.OpenPopup("Adjust Scale"u8);
        if (!ImGui.BeginPopupModal("Adjust Scale"u8, ImGuiWindowFlags.AlwaysAutoResize))
            return;
        try
        {
            partMenuOpen = true;
            if (!viewSizeDialog || document == null || sheet?.Options != Options || ViewSizeRatio(sizeView) is not { } accepted)
            {
                viewSizeDialog = false;
                ImGui.CloseCurrentPopup();
                return;
            }
            if (viewSizeUpdating && !busy)
            {
                viewSizeUpdating = false;
                sizeRatio = accepted;
                sizePercent = 100 * sizeStartRatio / accepted;
                sizeMessage = status.StartsWith("Preview failed:", StringComparison.Ordinal) ? status : "";
            }
            bool measuring = sizeFitTask is { IsCompleted: false };
            if (sizeFitTask is { IsCompletedSuccessfully: true })
            {
                sizeFit = sizeFitTask.Result;
                sizeFitTask = null;
                PrintDiagnostics.Record("view.scale.fit.ready");
            }
            ImGui.Text(sizeView < 1000 ? "Projection group scale" : "Exploded view scale");
            ImGui.BeginDisabled(busy || measuring);
            bool update;
            try
            {
                ImGui.SetNextItemWidth(360);
                if (ImGui.SliderFloat("##View size percent"u8, ref sizePercent, 10, 400, "%.1f%%"u8))
                    sizeRatio = Math.Clamp(sizeStartRatio * 100 / sizePercent, .01f, 1000000);
                update = ImGui.IsItemDeactivatedAfterEdit();
                var a = ImGui.GetItemRectMin();
                var z = ImGui.GetItemRectMax();
                if (sizeFit is { Maximum: < 400 } fit)
                {
                    // Match ImGui's slider grab travel, including the end inset.
                    float inset = 2 + Math.Max(ImGui.GetStyle().GrabMinSize, 1) * .5f;
                    float x = a.X + inset + (z.X - a.X - 2 * inset) * (fit.Maximum - 10) / 390;
                    ImGui.GetWindowDrawList().AddLine(new float2(x, a.Y), new float2(x, z.Y), 0xFF55DDEE, 2);
                }
                ImGui.Text("Scale 1 :");
                ImGui.SameLine();
                ImGui.SetNextItemWidth(150);
                if (ImGui.InputFloat("##Exact scale"u8, ref sizeRatio) && ValidScaleRatio(sizeRatio))
                    sizePercent = 100 * sizeStartRatio / sizeRatio;
                update |= ImGui.IsItemDeactivatedAfterEdit();
                if (!ValidScaleRatio(sizeRatio))
                    PrintUiStyle.Warning("Enter a scale between 0.01 and 1000000.");
                if (sizeFit is { } limit)
                {
                    PrintUiStyle.Warning(limit.Maximum < 400
                        ? $"Render limit{(sizeView < 1000 ? " for this group" : " here")}: {limit.Maximum:0.0}%" : "Fits through 400%");
                    if (limit.Maximum < 400 && limit.Warning.Length > 0)
                        PrintUiStyle.Warning(limit.Warning);
                    if (limit.Maximum < 400 && ImGui.Button("Use max fit"u8))
                    {
                        sizePercent = limit.Maximum;
                        sizeRatio = sizeStartRatio * 100 / sizePercent;
                        update = true;
                    }
                }
                if (ImGui.Button("Reset to opening size"u8))
                {
                    sizePercent = 100;
                    sizeRatio = sizeStartRatio;
                    update = true;
                }
            }
            finally { ImGui.EndDisabled(); }
            PrintUiText.Wrapped(sizeViews.Length > 1 ? "Changes the views sharing the title block scale." : sizeView < 1000
                ? "Changes this projection group only. Independent views retain their scale."
                : Options.FreeLayout ? "Scales this exploded view and fits its frame around the assembly."
                : "Changes this detail's parts. Frame and group centres stay fixed.");
            bool tooLarge = sizeFit is { } max && sizePercent > max.Maximum;
            if (update && ValidScaleRatio(sizeRatio) && !busy && !measuring && !tooLarge)
            {
                if (sizeRatio != accepted)
                {
                    sizeMessage = "";
                    viewSizeUpdating = ApplyScaleRatio(sizeViews, sizeRatio);
                }
            }
            ImGui.Text(measuring ? "Checking available space..." : busy ? "Updating preview..." : "Release the slider or finish typing to apply. Ctrl+Z undoes the change after closing.");
            if (tooLarge)
                PrintUiStyle.Warning("Render resource limit exceeded. The preview is unchanged.");
            if (sizeMessage.Length > 0)
                PrintUiStyle.Warning(sizeMessage);
            if (ImGui.Button("Done"u8))
            {
                viewSizeDialog = false;
                ImGui.CloseCurrentPopup();
            }
        }
        finally { ImGui.EndPopup(); }
    }

    static bool ValidScaleRatio(float ratio) => ratio is >= .01f and <= 1000000;

    static bool ApplyScaleRatio(int[] views, float ratio)
    {
        try
        {
            if (views[0] < 1000)
            {
                var drawing = CurrentDrawing();
                foreach (int id in views) drawing = ProjectionGroups.SetRatio(drawing, id, ratio);
                QueueDrawing(drawing);
            }
            else
            {
                var detail = sheet!.Scene!.Details.Single(d => d.Definition.ViewId == views[0]);
                var changed = Options.FreeLayout ? DetailFrames.Resize(detail, detail.Sizing!.Ratio / ratio, Options) : detail.Definition;
                QueueDetail(changed with { Sizing = (changed.Sizing ?? detail.Sizing!) with { Ratio = ratio } });
            }
            return true;
        }
        catch (InvalidOperationException error)
        {
            sizeMessage = error.Message;
            ReportFailure(error.Message);
            return false;
        }
    }

    static bool DrawPrintedScaleMenu(System.Numerics.Vector2 point, bool hovered, bool editable)
    {
        const string menu = "Round off scale";
        if (editable && hovered && !ControlsLocked && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            var scene = document!.Scene;
            var detail = scene.Details.LastOrDefault(d => d.ScaleLabelBounds is { } box && box.Contains(point));
            scaleMenuViews = [];
            if (detail?.Sizing != null)
                scaleMenuViews = [detail.Definition.ViewId];
            else if (scene.Options is { TitleBlockVisible: true, TitleBlock: { } title } && string.IsNullOrWhiteSpace(title.Scale)
                && scene.Drawing is { } drawing && CompanyTitleBlock.ScaleLabelBounds(scene.Options).Contains(point))
            {
                scaleMenuViews = PrintScale.TitleScaleViews(scene.Views, scene.Options)
                    .Where(v => drawing.Views.Any(d => d.Id == v.Id))
                    .Select(v => ProjectionGroups.Root(drawing, v.Id)).Distinct().ToArray();
            }
            if (scaleMenuViews.Length > 0) ImGui.OpenPopup(menu);
        }
        if (!ImGui.BeginPopup(menu)) return false;
        try
        {
            partMenuOpen = true;
            if (!editable || scaleMenuViews.Length == 0 || ViewSizeRatio(scaleMenuViews[0]) is not { } ratio)
                ImGui.CloseCurrentPopup();
            else
            {
                ImGui.Text("Round off scale");
                foreach (int step in new[] { 1, 5, 10 })
                    if (ImGui.MenuItem(step == 1 ? "Nearest whole number" : $"Nearest {step}"))
                    {
                        float rounded = PrintScale.RoundedRatio(ratio, step);
                        if (rounded != ratio) ApplyScaleRatio(scaleMenuViews, rounded);
                    }
                ImGui.Separator();
                if (ImGui.MenuItem("Adjust Scale...")) BeginViewSize(scaleMenuViews[0], scaleMenuViews);
            }
        }
        finally { ImGui.EndPopup(); }
        return true;
    }
}
