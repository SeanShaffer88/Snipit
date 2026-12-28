namespace Snipit.Core;

/// <summary>Close an owned audio track exactly once, only after both stop and worker exit are established.</summary>
public sealed class RecordingAudioCloseGate
{
    private readonly object _gate = new();
    private bool _workerCompleted, _closeRequested, _claimed;

    public void WorkerCompleted(Action close) => Advance(workerCompleted: true, close);
    public void RequestClose(Action close) => Advance(workerCompleted: false, close);

    private void Advance(bool workerCompleted, Action close)
    {
        bool run;
        lock (_gate)
        {
            if (workerCompleted) _workerCompleted = true;
            else _closeRequested = true;
            run = _workerCompleted && _closeRequested && !_claimed;
            if (run) _claimed = true;
        }
        if (run) close();
    }
}
