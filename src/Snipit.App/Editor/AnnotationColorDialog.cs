using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Snipit.Core;

namespace Snipit;

/// <summary>Choose a precise RGB colour without sampling the desktop or changing the editor until Apply.</summary>
internal sealed class AnnotationColorDialog : Window
{
    public const string DialogTitle = "Custom annotation colour";

    private readonly TextBox _input = new() { MaxLength = 32 };
    private readonly Button _apply = new() { Content = "Apply colour", IsDefault = true, MinWidth = 98, MinHeight = 30 };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _preview = new() { Width = 22, Height = 22, Margin = new Thickness(0, 0, 8, 0) };
    private string? _candidate;

    public string? ChosenColor { get; private set; }

    public AnnotationColorDialog(string initialColor)
    {
        Title = DialogTitle;
        Width = 345;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        AutomationProperties.SetName(this, DialogTitle);
        AutomationProperties.SetName(_input, "Hex colour");
        AutomationProperties.SetHelpText(_input, "Enter an RGB hex colour, such as #2D9CFF.");
        AutomationProperties.SetLiveSetting(_message, AutomationLiveSetting.Polite);
        _preview.BorderBrush = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : TesselTheme.Muted;
        _preview.BorderThickness = new Thickness(1);

        var label = new Label { Content = "_Hex colour", Target = _input, Padding = new Thickness(0, 0, 0, 3) };
        AutomationProperties.SetLabeledBy(_input, label);
        var panel = new StackPanel { Margin = new Thickness(18) };
        KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
        panel.Children.Add(label);
        panel.Children.Add(_input);
        var example = new DockPanel { Margin = new Thickness(0, 9, 0, 12), MinHeight = 22 };
        example.Children.Add(_preview);
        example.Children.Add(_message);
        panel.Children.Add(example);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        _apply.Margin = new Thickness(0, 0, 8, 0);
        actions.Children.Add(_apply);
        actions.Children.Add(new Button { Content = "Cancel", IsCancel = true, MinWidth = 76, MinHeight = 30 });
        panel.Children.Add(actions);
        Content = panel;

        _input.TextChanged += (_, _) => UpdatePreview();
        _input.Text = initialColor;
        UpdatePreview();
        _apply.Click += (_, _) =>
        {
            if (_candidate is null) return;
            ChosenColor = _candidate;
            DialogResult = true;
        };
        Loaded += (_, _) =>
        {
            TesselTheme.Apply(this);
            // The stock WPF label is not styled by TesselTheme.
            label.Foreground = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : TesselTheme.Foreground;
            _input.Focus();
            _input.SelectAll();
        };
    }

    private void UpdatePreview()
    {
        _candidate = TryParse(_input.Text, out var color) ? ColorFormat.Format("HTML", color.R, color.G, color.B) : null;
        _apply.IsEnabled = _candidate is not null;
        _preview.Background = _candidate is not null ? new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B)) : Brushes.Transparent;
        _message.Text = _candidate is not null ? $"Preview: {_candidate}" : "Enter a colour such as #2D9CFF or #FA0.";
        UIElementAutomationPeer.FromElement(_message)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private static bool TryParse(string input, out (byte R, byte G, byte B) color)
    {
        color = default;
        string digits = input.Trim();
        if (digits.StartsWith('#')) digits = digits[1..];
        // Do not truncate alpha or silently accept extra prefixes.
        return digits.Length is 3 or 6 && digits.All(Uri.IsHexDigit) && ColorFormat.TryParseHex(digits, out color);
    }
}
