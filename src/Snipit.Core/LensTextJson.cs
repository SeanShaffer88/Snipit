using System.Text.Json;

namespace Snipit.Core;

/// <summary>
/// The LensText result JSON, read into Snipit words. The word list comes
/// from the <c>words</c> array (the host asks for it with the include-words
/// flag). Without a word array, the <c>blocks</c> lines act as words.
/// With no boxes at all, each text line gets one word box that spans the
/// image width, so the text still reaches the user. Bad JSON is an error,
/// never a silent empty read.
/// </summary>
public static class LensTextJson
{
    /// <summary>Parses one result. Returns false with a reason when the JSON is not a LensText result.</summary>
    public static bool TryParse(string json, int imageWidth, int imageHeight,
        out IReadOnlyList<OcrWord> words, out string? error)
    {
        words = Array.Empty<OcrWord>();
        error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "LensText gave an empty result."; return false; }

        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException ex) { error = "LensText gave a bad result (" + ex.Message + ")."; return false; }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "LensText gave a bad result."; return false; }

            var found = new List<OcrWord>();
            if (root.TryGetProperty("words", out var wordArray) && wordArray.ValueKind == JsonValueKind.Array)
                foreach (var item in wordArray.EnumerateArray()) AddBoxed(found, item);
            if (found.Count == 0 && root.TryGetProperty("blocks", out var blocks) && blocks.ValueKind == JsonValueKind.Array)
                foreach (var item in blocks.EnumerateArray()) AddBoxed(found, item);

            if (found.Count == 0 && root.TryGetProperty("text", out var textEl) && textEl.ValueKind == JsonValueKind.String)
            {
                // No boxes: keep the text. One word box per line, full width,
                // stacked in equal rows. The boxes are a placement aid only.
                var lines = (textEl.GetString() ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                int w = Math.Max(1, imageWidth), h = Math.Max(1, imageHeight);
                int rowH = lines.Length == 0 ? h : Math.Max(1, h / lines.Length);
                for (int i = 0; i < lines.Length; i++)
                    found.Add(new OcrWord(lines[i], new RectPx(0, Math.Min(i * rowH, h - 1), w, Math.Min(rowH, h))));
            }

            words = found;
            return true;
        }
    }

    private static void AddBoxed(List<OcrWord> found, JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) return;
        if (!item.TryGetProperty("text", out var textEl) || textEl.ValueKind != JsonValueKind.String) return;
        string text = (textEl.GetString() ?? "").Trim();
        if (text.Length == 0) return;
        if (!item.TryGetProperty("bbox", out var box) || box.ValueKind != JsonValueKind.Object) return;
        int x = GetInt(box, "x"), y = GetInt(box, "y");
        int w = Math.Max(1, GetInt(box, "w")), h = Math.Max(1, GetInt(box, "h"));
        found.Add(new OcrWord(text, new RectPx(x, y, w, h)));
    }

    private static int GetInt(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : 0;
}
