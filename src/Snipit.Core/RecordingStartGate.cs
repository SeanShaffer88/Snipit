namespace Snipit.Core;

/// <summary>Dispatcher-owned, single pending recorder start. Cancellation reserves
/// the slot until the exact backend attempt finishes cleanup. No capture is
/// authorized merely by a delayed completion arriving.</summary>
public sealed class RecordingStartGate
{
    public enum Owner { Manual, Scheduled }

    public sealed class Ticket
    {
        internal readonly CancellationTokenSource Source = new();
        internal readonly TaskCompletionSource Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Ticket(Owner owner) { Kind = owner; }
        public Owner Kind { get; }
        public CancellationToken Token => Source.Token;
        public Task Cleaned => Completion.Task;
    }

    private Ticket? _active;
    public bool Pending => _active is not null;
    public bool Cancelling => _active?.Source.IsCancellationRequested == true;
    public bool Poisoned { get; private set; }

    public Ticket? TryBegin(Owner owner)
    {
        if (Pending || Poisoned) return null;
        return _active = new Ticket(owner);
    }

    public Ticket? Cancel(Owner? owner = null)
    {
        var ticket = _active;
        if (ticket is null || (owner is not null && ticket.Kind != owner)) return null;
        try { ticket.Source.Cancel(); }
        catch (AggregateException) { Poisoned = true; }
        return ticket;
    }

    public bool CanPublish(Ticket ticket) => ReferenceEquals(_active, ticket) && !Poisoned && !ticket.Token.IsCancellationRequested;
    public void Finish(Ticket ticket, bool cleanupConfirmed)
    {
        if (!ReferenceEquals(_active, ticket)) return;
        if (!cleanupConfirmed) Poisoned = true;
        _active = null;
        ticket.Source.Dispose();
        ticket.Completion.TrySetResult();
    }
}
