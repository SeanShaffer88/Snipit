using System.Text.Json;
using System.Text.Json.Serialization;

namespace Snipit.Core;

/// <summary>Center and five to seven clockwise outer positions. Only existing, user-invoked capture tools can occupy them.</summary>
public static class RadialLayout
{
    public const int DefaultOuterCount = 5;
    public const int MaxOuterCount = 7;
    public const int SlotCount = DefaultOuterCount + 1; // 0.48 compatibility
    public const int MaxSlotCount = MaxOuterCount + 1;
    public static int OuterCount(int value) => value is >= DefaultOuterCount and <= MaxOuterCount ? value : DefaultOuterCount;
    public static int Slots(int outerCount) => OuterCount(outerCount) + 1;
    public static IReadOnlyList<string> Positions { get; } = Array.AsReadOnly(new[]
        { "Center", "Top", "Upper right", "Lower right", "Lower left", "Upper left" });

    public static IReadOnlyList<string> PositionsFor(int outerCount) => OuterCount(outerCount) switch
    {
        6 => new[] { "Center", "Top", "Upper right", "Lower right", "Bottom", "Lower left", "Upper left" },
        7 => new[] { "Center", "Top", "Upper right", "Right", "Lower right", "Lower left", "Left", "Upper left" },
        _ => Positions,
    };

    public static double Angle(int outerIndex, int outerCount) => -90 + outerIndex * (360d / OuterCount(outerCount));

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

    'public static string[] DefaultIds(int outerCount = DefaultOuterCount) =>
        Tools.Take(SlotCount).Select(a => a.Id)
            .Concat(new[] { CommandIds.CaptureScrolling, CommandIds.CaptureRepeatLast })
            .Take(Slots(outerCount)).ToArray();'

    /// <summary>Keep valid unique assignments in their original position; repair missing, unknown or duplicate slots.</summary>
    public static string[] Sanitize(IReadOnlyList<string>? ids, int outerCount = DefaultOuterCount)
    {
        var defaults = DefaultIds(outerCount);
        int count = defaults.Length;
        var result = new string[count];
        var used = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
            if (ids is not null && i < ids.Count && Tools.Any(a => a.Id == ids[i]) && used.Add(ids[i]))
                result[i] = ids[i];
        // Prefer each original default when free; then fill remaining holes with unused defaults.
        for (int i = 0; i < count; i++)
            if (result[i] is null && used.Add(defaults[i])) result[i] = defaults[i];
        for (int i = 0; i < count; i++)
            if (result[i] is null)
            {
                string next = Tools.Select(a => a.Id).First(id => !used.Contains(id));
                result[i] = next;
                used.Add(next);
            }
        return result;
    }

    public static IReadOnlyList<LauncherAction> Actions(IReadOnlyList<string>? ids, int outerCount = DefaultOuterCount) =>
        Sanitize(ids, outerCount).Select(id => Tools.Single(a => a.Id == id)).ToArray();

    /// <summary>Choosing a tool already assigned swaps the two positions, without losing either choice.</summary>
    public static string[] Assign(IReadOnlyList<string>? ids, int position, string toolId, int outerCount = DefaultOuterCount)
    {
        if (position < 0 || position >= Slots(outerCount)) throw new ArgumentOutOfRangeException(nameof(position));
        if (!Tools.Any(a => a.Id == toolId)) throw new ArgumentException("Unknown radial tool.", nameof(toolId));
        var result = Sanitize(ids, outerCount);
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
        var ids = new string[RadialLayout.MaxSlotCount];
        int position = 0;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
                return ids.Take(Math.Max(RadialLayout.SlotCount, position)).ToArray();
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
        foreach (string id in RadialLayout.Sanitize(value, Math.Clamp(value?.Length ?? RadialLayout.SlotCount, RadialLayout.SlotCount, RadialLayout.MaxSlotCount) - 1)) writer.WriteStringValue(id);
        writer.WriteEndArray();
    }
}

/// <summary>Expansion is always explicit; malformed or out-of-range counts keep the five-wedge default.</summary>
internal sealed class RadialCountConverter : JsonConverter<int>
{
    public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int count))
            return RadialLayout.OuterCount(count);
        reader.Skip();
        return RadialLayout.DefaultOuterCount;
    }

    public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(RadialLayout.OuterCount(value));
}
