using System.Text.Json;
using System.Text.Json.Serialization;

namespace Snipit.Core;

/// <summary>Scoped launcher appearance. These are named UI choices, not arbitrary CSS or system settings.</summary>
public static class LauncherAppearance
{
    public const string Dark = "Dark";
    public const string Light = "Light";
    public const string System = "System";
    public const string Blue = "Blue";
    public const string Cyan = "Cyan";
    public const string Violet = "Violet";
    public const string Green = "Green";
    public const string Amber = "Amber";

    public static IReadOnlyList<string> Themes { get; } = Array.AsReadOnly(new[] { Dark, Light, System });
    public static IReadOnlyList<string> Accents { get; } = Array.AsReadOnly(new[] { Blue, Cyan, Violet, Green, Amber });

    public static string Theme(string? value) => value is not null && Themes.Contains(value, StringComparer.Ordinal) ? value : Dark;
    public static string Accent(string? value) => value is not null && Accents.Contains(value, StringComparer.Ordinal) ? value : Blue;
}

internal sealed class LauncherThemeConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String) return LauncherAppearance.Theme(reader.GetString());
        reader.Skip();
        return LauncherAppearance.Dark;
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(LauncherAppearance.Theme(value));
}

internal sealed class LauncherAccentConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String) return LauncherAppearance.Accent(reader.GetString());
        reader.Skip();
        return LauncherAppearance.Blue;
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(LauncherAppearance.Accent(value));
}
