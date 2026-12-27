using System.Text.Json;
using System.Text.Json.Serialization;

namespace Snipit.Core;

/// <summary>Explicit MP4 encoder selection; GIF has no MP4 encoder. Never automatically retry capture.</summary>
public static class RecordingEncoder
{
    public const string Hardware = "Hardware";
    public const string Software = "Software";
    public const string HardwareFormat = "MP4";
    public const string SoftwareFormat = "MP4 (software encoding)";
    public const string GifFormat = "GIF";
    public const string SoftwareFlag = "--software-encoder";
    public const int TransformTypeNotSet = unchecked((int)0xC00D6D60);

    public static string Sanitize(string? value) => value == Software ? Software : Hardware;
    public static string FormatFor(string? encoder) => Sanitize(encoder) == Software ? SoftwareFormat : HardwareFormat;
    public static bool IsGif(string? format) => format == GifFormat;
    public static bool UseSoftware(string? format) => format == SoftwareFormat;
    public static string? CliError(bool gif, bool software) => gif && software ? "--software-encoder is for MP4 only, not --gif." : null;

    // Call only at PrepareMediaStreamSourceTranscodeAsync, not on arbitrary recorder errors.
    public static bool SuggestSoftware(bool softwareRequested, int hresult) => !softwareRequested && hresult == TransformTypeNotSet;
    public const string RecoveryMessage = "The hardware MP4 encoder could not prepare this recording. Choose MP4 (software encoding) in Format, or use --software-encoder on the command line, then start again. No recording was saved.";
}

/// <summary>Malformed optional fields must not discard unrelated preferences.</summary>
internal sealed class RecordingEncoderConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String) return RecordingEncoder.Sanitize(reader.GetString());
        reader.Skip();
        return RecordingEncoder.Hardware;
    }
    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(RecordingEncoder.Sanitize(value));
}
