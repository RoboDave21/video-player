using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using LibVLCSharp.WPF;

namespace Luma;

/// <summary>
/// Turns key presses into player commands before WPF dispatches them, so it does not matter which window, element or native child has the focus.
/// VideoView shows its overlay in a separate top-level window; key handlers on the main window never see keys that arrive there.
/// A handled key is swallowed: no WPF element receives it, which also rules out executing it twice.
/// </summary>
public sealed class KeyboardRouter : IDisposable
{
    private const int WmKeyDown = 0x100, WmKeyUp = 0x101, WmSysKeyDown = 0x104, WmSysKeyUp = 0x105, WmAppCommand = 0x319;
    private const int VkMenu = 0x12, VkF10 = 0x79, VkLeftWin = 0x5B, VkRightWin = 0x5C;
    private const uint EventObjectFocus = 0x8005, GetRoot = 2, GetOwner = 4;

    private readonly Window _main;
    private readonly Func<PlayerCommand, bool> _execute;
    private readonly WinEventProc _focusChanged;   // field: native code keeps calling it
    private readonly HwndSourceHook _windowHook;
    private readonly List<HwndSource> _hooked = [];
    private readonly nint _focusHook;
    private Key _passedOn;                          // key the player declined, so its auto-repeat is passed on too
    private (PlayerCommand Command, bool FromKey, long Time) _lastMedia;
    private bool _disposed;

    public KeyboardRouter(Window main, Func<PlayerCommand, bool> execute)
    {
        (_main, _execute, _focusChanged, _windowHook) = (main, execute, OnFocusChanged, WindowHook);
        ComponentDispatcher.ThreadFilterMessage += OnMessage;
        _focusHook = SetWinEventHook(EventObjectFocus, EventObjectFocus, 0, _focusChanged, Environment.ProcessId, 0, 0);
        if (MainHandle != 0) Hook(MainHandle); else main.SourceInitialized += OnSourceInitialized;
        main.Closed += OnClosed;
    }

    private nint MainHandle => new WindowInteropHelper(_main).Handle;
    private void OnSourceInitialized(object? sender, EventArgs e) => Hook(MainHandle);
    private void OnClosed(object? sender, EventArgs e) => Dispose();

    private void OnMessage(ref MSG message, ref bool handled)
    {
        if (handled || message.message is not (WmKeyDown or WmKeyUp or WmSysKeyDown or WmSysKeyUp)) return;
        var root = GetAncestor(message.hwnd, GetRoot);
        if (!IsPlayerWindow(root)) return;
        Hook(root);

        var virtualKey = (int)message.wParam;
        var down = message.message is WmKeyDown or WmSysKeyDown;
        // Tapping Alt or F10 would start Windows' invisible menu mode, which swallows the next key.
        if (virtualKey == VkF10 || (virtualKey == VkMenu && message.message == WmSysKeyUp)) { handled = !BelongsToElement(); return; }

        var key = KeyInterop.KeyFromVirtualKey(virtualKey);
        var media = key is Key.MediaPlayPause or Key.MediaNextTrack or Key.MediaPreviousTrack or Key.MediaStop;
        if (!down)
        {
            // Windows may derive WM_APPCOMMAND from a media key's messages.
            handled = media;
            return;
        }
        if (IsDown(VkLeftWin) || IsDown(VkRightWin) || (!media && BelongsToElement())) return;

        // Media keys work with any modifier. WM_SYSKEYDOWN alone does not mean Alt: it is also sent when no window has the focus.
        var modifiers = media ? ModifierKeys.None : Modifiers();
        if (Shortcuts.Find(key, modifiers) is not { } shortcut) return;
        var repeated = ((long)message.lParam & 0x40000000) != 0;
        if (repeated && !shortcut.AllowRepeat) { handled = key != _passedOn; return; }

        var done = media ? ExecuteMedia(shortcut.Command, fromKey: true) : Execute(shortcut.Command);
        // Space and arrows never fall through to the focused button, slider or list, even when there is nothing to play.
        handled = done || media || key is Key.Space or Key.Left or Key.Right or Key.Up or Key.Down;
        _passedOn = handled ? Key.None : key;
    }

