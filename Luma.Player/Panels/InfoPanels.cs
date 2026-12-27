using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Luma;
/// <summary>All keyboard shortcuts, grouped, from the same table the keyboard router uses.</summary>
public sealed class ShortcutsPanel : StackPanel
{
    public ShortcutsPanel()
    {
        foreach (var (group, items) in Shortcuts.Help)
        {
            var section = Parts.Section(group);
            if (Children.Count == 0) section.Margin = new(0, 0, 0, 4);
            Children.Add(section);
            foreach (var (label, keys) in items)
            {
                if (keys.Length == 0) continue;
                var row = new DockPanel { MinHeight = 28 };
                var caps = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                foreach (var key in keys.Split(" / "))
                    caps.Children.Add(new Border { Background = Ui.Brush("Hover"), BorderBrush = Ui.Brush("Stroke"), BorderThickness = new(1), CornerRadius = new(5), Padding = new(7, 1, 7, 2), Margin = new(5, 0, 0, 0), Child = new TextBlock { Text = key, FontSize = 12 } });
                DockPanel.SetDock(caps, Dock.Right);
                row.Children.Add(caps);
                var text = Parts.Text(label);
                text.Foreground = Ui.Brush("TextSecondary"); text.TextWrapping = TextWrapping.Wrap;
                row.Children.Add(text);
                Children.Add(row);
            }
        }
    }
}

public sealed class MediaInfoPanel : StackPanel
{
    public MediaInfoPanel(IReadOnlyList<(string Label, string Value)> rows)
    {
        foreach (var (label, value) in rows)
        {
            var row = new Grid { Margin = new(0, 3, 0, 3) };
            row.ColumnDefinitions.Add(new() { Width = new(118) });
            row.ColumnDefinitions.Add(new());
            row.Children.Add(new TextBlock { Text = label, Style = Parts.Style("Secondary"), FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 10, 0) });
            var text = new TextBlock { Text = value, FontSize = 13, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            Children.Add(row);
        }
        if (rows.Count == 0) Children.Add(Parts.Note(Loc.T("No video is open.", "Es ist kein Video geöffnet.")));
        else
        {
            var copy = Parts.Button(Loc.T("Copy", "Kopieren"), () => { try { Clipboard.SetText(string.Join(Environment.NewLine, rows.Select(r => $"{r.Label}: {r.Value}"))); } catch (System.Runtime.InteropServices.ExternalException) { } });
            copy.HorizontalAlignment = HorizontalAlignment.Left; copy.Margin = new(0, 12, 0, 0);
            Children.Add(copy);
        }
    }
}

public sealed class JumpPanel : StackPanel
{
    public TextBox Input { get; } = new() { FontSize = 15 };
    private readonly TextBlock _preview = Parts.Note("");
    public JumpPanel(long time, long length, Action<long> jump, Action close)
    {
        Ui.SetHint(Input, "0:00:00");
        System.Windows.Automation.AutomationProperties.SetName(Input, Loc.T("Time", "Zeit"));
        var go = Parts.Button(Loc.T("Jump", "Springen"), Go, "AccentButton");
        go.Margin = new(10, 0, 0, 0); go.IsEnabled = false;
        var row = new DockPanel();
        DockPanel.SetDock(go, Dock.Right);
        row.Children.Add(go); row.Children.Add(Input);
        Children.Add(row);
        _preview.Margin = new(2, 8, 0, 0);
        Children.Add(_preview);
        Input.TextChanged += (_, _) => Update();
        // The keyboard router leaves every key to a focused text box, so Escape has to be handled here too.
        Input.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { Go(); e.Handled = true; } else if (e.Key == Key.Escape) { close(); e.Handled = true; } };
        Update();
        void Update()
        {
            long? target = Parse(Input.Text);
            go.IsEnabled = target <= length;
            _preview.Text = target is null ? Loc.T($"Now at {Ui.Time(time)} of {Ui.Time(length)}. For example 1:05:30, or 12 for minute 12.", $"Jetzt bei {Ui.Time(time)} von {Ui.Time(length)}. Zum Beispiel 1:05:30, oder 12 für Minute 12.")
                : target > length ? Loc.T($"The video is only {Ui.Time(length)} long.", $"Das Video ist nur {Ui.Time(length)} lang.") : Loc.T($"Jumps to {Ui.Time(target.Value)}", $"Springt zu {Ui.Time(target.Value)}");
        }
        void Go() { if (Parse(Input.Text) is { } target && target <= length) jump(target); }
    }
    /// <summary>"h:mm:ss", "m:ss" or whole minutes; separators may be colon, dot, comma or space.</summary>
    internal static long? Parse(string text)
    {
        var parts = text.Trim().Split(':', '.', ',', ' ');
        if (parts.Length is 0 or > 3) return null;
        var numbers = new List<long>();
        foreach (var part in parts) { if (part.Length is 0 or > 5 || !part.All(char.IsAsciiDigit)) return null; numbers.Add(long.Parse(part)); }
        if (numbers.Skip(1).Any(n => n > 59)) return null;
        return 1000 * numbers.Count switch { 1 => numbers[0] * 60, 2 => numbers[0] * 60 + numbers[1], _ => numbers[0] * 3600 + numbers[1] * 60 + numbers[2] };
    }
}

