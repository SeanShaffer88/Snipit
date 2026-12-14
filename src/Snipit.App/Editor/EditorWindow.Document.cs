namespace Snipit;

internal sealed partial class EditorWindow
{
    private string? _projectPath;
    private bool _savingProject;

    private async Task SaveProjectAsync()
    {
        if (_savingProject) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save editable project",
            Filter = "Snipit project (*.snipit)|*.snipit",
            DefaultExt = EditorDocument.Extension,
            AddExtension = true,
            OverwritePrompt = true,
            FileName = _projectPath is null ? "Capture" : Path.GetFileNameWithoutExtension(_projectPath),
        };
        if (_projectPath is not null) dialog.InitialDirectory = Path.GetDirectoryName(_projectPath);
        if (dialog.ShowDialog(this) != true) return;
        string path = dialog.FileName;
        if (!Path.GetExtension(path).Equals(EditorDocument.Extension, StringComparison.OrdinalIgnoreCase))
        {
            _status.Text = "Use the .snipit extension for an editable project.";
            return;
        }
        var snapshot = _session.Snapshot();
        int step = _session.NextStep;
        _savingProject = true;
        try
        {
            _status.Text = "Saving editable project…";
            bool tracked = await Task.Run(() => EditorDocument.SaveTracked(path, snapshot.Base, snapshot.Shapes, step));
            _projectPath = path;
            _status.Text = tracked ? "Editable project saved." : "Editable project saved. The Capture Library could not add it.";
        }
        catch (Exception ex)
        {
            Log.Error("Could not save editable project", ex);
            _status.Text = "Project not saved. Check the folder and try again.";
        }
        finally { _savingProject = false; }
    }
}
