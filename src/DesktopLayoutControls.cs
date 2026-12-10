using Blueprint.Rendering;
using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace Blueprint;

public sealed partial class BlueprintMod
{
    static readonly string[] TaskbarSizes = ["Default", "Small"];

    sealed class TaskbarEditor
    {
        public DesktopInsets Last = DesktopInsets.Taskbar(TaskbarEdge.Bottom);
        public DesktopDisplay[] Displays = [];

        public void Remember(DesktopInsets value)
        {
            if (value != default) Last = value;
        }

        public void Reset()
        {
            Last = DesktopInsets.Taskbar(TaskbarEdge.Bottom);
            Displays = [];
        }
    }

    static void DrawTaskbarSettings(OutputSelection choice)
    {
        var editor = choice.Taskbar;
        var inset = choice.Insets;
        editor.Remember(inset);
        bool reserve = inset != default;
        if (ImGui.Checkbox("Leave space for taskbar", ref reserve))
            inset = reserve ? editor.Last : default;

        if (ImGui.CollapsingHeader("Personalize taskbar settings"))
        {
            var value = reserve ? inset : editor.Last;
            var edge = value.Left > 0 ? TaskbarEdge.Left : value.Right > 0 ? TaskbarEdge.Right :
                value.Top > 0 ? TaskbarEdge.Top : TaskbarEdge.Bottom;
            int size = value.Top == 32 || value.Bottom == 32 ? 1 : 0;
            ImGui.BeginDisabled(!reserve);
            ImGui.Text("Taskbar position");
            float gap = ImGui.GetStyle().ItemSpacing.X;
            float available = ImGui.GetContentRegionAvail().X;
            int columns = Math.Clamp((int)((available + gap) / (66 + gap)), 1, 4);
            float width = Math.Clamp((available - (columns - 1) * gap) / columns, 1, 100);
            for (int i = 0; i < 4; i++)
            {
                if (i % columns != 0) ImGui.SameLine();
                var candidate = (TaskbarEdge)i;
                if (TaskbarTile(candidate, candidate == edge, width) && candidate != edge)
                {
                    edge = candidate;
                    value = DesktopInsets.Taskbar(edge, size == 1);
                }
            }
            bool side = edge is TaskbarEdge.Left or TaskbarEdge.Right;
            bool windows = OperatingSystem.IsWindows();
            bool lockedWidth = windows && side;
            if (windows)
            {
                ImGui.BeginDisabled(lockedWidth);
                string sizeLabel = lockedWidth ? TaskbarSizes[0] :
                    value == DesktopInsets.Taskbar(edge, size == 1) ? TaskbarSizes[size] : "Custom";
                if (ImGui.BeginCombo("Taskbar size", sizeLabel))
                {
                    for (int i = 0; i < TaskbarSizes.Length; i++)
                        if (ImGui.Selectable(TaskbarSizes[i], sizeLabel == TaskbarSizes[i]))
                            value = DesktopInsets.Taskbar(edge, i == 1);
                    ImGui.EndCombo();
                }
                ImGui.EndDisabled();
                if (reserve && lockedWidth && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    PrintUiText.Tooltip("Windows vertical taskbars are locked at default width.");
            }
            int thickness = edge switch { TaskbarEdge.Bottom => value.Bottom, TaskbarEdge.Top => value.Top,
                TaskbarEdge.Left => value.Left, _ => value.Right };
            ImGui.BeginDisabled(lockedWidth);
            ImGui.SetNextItemWidth(130);
            if (ImGui.InputInt("Clearance (px)", ref thickness))
            {
                thickness = Math.Clamp(thickness, 1, 8192);
                value = edge switch { TaskbarEdge.Bottom => value with { Bottom = thickness },
                    TaskbarEdge.Top => value with { Top = thickness }, TaskbarEdge.Left => value with { Left = thickness },
                    _ => value with { Right = thickness } };
            }
            ImGui.EndDisabled();
            if (reserve) inset = value;
            ImGui.EndDisabled();
        }
        if (inset.Fits(choice.Size)) choice.Insets = inset;
        else
        {
            if (!choice.Insets.Fits(choice.Size)) choice.Insets = default;
            PrintUiText.Wrapped("This sheet is too small for the selected taskbar clearance.");
        }
    }

    static bool TaskbarTile(TaskbarEdge edge, bool selected, float width)
    {
        ImGui.BeginGroup();
        var start = ImGui.GetCursorScreenPos();
        var extent = new float2(width, width * .57f);
        bool clicked = ImGui.Button("##Taskbar" + edge, extent);
        var draw = ImGui.GetWindowDrawList();
        var end = start + extent;
        draw.AddRectFilled(start, end, 0xff513819);
        for (int n = 1; n < 5; n++)
        {
            float x = start.X + width * n / 5;
            draw.AddLine(new(x, start.Y), new(x, end.Y), 0x446f9fb5);
        }
        DrawTemplateView((start + end) * .5f, width * .13f, 1, 0xffeaded1);
        float bar = Math.Max(4, width * .1f);
        var lo = edge switch { TaskbarEdge.Bottom => new float2(start.X, end.Y - bar),
            TaskbarEdge.Right => new float2(end.X - bar, start.Y), _ => start };
        var hi = edge switch { TaskbarEdge.Top => new float2(end.X, start.Y + bar),
            TaskbarEdge.Left => new float2(start.X + bar, end.Y), _ => end };
        draw.AddRectFilled(lo, hi, 0xffc3bcaf);
        for (int n = -1; n <= 1; n++)
        {
            var along = edge is TaskbarEdge.Top or TaskbarEdge.Bottom ? new float2(n * bar, 0) : new float2(0, n * bar);
            draw.AddCircleFilled((lo + hi) * .5f + along, bar * .23f, 0xff65605a);
        }
        draw.AddRect(start, end, selected ? 0xff55cdffu : 0xff82776du, 0, 0, selected ? 2 : 1);
        ImGui.Text(edge.ToString());
        ImGui.EndGroup();
        return clicked;
    }

    static void DrawIconSpacingSample(ShelfGrid grid, int pixels)
    {
        float scale = Math.Min(1f, Math.Min(ImGui.GetContentRegionAvail().X / (3 * grid.PitchX), 116f / grid.PitchY));
        if (scale <= 0) return;
        var start = ImGui.GetCursorScreenPos();
        var size = new float2(3 * grid.PitchX * scale, grid.PitchY * scale);
        var draw = ImGui.GetWindowDrawList();
        draw.PushClipRect(start, start + size, true);
        for (int i = 0; i < 3; i++)
        {
            var tile = start + new float2(i * grid.PitchX * scale, 0);
            var end = tile + new float2(grid.PitchX * scale, size.Y);
            draw.AddRect(tile, end, 0x668c959e);
            var icon = tile + new float2((grid.PitchX - pixels) * scale * .5f, 4 * scale);
            draw.AddRectFilled(icon, icon + new float2(pixels * scale), 0xffdcb384);
            float center = (tile.X + end.X) * .5f, y = icon.Y + (pixels + 5) * scale;
            float half = Math.Min(grid.PitchX * .38f, 30) * scale;
            draw.AddLine(new(center-half, y), new(center+half, y), 0xffe0e6ea);
            draw.AddLine(new(center-half*.6f, y+10*scale), new(center+half*.6f, y+10*scale), 0xffe0e6ea);
        }
        draw.PopClipRect();
        ImGui.Dummy(size);
    }
}
