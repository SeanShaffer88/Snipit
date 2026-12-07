namespace Snipit.Core;

/// <summary>One display. Index is 1-based and stable for the current display configuration.</summary>
public sealed record MonitorInfo(int Index, RectPx Bounds, uint Dpi, bool IsPrimary, string DeviceName)
{
    public double Scale => Dpi / 96.0;
    public int ScalePercent => (int)Math.Round(Dpi * 100.0 / 96.0);

    /// <summary>Chip text, e.g. "1 · 2560×1440 · 150% · PRIMARY".</summary>
    public string Label =>
        $"{Index} · {Bounds.Width}×{Bounds.Height} · {ScalePercent}%{(IsPrimary ? " · PRIMARY" : "")}";
}

/// <summary>
/// The <c>--list-monitors</c> JSON, built as typed shapes so the source-generated serializer
/// can write it (an anonymous object could only go through reflection). This is the one entry
/// point the command line uses; the document and row types stay internal to Core.
/// </summary>
public static class MonitorListJson
{
    public static string Serialize(IEnumerable<MonitorInfo> monitors) =>
        System.Text.Json.JsonSerializer.Serialize(
            MonitorListDocument.From(monitors), MonitorJson.Default.MonitorListDocument);
}

/// <summary>The document shape: one array of monitor rows.</summary>
internal sealed class MonitorListDocument
{
    [System.Text.Json.Serialization.JsonPropertyName("monitors")]
    public List<MonitorRow> Monitors { get; set; } = new();

    public static MonitorListDocument From(IEnumerable<MonitorInfo> monitors) => new()
    {
        Monitors = monitors.Select(m => new MonitorRow
        {
            Index = m.Index,
            X = m.Bounds.X,
            Y = m.Bounds.Y,
            Width = m.Bounds.Width,
            Height = m.Bounds.Height,
            Dpi = m.Dpi,
            Primary = m.IsPrimary,
        }).ToList(),
    };
}

/// <summary>One monitor in the JSON document; key names match the shape this command has always printed.</summary>
internal sealed class MonitorRow
{
    [System.Text.Json.Serialization.JsonPropertyName("index")] public int Index { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("x")] public int X { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("y")] public int Y { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("width")] public int Width { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("height")] public int Height { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("dpi")] public uint Dpi { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("primary")] public bool Primary { get; set; }
}

/// <summary>
/// Source-generated JSON for the command line. Separate from the settings context on purpose:
/// this output is one compact line for scripts, while the settings file stays indented.
/// </summary>
[System.Text.Json.Serialization.JsonSourceGenerationOptions(WriteIndented = false)]
[System.Text.Json.Serialization.JsonSerializable(typeof(MonitorListDocument))]
[System.Text.Json.Serialization.JsonSerializable(typeof(MonitorRow))]
internal sealed partial class MonitorJson : System.Text.Json.Serialization.JsonSerializerContext
{
}
