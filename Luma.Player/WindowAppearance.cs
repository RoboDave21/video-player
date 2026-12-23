using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Luma;
// Keep maximized windows inside the current monitor's work area; fullscreen
// deliberately uses the whole monitor. Coordinates here are native pixels.
internal sealed class WindowAppearance
{
    private readonly Window _window;
    private readonly Func<bool> _isFullscreen;
    private readonly Func<double?> _aspect;
    private nint _handle;
    /// <summary>Test pictures may be larger than the screen.</summary>
    public bool AllowAnySize { get; init; }
    public WindowAppearance(Window window, Func<bool> isFullscreen, Func<double?> aspect)
    {
        (_window, _isFullscreen, _aspect) = (window, isFullscreen, aspect);
        window.SourceInitialized += (_, _) =>
        {
            _handle = new WindowInteropHelper(window).Handle;
            HwndSource.FromHwnd(_handle)?.AddHook(WindowMessage);
            UpdateCorners();
        };
        window.StateChanged += (_, _) => UpdateCorners();
    }
    public void UpdateCorners()
    {
        if (_handle == 0) return;
        bool full = _isFullscreen() || _window.WindowState == WindowState.Maximized;
        int corners = full ? 1 : 2;
        // Windows 11 rounds the actual native window, including video child windows.
        // Older Windows versions simply ignore these attributes.
        DwmSetWindowAttribute(_handle, 33, ref corners, sizeof(int));
        int border = full ? unchecked((int)0xFFFFFFFE) : 0x0028303A; // no outline, or a subtle warm grey (COLORREF: blue, green, red)
        DwmSetWindowAttribute(_handle, 34, ref border, sizeof(int));
    }
    private nint WindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x0214 && _aspect() is { } aspect) // WM_SIZING: the mini player keeps the video's shape
        {
            var rect = Marshal.PtrToStructure<NativeRect>(lParam);
            int edge = (int)wParam; // 1 left, 2 right, 3 top, 4/5 top corners, 6 bottom, 7/8 bottom corners
            if (edge is 3 or 6) rect.Right = rect.Left + (int)Math.Round((rect.Bottom - rect.Top) * aspect);
            else
            {
                int height = (int)Math.Round((rect.Right - rect.Left) / aspect);
                if (edge is 4 or 5) rect.Top = rect.Bottom - height; else rect.Bottom = rect.Top + height;
            }
            Marshal.StructureToPtr(rect, lParam, false);
            handled = true;
            return 1;
        }
        if (message != 0x0024) return 0; // WM_GETMINMAXINFO
        var limits = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        if (AllowAnySize) limits.MaxTrackSize = new NativePoint { X = 16000, Y = 16000 };
        else
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref info)) return 0;
            var area = _isFullscreen() ? info.Monitor : info.Work;
            limits.MaxPosition = new NativePoint { X = area.Left - info.Monitor.Left, Y = area.Top - info.Monitor.Top };
            limits.MaxSize = new NativePoint { X = area.Right - area.Left, Y = area.Bottom - area.Top };
            limits.MaxTrackSize = limits.MaxSize;
        }
        // Handling this message replaces WPF's own limits, so the minimum size has to be passed on here.
        var dpi = VisualTreeHelper.GetDpi(_window);
        limits.MinTrackSize = new NativePoint { X = (int)Math.Ceiling(_window.MinWidth * dpi.DpiScaleX), Y = (int)Math.Ceiling(_window.MinHeight * dpi.DpiScaleY) };
        Marshal.StructureToPtr(limits, lParam, false);
        handled = true;
        return 0;
    }
    internal static Rect WorkArea(Window window)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        GetMonitorInfo(MonitorFromWindow(new WindowInteropHelper(window).Handle, 2), ref info);
        return new(info.Work.Left, info.Work.Top, info.Work.Right - info.Work.Left, info.Work.Bottom - info.Work.Top);
    }
    /// <summary>These bounds (pixels), moved into the nearest work area if the title bar could not be reached any more.</summary>
    internal static Rect KeepVisible(Rect bounds)
    {
        var strip = new NativeRect { Left = (int)bounds.Left, Top = (int)bounds.Top, Right = (int)bounds.Right, Bottom = (int)bounds.Top + 40 };
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromRect(ref strip, 2), ref info)) return bounds;
        var work = new Rect(info.Work.Left, info.Work.Top, info.Work.Right - info.Work.Left, info.Work.Bottom - info.Work.Top);
        var visible = Rect.Intersect(work, new Rect(strip.Left, strip.Top, strip.Right - strip.Left, 40));
        if (!visible.IsEmpty && visible.Width >= 150 && visible.Height >= 20) return bounds;
        double width = Math.Min(bounds.Width, work.Width), height = Math.Min(bounds.Height, work.Height);
        return new(Math.Clamp(bounds.X, work.Left, work.Right - width), Math.Clamp(bounds.Y, work.Top, work.Bottom - height), width, height);
    }
    internal static Rect Bounds(Window window) => Bounds(new WindowInteropHelper(window).Handle);
    internal static Rect Bounds(nint handle)
    {
        GetWindowRect(handle, out var bounds);
        return new(bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
    }
    /// <summary>Moves a window to exact pixels without activating it or changing its order.</summary>
    internal static void Place(nint handle, Rect pixels) => SetWindowPos(handle, 0, (int)Math.Round(pixels.X), (int)Math.Round(pixels.Y), (int)Math.Round(pixels.Width), (int)Math.Round(pixels.Height), 0x0214);
    /// <summary>Continues a mouse press as a native move or resize of the window (HTCAPTION or one of the HT... edges).</summary>
    internal static void DragFrame(Window window, int hitTest)
    {
        ReleaseCapture();
        SendMessage(new WindowInteropHelper(window).Handle, 0x00A1, hitTest, 0);
    }
    /// <summary>HT... code of the window edge at this screen point, or 0. The overlay covers the video up to the window border.</summary>
    internal static int EdgeAt(Window window, Point screen, double margin)
    {
        var b = Bounds(window);
        bool left = screen.X < b.Left + margin, right = screen.X >= b.Right - margin, top = screen.Y < b.Top + margin, bottom = screen.Y >= b.Bottom - margin;
        return (left, right, top, bottom) switch
        {
            (true, _, true, _) => 13, (_, true, true, _) => 14, (true, _, _, true) => 16, (_, true, _, true) => 17,
            (true, _, _, _) => 10, (_, true, _, _) => 11, (_, _, true, _) => 12, (_, _, _, true) => 15, _ => 0
        };
    }
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MinMaxInfo { public NativePoint Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public uint Flags; }
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll")] private static extern nint MonitorFromRect(ref NativeRect rect, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out NativeRect bounds);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern nint SendMessage(nint hwnd, int message, nint wParam, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
}
