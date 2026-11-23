using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace Dispatch.Ui;

/// <summary>The dark style shared with the GPS and the cluster: colours, fonts and a few control factories.</summary>
public static class Theme
{
    public static readonly SolidColorBrush Background = Brush(0x0e, 0x11, 0x16);
    public static readonly SolidColorBrush Panel = Brush(0x15, 0x1a, 0x22);
    public static readonly SolidColorBrush PanelHover = Brush(0x1f, 0x26, 0x31);
    public static readonly SolidColorBrush Border = Brush(0x2a, 0x32, 0x40);
    public static readonly SolidColorBrush Amber = Brush(0xf0, 0xb4, 0x29);
    public static readonly SolidColorBrush Green = Brush(0x5f, 0xd3, 0x8a);
    public static readonly SolidColorBrush Red = Brush(0xe5, 0x53, 0x4b);
    public static readonly SolidColorBrush Text = Brush(0xe6, 0xe9, 0xef);
    public static readonly SolidColorBrush Dim = Brush(0x8b, 0x95, 0xa5);
    public static readonly SolidColorBrush Faint = Brush(0x5c, 0x66, 0x75);
    public static readonly SolidColorBrush Cb = Brush(0x5f, 0xb8, 0xb0);   // CB radio lines: muted teal
    public static readonly SolidColorBrush Off = Brush(0x4a, 0x54, 0x63);
    public static readonly SolidColorBrush BarTrack = Brush(0x24, 0x2b, 0x37);

    public static readonly FontFamily Font = new("Segoe UI");

    static SolidColorBrush Brush(byte r, byte g, byte b)
    {
        var x = new SolidColorBrush(Color.FromRgb(r, g, b));
        x.Freeze();
        return x;
    }

    public static TextBlock Label(string text = "", double size = 13, Brush? brush = null, bool bold = false) => new()
    {
        Text = text, FontSize = size, Foreground = brush ?? Text, FontFamily = Font,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    /// <summary>A flat dark button (the default WPF template ignores the background on hover).</summary>
    public static Button Button(string text, double size = 13) => new()
    {
        Content = text, FontSize = size, FontFamily = Font, Foreground = Text, Background = Panel, BorderBrush = Border,
        BorderThickness = new Thickness(1), Padding = new Thickness(10, 3, 10, 4), Cursor = System.Windows.Input.Cursors.Hand,
        Template = ButtonTemplate.Value, FocusVisualStyle = null,
    };

    static readonly Lazy<ControlTemplate> ButtonTemplate = new(() =>
    {
        var border = new FrameworkElementFactory(typeof(System.Windows.Controls.Border)) { Name = "b" };
        border.SetValue(System.Windows.Controls.Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(System.Windows.Controls.Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        border.SetValue(System.Windows.Controls.Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        border.SetValue(System.Windows.Controls.Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        border.SetValue(System.Windows.Controls.Border.CornerRadiusProperty, new CornerRadius(4));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(content);

        var t = new ControlTemplate(typeof(Button)) { VisualTree = border };
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(System.Windows.Controls.Border.BackgroundProperty, PanelHover, "b"));
        hover.Setters.Add(new Setter(System.Windows.Controls.Border.BorderBrushProperty, Amber, "b"));
        t.Triggers.Add(hover);
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
        t.Triggers.Add(disabled);
        t.Seal();
        return t;
    });

    public static TextBox TextBox(string text = "") => new()
    {
        Text = text, FontSize = 13, FontFamily = Font, Foreground = Text, Background = Panel, BorderBrush = Border,
        CaretBrush = Text, Padding = new Thickness(4, 3, 4, 3), SelectionBrush = Amber,
    };

    public static PasswordBox PasswordBox() => new()
    {
        FontSize = 13, FontFamily = Font, Foreground = Text, Background = Panel, BorderBrush = Border,
        CaretBrush = Text, Padding = new Thickness(4, 3, 4, 3), SelectionBrush = Amber,
    };

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>Asks Windows 10 (20H1+) / 11 for a dark title bar; silently does nothing elsewhere.</summary>
    public static void DarkTitleBar(Window w)
    {
        try
        {
            var hwnd = new WindowInteropHelper(w).Handle;
            if (hwnd == IntPtr.Zero) return;
            int on = 1;
            DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int));   // DWMWA_USE_IMMERSIVE_DARK_MODE
        }
        catch (Exception) { }
    }
}
