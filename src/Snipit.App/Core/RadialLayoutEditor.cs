using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Snipit.Core;

namespace Snipit;

/// <summary>Edits a private layout copy; Settings commits it only when the user saves.</summary>
internal sealed class RadialLayoutEditor : StackPanel
{
    private string[] _ids;
    private int _outerCount;
    private string _theme;
    private string _accent;
    private bool _refreshing;
    private readonly ComboBox _count = new() { MinWidth = 120 };
    private readonly ComboBox[] _choices = new ComboBox[RadialLayout.MaxSlotCount];
    private readonly TextBlock[] _labels = new TextBlock[RadialLayout.MaxSlotCount];
    private readonly Viewbox _preview = new() { Stretch = Stretch.Uniform,
        MaxWidth = SettingsLayoutPolicy.RadialPreviewWidth, MaxHeight = 374, IsHitTestVisible = false, Focusable = false };
    private readonly Grid _layout = new();
    private readonly StackPanel _previewPanel = new(), _assignmentPanel = new();
    private bool _allowPairing, _paired;
    internal string[] ToolIds => (string[])_ids.Clone();
    internal int OuterCount => _outerCount;
    internal bool IsPaired => _paired;

    public RadialLayoutEditor(IReadOnlyList<string>? ids, int outerCount = RadialLayout.DefaultOuterCount, string theme = LauncherAppearance.Dark, string accent = LauncherAppearance.Blue)
    {
        // Keep numbered tab stops local to this editor, beginning at the count.
        // Otherwise WPF sorts the assignment selectors before the unnumbered
        // count, allowing Tab to jump directly from count to the Settings footer.
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Local);
        KeyboardNavigation.SetTabIndex(_count, 0);
        _outerCount = RadialLayout.OuterCount(outerCount);
        _ids = RadialLayout.Sanitize(ids, _outerCount);
        _theme = theme; _accent = accent;

