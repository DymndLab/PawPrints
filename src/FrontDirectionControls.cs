using Blueprint.Rendering;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using Vec = System.Numerics.Vector2;

namespace Blueprint;

public sealed partial class BlueprintMod
{
    static SetupCraftSketch.Outline? frontOutline;

    static void ApplyFrontFace(int camera)
    {
        if (sheet == null || document == null)
        {
            frontDirection = camera;
            return;
        }
        if (sheet.Options.FrontDirection == camera) return;
        var current = sheet with { Scene = document.Scene, Labels = document.Labels, Details = document.Details };
        var main = sheet.PoseMain ?? basePrint ?? sheet;
        var desired = current.Options with { FrontDirection = camera };
        renderKeepsDocument = composingLabels = true;
        renderAdoptsHistory = false;
        progress = "Updating front face";
        StartRender(token => current.PoseSource == null
            ? PreviewUpdates.RenderBlank(current, desired, token)
            : PreviewUpdates.Render(current, main, desired, token));
    }

    static void DrawFrontDirection()
    {
        const string popup = "Select Front Face";
        if (PrintUiStyle.YellowButton("Select Front Face##OpenFrontPicker"))
        {
            try
            {
                var sketch = sheet?.PoseSource is { } source ? SetupCraftSketch.FromDrawing(source)
                    : KSA.Program.Editor is { } editor && ObserveCraft(editor) is { Pending: false } craft
                        ? SetupCraftSketch.Read(craft.Tree) : null;
                frontOutline = sketch?.Project(FrontFaces.Isometric, false);
            }
            catch (Exception e) { PrintDiagnostics.Error("front.sketch", e); frontOutline = null; }
            ImGui.OpenPopup(popup);
        }
        if (!ImGui.IsPopupOpen(popup)) { frontOutline = null; return; }
        var viewport = ImGui.GetWindowViewport();
        ImGui.SetNextWindowPos(viewport.Pos + viewport.Size * .5f, ImGuiCond.Appearing, new float2(.5f));
        if (!ImGui.BeginPopupModal(popup, ImGuiWindowFlags.AlwaysAutoResize)) return;
        try
        {
            ImGui.Text("Click a face to make it the front."u8);
            float size = Math.Clamp(Math.Min(viewport.Size.X - 50, viewport.Size.Y - 170), 100, 340);
            var origin = ImGui.GetCursorScreenPos();
            bool pressed = ImGui.InvisibleButton("##Front faces"u8, new float2(size));
            var center = origin + new float2(size * .5f);
            float scale = size * .28f;
            var mouse = (ImGui.GetMousePos() - center) / scale;
            var hover = ImGui.IsItemHovered() ? FrontFaces.Pick(new(mouse.X, mouse.Y), frontDirection) : null;
            bool choose = hover != null && pressed;
            int active = hover?.Camera ?? frontDirection;
            var draw = ImGui.GetWindowDrawList();
            uint paper = ImGui.GetColorU32(ImGuiCol.WindowBg), ink = ImGui.GetColorU32(ImGuiCol.Text);
            const uint accent = 0xfff3d27b;
            float2 Screen(Vec p) => center + new float2(p.X, p.Y) * scale;
            void Outline(FrontFaces.Face face, uint color, float width)
            {
                foreach (var p in face.Corners) draw.PathLineTo(Screen(p));
                draw.PathStroke(color, ImDrawFlags.Closed, width);
            }
            foreach (var face in FrontFaces.All) Outline(face, face.Visible ? 0xff788898 : 0xff474c50, 1);
            if (frontOutline is { Faces.Length: > 0 } craftSketch)
            {
                float fit = 1.75f / Math.Max(.001f, Math.Max(craftSketch.Size.X, craftSketch.Size.Y));
                foreach (var polygon in craftSketch.Faces)
                {
                    foreach (var p in polygon) draw.PathLineTo(Screen((p - craftSketch.Center) * fit));
                    draw.PathFillConvex(paper);
                    foreach (var p in polygon) draw.PathLineTo(Screen((p - craftSketch.Center) * fit));
                    draw.PathStroke(ink, ImDrawFlags.Closed, 1);
                }
            }
            var selected = FrontFaces.All.Single(f => f.Camera == active);
            foreach (var p in selected.Corners) draw.PathLineTo(Screen(p));
            draw.PathFillConvex(0x406ac7ed);
            Outline(selected, accent, 2);
            if (frontOutline is not { Faces.Length: > 0 }) ImGui.Text("Craft preview unavailable."u8);
            if (PrintUiStyle.YellowButton("Cancel") || choose || ImGui.IsKeyPressed(ImGuiKey.Escape))
                ImGui.CloseCurrentPopup();
            if (choose) ApplyFrontFace(active);
        }
        finally { ImGui.EndPopup(); }
    }
}
