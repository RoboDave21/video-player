using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Luma;
public enum AdjustTab { Equalizer, Picture, Sync }
/// <summary>Equalizer, picture and synchronisation in one card with three tabs.</summary>
public sealed class AdjustPanel : StackPanel
{
    internal static readonly (string? Value, string Text)[] Aspects = [(null, ""), ("16:9", "16:9"), ("4:3", "4:3"), ("21:9", "21:9"), ("64:27", "64:27"), ("16:10", "16:10"), ("1:1", "1:1"), ("5:4", "5:4")];
    internal static readonly (string? Value, string Text)[] Crops = [(null, ""), ("16:9", "16:9"), ("4:3", "4:3"), ("1.85:1", "1,85:1"), ("2.35:1", "2,35:1"), ("2.39:1", "2,39:1"), ("1:1", "1:1")];
    internal static readonly float[] Zooms = [0, .5f, 1, 1.5f, 2];
    private readonly PlaybackFeatures _features;
    private readonly List<Button> _tabs = [];
    private readonly StackPanel _content = new() { Margin = new(0, 8, 0, 0) };
    private bool _loading;
    public AdjustTab Tab { get; private set; }
    internal List<LumaSlider> Bands { get; } = [];
    internal ComboBox? Presets { get; private set; }
    internal CheckBox? EqualizerSwitch { get; private set; }
    internal CheckBox? DeinterlaceSwitch { get; private set; }
    internal List<LumaSlider> Colours { get; } = [];
    public AdjustPanel(PlaybackFeatures features, AdjustTab tab)
    {
        _features = features;
        var strip = new UniformGrid { Rows = 1 };
        foreach (var (value, text) in new[] { (AdjustTab.Equalizer, "Equalizer"), (AdjustTab.Picture, Loc.T("Picture", "Bild")), (AdjustTab.Sync, Loc.T("Sync", "Versatz")) })
        {
            var button = Parts.Button(text, () => Show(value), "SegmentButton");
            _tabs.Add(button);
            strip.Children.Add(button);
        }
        Children.Add(new Border { Background = Ui.Brush("Hover"), CornerRadius = new(8), Padding = new(2), Child = strip });
        Children.Add(_content);
        Show(tab);
    }
    public void Show(AdjustTab tab)
    {
        Tab = tab;
        for (int i = 0; i < _tabs.Count; i++) Ui.SetActive(_tabs[i], i == (int)tab);
        _content.Children.Clear();
        switch (tab) { case AdjustTab.Equalizer: Equalizer(); break; case AdjustTab.Picture: Picture(); break; default: Sync(); break; }
    }
    /// <summary>Values may also change by keyboard or menu while the panel is open.</summary>
    public void Reload() { if (!_loading) Show(Tab); }

