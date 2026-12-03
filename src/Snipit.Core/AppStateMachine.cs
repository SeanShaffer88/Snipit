namespace Snipit.Core;

public enum AppState
{
    Idle, ModeMenu, ElementPicking, RegionPicking, WindowPicking, FullScreenPicking,
    FullScreenInstant, Captured, Editing, Exporting,
}

public enum PickMode { Menu, Element, Region, FixedRegion, Window, FullScreen, Freehand, Text }

/// <summary>The blueprint state machine (§1). Illegal transitions are refused, never thrown.</summary>
public sealed class AppStateMachine
{
    private static readonly AppState[] Pickers =
        { AppState.ElementPicking, AppState.RegionPicking, AppState.WindowPicking, AppState.FullScreenPicking };

    private static readonly Dictionary<AppState, AppState[]> Allowed = Build();

    private static Dictionary<AppState, AppState[]> Build()
    {
        var d = new Dictionary<AppState, AppState[]>
        {
            [AppState.Idle] = new[] { AppState.ModeMenu, AppState.FullScreenInstant },
            [AppState.ModeMenu] = Pickers.Append(AppState.Idle).ToArray(),
            [AppState.FullScreenInstant] = new[] { AppState.Captured, AppState.Exporting, AppState.Idle },
            [AppState.Captured] = new[] { AppState.Editing, AppState.Exporting, AppState.Idle },
            [AppState.Editing] = new[] { AppState.Exporting, AppState.Idle },
            [AppState.Exporting] = new[] { AppState.Idle },
        };
        foreach (var p in Pickers)
            d[p] = Pickers.Where(o => o != p).Concat(new[] { AppState.ModeMenu, AppState.Captured, AppState.Idle }).ToArray();
        return d;
    }

    public AppState State { get; private set; } = AppState.Idle;

    /// <summary>Raised after every accepted transition, on the caller's thread. Observers must be quick.</summary>
    public event Action<AppState>? StateChanged;

    private readonly Queue<(AppState From, AppState To, DateTime At)> _history = new();
    private const int HistoryCapacity = 32;

    public bool TryTransition(AppState to)
    {
        if (!Allowed[State].Contains(to)) return false;
        var from = State;
        State = to;
        Record(from, to);
        StateChanged?.Invoke(to);
        return true;
    }

    public void ForceIdle()
    {
        if (State == AppState.Idle) return;
        var from = State;
        State = AppState.Idle;
        Record(from, AppState.Idle);
        StateChanged?.Invoke(AppState.Idle);
    }

    private void Record(AppState from, AppState to)
    {
        _history.Enqueue((from, to, DateTime.Now));
        while (_history.Count > HistoryCapacity) _history.Dequeue();
    }

    /// <summary>The most recent accepted transitions, oldest first — the structured snapshot that makes a stuck or crashed session reproducible.</summary>
    public IReadOnlyList<(AppState From, AppState To, DateTime At)> RecentTransitions(int max = HistoryCapacity)
    {
        max = Math.Max(1, max);
        return [.. _history.Skip(Math.Max(0, _history.Count - max))];
    }

    /// <summary>One-line diagnostic summary of where the machine is and how it got there.</summary>
    public string Describe() =>
        $"state={State}; transitions={string.Join(" -> ", _history.Select(t => t.To))}";

    public static AppState ForMode(PickMode mode) => mode switch
    {
        PickMode.Menu => AppState.ModeMenu,
        PickMode.Element => AppState.ElementPicking,
        PickMode.Region or PickMode.FixedRegion or PickMode.Freehand or PickMode.Text => AppState.RegionPicking,
        PickMode.Window => AppState.WindowPicking,
        _ => AppState.FullScreenPicking,
    };
}
