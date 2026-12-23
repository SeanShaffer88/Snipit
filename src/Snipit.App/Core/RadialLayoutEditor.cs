using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Shapes;
using Snipit.Core;

namespace Snipit;

/// <summary>Edits a private layout copy; Settings commits it only when the user saves.</summary>
internal sealed class RadialLayoutEditor : StackPanel
{
    private string[] _ids;
    private bool _refreshing;
    private readonly ComboBox[] _choices = new ComboBox[RadialLayout.SlotCount];
    private readonly TextBlock[] _preview = new TextBlock[RadialLayout.SlotCount];
    internal string[] ToolIds => (string[])_ids.Clone();

    public RadialLayoutEditor(IReadOnlyList<string>? ids)
    {
        _ids = RadialLayout.Sanitize(ids);
        bool highContrast = SystemParameters.HighContrast;
        Brush ink = highContrast ? SystemColors.WindowTextBrush : SettingsChrome.Ink;
        Brush panel = highContrast ? SystemColors.WindowBrush : SettingsChrome.Panel;
        Brush edge = highContrast ? SystemColors.WindowTextBrush : SettingsChrome.Edge;
        Children.Add(new TextBlock
        {
            Text = "Choose a tool for each position. Assigning a tool already on the menu swaps the two positions. Settings stays below the menu.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10), Foreground = ink,
        });

        // A schematic preview mirrors the exact clockwise positions, not a second interactive menu.
        var diagram = new Canvas { Width = 252, Height = 180, IsHitTestVisible = false };
        var disc = new Ellipse { Width = 170, Height = 170, Stroke = edge, Fill = panel, StrokeThickness = 1 };
        Canvas.SetLeft(disc, 41); Canvas.SetTop(disc, 5); diagram.Children.Add(disc);
        for (int i = 0; i < _preview.Length; i++)
        {
            double angle = (-90 + (i - 1) * 72) * Math.PI / 180;
            double x = i == 0 ? 126 : 126 + 67 * Math.Cos(angle);
            double y = i == 0 ? 90 : 90 + 67 * Math.Sin(angle);
            Brush background = i == 0 ? (highContrast ? SystemColors.HighlightBrush : SettingsChrome.Selected) : panel;
            var label = new TextBlock
            {
                Foreground = i == 0 && highContrast ? SystemColors.HighlightTextBrush : ink,
                FontSize = 11, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center, Tag = "keep",
            };
            _preview[i] = label;
            var box = new Border { Width = i == 0 ? 56 : 70, Height = 30, CornerRadius = new CornerRadius(5),
                Background = background, BorderBrush = edge, BorderThickness = new Thickness(1), Child = label };
            Canvas.SetLeft(box, x - box.Width / 2); Canvas.SetTop(box, y - box.Height / 2); diagram.Children.Add(box);
        }
        var preview = new Viewbox { Child = diagram, Stretch = Stretch.Uniform, MaxWidth = 252, MaxHeight = 180,
            HorizontalAlignment = HorizontalAlignment.Center, Focusable = false, Margin = new Thickness(0, 0, 0, 10) };
        AutomationProperties.SetName(preview, "Radial menu position preview");
        Children.Add(preview);

        var form = new Grid();
        form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        for (int i = 0; i < _choices.Length; i++)
        {
            form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = RadialLayout.Positions[i], TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 8, 3), VerticalAlignment = VerticalAlignment.Center };
            // Keep the visible label as actual ComboBoxItem content. The Tessel
            // selection presenter binds SelectionBoxItem, not DisplayMemberPath's
            // template selector; handing it a LauncherAction renders record.ToString().
            // Tag remains the stable command identity, independent of display text.
            var combo = new ComboBox { SelectedValuePath = nameof(FrameworkElement.Tag),
                IsEditable = false, MinHeight = 26, Margin = new Thickness(0, 3, 0, 3) };
            foreach (var tool in RadialLayout.Tools)
                combo.Items.Add(new ComboBoxItem { Content = tool.Label, Tag = tool.Id });
            AutomationProperties.SetName(combo, RadialLayout.Positions[i] + " radial tool");
            AutomationProperties.SetLabeledBy(combo, label);
            AutomationProperties.SetHelpText(combo, "Choose a tool for this position. A duplicate selection swaps positions.");
            KeyboardNavigation.SetTabIndex(combo, i);
            if (!highContrast) { combo.Background = panel; combo.Foreground = ink; combo.BorderBrush = edge; }
            int slot = i;
            combo.SelectionChanged += (_, _) =>
            {
                if (_refreshing || combo.SelectedValue is not string selected) return;
                _ids = RadialLayout.Assign(_ids, slot, selected);
                Refresh();
            };
            _choices[i] = combo;
            Grid.SetRow(label, i); Grid.SetRow(combo, i); Grid.SetColumn(combo, 1);
            form.Children.Add(label); form.Children.Add(combo);
        }
        Children.Add(form);
        var reset = new Button { Content = "Reset radial menu", HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(8, 3, 8, 3), MinHeight = 28,
            ToolTip = "Restore the default layout, including Text Capture. Changes are applied only when you save Settings." };
        AutomationProperties.SetName(reset, "Reset radial menu to defaults");
        KeyboardNavigation.SetTabIndex(reset, _choices.Length);
        if (!highContrast) { reset.Tag = "keep"; reset.Style = SettingsChrome.ButtonStyle; }
        reset.Click += (_, _) => { _ids = RadialLayout.DefaultIds(); Refresh(); };
        Children.Add(reset);
        Refresh();
    }

    private void Refresh()
    {
        _refreshing = true;
        try
        {
            var tools = RadialLayout.Actions(_ids);
            for (int i = 0; i < _choices.Length; i++)
            {
                _choices[i].SelectedValue = tools[i].Id;
                _choices[i].ToolTip = tools[i].Help;
                _preview[i].Text = tools[i].Label;
            }
        }
        finally { _refreshing = false; }
    }
}
