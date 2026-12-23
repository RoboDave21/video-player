using System.Runtime.InteropServices;
using System.Windows.Input;
using static Luma.PlayerCommand;
using static System.Windows.Input.ModifierKeys;

namespace Luma;

public sealed record Shortcut(PlayerCommand Command, Key Key, ModifierKeys Modifiers, bool AllowRepeat);

/// <summary>The only table of keyboard shortcuts: used by the router, tooltips and the help panel. The first shortcut of a command is the one shown.</summary>
public static class Shortcuts
{
    // Commands that keep running while the key is held down.
    private static readonly HashSet<PlayerCommand> Repeating =
    [
        SeekForward, SeekBack, SeekForwardSmall, SeekBackSmall, SeekForwardLarge, SeekBackLarge, FrameForward, VolumeUp, VolumeDown,
        SpeedUp, SpeedDown, SubtitleDelayUp, SubtitleDelayDown, AudioDelayUp, AudioDelayDown
    ];

    private static readonly Shortcut[] Fixed =
    [
        New(Open, Key.O, Control),
        New(PlayPause, Key.Space), New(PlayPause, Key.MediaPlayPause),
        New(Next, Key.N), New(Next, Key.MediaNextTrack),
        New(Previous, Key.P), New(Previous, Key.MediaPreviousTrack),
        New(Stop, Key.S), New(Stop, Key.MediaStop),
        New(SeekForward, Key.Right), New(SeekBack, Key.Left),
        New(SeekForwardSmall, Key.Right, Shift), New(SeekBackSmall, Key.Left, Shift),
        New(SeekForwardLarge, Key.Right, Control), New(SeekBackLarge, Key.Left, Control),
        New(JumpToTime, Key.T, Control),
        .. Enumerable.Range(0, 10).Select(i => New(SeekPercent0 + i, Key.D0 + i)),
        .. Enumerable.Range(0, 10).Select(i => New(SeekPercent0 + i, Key.NumPad0 + i)),
        New(FrameForward, Key.E),
        New(VolumeUp, Key.Up), New(VolumeUp, Key.Up, Control), New(VolumeDown, Key.Down), New(VolumeDown, Key.Down, Control),
        New(Mute, Key.M),
        New(Fullscreen, Key.F), New(Fullscreen, Key.F11), New(ExitFullscreen, Key.Escape),
        New(SpeedUp, Key.Add), New(SpeedDown, Key.Subtract),
        New(CycleAudioTrack, Key.B), New(CycleSubtitle, Key.V),
        New(SubtitleDelayUp, Key.H), New(SubtitleDelayDown, Key.G), New(AudioDelayUp, Key.K), New(AudioDelayDown, Key.J),
        New(NextChapter, Key.N, Shift), New(PreviousChapter, Key.P, Shift),
        New(LoopAB, Key.L), New(Snapshot, Key.S, Shift),
        New(CycleAspectRatio, Key.A), New(CycleCrop, Key.C), New(CycleRepeat, Key.R),
        New(ToggleSidebar, Key.L, Control), New(MiniPlayer, Key.I), New(AlwaysOnTop, Key.T),
        New(AddToPlaylist, Key.Q), New(SwitchList, Key.P, Control), New(SavePlaylist, Key.S, Control), New(UndoPlaylist, Key.Z, Control),
        New(PlayerCommand.MediaInfo, Key.I, Control), New(ShowShortcuts, Key.F1)
    ];

    // Bound to the character, not to a key position: "=" is Shift+0 and "[" is AltGr+8 on a German keyboard.
    private static readonly (PlayerCommand Command, char Symbol)[] Symbols =
        [(SpeedUp, '+'), (SpeedUp, ']'), (SpeedDown, '-'), (SpeedDown, '['), (SpeedReset, '='), (ShowShortcuts, '?')];

    private static (nint Layout, IReadOnlyList<Shortcut> All) _current;

    public static IReadOnlyList<Shortcut> All
    {
        get
        {
            var layout = GetKeyboardLayout(0);
            if (_current.All is null || _current.Layout != layout) _current = (layout, ForLayout(layout));
            return _current.All;
        }
    }

    public static Shortcut? Find(Key key, ModifierKeys modifiers) => All.FirstOrDefault(s => s.Key == key && s.Modifiers == modifiers);

    public static string KeyText(PlayerCommand command)
    {
        foreach (var (symbolCommand, symbol) in Symbols)
            if (symbolCommand == command && command != ShowShortcuts) return symbol.ToString();
        return Array.Find(Fixed, s => s.Command == command) is { } shortcut ? Text(shortcut) : "";
    }

