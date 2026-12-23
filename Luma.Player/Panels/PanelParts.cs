using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Luma;
/// <summary>Floating card with title, close button and scrolling content. It lives in the video overlay, so it also works in fullscreen.</summary>
public sealed class PanelFrame : Border
{
    public string Id { get; }
    public FrameworkElement Body { get; }
    internal ScrollViewer Scroll { get; }
    public PanelFrame(string id, string title, FrameworkElement body, double width, Action close)
    {
        (Id, Body, Width) = (id, body, width);
        Background = Ui.Brush("Floating"); BorderBrush = Ui.Brush("StrokeStrong"); BorderThickness = new(1); CornerRadius = new(12);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        AutomationProperties.SetName(this, title);
        var closeButton = new Button { Style = (Style)Application.Current.FindResource("SmallIconButton"), Content = "\uE711", FontSize = 11 };
        Ui.Describe(closeButton, Loc.T("Close", "Schließen") );
        closeButton.Click += (_, _) => close();
        var heading = new TextBlock { Text = title, Style = (Style)Application.Current.FindResource("Heading"), FontSize = 15, VerticalAlignment = VerticalAlignment.Center };
        var header = new DockPanel { Margin = new(16, 8, 8, 6) };
        DockPanel.SetDock(closeButton, Dock.Right);
        header.Children.Add(closeButton); header.Children.Add(heading);
        body.Margin = new(16, 0, 16, 16);
        Scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        var stack = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        stack.Children.Add(header); stack.Children.Add(Scroll);
        Child = stack;
    }
}

/// <summary>Building blocks shared by the panels, so spacing and type sizes stay the same everywhere.</summary>
internal static class Parts
{
    public static Style Style(string key) => (Style)Application.Current.FindResource(key);
    public static TextBlock Text(string text, string style = "Label") => new() { Text = text, Style = Style(style) };
    public static TextBlock Note(string text) => new() { Text = text, Style = Style("Secondary"), TextWrapping = TextWrapping.Wrap, LineHeight = 17, Margin = new(0, 0, 0, 6) };
    public static TextBlock Section(string text) => new() { Text = text, Style = Style("Label"), FontWeight = FontWeights.SemiBold, Margin = new(0, 12, 0, 4) };
    public static Border Line() => new() { Height = 1, Background = Ui.Brush("Stroke"), Margin = new(0, 8, 0, 4) };
    public static Button Button(string text, Action click, string? style = null)
    {
        var button = new Button { Content = text };
        if (style is not null) button.Style = Style(style);
        button.Click += (_, _) => click();
        return button;
    }
    public static CheckBox Toggle(string text, bool value, Action<bool> changed)
    {
        var box = new CheckBox { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, IsChecked = value, MinHeight = 36 };
        AutomationProperties.SetName(box, text);
        box.Checked += (_, _) => changed(true);
        box.Unchecked += (_, _) => changed(false);
        return box;
    }
    public static Grid Row(string label, FrameworkElement control, double controlWidth = 170)
    {
        var row = new Grid { MinHeight = 38 };
        row.ColumnDefinitions.Add(new());
        row.ColumnDefinitions.Add(new() { Width = new(controlWidth) });
        var text = Text(label);
        text.TextWrapping = TextWrapping.Wrap; text.Margin = new(0, 0, 12, 0);
        row.Children.Add(text);
        Grid.SetColumn(control, 1);
        control.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(control, label);
        row.Children.Add(control);
        return row;
    }
    public static ComboBox Choice<TValue>(IReadOnlyList<(string Text, TValue Value)> options, TValue current, Action<TValue> changed)
    {
        var box = new ComboBox { ItemsSource = options.Select(o => o.Text).ToList(), SelectedIndex = options.ToList().FindIndex(o => EqualityComparer<TValue>.Default.Equals(o.Value, current)) };
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) changed(options[box.SelectedIndex].Value); };
        return box;
    }
    /// <summary>Label, slider and current value in one line.</summary>
    public static (Grid Row, LumaSlider Slider) Level(string label, double min, double max, double value, double origin, double step, Func<double, string> format, Action<double> changed)
    {
        var row = new Grid { MinHeight = 34 };
        foreach (double width in new[] { 88d, double.NaN, 56d }) row.ColumnDefinitions.Add(new() { Width = double.IsNaN(width) ? new GridLength(1, GridUnitType.Star) : new GridLength(width) });
        var slider = new LumaSlider { Minimum = min, Maximum = max, Origin = origin, ResetValue = origin, SmallChange = step, LargeChange = step * 5, Value = value, VerticalAlignment = VerticalAlignment.Center };
        var readout = new TextBlock { Style = Style("Secondary"), TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Text = format(value) };
        slider.ValueChanged += (_, e) => { readout.Text = format(e.NewValue); changed(e.NewValue); };
        AutomationProperties.SetName(slider, label);
        Grid.SetColumn(slider, 1); Grid.SetColumn(readout, 2);
        row.Children.Add(Text(label)); row.Children.Add(slider); row.Children.Add(readout);
        return (row, slider);
    }
}
