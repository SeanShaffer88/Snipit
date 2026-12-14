using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Snipit;

internal sealed class WatermarkDialog : Window
{
    private readonly BitmapSource _baseImage;
    private readonly Func<WatermarkOptions, bool> _applyToBase;
    private readonly TextBox _text = new() { Text = "CONFIDENTIAL", MaxLength = TextWatermark.MaxCharacters };
    private readonly ComboBox _placement = new() { ItemsSource = new[] { "Bottom right", "Diagonal tiles" }, SelectedIndex = 0 };
    private readonly ComboBox _color = new() { SelectedIndex = 0 };
    private readonly Slider _opacity = new() { Minimum = 10, Maximum = 90, Value = 40, SmallChange = 5, LargeChange = 10, TickFrequency = 5, IsSnapToTickEnabled = true };
    private readonly Image _preview = new() { MaxWidth = 300, MaxHeight = 130, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 8) };
    private readonly Button _apply = new() { Content = "Apply watermark", IsDefault = true, MinWidth = 128, MinHeight = 30, Margin = new Thickness(0, 0, 8, 0) };
    private readonly Color[] _colors;
    private WatermarkOptions? _candidate;

    internal event Action? Applied;

    internal WatermarkOptions? AppliedOptions { get; private set; }

    internal WatermarkDialog(BitmapSource image, Color annotationColor, Func<WatermarkOptions, bool> applyToBase)
    {
        _baseImage = image;
        _applyToBase = applyToBase;
        _colors = [Colors.White, Colors.Black, annotationColor];
        _color.ItemsSource = new[] { "White", "Black", $"Annotation color (#{annotationColor.R:X2}{annotationColor.G:X2}{annotationColor.B:X2})" };
        _color.SelectedIndex = 0;
        Title = "Text watermark";
        Width = 405;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        AutomationProperties.SetName(this, Title);
        AutomationProperties.SetName(_preview, "Base image watermark preview");
        AutomationProperties.SetLiveSetting(_message, AutomationLiveSetting.Polite);

        var panel = new StackPanel { Margin = new Thickness(18) };
        KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
        panel.Children.Add(new TextBlock
        {
            Text = "Preview of the base image. Apply adds the watermark to the image pixels. It is not an annotation. Existing annotations stay editable. Press Ctrl+Z to undo.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 4),
        });

        var labels = new[]
        {
            AddField(panel, _text, "Watermark _text", "Watermark text", "Enter up to 64 characters on one line."),
            AddField(panel, _placement, "_Placement", "Placement", "Use one mark at the bottom right or repeat the mark diagonally."),
            AddField(panel, _color, "_Color", "Color", "Use white, black, or the current annotation color."),
            AddField(panel, _opacity, "_Opacity", "Opacity", "Use the arrow keys to set opacity from 10 to 90 percent."),
        };
        var previewFrame = new Border { Child = _preview, Margin = new Thickness(0, 7, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        panel.Children.Add(previewFrame);
        panel.Children.Add(_message);
        var actionRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        actionRow.Children.Add(_apply);
        actionRow.Children.Add(new Button { Content = "Cancel", IsCancel = true, MinWidth = 76, MinHeight = 30 });
        panel.Children.Add(actionRow);
        Content = panel;

        _text.TextChanged += (_, _) => Refresh();
        _placement.SelectionChanged += (_, _) => Refresh();
        _color.SelectionChanged += (_, _) => Refresh();
        _opacity.ValueChanged += (_, _) => Refresh();
        _apply.Click += (_, _) =>
        {
            if (_candidate is not { } candidate || AppliedOptions is not null) return;
            try
            {
                if (!_applyToBase(candidate))
                {
                    ShowMessage("The watermark does not change the image. Try a different color or opacity.");
                    return;
                }
                AppliedOptions = candidate;
                Applied?.Invoke();
            }
            catch (Exception ex) when (RenderFailure(ex))
            {
                Log.Error("Text watermark failed", ex);
                ShowMessage("Snipit could not apply the watermark.");
            }
        };
        Loaded += (_, _) =>
        {
            TesselTheme.Apply(this);
            var foreground = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : TesselTheme.Foreground;
            foreach (var label in labels) label.Foreground = foreground;
            _text.Focus();
            _text.SelectAll();
        };
        Refresh();
    }

    private static Label AddField(StackPanel panel, Control field, string text, string name, string help)
    {
        var label = new Label { Content = text, Target = field, Padding = new Thickness(0, 3, 0, 3) };
        AutomationProperties.SetLabeledBy(field, label);
        AutomationProperties.SetName(field, name);
        AutomationProperties.SetHelpText(field, help);
        panel.Children.Add(label);
        panel.Children.Add(field);
        return label;
    }

    private void Refresh()
    {
        _candidate = null;
        _apply.IsEnabled = false;
        _preview.Source = null;
        if (_color.SelectedIndex < 0 || _placement.SelectedIndex < 0) return;
        var options = new WatermarkOptions(_text.Text.Trim(), _placement.SelectedIndex == 1,
            _colors[_color.SelectedIndex], (int)_opacity.Value);
        try
        {
            var layout = TextWatermark.Create(_baseImage.PixelWidth, _baseImage.PixelHeight, options);
            if (layout is null)
            {
                ShowMessage("Enter one line of watermark text.");
                return;
            }
            _preview.Source = layout.Preview(_baseImage, options);
            _candidate = options;
            _apply.IsEnabled = true;
            ShowMessage($"Opacity: {options.Opacity}%.");
        }
        catch (Exception ex) when (RenderFailure(ex))
        {
            Log.Error("Text watermark preview failed", ex);
            ShowMessage("Snipit could not show the watermark preview.");
        }
    }

    private void ShowMessage(string text)
    {
        _message.Text = text;
        UIElementAutomationPeer.FromElement(_message)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private static bool RenderFailure(Exception ex) =>
        ex is ArgumentException or InvalidOperationException or NotSupportedException
            or System.Runtime.InteropServices.COMException or OutOfMemoryException;
}