    public static IReadOnlyList<(string Group, IReadOnlyList<(string Label, string Keys)> Items)> Help =>
    [
        (Loc.T("Playback", "Wiedergabe"),
        [
            Row(PlayPause, "Play / pause", "Wiedergabe / Pause"),
            Row(Stop, "Stop", "Stopp"),
            Row(Next, "Next video", "Nächstes Video"),
            Row(Previous, "Previous video", "Vorheriges Video"),
            Row(FrameForward, "One frame forward", "Ein Bild vor"),
            Row(SpeedUp, "Faster", "Schneller"),
            Row(SpeedDown, "Slower", "Langsamer"),
            Row(SpeedReset, "Normal speed", "Normale Geschwindigkeit"),
            Row(CycleRepeat, "Repeat", "Wiederholung"),
            Row(LoopAB, "Loop a section (A–B)", "Abschnitt wiederholen (A–B)")
        ]),
        (Loc.T("Jump", "Springen"),
        [
            Pair(SeekBack, SeekForward, "10 seconds back / forward", "10 Sekunden zurück / vor"),
            Pair(SeekBackSmall, SeekForwardSmall, "3 seconds back / forward", "3 Sekunden zurück / vor"),
            Pair(SeekBackLarge, SeekForwardLarge, "1 minute back / forward", "1 Minute zurück / vor"),
            (Loc.T("Jump to 0–90 %", "Zu 0–90 % springen"), "0 – 9"),
            Row(JumpToTime, "Jump to a time", "Zu einer Zeit springen"),
            Pair(PreviousChapter, NextChapter, "Previous / next chapter", "Voriges / nächstes Kapitel")
        ]),
        (Loc.T("Sound and subtitles", "Ton und Untertitel"),
        [
            Pair(VolumeUp, VolumeDown, "Louder / quieter", "Lauter / leiser"),
            Row(Mute, "Mute", "Stumm"),
            Row(CycleAudioTrack, "Next audio track", "Nächste Tonspur"),
            Pair(AudioDelayDown, AudioDelayUp, "Sound earlier / later", "Ton früher / später"),
            Row(CycleSubtitle, "Next subtitles", "Nächster Untertitel"),
            Pair(SubtitleDelayDown, SubtitleDelayUp, "Subtitles earlier / later", "Untertitel früher / später")
        ]),
        (Loc.T("Picture and window", "Bild und Fenster"),
        [
            (Loc.T("Fullscreen", "Vollbild"), KeyText(Fullscreen) + " / F11"),
            Row(ExitFullscreen, "Exit fullscreen", "Vollbild beenden"),
            Row(CycleAspectRatio, "Aspect ratio", "Seitenverhältnis"),
            Row(CycleCrop, "Crop", "Bild zuschneiden"),
            Row(Snapshot, "Take a snapshot", "Standbild speichern"),
            Row(MiniPlayer, "Mini player", "Mini-Player"),
            Row(AlwaysOnTop, "Always on top", "Immer im Vordergrund"),
            Row(ToggleSidebar, "Show / hide list", "Liste ein- / ausblenden")
        ]),
        (Loc.T("Playlist", "Playlist"),
        [
            Row(AddToPlaylist, "Add this video", "Dieses Video hinzufügen"),
            Row(SwitchList, "Switch between folder and playlist", "Zwischen Ordner und Playlist wechseln"),
            Row(SavePlaylist, "Save the playlist", "Playlist speichern"),
            Row(UndoPlaylist, "Undo the last change", "Letzte Änderung rückgängig"),
            // These act on the selected rows, so the list handles them itself while it has the focus.
            (Loc.T("Move the selection up / down", "Auswahl nach oben / unten"), MoveKeys),
            (Loc.T("Remove the selection", "Auswahl entfernen"), DeleteKey)
        ]),
        (Loc.T("General", "Allgemein"),
        [
            Row(Open, "Open a video or playlist", "Video oder Playlist öffnen"),
            Row(PlayerCommand.MediaInfo, "Media information", "Medieninformationen"),
            (Loc.T("This overview", "Diese Übersicht"), KeyText(ShowShortcuts) + " / ?")
        ])
    ];

    internal static string MoveKeys => "Alt+↑ / Alt+↓";
    internal static string DeleteKey => Loc.T("Del", "Entf");
    private static (string, string) Row(PlayerCommand command, string english, string german) => (Loc.T(english, german), KeyText(command));
    private static (string, string) Pair(PlayerCommand first, PlayerCommand second, string english, string german) => (Loc.T(english, german), $"{KeyText(first)} / {KeyText(second)}");

    private static Shortcut New(PlayerCommand command, Key key, ModifierKeys modifiers = ModifierKeys.None) => new(command, key, modifiers, Repeating.Contains(command));

    private static IReadOnlyList<Shortcut> ForLayout(nint layout)
    {
        var all = Fixed.ToList();
        foreach (var (command, symbol) in Symbols)
        {
            var scan = VkKeyScanEx(symbol, layout);
            if (scan == -1) continue;
            // VkKeyScan reports Shift=1, Ctrl=2, Alt=4; ModifierKeys uses Alt=1, Ctrl=2, Shift=4.
            var state = scan >> 8;
            var modifiers = ((state & 1) != 0 ? Shift : 0) | ((state & 2) != 0 ? Control : 0) | ((state & 4) != 0 ? Alt : 0);
            var key = KeyInterop.KeyFromVirtualKey(scan & 0xFF);
            if (!all.Exists(s => s.Key == key && s.Modifiers == modifiers)) all.Add(New(command, key, modifiers));
        }
        return all;
    }

    private static string Text(Shortcut shortcut) =>
        (shortcut.Modifiers.HasFlag(Control) ? Loc.T("Ctrl+", "Strg+") : "") + (shortcut.Modifiers.HasFlag(Shift) ? Loc.T("Shift+", "Umschalt+") : "") + shortcut.Key switch
        {
            Key.Space => Loc.T("Space", "Leertaste"),
            Key.Up => Loc.T("Arrow up", "Pfeil hoch"),
            Key.Down => Loc.T("Arrow down", "Pfeil runter"),
            Key.Left => Loc.T("Arrow left", "Pfeil links"),
            Key.Right => Loc.T("Arrow right", "Pfeil rechts"),
            Key.Escape => "Esc",
            >= Key.D0 and <= Key.D9 => ((char)('0' + (shortcut.Key - Key.D0))).ToString(),
            _ => shortcut.Key.ToString()
        };

    [DllImport("user32.dll")] private static extern nint GetKeyboardLayout(int thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "VkKeyScanExW")] private static extern short VkKeyScanEx(char character, nint layout);
}