    private void Equalizer()
    {
        var current = _features.Equalizer;
        var presets = PlaybackFeatures.EqualizerPresets;
        EqualizerSwitch = Parts.Toggle(Loc.T("Use equalizer", "Equalizer verwenden"), current.Enabled, on => Change(s => s with { Enabled = on }));
        _content.Children.Add(EqualizerSwitch);
        var names = presets.Select(p => p.Name).Append(Loc.T("Custom", "Eigene Einstellung")).ToList();
        Presets = new ComboBox { ItemsSource = names, SelectedIndex = PresetIndex(current) };
        Presets.SelectionChanged += (_, _) =>
        {
            if (_loading || Presets.SelectedIndex < 0 || Presets.SelectedIndex >= presets.Count) return;
            Change(_ => presets[Presets.SelectedIndex].Settings with { Enabled = true });
            Reload();
        };
        _content.Children.Add(Parts.Row(Loc.T("Preset", "Profil"), Presets, 190));
        Bands.Clear();
        var grid = new UniformGrid { Rows = 1, Margin = new(-4, 8, -4, 4) };
        for (int i = 0; i < 10; i++)
        {
            int band = i;
            var label = PlaybackFeatures.BandLabels[i];
            var slider = new LumaSlider { Orientation = Orientation.Vertical, Minimum = -20, Maximum = 20, Origin = 0, ResetValue = 0, SmallChange = 1, LargeChange = 3, Height = 130, Value = current.Bands[i], HorizontalAlignment = HorizontalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(slider, label);
            var readout = new TextBlock { Style = Parts.Style("Secondary"), FontSize = 12, TextAlignment = TextAlignment.Center, Text = Decibel(current.Bands[i]) };
            slider.ValueChanged += (_, e) =>
            {
                readout.Text = Decibel(e.NewValue);
                Change(s => { var bands = s.Bands.ToArray(); bands[band] = (float)Math.Round(e.NewValue, 1); return s with { Enabled = true, Bands = bands }; });
            };
            Bands.Add(slider);
            var column = new StackPanel();
            column.Children.Add(readout); column.Children.Add(slider);
            column.Children.Add(new TextBlock { Text = label.Replace(" Hz", "").Replace(" kHz", "k"), Style = Parts.Style("Secondary"), FontSize = 12, TextAlignment = TextAlignment.Center, Foreground = Ui.Brush("TextTertiary") });
            grid.Children.Add(column);
        }
        _content.Children.Add(grid);
        // VLC plays at the original loudness with a preamp of 12, so that is shown as 0 dB.
        _content.Children.Add(Parts.Level(Loc.T("Loudness", "Lautstärke"), 0, 20, current.Preamp, 12, 1, v => Decibel(v - 12) + " dB", v => Change(s => s with { Enabled = true, Preamp = (float)Math.Round(v, 1) })).Row);
        Reset(() => { Change(_ => EqualizerSettings.Off); Reload(); });
    }
    private static string Decibel(double value) => Math.Abs(value) < .5 ? "0" : value.ToString("+0;−0");
    private static int PresetIndex(EqualizerSettings settings)
    {
        var presets = PlaybackFeatures.EqualizerPresets;
        int index = presets.ToList().FindIndex(p => p.Settings.Equals(settings with { Enabled = p.Settings.Enabled }));
        return index < 0 ? presets.Count : index;
    }
    private void Change(Func<EqualizerSettings, EqualizerSettings> change)
    {
        if (_loading) return;
        _loading = true;
        _features.Equalizer = change(_features.Equalizer);
        EqualizerSwitch!.IsChecked = _features.Equalizer.Enabled;
        Presets!.SelectedIndex = PresetIndex(_features.Equalizer);
        _loading = false;
    }

    private void Picture()
    {
        var p = _features.Picture;
        Colours.Clear();
        // The two exclude each other (LibVLC cannot run both filters), so each change shows what became of the other one.
        void Set(Action change)
        {
            if (_loading) return;
            _loading = true;
            change();
            DeinterlaceSwitch!.IsChecked = _features.Deinterlace;
            if (_features.Deinterlace) foreach (var slider in Colours) slider.Value = slider.Origin;
            _loading = false;
        }
        string Percent(double v) => $"{v * 100:0} %";
        void Add(string name, double max, double value, double origin, Func<double, string> format, Func<PictureSettings, float, PictureSettings> set, double min = 0)
        {
            var (row, slider) = Parts.Level(name, min, max, value, origin, (max - min) / 100, format, v => Set(() => _features.Picture = set(_features.Picture, (float)v)));
            Colours.Add(slider);
            _content.Children.Add(row);
        }
        Add(Loc.T("Brightness", "Helligkeit"), 2, p.Brightness, 1, Percent, (s, v) => s with { Brightness = v });
        Add(Loc.T("Contrast", "Kontrast"), 2, p.Contrast, 1, Percent, (s, v) => s with { Contrast = v });
        Add(Loc.T("Saturation", "Sättigung"), 2, p.Saturation, 1, Percent, (s, v) => s with { Saturation = v });
        Add("Gamma", 2.5, p.Gamma, 1, v => v.ToString("0.00"), (s, v) => s with { Gamma = v }, .2);
        Add(Loc.T("Hue", "Farbton"), 180, p.Hue, 0, v => $"{v:0}°", (s, v) => s with { Hue = v }, -180);
        _content.Children.Add(Parts.Line());
        _content.Children.Add(Parts.Row(Loc.T("Aspect ratio", "Seitenverhältnis"), Parts.Choice(Names(Aspects), _features.AspectRatio, v => _features.AspectRatio = v)));
        _content.Children.Add(Parts.Row(Loc.T("Crop", "Zuschneiden"), Parts.Choice(Names(Crops), _features.Crop, v => _features.Crop = v)));
        _content.Children.Add(Parts.Row("Zoom", Parts.Choice(Zooms.Select(z => (ZoomName(z), z)).ToList(), _features.Zoom, v => _features.Zoom = v)));
        DeinterlaceSwitch = Parts.Toggle(Loc.T("Remove interlacing", "Zeilenflimmern entfernen"), _features.Deinterlace, v => Set(() => _features.Deinterlace = v));
        _content.Children.Add(DeinterlaceSwitch);
        _content.Children.Add(Parts.Note(Loc.T("Cannot be combined with brightness and colours.", "Nicht zusammen mit Helligkeit und Farben möglich.")));
        Reset(() =>
        {
            _features.Picture = PictureSettings.Default;
            (_features.AspectRatio, _features.Crop, _features.Zoom, _features.Deinterlace) = (null, null, 0, false);
            Reload();
        });
    }
    internal static List<(string Text, string? Value)> Names((string? Value, string Text)[] options) => options.Select(o => (o.Value is null ? Loc.T("Original", "Original") : Loc.German ? o.Text : o.Value, o.Value)).ToList();
    internal static string ZoomName(float zoom) => zoom == 0 ? Loc.T("Fit window", "An Fenster anpassen") : $"{zoom * 100:0} %";

    private void Sync()
    {
        void Add(string name, string note, long value, Action<long> set)
        {
            var (row, slider) = Parts.Level(name, -5000, 5000, value, 0, 50, v => $"{v / 1000:+0.00;−0.00;0} s", v => set((long)v));
            slider.TickFrequency = 50; slider.IsSnapToTickEnabled = true;
            _content.Children.Add(row);
            _content.Children.Add(Parts.Note(note));
        }
        Add(Loc.T("Sound", "Ton"), Loc.T("To the right, the sound plays later.", "Nach rechts kommt der Ton später."), _features.AudioDelayMs, v => _features.AudioDelayMs = v);
        Add(Loc.T("Subtitles", "Untertitel"), Loc.T("To the right, subtitles appear later.", "Nach rechts erscheinen Untertitel später."), _features.SubtitleDelayMs, v => _features.SubtitleDelayMs = v);
        Reset(() => { _features.AudioDelayMs = _features.SubtitleDelayMs = 0; Reload(); });
    }
    private void Reset(Action action)
    {
        var button = Parts.Button(Loc.T("Reset", "Zurücksetzen"), action);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.Margin = new(0, 10, 0, 0);
        _content.Children.Add(button);
    }
}
