using System.Text.Json;
using System.Text.Json.Serialization;

namespace Snipit.Core;

/// <summary>Center and five clockwise outer positions. Only existing, user-invoked capture tools can occupy them.</summary>
public static class RadialLayout
{
    public const int SlotCount = 6;
    public static IReadOnlyList<string> Positions { get; } = Array.AsReadOnly(new[]
        { "Center", "Top", "Upper right", "Lower right", "Lower left", "Upper left" });

    // Derive command identity, icon and help from the real palette; shorter labels fit the wedges.
    // The first six are the new default. Settings stays fixed.
    private static LauncherAction Tool(string id, string label) => LauncherActions.Palette.Single(a => a.Id == id)
        with { Label = label, Shortcut = null };

    public static IReadOnlyList<LauncherAction> Tools { get; } = Array.AsReadOnly(new[]
    {
        LauncherActions.Center,
        Tool(CommandIds.RecordScreen, "Record"),
        Tool(CommandIds.CaptureFullScreen, "Full screen"),
        Tool(CommandIds.CaptureText, "Text Capture"),
        Tool(CommandIds.CaptureWindow, "Window"),
        Tool(CommandIds.CaptureRegion, "Region"),
        Tool(CommandIds.RecordAudioOptions, "Audio options"),
        Tool(CommandIds.CaptureScrolling, "Scrolling"),
        Tool(CommandIds.CaptureMenu, "Menu capture"),
        Tool(CommandIds.MeasureArea, "Measure area"),
        Tool(CommandIds.CaptureColor, "Pick colour"),
        Tool(CommandIds.CaptureAllScreens, "All screens"),
        Tool(CommandIds.CaptureRepeatLast, "Repeat last"),
        Tool(CommandIds.CapturePresetRegion, "Preset region"),
        Tool(CommandIds.ScheduleStill, "Schedule"),
        Tool(CommandIds.RecordIntervalToggle, "Interval"),
    });

    public static string[] DefaultIds() => Tools.Take(SlotCount).Select(a => a.Id).ToArray();

    /// <summary>Keep valid unique assignments in their original position; repair missing, unknown or duplicate slots.</summary>
    public static string[] Sanitize(IReadOnlyList<string>? ids)
    {
        var defaults = DefaultIds();
        var result = new string[SlotCount];
        var used = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < SlotCount; i++)
            if (ids is not null && i < ids.Count && Tools.Any(a => a.Id == ids[i]) && used.Add(ids[i]))
                result[i] = ids[i];
        // Prefer each original default when free; then fill remaining holes with unused defaults.
        for (int i = 0; i < SlotCount; i++)
            if (result[i] is null && used.Add(defaults[i])) result[i] = defaults[i];
        for (int i = 0; i < SlotCount; i++)
            if (result[i] is null)
            {
                string next = defaults.First(id => !used.Contains(id));
                result[i] = next;
                used.Add(next);
            }
        return result;
    }

    public static IReadOnlyList<LauncherAction> Actions(IReadOnlyList<string>? ids) =>
        Sanitize(ids).Select(id => Tools.Single(a => a.Id == id)).ToArray();

    /// <summary>Choosing a tool already assigned swaps the two positions, without losing either choice.</summary>
    public static string[] Assign(IReadOnlyList<string>? ids, int position, string toolId)
    {
        if (position is < 0 or >= SlotCount) throw new ArgumentOutOfRangeException(nameof(position));
        if (!Tools.Any(a => a.Id == toolId)) throw new ArgumentException("Unknown radial tool.", nameof(toolId));
        var result = Sanitize(ids);
        int previous = Array.IndexOf(result, toolId);
        if (previous >= 0) result[previous] = result[position];
        result[position] = toolId;
        return result;
    }
}

/// <summary>A corrupt layout field must not reset unrelated preferences.</summary>
internal sealed class RadialLayoutConverter : JsonConverter<string[]>
{
    public override string[] Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            reader.Skip();
            return RadialLayout.DefaultIds();
        }
        var ids = new string[RadialLayout.SlotCount];
        int position = 0;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray) return RadialLayout.Sanitize(ids);
            if (position < ids.Length && reader.TokenType == JsonTokenType.String)
                ids[position] = reader.GetString() ?? "";
            else reader.Skip();
            if (position < ids.Length) position++;
        }
        throw new JsonException("Incomplete radial layout array.");
    }

    public override void Write(Utf8JsonWriter writer, string[] value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (string id in RadialLayout.Sanitize(value)) writer.WriteStringValue(id);
        writer.WriteEndArray();
    }
}
