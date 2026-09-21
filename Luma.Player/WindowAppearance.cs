using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Luma;
// Keep maximized windows inside the current monitor's work area; fullscreen
// deliberately uses the whole monitor. Coordinates here are native pixels.
internal sealed class WindowAppearance
{
    private readonly Window _window;
    private readonly Func<bool> _isFullscreen;
    private nint _handle;
    public WindowAppearance(Window window, Func<bool> isFullscreen)
    {
        _window = window;
        _isFullscreen = isFullscreen;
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
        int corners = _isFullscreen() || _window.WindowState == WindowState.Maximized ? 1 : 2;
        // Windows 11 rounds the actual native window, including video child windows.
        // Older Windows versions simply ignore these attributes.
        DwmSetWindowAttribute(_handle, 33, ref corners, sizeof(int));
        int border = 0x00433D38; // COLORREF: subtle neutral-gray outline.
        DwmSetWindowAttribute(_handle, 34, ref border, sizeof(int));
    }
    private nint WindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != 0x0024) return 0; // WM_GETMINMAXINFO
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref info)) return 0;
        var area = _isFullscreen() ? info.Monitor : info.Work;
        var limits = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        limits.MaxPosition = new NativePoint { X = area.Left - info.Monitor.Left, Y = area.Top - info.Monitor.Top };
        limits.MaxSize = new NativePoint { X = area.Right - area.Left, Y = area.Bottom - area.Top };
        limits.MaxTrackSize = limits.MaxSize;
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
    internal static Rect Bounds(Window window)
    {
        GetWindowRect(new WindowInteropHelper(window).Handle, out var bounds);
        return new(bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
    }
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MinMaxInfo { public NativePoint Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public uint Flags; }
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out NativeRect bounds);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
}
