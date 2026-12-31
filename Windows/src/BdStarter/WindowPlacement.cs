using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace BdStarter;

/// <summary>Reads and sets where a window is through Windows itself, in screen pixels, so
/// it's right across monitors with different scaling.</summary>
internal static class WindowPlacement
{
    private const int ShowMaximized = 3;
    private const int ShowNormal = 1;

    public static WindowPlace? Of(Window window)
    {
        var placement = new Placement { Length = Marshal.SizeOf<Placement>() };
        if (!GetWindowPlacement(new WindowInteropHelper(window).Handle, ref placement)) return null;
        // The size it goes back to, even while it's maximized or minimized.
        var normal = placement.Normal;
        return new WindowPlace(
            normal.Left, normal.Top, normal.Right, normal.Bottom, window.WindowState == WindowState.Maximized);
    }

    /// <summary>Puts it back, on a screen that's there now.</summary>
    public static void Put(Window window, WindowPlace place)
    {
        var (left, top, right, bottom, maximized) = place.Fit(Screens());
        var placement = new Placement
        {
            Length = Marshal.SizeOf<Placement>(),
            Show = maximized ? ShowMaximized : ShowNormal,
            Normal = new Rect { Left = left, Top = top, Right = right, Bottom = bottom },
        };
        SetWindowPlacement(new WindowInteropHelper(window).Handle, ref placement);
    }

    /// <summary>Each screen without its taskbar, the main one first.</summary>
    private static List<WindowPlace> Screens()
    {
        var screens = new List<(bool Main, WindowPlace Place)>();
        EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref info))
            {
                var work = info.Work;
                screens.Add(((info.Flags & 1) != 0, new WindowPlace(work.Left, work.Top, work.Right, work.Bottom)));
            }

            return true;
        }, 0);
        return screens.OrderByDescending(screen => screen.Main).Select(screen => screen.Place).ToList();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Placement
    {
        public int Length;
        public int Flags;
        public int Show;
        public int MinX;
        public int MinY;
        public int MaxX;
        public int MaxY;
        public Rect Normal;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }

    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool MonitorFound(nint monitor, nint deviceContext, nint area, nint data);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowPlacement(nint window, ref Placement placement);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPlacement(nint window, ref Placement placement);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(nint deviceContext, nint clip, MonitorFound found, nint data);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
}