public sealed class SettingsPanel : StackPanel
{
    internal ComboBox Scale { get; }
    internal new ComboBox Language { get; }
    internal CheckBox History { get; }
    internal CheckBox ShowPlaylists { get; }
    internal Button Forget { get; }
    public SettingsPanel(Preferences preferences, double automaticScale, bool autoNext, Action<double> scale, Action<string?> language, Action<bool> setAutoNext, Action<bool> history, Action<bool> playlists, Action forget, Updater updater, Action install)
    {
        var scales = UiScale.Choices.Select(v => (v == 0 ? Loc.T("Automatic", "Automatisch") + $" ({automaticScale * 100:0} %)" : $"{v * 100:0} %", v)).ToList();
        Scale = Parts.Choice(scales, scales.Any(s => s.v == preferences.UiScale) ? preferences.UiScale : 0, scale);
        Children.Add(Parts.Row(Loc.T("Interface size", "Größe der Bedienung"), Scale, 210));
        Language = Parts.Choice<string?>([(Loc.T("Automatic", "Automatisch"), null), ("Deutsch", "de"), ("English", "en")], preferences.Language, language);
        Children.Add(Parts.Row(Loc.T("Language", "Sprache"), Language, 210));
        Children.Add(Parts.Line());
        Children.Add(Parts.Toggle(Loc.T("Play next video automatically", "Nächstes Video automatisch abspielen"), autoNext, setAutoNext));
        Children.Add(Parts.Toggle(Loc.T("Resume where I stopped", "An der letzten Stelle weiterspielen"), preferences.Resume, v => preferences.Resume = v));
        Children.Add(Parts.Line());
        Children.Add(Parts.Section(Loc.T("Start screen", "Startseite")));
        History = Parts.Toggle(Loc.T("Show videos watched last", "Zuletzt gesehene Videos zeigen"), preferences.History, history);
        Children.Add(History);
        ShowPlaylists = Parts.Toggle(Loc.T("Show playlists", "Playlists zeigen"), preferences.ShowPlaylists, playlists);
        Children.Add(ShowPlaylists);
        Children.Add(Parts.Note(Loc.T("Switching the videos off clears this history. Luma still remembers where you stopped in each video, on this PC only.", "Wenn du die Videos ausschaltest, wird dieser Verlauf geleert. Wo du bei einem Video aufgehört hast, merkt sich Luma trotzdem, nur auf diesem PC.")));
        Forget = Parts.Button(Loc.T("Forget all positions", "Alle gemerkten Stellen löschen"), () => { });
        Forget.HorizontalAlignment = HorizontalAlignment.Left;
        Forget.IsEnabled = preferences.Positions.Count + preferences.Finished.Count > 0;
        Forget.Click += (_, _) => { forget(); Forget.IsEnabled = false; };
        Children.Add(Forget);
        Children.Add(Parts.Line());
        AddUpdates(preferences, updater, install);
    }
    internal Button UpdateAction { get; } = new();
    internal TextBlock UpdateText { get; } = Parts.Text("");
    private void AddUpdates(Preferences preferences, Updater updater, Action install)
    {
        var row = new DockPanel { MinHeight = 38 };
        UpdateAction.VerticalAlignment = VerticalAlignment.Center;
        UpdateText.TextWrapping = TextWrapping.Wrap; UpdateText.Margin = new(0, 0, 12, 0);
        UpdateAction.Margin = new(0);
        DockPanel.SetDock(UpdateAction, Dock.Right);
        row.Children.Add(UpdateAction); row.Children.Add(UpdateText);
        Children.Add(row);
        if (updater.Installed)
        {
            Children.Add(Parts.Toggle(Loc.T("Look for updates when starting", "Beim Start nach Updates suchen"), preferences.CheckUpdates, v => preferences.CheckUpdates = v));
            if (AppRegistration.Registered)
            {
            var defaults = Parts.Button(Loc.T("Make Luma the default player…", "Luma als Standard-Player festlegen…"), AppRegistration.OpenDefaults);
            defaults.HorizontalAlignment = HorizontalAlignment.Left; defaults.Margin = new(0, 4, 0, 0);
            Children.Add(defaults);
            }
        }
        else Children.Add(Parts.Note(Loc.T("This copy was not installed, so it cannot update itself.", "Diese Kopie wurde nicht installiert und kann sich deshalb nicht selbst aktualisieren.")));
        void Show()
        {
            UpdateText.Text = $"Luma {UpdateService.Version}" + updater.State switch
            {
                UpdateState.Checking => "  ·  " + Loc.T("Looking for updates…", "Suche nach Updates…"),
                UpdateState.Latest => "  ·  " + Loc.T("Up to date", "Auf dem neuesten Stand"),
                UpdateState.Available => "  ·  " + Loc.T($"{updater.NewVersion} is available", $"{updater.NewVersion} ist verfügbar"),
                UpdateState.Downloading => $"  ·  {updater.Percent} %",
                UpdateState.Ready => "  ·  " + Loc.T($"{updater.NewVersion} is ready", $"{updater.NewVersion} ist bereit"),
                UpdateState.Failed => "  ·  " + Loc.T("GitHub could not be reached", "GitHub war nicht erreichbar"),
                _ => ""
            };
            UpdateAction.Content = updater.State switch { UpdateState.Available => Loc.T("Update", "Aktualisieren"), UpdateState.Ready => Loc.T("Restart now", "Jetzt neu starten"), _ => Loc.T("Check now", "Jetzt suchen") };
            UpdateAction.IsEnabled = updater.State is not (UpdateState.Checking or UpdateState.Downloading);
            UpdateAction.Visibility = updater.Installed ? Visibility.Visible : Visibility.Collapsed;
        }
        UpdateAction.Click += (_, _) => { if (updater.State is UpdateState.Available or UpdateState.Ready) install(); else _ = updater.Check(); };
        Loaded += (_, _) => { updater.Changed += Show; Show(); };
        Unloaded += (_, _) => updater.Changed -= Show;
        Show();
    }
}
