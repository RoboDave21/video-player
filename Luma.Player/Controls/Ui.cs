using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;

namespace Luma;
/// <summary>Attached properties used by the shared templates, plus small helpers for building interface parts in code.</summary>
public static class Ui
{
    public static readonly DependencyProperty ActiveProperty = DependencyProperty.RegisterAttached("Active", typeof(bool), typeof(Ui), new(false));
    public static bool GetActive(DependencyObject o) => (bool)o.GetValue(ActiveProperty);
    public static void SetActive(DependencyObject o, bool value) => o.SetValue(ActiveProperty, value);
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.RegisterAttached("Radius", typeof(CornerRadius), typeof(Ui), new(new CornerRadius(10)));
    public static CornerRadius GetRadius(DependencyObject o) => (CornerRadius)o.GetValue(RadiusProperty);
    public static void SetRadius(DependencyObject o, CornerRadius value) => o.SetValue(RadiusProperty, value);
    public static readonly DependencyProperty HoverBrushProperty = DependencyProperty.RegisterAttached("HoverBrush", typeof(Brush), typeof(Ui), new(new SolidColorBrush(Color.FromArgb(0x1C, 255, 255, 255))));
    public static Brush GetHoverBrush(DependencyObject o) => (Brush)o.GetValue(HoverBrushProperty);
    public static void SetHoverBrush(DependencyObject o, Brush value) => o.SetValue(HoverBrushProperty, value);
    public static readonly DependencyProperty HintProperty = DependencyProperty.RegisterAttached("Hint", typeof(string), typeof(Ui), new(""));
    public static string GetHint(DependencyObject o) => (string)o.GetValue(HintProperty);
    public static void SetHint(DependencyObject o, string value) => o.SetValue(HintProperty, value);

    public static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);

    /// <summary>Tooltip and accessible name in one go; the shortcut is added to the tooltip only.</summary>
    public static void Describe(FrameworkElement element, string text, PlayerCommand? command = null)
    {
        var keys = command is { } c ? Shortcuts.KeyText(c) : "";
        element.ToolTip = keys.Length > 0 ? $"{text}  ({keys})" : text;
        AutomationProperties.SetName(element, text);
    }

    /// <summary>The icon of audio tracks for menus and messages. The others are characters of the icon font.</summary>
    public static Glyph AudioTrackIcon(double size = 15.5) => Icon(GlyphKind.AudioTrack, size);
    public static Glyph Icon(GlyphKind kind, double size = 15.5) => new() { Kind = kind, Width = size, Height = size };
    /// <param name="icon">A character of the icon font or a drawn icon.</param>
    public static MenuItem Item(string text, Action? click = null, object? icon = null, bool? check = null, bool enabled = true, string keys = "")
    {
        var item = new MenuItem { Header = text, Icon = icon, IsChecked = check == true, IsEnabled = enabled, InputGestureText = keys };
        if (click is not null) item.Click += (_, e) => { if (ReferenceEquals(e.OriginalSource, item)) click(); };
        return item;
    }

    public static string Time(long ms, bool negative = false)
    {
        var time = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return (negative ? "−" : "") + (time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time:mm\\:ss}" : $"{time:m\\:ss}");
    }
}

/// <summary>Language switch at run time: texts written with {l:T English, Deutsch} follow immediately.</summary>
public sealed class UiLanguage : INotifyPropertyChanged
{
    public static UiLanguage Current { get; } = new();
    private static readonly bool SystemGerman = Loc.German;
    public bool German => Loc.German;
    public event PropertyChangedEventHandler? PropertyChanged;
    public void Apply(string? choice)
    {
        Loc.German = choice switch { "de" => true, "en" => false, _ => SystemGerman };
        PropertyChanged?.Invoke(this, new(nameof(German)));
    }
}

[MarkupExtensionReturnType(typeof(string))]
public sealed class T(string english, string german) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider services) =>
        new Binding(nameof(UiLanguage.German)) { Source = UiLanguage.Current, Mode = BindingMode.OneWay, Converter = new Pick(english, german) }.ProvideValue(services);
    private sealed class Pick(string english, string german) : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is true ? german : english;
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}

/// <summary>Size of the whole interface (never of the video). Everything scaled references the UiTransform resource.</summary>
public static class UiScale
{
    public static readonly double[] Choices = [0, .9, 1, 1.15, 1.3, 1.5]; // 0 = automatic
    public static double Value { get; private set; } = 1;
    /// <summary>1.0 from a 1080p desktop up to 4K at 150 % (the size the owner chose there); smaller or larger beyond, in steps of 5 %.</summary>
    public static double Automatic(Size workArea)
    {
        double relative = Math.Min(workArea.Width / 1920, workArea.Height / 1040);
        double beyond = relative < 1 ? relative - 1 : Math.Max(0, relative - 1.4);
        return Math.Clamp(Math.Round((1 + beyond * .3) * 20) / 20, .9, 1.5);
    }
    public static bool Apply(double value)
    {
        if (value == Value && Application.Current.Resources.Contains("UiTransform")) return false;
        Value = value;
        var transform = new ScaleTransform(value, value);
        transform.Freeze();
        Application.Current.Resources["UiTransform"] = transform;
        return true;
    }
}