        Children.Add(new TextBlock
        {
            Text = "Choose five, six or seven outer tools. Assigning a tool already on the menu swaps its position. The center is independent; Settings stays below.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8),
        });
        var countLabel = new TextBlock { Text = "Outer tools" };
        var countRow = new AdaptiveSettingsForm { Margin = new Thickness(0, 0, 0, 8) };
        _count.ItemsSource = Enumerable.Range(RadialLayout.DefaultOuterCount, RadialLayout.MaxOuterCount - RadialLayout.DefaultOuterCount + 1);
        AutomationProperties.SetName(_count, "Outer tools");
        AutomationProperties.SetLabeledBy(_count, countLabel);
        _count.ToolTip = "Expanding keeps your existing tool order; reducing removes the last outer positions.";
        _count.SelectedItem = _outerCount;
        _count.SelectionChanged += (_, _) =>
        {
            if (_refreshing || _count.SelectedItem is not int count) return;
            _outerCount = RadialLayout.OuterCount(count);
            _ids = RadialLayout.Sanitize(_ids, _outerCount);
            Refresh();
        };
        countRow.AddRow(countLabel, _count);
        Children.Add(countRow);
        _previewPanel.Children.Add(new TextBlock
        {
            Text = "Preview · clockwise from the top",
            FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 3),
        });
        AutomationProperties.SetName(_preview, "Radial menu layout preview, not interactive");
        _previewPanel.Children.Add(_preview);

        var form = new AdaptiveSettingsForm { Margin = new Thickness(0, 6, 0, 0) };
        // Keep labels stacked in the assignment pane: at the paired 268-DIP
        // width the full selector is needed for readable tool labels.
        for (int i = 0; i < _choices.Length; i++)
        {
            var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 5, 4) };
            var combo = new ComboBox
            {
                SelectedValuePath = nameof(FrameworkElement.Tag), IsEditable = false, Margin = new Thickness(0, 3, 0, 3), MinHeight = 28,
            };
            // The supported themed selection presenter uses SelectionBoxItem; keep
            // actual label content rather than relying on record.ToString().
            foreach (var tool in RadialLayout.Tools)
                combo.Items.Add(new ComboBoxItem { Content = tool.Label, Tag = tool.Id });
            AutomationProperties.SetLabeledBy(combo, label);
            AutomationProperties.SetHelpText(combo, "Choose a tool for this position. A duplicate selection swaps positions.");
            KeyboardNavigation.SetTabIndex(combo, i + 1);
            int slot = i;
            combo.SelectionChanged += (_, _) =>
            {
                if (_refreshing || slot >= _ids.Length || combo.SelectedValue is not string selected) return;
                _ids = RadialLayout.Assign(_ids, slot, selected, _outerCount);
                Refresh();
            };
            _choices[i] = combo; _labels[i] = label;
            form.AddRow(label, combo);
        }
        _assignmentPanel.Children.Add(form);
        var reset = new Button { Content = "Reset radial menu", HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(8, 3, 8, 3), MinHeight = 28,
            ToolTip = "Restore five outer tools and the default assignments, including Text Capture. Changes apply only when you save." };
        AutomationProperties.SetName(reset, "Reset radial menu to defaults");
        KeyboardNavigation.SetTabIndex(reset, _choices.Length + 1);
        reset.Click += (_, _) =>
        {
            _outerCount = RadialLayout.DefaultOuterCount; _ids = RadialLayout.DefaultIds(); Refresh();
        };
        _assignmentPanel.Children.Add(reset);
        _layout.ColumnDefinitions.Add(new ColumnDefinition());
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _layout.Children.Add(_previewPanel);
        _layout.Children.Add(_assignmentPanel);
        Children.Add(_layout);
        _layout.SizeChanged += (_, _) => UpdatePairing();
        ArrangePairing(false);
        Refresh();
    }

    internal void SetPairingAllowed(bool allowed)
    {
        if (_allowPairing == allowed) return;
        _allowPairing = allowed;
        UpdatePairing();
    }

    private void UpdatePairing()
    {
        bool pair = _allowPairing && _layout.ActualWidth >= SettingsLayoutPolicy.PairedRadialThreshold;
        if (_paired != pair) ArrangePairing(pair);
    }

    private void ArrangePairing(bool pair)
    {
        _paired = pair;
        _layout.ColumnDefinitions[0].Width = pair ? new GridLength(SettingsLayoutPolicy.RadialPreviewWidth) : new GridLength(1, GridUnitType.Star);
        _layout.ColumnDefinitions[1].Width = new GridLength(pair ? SettingsLayoutPolicy.Gap : 0);
        _layout.ColumnDefinitions[2].Width = pair ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        _layout.RowDefinitions[1].Height = pair ? new GridLength(0) : GridLength.Auto;
        Grid.SetRow(_assignmentPanel, pair ? 0 : 1);
        Grid.SetColumn(_assignmentPanel, pair ? 2 : 0);
        _previewPanel.VerticalAlignment = _assignmentPanel.VerticalAlignment = VerticalAlignment.Top;
    }

    internal void PreviewAppearance(string theme, string accent)
    {
        _theme = theme; _accent = accent; RefreshPreview();
    }

    private void RefreshPreview()
    {
        _preview.Child = RadialRingVisual.Build(RadialLayout.Actions(_ids, _outerCount),
            RadialMetrics.For(_outerCount), new LauncherChrome(_theme, _accent), configure: null);
    }

    private void Refresh()
    {
        _refreshing = true;
        try
        {
            _count.SelectedItem = _outerCount;
            var tools = RadialLayout.Actions(_ids, _outerCount);
            var positions = RadialLayout.PositionsFor(_outerCount);
            for (int i = 0; i < _choices.Length; i++)
            {
                bool visible = i < tools.Count;
                _labels[i].Visibility = _choices[i].Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                if (!visible) continue;
                _labels[i].Text = positions[i];
                AutomationProperties.SetName(_choices[i], positions[i] + " radial tool");
                _choices[i].SelectedValue = tools[i].Id;
                _choices[i].ToolTip = tools[i].Help;
            }
            RefreshPreview();
        }
        finally { _refreshing = false; }
    }
}
