using System.Numerics;
using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace Blueprint;

sealed class GimbalPad
{
    Vector2? start;
    Vector2 grabOffset;

    public void Reset() => start = null;

    // The widget tracks its gesture in unit-circle coordinates. The pose
    // dialog converts the point to native axis angles and commits on release.
    public bool Draw(ref Vector2 point, bool horizontal, bool vertical)
    {
        float font = ImGui.GetFontSize();
        float radius = Math.Clamp(ImGui.GetWindowViewport().Size.Y * .115f, font * 2.5f, font * 5f);
        float dotRadius = Math.Max(4, font * .32f);
        float half = radius + dotRadius + 2;
        var center = ImGui.GetCursorScreenPos() + new float2(half);
        ImGui.InvisibleButton("Gimbal position##pad"u8, new float2(half * 2), ImGuiButtonFlags.EnableNav);
        var mouse = (ImGui.GetMousePos() - center) / radius;
        var pointer = new Vector2(mouse.X, -mouse.Y);
        bool active = ImGui.IsItemActive();
        bool released = ImGui.IsItemDeactivated() && ImGui.IsMouseReleased(ImGuiMouseButton.Left);
        if (ImGui.IsItemActivated() && ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            float hit = dotRadius / radius;
            bool onDot = Vector2.DistanceSquared(point, pointer) <= hit * hit;
            start = onDot || pointer.LengthSquared() <= 1 ? point : null;
            grabOffset = onDot ? point - pointer : Vector2.Zero;
        }

        bool commit = false;
        if (start is { } origin)
        {
            if (active || released) point = Constrain(pointer + grabOffset);
            if (!active)
            {
                commit = released && Vector2.DistanceSquared(point, origin) > 1e-10f;
                if (!commit) point = origin;
                Reset();
            }
        }
        else if (ImGui.IsItemFocused())
        {
            int x = (ImGui.IsKeyPressed(ImGuiKey.RightArrow) ? 1 : 0) - (ImGui.IsKeyPressed(ImGuiKey.LeftArrow) ? 1 : 0);
            int y = (ImGui.IsKeyPressed(ImGuiKey.UpArrow) ? 1 : 0) - (ImGui.IsKeyPressed(ImGuiKey.DownArrow) ? 1 : 0);
            if (x != 0 || y != 0)
            {
                var next = Constrain(point + new Vector2(x, y) * .01f);
                commit = next != point;
                point = next;
            }
        }

        var draw = ImGui.GetWindowDrawList();
        uint guides = ImGui.GetColorU32(ImGuiCol.TextDisabled);
        draw.AddCircleFilled(center, radius, ImGui.GetColorU32(ImGuiCol.FrameBg), 64);
        draw.AddCircle(center, radius, guides, 64, 1.5f);
        if (horizontal) draw.AddLine(center - new float2(radius, 0), center + new float2(radius, 0), guides);
        if (vertical) draw.AddLine(center - new float2(0, radius), center + new float2(0, radius), guides);
        var dot = center + new float2(point.X, -point.Y) * radius;
        draw.AddCircleFilled(dot, dotRadius + 1, ImGui.GetColorU32(ImGuiCol.WindowBg), 24);
        draw.AddCircleFilled(dot, dotRadius, ImGui.GetColorU32(ImGuiCol.Text), 24);
        return commit;

        Vector2 Constrain(Vector2 p)
        {
            if (!horizontal) p.X = 0;
            if (!vertical) p.Y = 0;
            return p.LengthSquared() > 1 ? Vector2.Normalize(p) : p;
        }
    }
}
