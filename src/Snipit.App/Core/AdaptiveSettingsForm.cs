using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Snipit.Core;

namespace Snipit;

/// <summary>
/// A stable set of controls with two arrangements. The page policy permits
/// inline rows, but the measured form width is the final fit check. Moving
/// Grid coordinates (rather than rebuilding/reparenting) preserves edits,
/// control identity, keyboard order and accessibility relationships.
/// </summary>
internal sealed class AdaptiveSettingsForm : Grid
{
    private readonly List<(TextBlock? Label, FrameworkElement Field)> _rows = new();
    private readonly ColumnDefinition _label = new();
    private readonly ColumnDefinition _gap = new();
    private bool _allowInline;
    private bool _inline;

    internal AdaptiveSettingsForm()
    {
        ColumnDefinitions.Add(_label);
        ColumnDefinitions.Add(_gap);
        ColumnDefinitions.Add(new ColumnDefinition());
        SizeChanged += (_, _) => ApplyMeasuredWidth();
        ApplyMeasuredWidth();
    }

    internal void AddRow(TextBlock? label, FrameworkElement field)
    {
        int index = _rows.Count;
        _rows.Add((label, field));
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        if (label is not null)
        {
            label.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetLabeledBy(field, label);
            if (string.IsNullOrEmpty(AutomationProperties.GetName(field)) && !string.IsNullOrEmpty(label.Text))
                AutomationProperties.SetName(field, label.Text);
            Children.Add(label);
        }
        if (field.ToolTip is string help && string.IsNullOrEmpty(AutomationProperties.GetHelpText(field)))
            AutomationProperties.SetHelpText(field, help);
        field.Margin = new Thickness(0, 3, 0, 3);
        field.MinHeight = Math.Max(26, field.MinHeight);
        if (field is Button) field.HorizontalAlignment = HorizontalAlignment.Left;
        Children.Add(field);
        PlaceRow(index);
    }

    internal void SetInlineAllowed(bool allowed)
    {
        if (_allowInline == allowed) return;
        _allowInline = allowed;
        ApplyMeasuredWidth();
    }

    private void ApplyMeasuredWidth()
    {
        bool inline = _allowInline && ActualWidth >= SettingsLayoutPolicy.InlineRowThreshold;
        if (_inline == inline && _rows.Count > 0) return;
        _inline = inline;
        _label.Width = new GridLength(inline ? SettingsLayoutPolicy.LabelWidth : 0);
        _gap.Width = new GridLength(inline ? SettingsLayoutPolicy.RowGap : 0);
        for (int i = 0; i < _rows.Count; i++) PlaceRow(i);
    }

    private void PlaceRow(int index)
    {
        var (label, field) = _rows[index];
        int top = index * 2;
        RowDefinitions[top + 1].Height = label is not null && !_inline ? GridLength.Auto : new GridLength(0);
        if (label is not null)
        {
            label.Margin = new Thickness(0, 3, 0, _inline ? 3 : 0);
            label.VerticalAlignment = _inline ? VerticalAlignment.Center : VerticalAlignment.Top;
            SetRow(label, top);
            SetColumn(label, 0);
            SetColumnSpan(label, _inline ? 1 : 3);
        }
        SetRow(field, label is not null && !_inline ? top + 1 : top);
        SetColumn(field, label is not null && _inline ? 2 : 0);
        SetColumnSpan(field, label is not null && _inline ? 1 : 3);
    }
}
