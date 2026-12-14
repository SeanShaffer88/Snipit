using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Snipit;

internal sealed partial class EditorWindow
{
    private async Task SaveSmallerCopyAsync()
    {
        try { await SaveSmallerCopyCoreAsync(); }
        catch (Exception ex)
        {
            Log.Error("Could not open smaller copy options", ex);
            _status.Text = "Could not open the smaller copy options.";
        }
    }

    private async Task SaveSmallerCopyCoreAsync()
    {
        if (_busyFlattening) return;
        var snapshot = _session.Snapshot();
        if (snapshot.Width < 2)
        {
            _status.Text = "The image is already one pixel wide.";
            return;
        }

        // Keep the same snapshot for the displayed dimensions and the export.
        var panel = new StackPanel { Margin = new Thickness(18) };
        var details = new TextBlock
        {
            Text = $"Original: {snapshot.Width} x {snapshot.Height} pixels. The PNG copy keeps the proportions. The open image and its annotations stay unchanged.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10),
        };
        int startWidth = Math.Min(1920, snapshot.Width / 2);
        while (startWidth > 1 && !SmallerCopy.TryGetSize(startWidth.ToString(CultureInfo.CurrentCulture),
            snapshot.Width, snapshot.Height, out _, out _)) startWidth /= 2;

        var input = new TextBox
        {
            Text = startWidth.ToString(CultureInfo.CurrentCulture),
            MinWidth = 100, MaxLength = 8, HorizontalAlignment = HorizontalAlignment.Left,
        };
        var label = new Label { Content = "_Width in pixels", Target = input, Padding = new Thickness(0, 0, 0, 3) };
        AutomationProperties.SetLabeledBy(input, label);
        AutomationProperties.SetName(input, "Width in pixels");
        var preview = new TextBlock { Margin = new Thickness(0, 8, 0, 12), TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetLiveSetting(preview, AutomationLiveSetting.Polite);
        var ok = new Button
        {
            Content = "Save PNG copy", IsDefault = true, MinWidth = 125, MinHeight = 30, Margin = new Thickness(0, 0, 8, 0),
        };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 76, MinHeight = 30 };
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        row.Children.Add(ok);
        row.Children.Add(cancel);
        panel.Children.Add(details);
        panel.Children.Add(label);
        panel.Children.Add(input);
        panel.Children.Add(preview);
        panel.Children.Add(row);
        var dialog = new Window
        {
            Title = "Save smaller copy", Owner = this, Content = panel, Width = 390,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        int width = 0, height = 0;
        void Update()
        {
            ok.IsEnabled = SmallerCopy.TryGetSize(input.Text, snapshot.Width, snapshot.Height, out width, out height);
            preview.Text = ok.IsEnabled ? $"Copy size: {width} x {height} pixels."
                : $"Enter a width from 1 to {snapshot.Width - 1} pixels. If the copy is too large, use a lower width.";
            System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(preview)?
                .RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
        }
        input.TextChanged += (_, _) => Update();
        dialog.Loaded += (_, _) =>
        {
            TesselTheme.Apply(dialog);
            // Label keeps its stock foreground when the application applies its dark theme.
            label.Foreground = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : TesselTheme.Foreground;
            input.Focus();
            input.SelectAll();
        };
        ok.Click += (_, _) => dialog.DialogResult = true;
        Update();
        if (dialog.ShowDialog() != true) return;

        _busyFlattening = true;
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            _status.Text = $"Saving a {width} x {height} PNG copy.";
            _savedPath = await Task.Run(() => Exporter.SaveSmallerPng(
                SmallerCopy.Render(snapshot.Base, snapshot.Shapes, width, height), _prefs));
            _status.Text = $"Saved a {width} x {height} PNG copy.";
            _openFolder.Visibility = _copyPath.Visibility = Visibility.Visible;
            _notify("Saved smaller copy", _savedPath, _savedPath);
        }
        catch (Exception ex)
        {
            Log.Error("Could not save smaller copy", ex);
            _status.Text = "Copy not saved. Check the output folder and try again.";
        }
        finally
        {
            Mouse.OverrideCursor = null;
            _busyFlattening = false;
        }
    }
}
