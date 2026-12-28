using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Snipit;

/// <summary>Two stable views of one section selection. Only a genuine page
/// change emits Selected; resizing never resets a draft or diagnostic.</summary>
internal sealed class SettingsSectionNavigation
{
    private bool _syncing;
    private int _selected = -1;
    internal ListBox Rail { get; } = new();
    internal ComboBox Compact { get; } = new() { Visibility = Visibility.Collapsed, MinHeight = 30 };
    internal int SelectedIndex => _selected;
    internal event Action<int>? Selected;

    internal SettingsSectionNavigation()
    {
        AutomationProperties.SetName(Rail, "Settings sections");
        AutomationProperties.SetName(Compact, "Settings sections");
        const string help = "Choose the settings section. Edits are preserved when changing sections.";
        AutomationProperties.SetHelpText(Rail, help);
        AutomationProperties.SetHelpText(Compact, help);
        Rail.SelectionChanged += (_, _) => Select(Rail.SelectedIndex);
        Compact.SelectionChanged += (_, _) => Select(Compact.SelectedIndex);
    }

    internal void Add(string title)
    {
        Rail.Items.Add(title);
        Compact.Items.Add(title);
    }

    internal void Select(string title) => Select(Rail.Items.IndexOf(title));

    internal void Select(int index)
    {
        if (_syncing || index < 0 || index >= Rail.Items.Count || index == _selected) return;
        _syncing = true;
        try
        {
            _selected = index;
            Rail.SelectedIndex = Compact.SelectedIndex = index;
        }
        finally { _syncing = false; }
        Selected?.Invoke(index);
    }

    internal void UseRail(bool rail)
    {
        Control show = rail ? Rail : Compact;
        Control hide = rail ? Compact : Rail;
        if (show.Visibility == Visibility.Visible && hide.Visibility == Visibility.Collapsed) return;
        bool moveFocus = hide.IsKeyboardFocusWithin;
        show.Visibility = Visibility.Visible;
        if (hide == Compact) Compact.IsDropDownOpen = false;
        if (moveFocus) show.Focus();
        hide.Visibility = Visibility.Collapsed;
    }
}
