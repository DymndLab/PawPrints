using System.Numerics;

namespace Blueprint.Rendering;

static class FrontFaces
{
    public sealed record Face(int Camera, Vector2 Center, Vector2[] Corners, bool Visible);
    public static readonly ViewAxes Isometric = DrawingPlacements.Axes(new(0, 4, 0, 0));
    public static readonly Face[] All = new[] { 5, 6, 7, 1, 2, 3 }.Select(Build).ToArray();

    static Vector2 Project(Vector3 point) => new(Vector3.Dot(point, Isometric.Right), -Vector3.Dot(point, Isometric.Up));

    static Face Build(int camera)
    {
        var (right, up, normal) = SheetLayout.Basis(camera);
        var corners = new[] { normal - right - up, normal + right - up, normal + right + up, normal - right + up };
        var quad = corners.Select(Project).ToArray();
        var a = quad[1] - quad[0];
        var b = quad[2] - quad[0];
        if (a.X * b.Y - a.Y * b.X < 0) Array.Reverse(quad);
        return new(camera, Project(normal), quad, Vector3.Dot(normal, Isometric.Toward) > 0);
    }

    public static Face? Pick(Vector2 cursor, int current)
    {
        // The silhouette of the unit cube in the fixed isometric projection is a regular hexagon.
        float x = Math.Abs(cursor.X), y = Math.Abs(cursor.Y);
        if (x > MathF.Sqrt(2) || y > MathF.Sqrt(8f / 3) - x / MathF.Sqrt(3)) return null;
        Face? nearest = null;
        float best = float.PositiveInfinity;
        foreach (var face in All)
        {
            float d = Vector2.DistanceSquared(cursor, face.Center);
            if (d < best - .000001f || (Math.Abs(d - best) <= .000001f && face.Camera == current))
            {
                nearest = face;
                best = d;
            }
        }
        return nearest;
    }
}
