using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit.Core;

namespace Snipit;

internal sealed class StripCutDialog : Window
{
    private readonly int _width, _height;
    private readonly ComboBox _axis = new() { ItemsSource = new[] { "Rows (horizontal)", "Columns (vertical)" } };
    private readonly TextBox _first = new() { MaxLength = 8 };
    private readonly TextBox _last = new() { MaxLength = 8 };
    private readonly Label _firstLabel, _lastLabel;
    private readonly Canvas _preview;
    private readonly Border _band = new()
    {
        Background = new SolidColorBrush(Color.FromArgb(150, 229, 72, 77)),
        BorderBrush = Brushes.White, BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed,
    };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 9) };
    private readonly Button _apply = new() { Content = "Cut strip", IsDefault = true, MinWidth = 96, MinHeight = 30, Margin = new Thickness(0, 0, 8, 0) };

    internal (int Width, int Height)? AppliedSize { get; private set; }

    internal StripCutDialog(BitmapSource image, Func<StripAxis, int, int, StripCutResult> applyCut)
    {
        _width = image.PixelWidth;
        _height = image.PixelHeight;
        Title = "Cut strip";
        Width = 400;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        AutomationProperties.SetName(this, Title);
        AutomationProperties.SetLiveSetting(_message, AutomationLiveSetting.Polite);

        var panel = new StackPanel { Margin = new Thickness(18) };
        KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
        panel.Children.Add(new TextBlock
        {
            Text = "Remove a strip across the image and join the two sides. Numbering starts at 1. The preview shows the base image.",
            TextWrapping = TextWrapping.Wrap,
        });

        double scale = Math.Min(285d / _width, 130d / _height);
        _preview = new Canvas
        {
            Width = Math.Max(1, _width * scale), Height = Math.Max(1, _height * scale), ClipToBounds = true,
            Margin = new Thickness(0, 7, 0, 7), HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false,
        };
        _preview.Children.Add(new Image { Source = image, Stretch = Stretch.Fill, Width = _preview.Width, Height = _preview.Height });
        _preview.Children.Add(_band);
        panel.Children.Add(_preview);

        var axisLabel = AddField(panel, _axis, "_Direction");
        AutomationProperties.SetName(_axis, "Strip direction");
        AutomationProperties.SetHelpText(_axis, "Rows remove a horizontal strip. Columns remove a vertical strip.");
        _firstLabel = AddField(panel, _first, "_First row");
        _lastLabel = AddField(panel, _last, "_Last row");
        panel.Children.Add(_message);
        var actionRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        actionRow.Children.Add(_apply);
        actionRow.Children.Add(new Button { Content = "Cancel", IsCancel = true, MinWidth = 76, MinHeight = 30 });
        panel.Children.Add(actionRow);
        Content = panel;

        _axis.SelectedIndex = _height > 1 ? 0 : 1;
        _axis.SelectionChanged += (_, _) => Refresh();
        _first.TextChanged += (_, _) => Refresh();
        _last.TextChanged += (_, _) => Refresh();
        _apply.Click += (_, _) =>
        {
            if (!TryRange(out int first, out int last, out int width, out int height)) return;
            var result = applyCut(Axis, first, last);
            if (result != StripCutResult.Applied)
            {
                ShowMessage(result switch
                {
                    StripCutResult.TouchesAnnotation => "The strip touches an annotation. Change the range or move the annotation first.",
                    StripCutResult.UnsupportedAnnotations => "Snipit cannot check all annotation positions for this strip. The image did not change.",
                    _ => "Snipit could not cut this strip. The image did not change.",
                });
                return;
            }

            AppliedSize = (width, height);
            DialogResult = true;
        };
        Loaded += (_, _) =>
        {
            TesselTheme.Apply(this);
            axisLabel.Foreground = _firstLabel.Foreground = _lastLabel.Foreground =
                SystemParameters.HighContrast ? SystemColors.WindowTextBrush : TesselTheme.Foreground;
            _axis.Focus();
        };
        Refresh();
    }

    private StripAxis Axis => _axis.SelectedIndex == 0 ? StripAxis.Rows : StripAxis.Columns;

    private static Label AddField(StackPanel panel, Control field, string text)
    {
        var label = new Label { Content = text, Target = field, Padding = new Thickness(0, 3, 0, 3) };
        AutomationProperties.SetLabeledBy(field, label);
        panel.Children.Add(label);
        panel.Children.Add(field);
        return label;
    }

    private bool TryRange(out int first, out int last, out int width, out int height)
    {
        bool startOk = int.TryParse(_first.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out first);
        bool endOk = int.TryParse(_last.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out last);
        width = height = 0;
        return startOk && endOk && ImageStripCut.TryGetOutput(_width, _height, Axis, first, last, out width, out height);
    }

    private void Refresh()
    {
        bool rows = Axis == StripAxis.Rows;
        string unit = rows ? "row" : "column";
        int total = rows ? _height : _width;
        _firstLabel.Content = "_First " + unit;
        _lastLabel.Content = "_Last " + unit;
        AutomationProperties.SetName(_first, "First " + unit);
        AutomationProperties.SetName(_last, "Last " + unit);
        AutomationProperties.SetHelpText(_first, $"Enter the first {unit} to cut. Use 1 to {total}.");
        AutomationProperties.SetHelpText(_last, $"Enter the last {unit} to cut. At least one {unit} must stay in the image.");

        _apply.IsEnabled = TryRange(out int first, out int last, out int width, out int height);
        _band.Visibility = _apply.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
        if (_apply.IsEnabled)
        {
            double start = (double)(first - 1) / total, length = (double)(last - first + 1) / total;
            Canvas.SetLeft(_band, rows ? 0 : _preview.Width * start);
            Canvas.SetTop(_band, rows ? _preview.Height * start : 0);
            _band.Width = rows ? _preview.Width : Math.Max(1, _preview.Width * length);
            _band.Height = rows ? Math.Max(1, _preview.Height * length) : _preview.Height;
            ShowMessage($"New image: {width} x {height} pixels.");
        }
        else ShowMessage($"Enter a range from 1 to {total}. Keep at least one {unit}.");
    }

    private void ShowMessage(string message)
    {
        _message.Text = message;
        UIElementAutomationPeer.FromElement(_message)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