    /// <summary>WM_APPCOMMAND is sent, not posted, so only a window hook sees it. Headsets and some keyboards send nothing else.</summary>
    private nint WindowHook(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != WmAppCommand || !IsPlayerWindow(window)) return 0;
        PlayerCommand? command = ((int)(lParam >> 16) & 0xFFF) switch
        {
            11 => PlayerCommand.Next,
            12 => PlayerCommand.Previous,
            13 => PlayerCommand.Stop,
            14 or 46 or 47 => PlayerCommand.PlayPause,
            _ => null
        };
        if (command is null) return 0;
        ExecuteMedia(command.Value, fromKey: false);
        handled = true;
        return 1;
    }

    private bool ExecuteMedia(PlayerCommand command, bool fromKey)
    {
        // One press can arrive both as a key and as WM_APPCOMMAND.
        var now = Environment.TickCount64;
        if (_lastMedia.Command == command && _lastMedia.FromKey != fromKey && now - _lastMedia.Time < 400) return true;
        _lastMedia = (command, fromKey, now);
        return Execute(command);
    }

    private bool Execute(PlayerCommand command)
    {
        try { return _execute(command); }
        catch (Exception error)
        {
            // Outside a dispatcher operation an exception would bypass DispatcherUnhandledException and end the app.
            _main.Dispatcher.BeginInvoke(() => ExceptionDispatchInfo.Throw(error));
            return true;
        }
    }

    /// <summary>The main window, VideoView's overlay window, and popups belonging to either. Dialogs and other windows keep their keys.</summary>
    private bool IsPlayerWindow(nint window)
    {
        var main = MainHandle;
        if (main == 0 || !IsWindowEnabled(main)) return false;   // disabled while a modal dialog is open
        while (window != 0)
        {
            if (window == main) return true;
            var content = HwndSource.FromHwnd(window)?.RootVisual;
            if (content is null || (content is Window && content.GetType().Assembly != typeof(VideoView).Assembly)) return false;
            // WPF gives a popup an owner window only if the app was in the foreground when it opened, so follow its placement target.
            window = content is FrameworkElement { Parent: Popup popup }
                ? (PresentationSource.FromDependencyObject(popup.PlacementTarget ?? popup) as HwndSource)?.Handle ?? 0
                : GetWindow(window, GetOwner);
        }
        return false;
    }

    /// <summary>True while typing text or while a menu or drop-down list is open.</summary>
    private static bool BelongsToElement()
    {
        if (InputManager.Current.IsInMenuMode || Mouse.Captured is MenuBase or ComboBox { IsDropDownOpen: true }) return true;
        var focused = Keyboard.FocusedElement;
        if (focused is TextBoxBase { IsReadOnly: false } or PasswordBox) return true;
        for (var element = focused as DependencyObject; element is not null; element = Parent(element))
            if (element is MenuBase or ComboBox { IsDropDownOpen: true }) return true;
        return false;
    }

    private static DependencyObject? Parent(DependencyObject element) =>
        ItemsControl.ItemsControlFromItemContainer(element) ?? LogicalTreeHelper.GetParent(element) ?? (element is Visual ? VisualTreeHelper.GetParent(element) : null);

    /// <summary>Takes the focus back when a native child (HwndHost, VLC's own video window) gets it; VLC's thread would swallow the keys.</summary>
    private void OnFocusChanged(nint hook, uint eventType, nint window, int objectId, int childId, uint thread, uint time)
    {
        if (_disposed || window == 0) return;
        var root = GetAncestor(window, GetRoot);
        if (!IsPlayerWindow(root)) return;
        Hook(root);
        // Through WPF, not SetFocus: on WM_SETFOCUS WPF would hand the focus straight back to the child, endlessly.
        if (window != root && GetFocus() == window && HwndSource.FromHwnd(root)?.RootVisual is IInputElement element) Keyboard.Focus(element);
    }

    private void Hook(nint window)
    {
        _hooked.RemoveAll(source => source.IsDisposed);
        if (HwndSource.FromHwnd(window) is not { } source || _hooked.Contains(source)) return;
        source.AddHook(_windowHook);
        _hooked.Add(source);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ComponentDispatcher.ThreadFilterMessage -= OnMessage;
        UnhookWinEvent(_focusHook);
        _main.SourceInitialized -= OnSourceInitialized;
        _main.Closed -= OnClosed;
        foreach (var source in _hooked) if (!source.IsDisposed) source.RemoveHook(_windowHook);
        _hooked.Clear();
    }

    private static ModifierKeys Modifiers() =>
        (IsDown(0x10) ? ModifierKeys.Shift : 0) | (IsDown(0x11) ? ModifierKeys.Control : 0) | (IsDown(VkMenu) ? ModifierKeys.Alt : 0);
    private static bool IsDown(int virtualKey) => GetKeyState(virtualKey) < 0;

    private delegate void WinEventProc(nint hook, uint eventType, nint window, int objectId, int childId, uint thread, uint time);
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint first, uint last, nint module, WinEventProc callback, int process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint window);
    [DllImport("user32.dll")] private static extern nint GetFocus();
    [DllImport("user32.dll")] private static extern short GetKeyState(int virtualKey);
}
