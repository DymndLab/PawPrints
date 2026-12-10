using System.Runtime.InteropServices;
using Blueprint.Rendering;

namespace Blueprint;

sealed record DesktopDisplay(string Name, PageSize Size, DesktopInsets Insets);

static class DesktopCalibration
{
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo { public int Size; public Rect Screen, Work; public int Flags; }

    delegate bool MonitorCallback(nint monitor, nint dc, nint rect, nint data);
    delegate bool WindowCallback(nint window, nint data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorCallback callback, nint data);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowCallback callback, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindowEx(nint parent, nint after, string name, string? title);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")] static extern nint SendMessageTimeout(nint window, uint message, nuint w, nint l, uint flags, uint timeout, out nuint result);
    [DllImport("user32.dll")] static extern nint SetThreadDpiAwarenessContext(nint context);

    internal static DesktopDisplay[] Displays()
    {
        if (!OperatingSystem.IsWindows()) return [];
        var displays = new List<DesktopDisplay>();
        var previous = SetThreadDpiAwarenessContext(-4);
        try
        {
            EnumDisplayMonitors(0, 0, (handle, _, _, _) =>
            {
                var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                if (!GetMonitorInfo(handle, ref info)) return true;
                var s = info.Screen;
                var w = info.Work;
                var size = new PageSize(s.Right - s.Left, s.Bottom - s.Top);
                var inset = new DesktopInsets(w.Left - s.Left, w.Top - s.Top, s.Right - w.Right, s.Bottom - w.Bottom);
                if (inset.Fits(size))
                {
                    bool primary = (info.Flags & 1) != 0;
                    var display = new DesktopDisplay($"{(primary ? "Primary" : "Display")} {size.Width} x {size.Height} ({s.Left}, {s.Top})", size, inset);
                    if (primary) displays.Insert(0, display);
                    else displays.Add(display);
                }
                return true;
            }, 0);
        }
        finally { if (previous != 0) SetThreadDpiAwarenessContext(previous); }
        return displays.ToArray();
    }

    internal static ShelfGrid? LiveGrid()
    {
        if (!OperatingSystem.IsWindows()) return null;
        ShelfGrid? result = null;
        EnumWindows((window, _) =>
        {
            var shell = FindWindowEx(window, 0, "SHELLDLL_DefView", null);
            if (shell == 0) return true;
            var list = FindWindowEx(shell, 0, "SysListView32", null);
            if (list == 0 || SendMessageTimeout(list, 0x1033, 0, 0, 2, 150, out var spacing) == 0) return true;
            var grid = new ShelfGrid((int)(spacing & 65535), (int)((spacing >> 16) & 65535));
            if (grid.Valid) result = grid;
            return result == null;
        }, 0);
        return result;
    }
}
