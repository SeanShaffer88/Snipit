using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;

namespace Snipit;

internal sealed class CanvasResizeDialog : Window
{
    private readonly int _originalWidth, _originalHeight;
    private readonly TextBox _width = new() { MaxLength = 12, MinWidth = 110, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _height = new() { MaxLength = 12, MinWidth = 110, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly CheckBox _keep = new() { Content = "Keep proportions", IsChecked = true };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 7, 0, 10) };
    private readonly Button _apply = new() { Content = "Resize image", IsDefault = true, MinWidth = 115, MinHeight = 30, Margin = new Thickness(0, 0, 8, 0) };
    private bool _syncing;

    internal (int Width, int Height)? ChosenSize { get; private set; }

    internal CanvasResizeDialog(int originalWidth, int originalHeight)
    {
        _originalWidth = originalWidth;
        _originalHeight = originalHeight;
        Title = "Resize image";
        Width = 390;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        AutomationProperties.SetName(this, Title);
        AutomationProperties.SetLiveSetting(_message, AutomationLiveSetting.Polite);
        AutomationProperties.SetHelpText(_keep, "When selected, changing one dimension updates the other.");

        var panel = new StackPanel { Margin = new Thickness(18) };
        KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
        panel.Children.Add(new TextBlock
        {
            Text = $"Current image: {originalWidth} x {originalHeight} pixels. Resize changes this image. Annotations stay editable and move with the image.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 7),
        });
        Label widthLabel = AddInput(panel, _width, "_Width in pixels", "Width in pixels");
        Label heightLabel = AddInput(panel, _height, "_Height in pixels", "Height in pixels");
        _keep.Margin = new Thickness(0, 8, 0, 0);
        panel.Children.Add(_keep);
        panel.Children.Add(_message);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(_apply);
        actions.Children.Add(new Button { Content = "Cancel", IsCancel = true, MinWidth = 76, MinHeight = 30 });
        panel.Children.Add(actions);
        Content = panel;

        _width.Text = originalWidth.ToString(CultureInfo.CurrentCulture);
        _height.Text = originalHeight.ToString(CultureInfo.CurrentCulture);
        _width.TextChanged += (_, _) => Update(fromWidth: true);
        _height.TextChanged += (_, _) => Update(fromWidth: false);
        _keep.Checked += (_, _) => Update(fromWidth: true);
        _keep.Unchecked += (_, _) => Update(fromWidth: true);
        _apply.Click += (_, _) =>
        {
            if (!TryGetSize(out int width, out int height)) return;
            ChosenSize = (width, height);
            DialogResult = true;
        };
        Loaded += (_, _) =>
        {
            TesselTheme.Apply(this);
            widthLabel.Foreground = heightLabel.Foreground =
                SystemParameters.HighContrast ? SystemColors.WindowTextBrush : TesselTheme.Foreground;
            _width.Focus();
            _width.SelectAll();
        };
        Update(fromWidth: true);
    }

    private static Label AddInput(StackPanel panel, TextBox box, string labelText, string name)
    {
        var label = new Label { Content = labelText, Target = box, Padding = new Thickness(0, 3, 0, 3) };
        AutomationProperties.SetLabeledBy(box, label);
        AutomationProperties.SetName(box, name);
        AutomationProperties.SetHelpText(box, "Enter a whole number. The image can have at most 16 million pixels.");
        panel.Children.Add(label);
        panel.Children.Add(box);
        return label;
    }

    private static bool TryDimension(string text, out int side) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out side)
        && side is > 0 and <= CanvasResize.MaxSide;

    private bool TryGetSize(out int width, out int height)
    {
        bool validWidth = TryDimension(_width.Text, out width), validHeight = TryDimension(_height.Text, out height);
        return validWidth && validHeight && CanvasResize.Supports(width, height)
            && (width != _originalWidth || height != _originalHeight);
    }

    private void Update(bool fromWidth)
    {
        if (_syncing) return;
        if (_keep.IsChecked == true)
        {
            var from = fromWidth ? _width : _height;
            var to = fromWidth ? _height : _width;
            if (TryDimension(from.Text, out int side))
            {
                long other = CanvasResize.ProportionalSide(fromWidth ? _originalWidth : _originalHeight,
                    fromWidth ? _originalHeight : _originalWidth, side);
                _syncing = true;
                to.Text = other.ToString(CultureInfo.CurrentCulture);
                _syncing = false;
            }
        }

        _apply.IsEnabled = TryGetSize(out int width, out int height);
        _message.Text = _apply.IsEnabled ? $"New image: {width} x {height} pixels. Ctrl+Z undoes the resize."
            : width == _originalWidth && height == _originalHeight ? "Enter a different size."
            : "Enter dimensions from 1 to 16,384 pixels. The image can have at most 16 million pixels.";
        UIElementAutomationPeer.FromElement(_message)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
