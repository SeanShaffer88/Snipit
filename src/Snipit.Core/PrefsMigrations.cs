using System.Text.Json;
using System.Text.Json.Nodes;

namespace Snipit.Core;

/// <summary>
/// Upward migrations for the settings file. The file carries a schema
/// version (<see cref="Preferences.SchemaVersion"/>); before the settings
/// are read, the raw JSON passes through here. A document older than the
/// current schema is rewritten step by step (schema N → N+1 → …) so a
/// renamed or reshaped setting keeps its value instead of silently
/// resetting. A document from a NEWER build is refused: this build must
/// never load it, drop the keys it does not know, and overwrite the file
/// on the next save. A refused file is quarantined by the caller, never
/// deleted. A file with no version predates versioning and counts as
/// schema 1.
/// </summary>
public static class PrefsMigrations
{
    /// <summary>
    /// One step per from-version: rewrites a schema-N document into
    /// schema N+1. Empty today — schema 1 is the first versioned schema.
    /// The first breaking settings change adds its step here and bumps
    /// <see cref="Preferences.CurrentSchema"/> in the same change, with
    /// self-test checks for the step.
    /// </summary>
    private static readonly IReadOnlyDictionary<int, Func<JsonObject, JsonObject>> Steps =
        new Dictionary<int, Func<JsonObject, JsonObject>>();

    /// <summary>
    /// Brings <paramref name="json"/> up to the current schema. Returns
    /// false (with <paramref name="error"/> set) when the document cannot
    /// be trusted: not a JSON object, an unsupported version, a newer
    /// version, or a missing step. <paramref name="fromVersion"/> reports
    /// the version found in the file (1 when the file carries none).
    /// </summary>
    public static bool TryUpgrade(string json, out string upgraded, out int fromVersion, out string? error)
    {
        upgraded = json;
        fromVersion = 1;
        error = null;
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json, new JsonNodeOptions(),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException ex)
        {
            error = "settings are not valid JSON (" + ex.Message + ")";
            return false;
        }
        if (root is not JsonObject obj)
        {
            error = "settings root is not a JSON object";
            return false;
        }
        int version = obj["SchemaVersion"] is JsonValue v && v.TryGetValue<int>(out int n) ? n : 1;
        fromVersion = version;
        if (version < 1)
        {
            error = $"settings schema {version} is not supported";
            return false;
        }
        if (version > Preferences.CurrentSchema)
        {
            error = $"settings schema {version} is newer than this build (schema {Preferences.CurrentSchema})";
            return false;
        }
        bool changed = false;
        while (version < Preferences.CurrentSchema)
        {
            if (!Steps.TryGetValue(version, out var step))
            {
                error = $"no migration step from settings schema {version}";
                return false;
            }
            obj = step(obj);
            version++;
            obj["SchemaVersion"] = version;
            changed = true;
        }
        if (changed)
            upgraded = obj.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        return true;
    }
}
