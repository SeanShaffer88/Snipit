using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Snipit;
using Snipit.Core;

internal static partial class Program
{
    /// <summary>Offscreen WPF component test; does not create SettingsWindow,
    /// register a hotkey, access preferences, or change Windows appearance.</summary>
    private static void TestAdaptiveSettingsComponents()
    {
        var sections = new SettingsSectionNavigation();
        sections.Add("General");
        sections.Add("Hotkeys");
        sections.Add("Appearance");
        var selected = new List<int>();
        sections.Selected += selected.Add;
        sections.Select(0);
        sections.Rail.SelectedIndex = 1;
        sections.UseRail(false);
        Require(sections.SelectedIndex == 1 && sections.Compact.SelectedIndex == 1 &&
            sections.Compact.Visibility == Visibility.Visible && sections.Rail.Visibility == Visibility.Collapsed &&
            selected.SequenceEqual(new[] { 0, 1 }), "A compact transition preserves Hotkeys without re-emitting a selection.");
        sections.Compact.SelectedIndex = 2;
        sections.UseRail(true);
        Require(sections.SelectedIndex == 2 && sections.Rail.SelectedIndex == 2 &&
            sections.Rail.Visibility == Visibility.Visible && sections.Compact.Visibility == Visibility.Collapsed &&
            selected.SequenceEqual(new[] { 0, 1, 2 }), "Rail and compact selection are synchronized; resize does not dispatch page changes.");
        sections.Select("Hotkeys");
        sections.Select("Hotkeys");
        Require(selected.SequenceEqual(new[] { 0, 1, 2, 1 }), "Programmatic Hotkeys navigation dispatches only one genuine page change.");

        var form = new AdaptiveSettingsForm();
        var label = new TextBlock { Text = "Output folder" };
        var field = new TextBox { Text = "Synthetic draft", ToolTip = "Synthetic path help" };
        field.Select(0, 9);
        form.AddRow(label, field);
        form.SetInlineAllowed(true);
        Measure(form, 391, 200);
        Require(Grid.GetRow(field) > Grid.GetRow(label) && Grid.GetColumnSpan(field) == 3,
            "Measured form below the exact 392 DIP threshold stacks labels even if the root allows inline.");
        var parent = field.Parent;
        Measure(form, 392, 200);
        Require(Grid.GetRow(field) == Grid.GetRow(label) && Grid.GetColumn(field) > Grid.GetColumn(label) &&
            ReferenceEquals(field.Parent, parent), "Inline arrangement changes coordinates without reparenting the control.");
        form.SetInlineAllowed(false);
        Measure(form, 450, 200);
        Require(Grid.GetRow(field) > Grid.GetRow(label) && field.Text == "Synthetic draft" &&
            field.SelectionStart == 0 && field.SelectionLength == 9 && ReferenceEquals(field.Parent, parent),
            "Root policy can force stacking; draft text, selection and control identity survive.");
        Require(ReferenceEquals(AutomationProperties.GetLabeledBy(field), label) &&
            AutomationProperties.GetName(field) == "Output folder" &&
            AutomationProperties.GetHelpText(field) == "Synthetic path help",
            "LabelledBy, Name and HelpText survive both arrangements.");

        var radial = new RadialLayoutEditor(RadialLayout.DefaultIds());
        var radialControls = LogicalChildren(radial).OfType<Control>()
            .Where(c => c is ComboBox || AutomationProperties.GetName(c) == "Reset radial menu to defaults").ToArray();
        Require(KeyboardNavigation.GetTabNavigation(radial) == KeyboardNavigationMode.Local,
            "Radial assignments must not reorder the Settings-level navigation or footer.");
        var countSelector = radialControls.OfType<ComboBox>().Single(c => AutomationProperties.GetName(c) == "Outer tools");
        var resetSelector = radialControls.Single(c => AutomationProperties.GetName(c) == "Reset radial menu to defaults");
        int[] tabOrder = radialControls.Select(KeyboardNavigation.GetTabIndex).ToArray();
        Require(KeyboardNavigation.GetTabIndex(countSelector) == 0 &&
            tabOrder.SequenceEqual(Enumerable.Range(0, RadialLayout.MaxSlotCount + 2)) &&
            KeyboardNavigation.GetTabIndex(resetSelector) == RadialLayout.MaxSlotCount + 1,
            "The count, every assignment, and Reset must have increasing local tab indices.");
        countSelector.SelectedItem = 7;
        Require(radialControls.Where(c => c.Visibility == Visibility.Visible).Select(KeyboardNavigation.GetTabIndex)
            .SequenceEqual(Enumerable.Range(0, RadialLayout.MaxSlotCount + 2)),
            "All seven outer assignments participate in local tab order.");
        countSelector.SelectedItem = RadialLayout.DefaultOuterCount;
        Require(radialControls.Where(c => c.Visibility == Visibility.Visible).Select(KeyboardNavigation.GetTabIndex)
            .SequenceEqual(new[] { 0, 1, 2, 3, 4, 5, 6, RadialLayout.MaxSlotCount + 1 }),
            "The five-tool layout excludes collapsed assignment controls.");
        var combo = LogicalChildren(radial).OfType<ComboBox>()
            .Single(c => AutomationProperties.GetName(c) == "Center radial tool");
        combo.SelectedValue = CommandIds.CaptureText;
        string[] before = radial.ToolIds;
        var comboParent = combo.Parent;
        radial.SetPairingAllowed(true);
        Measure(radial, 523, 1000);
        Require(!radial.IsPaired, "Measured radial content below 524 DIP remains stacked.");
        Measure(radial, 524, 1000);
        Require(radial.IsPaired && ReferenceEquals(combo.Parent, comboParent),
            "At 524 DIP preview and assignments pair without reparenting selectors.");
        radial.SetPairingAllowed(false);
        Measure(radial, 650, 1000);
        Require(!radial.IsPaired && ReferenceEquals(combo.Parent, comboParent) && radial.ToolIds.SequenceEqual(before) &&
            (string)combo.SelectedValue == CommandIds.CaptureText,
            "Stacking on root request retains the exact draft radial assignments.");
    }

    private static void Measure(FrameworkElement element, double width, double height)
    {
        // SizeChanged is delivered after arrange. Give the resulting Grid
        // coordinate update an ordinary second layout pass.
        for (int pass = 0; pass < 2; pass++)
        {
            element.Measure(new Size(width, height));
            element.Arrange(new Rect(0, 0, width, height));
            element.UpdateLayout();
        }
    }

    private static IEnumerable<DependencyObject> LogicalChildren(DependencyObject parent)
    {
        foreach (var item in LogicalTreeHelper.GetChildren(parent))
        {
            if (item is not DependencyObject child) continue;
            yield return child;
            foreach (var descendant in LogicalChildren(child)) yield return descendant;
        }
    }
}
