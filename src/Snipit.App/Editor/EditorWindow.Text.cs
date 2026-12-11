using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snipit.Core;
using Snipit.Native;
namespace Snipit;

/// <summary>EditorWindow — text part. Split from EditorWindow.cs; a pure move, no behavior change.</summary>
internal sealed partial class EditorWindow
{
    // ---- text -----------------------------------------------------------------------------------

    /// <summary>Opens the in-place text box at a stage point (a new label or callout).</summary>
    private void OpenTextEditor(Point at, EditShape? callout)
    {
        if (_textBox is not null) CommitText();
        var box = TextBoxAt(at, "",
            "Type the annotation, then press Enter. Emojis work too.");
        _pendingCallout = callout;
        _editingIndex = -1;
        _textBoxAnchor = at;
        ShowTextBox(box);
        _status.Text = "Type the text, press Enter to place it (Esc cancels).";
    }

    /// <summary>Re-opens the text of an existing label, so a typo is a double-click and an Enter.</summary>
    private void EditTextOf(int index)
    {
        if (index < 0 || index >= _session.Shapes.Count) return;
        var shape = _session.Shapes[index];
        CancelText();
        var box = TextBoxAt(StagePointOf(shape), shape.Text ?? "",
            "Change the text, then press Enter. Esc keeps the old text.");
        _editingIndex = index;
        _pendingCallout = null;
        _textBoxAnchor = StagePointOf(shape);
        ShowTextBox(box);
        box.SelectAll();
        _status.Text = "Editing the text — Enter keeps the change, Esc leaves it as it was.";
    }

    /// <summary>An image-pixel point as a position on the stage (which is laid out, then scaled by the zoom).</summary>
    private Point StagePointOf(EditShape shape) => shape.Kind == EditShapeKind.Callout
        ? StagePointOf(shape.X2, shape.Y2) : StagePointOf(shape.X1, shape.Y1);

    private Point StagePointOf(double imageX, double imageY) => _viewport.ToStage(imageX, imageY);

    /// <summary>
    /// The in-place text box lives on the stage, which is scaled by the zoom, so its font and
    /// minimum width are divided by the zoom to keep them a constant size on screen.
    /// </summary>
    private TextBox TextBoxAt(Point at, string text, string tip) => new()
    {
        Text = text, MinWidth = 140 / Math.Max(0.05, _viewport.Zoom),
        FontSize = 14 / Math.Max(0.05, _viewport.Zoom),
        Foreground = Brushes.Black, Background = Brushes.White,
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        Margin = new Thickness(at.X, at.Y, 0, 0), Tag = EditorChrome.Keep, ToolTip = tip,
    };

    private void ShowTextBox(TextBox box)
    {
        _textBox = box;
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { CommitText(); e.Handled = true; }
            else if (e.Key == Key.Escape) { CancelText(); e.Handled = true; }
        };
        box.LostFocus += (_, _) => CommitText();
        _stage.Children.Add(box);
        box.Focus();
    }

    private void CommitText()
    {
        var box = _textBox;
        if (box is null) return;
        _textBox = null;
        string text = box.Text;
        var anchor = _textBoxAnchor;
        var callout = _pendingCallout;
        _pendingCallout = null;
        int editing = _editingIndex;
        _editingIndex = -1;
        _stage.Children.Remove(box);
        if (editing >= 0 && editing < _session.Shapes.Count)
        {
            // Re-editing an existing label: blank text deletes it, anything else replaces it.
            if (string.IsNullOrWhiteSpace(text)) _session.Delete(editing);
            else _session.Replace(editing, _session.Shapes[editing] with { Text = text });
            Select(string.IsNullOrWhiteSpace(text) ? -1 : editing);
            return;
        }
        if (string.IsNullOrWhiteSpace(text)) return;
        // The box's margin is a stage point (device-independent, already zoomed), so convert it
        // back to image pixels before it becomes an annotation.
        var at = new Point(anchor.X * _viewport.DisplayScale, anchor.Y * _viewport.DisplayScale);
        if (callout is not null) _session.Add(callout with { Text = text });
        else _session.Add(new EditShape(EditShapeKind.Text, at.X, at.Y, at.X, at.Y, _color, _width, Text: text));
        Select(_session.Shapes.Count - 1);
    }

    private void CancelText()
    {
        var box = _textBox;
        if (box is null) return;
        _textBox = null;
        _pendingCallout = null;
        _editingIndex = -1;
        _stage.Children.Remove(box);
    }

}
