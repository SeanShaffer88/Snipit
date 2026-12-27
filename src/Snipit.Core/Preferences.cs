using System.Text.Json;
using System.Text.Json.Serialization;

namespace Snipit.Core;

/// <summary>User settings. Stored as human-readable, versioned JSON; never tied to hardware or SID.</summary>
public sealed class Preferences
{
    public const int CurrentSchema = 1;

    public int SchemaVersion { get; set; } = CurrentSchema;
    public string OutputFolder { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PortableCaptureOutput? PortableOutput { get; set; }
    public string CaptureNamePattern { get; set; } = "";
    public string CaptureFolderPattern { get; set; } = "";
    public string ImageFormat { get; set; } = "png";
    public int FixedWidth { get; set; } = 1280;
    public int FixedHeight { get; set; } = 720;
    public int IntervalSeconds { get; set; } = 5;
    public string FullScreenTarget { get; set; } = "CurrentMonitor";
    public bool QuickMode { get; set; }
    [JsonConverter(typeof(CaptureHotkeyConverter))]
    public string LauncherHotkey { get; set; } = CaptureHotkey.Default;
    /// <summary>On-demand launcher appearance; existing preferences default to radial.</summary>
    public string CaptureLauncherStyle { get; set; } = LauncherActions.Radial;
    /// <summary>Five outer wedges by default. Expanding to six or seven is opt-in.</summary>
    [JsonConverter(typeof(RadialCountConverter))]
    public int RadialOuterCount { get; set; } = RadialLayout.DefaultOuterCount;
    /// <summary>Center and selected number of outer tools clockwise from the top. Stable command ids.</summary>
    [JsonConverter(typeof(RadialLayoutConverter))]
    public string[] RadialToolIds { get; set; } = RadialLayout.DefaultIds();
    [JsonConverter(typeof(LauncherThemeConverter))]
    public string LauncherTheme { get; set; } = LauncherAppearance.Dark;
    [JsonConverter(typeof(LauncherAccentConverter))]
    public string LauncherAccent { get; set; } = LauncherAppearance.Blue;
    public int DefaultDelaySeconds { get; set; }
    public bool ShowToasts { get; set; } = true;
    public double DimmerOpacity { get; set; } = 0.47;
    public bool HighContrastHighlight { get; set; }
    public string MatteColor { get; set; } = "Transparent";
    /// <summary>Viewer window x,y,width,height in physical pixels; null = never saved.</summary>
    public int[]? EditorBounds { get; set; }
    /// <summary>Last capture rectangle x,y,width,height in physical pixels, so "repeat last" survives a restart; null = none yet.</summary>
    public int[]? LastCaptureRect { get; set; }
    /// <summary>Recording region x,y,width,height in physical pixels, set by the Recorder's "Pick region…"; null = fall back to the last capture rectangle.</summary>
    public int[]? RecordingRegion { get; set; }
    public bool EditorMaximized { get; set; }
    /// <summary>Screen-recording frame rate (RecordingPlan bounds).</summary>
    public int RecordingFps { get; set; } = RecordingPlan.DefaultFps;
    /// <summary>Record the machine's own sound (WASAPI loopback) with recordings.</summary>
    public bool RecordSystemAudio { get; set; } = true;
    /// <summary>Record the default microphone with recordings (off by default — a mic is private by nature).</summary>
    public bool RecordMic { get; set; }
    /// <summary>Recording quality preset name (RecordingQuality).</summary>
    public string RecordingQualityName { get; set; } = RecordingQuality.Default;
    /// <summary>Explicit MP4 encoder choice, hardware by default.</summary>
    [JsonConverter(typeof(RecordingEncoderConverter))]
    public string RecordingEncoderName { get; set; } = RecordingEncoder.Hardware;
    /// <summary>Recording output height cap: Original, 1080p, 720p or 480p.</summary>
    public string RecordingSizeName { get; set; } = RecordingSize.Default;
    /// <summary>Overlay the webcam on recordings, picture-in-picture.</summary>
    public bool RecordWebcam { get; set; }
    /// <summary>Webcam overlay corner (PipCorner name).</summary>
    public string WebcamCorner { get; set; } = "BottomRight";
    /// <summary>Mirror the webcam overlay horizontally (natural for self-view).</summary>
    public bool WebcamMirrored { get; set; } = true;
    /// <summary>Render the webcam overlay as a round bubble.</summary>
    public bool WebcamRound { get; set; }
    /// <summary>Stop a recording after this many minutes (0 = no limit).</summary>
    public int RecordMaxMinutes { get; set; }
    /// <summary>Stop a recording when the file reaches this many MB (0 = no limit).</summary>
    public int RecordMaxMb { get; set; }
    /// <summary>Effect baked into every still capture (AutoEffects names).</summary>
    public string AutoEffect { get; set; } = AutoEffects.Default;
    /// <summary>Recognise a capture's text with the built-in Windows OCR and copy it to the clipboard alongside the image. Off by default (OCR is not free in time or battery).</summary>
    public bool CopyTextAfterCapture { get; set; }
    /// <summary>The OCR engine name (OcrEngineChoice): WindowsOcr is the default. LensText is optional and loads only from a user-placed folder. An additive key, so the schema stays at 1.</summary>
    public string OcrEngine { get; set; } = OcrEngineChoice.WindowsName;
    /// <summary>The folder that holds lenstext.dll, as set by the user. Empty = search the bundled folder and the program folder only.</summary>
    public string LensTextFolder { get; set; } = "";
    /// <summary>Scan a capture for sensitive text (emails, cards, IPs, phone numbers, key-shaped tokens) and cover it with black boxes before it is saved. Off by default.</summary>
    public bool RedactAfterCapture { get; set; }
    /// <summary>Preset capture rectangle x,y,width,height in physical pixels; null = not set.</summary>
    public int[]? PresetRect { get; set; }
    /// <summary>External image editor executable for the viewer's "External editor…" button. Empty = none.</summary>
    public string ExternalEditorPath { get; set; } = "";
    /// <summary>Override path to an ffmpeg.exe. Empty = use the bundled FFmpeg (owner-approved bundle, 2026-11-13).</summary>
    public string FfmpegPath { get; set; } = "";
    /// <summary>Named post-capture workflows (owner program v0.8.0); each runs locally on a finished file.</summary>
    public List<WorkflowDef> Workflows { get; set; } = new();
    /// <summary>Workflow auto-run after a still capture is saved; empty = none.</summary>
    /// <summary>Hash of the program-launching settings as last saved by the app (see WorkflowTrust). Blank = not recorded yet.</summary>
    public string WorkflowTrust { get; set; } = "";
    /// <summary>Runtime only: the settings file changed outside the app, so program-launching steps are blocked.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool WorkflowsLocked { get; set; }
    /// <summary>Colour picker output format (HEX, RGB, HTML, C++, Delphi); remembered between uses.</summary>
    public string ColorFormatName { get; set; } = ColorFormat.Default;
    /// <summary>Last RGB value applied in the annotation chooser; null when none was applied.</summary>
    [JsonConverter(typeof(LastAnnotationColorConverter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LastCustomAnnotationColor { get; set; }
    /// <summary>Capture mode bar position along the top edge: its centre as a fraction of the monitor width. Saved after each drag.</summary>
    public double ModeBarCenter { get; set; } = ModeBarLayout.DefaultCenter;
    public string CaptureWorkflow { get; set; } = "";
    /// <summary>Workflow auto-run after a recording is saved; empty = none.</summary>
    public string RecordingWorkflow { get; set; } = "";
    /// <summary>The Windows "Print Screen opens Snipping Tool" value recorded the first time Snipit applied its Print Screen override: -1 = the value did not exist, 0/1 = its DWORD. Written back by --clean. The override applies only while Snipit uses Print Screen as its configured launcher shortcut.</summary>
    public int PrintScreenSnippingPrior { get; set; } = -1;
    /// <summary>True once PrintScreenSnippingPrior holds a real recorded value (the override has been applied at least once).</summary>
    public bool PrintScreenPriorRecorded { get; set; }
    /// <summary>False when the user hid the tray icon from its context menu. Running Snipit again brings it back.</summary>
    public bool ShowTrayIcon { get; set; } = true;

    /// <summary>Matte for monitor-layout gaps as 0xAARRGGBB.</summary>
    public uint MatteArgb => MatteColor switch
    {
        "Black" => 0xFF000000u,
        "White" => 0xFFFFFFFFu,
        _ => 0x00000000u,
    };

    /// <summary>Canonical file extension for <see cref="ImageFormat"/> (aliases already folded).</summary>
    public string Extension => ImageFormats.Normalize(ImageFormat) ?? ImageFormats.Default;

    /// <summary>Clamp every field to a legal value. Never throws.</summary>
    /// <summary>A deep copy (through JSON, so every stored setting is carried). Settings starts from this so a setting the dialog does not edit is never silently reset.</summary>
    public Preferences Clone()
    {
        var copy = JsonSerializer.Deserialize(
            JsonSerializer.Serialize(this, PrefsJson.Default.Preferences),
            PrefsJson.Default.Preferences) ?? new Preferences();
        copy.WorkflowsLocked = WorkflowsLocked;   // runtime-only flag, never serialised
        return copy;
    }

    public Preferences Sanitize()
    {
        SchemaVersion = CurrentSchema;
        OutputFolder ??= "";
        if (!NamePattern.IsValid(CaptureNamePattern)) CaptureNamePattern = "";
        if (!NamePattern.IsValid(CaptureFolderPattern)) CaptureFolderPattern = "";
        ImageFormat = ImageFormats.Normalize(ImageFormat) ?? ImageFormats.Default;
        FixedWidth = FixedRegion.ClampSize(FixedWidth);
        FixedHeight = FixedRegion.ClampSize(FixedHeight);
        IntervalSeconds = IntervalPlan.SanitizeSeconds(IntervalSeconds);
        FullScreenTarget = Snipit.Core.FullScreenTarget.Parse(FullScreenTarget).Format();
        if (FullScreenTarget.StartsWith("Monitor:", StringComparison.Ordinal)) FullScreenTarget = "CurrentMonitor";
        LauncherHotkey = CaptureHotkey.Parse(LauncherHotkey).Name;
        CaptureLauncherStyle = LauncherActions.SanitizeStyle(CaptureLauncherStyle);
        RadialOuterCount = RadialLayout.OuterCount(RadialOuterCount);
        RadialToolIds = RadialLayout.Sanitize(RadialToolIds, RadialOuterCount);
        LauncherTheme = LauncherAppearance.Theme(LauncherTheme);
        LauncherAccent = LauncherAppearance.Accent(LauncherAccent);
        DefaultDelaySeconds = DelayCycle.Sanitize(DefaultDelaySeconds);
        DimmerOpacity = double.IsFinite(DimmerOpacity) ? Math.Clamp(DimmerOpacity, 0.2, 0.9) : 0.47;
        MatteColor = MatteColor is "Transparent" or "Black" or "White" ? MatteColor : "Transparent";
        if (EditorBounds is { Length: not 4 }) EditorBounds = null;
        if (LastCaptureRect is not { Length: 4 } r || r[2] is < 1 or > 32767 || r[3] is < 1 or > 32767) LastCaptureRect = null;
        if (RecordingRegion is not { Length: 4 } rr || rr[2] is < 1 or > 32767 || rr[3] is < 1 or > 32767) RecordingRegion = null;
        PrintScreenSnippingPrior = Math.Clamp(PrintScreenSnippingPrior, -1, 1);
        RecordingFps = RecordingPlan.ClampFps(RecordingFps);
        RecordingQualityName = RecordingQuality.Sanitize(RecordingQualityName);
        RecordingEncoderName = RecordingEncoder.Sanitize(RecordingEncoderName);
        RecordingSizeName = RecordingSize.Sanitize(RecordingSizeName);
        WebcamCorner = PipLayout.ParseCorner(WebcamCorner).ToString();
        RecordMaxMinutes = Math.Clamp(RecordMaxMinutes, 0, 1440);
        RecordMaxMb = Math.Clamp(RecordMaxMb, 0, 102400);
        AutoEffect = AutoEffects.Sanitize(AutoEffect);
        OcrEngine = OcrEngineChoice.Name(OcrEngineChoice.Parse(OcrEngine));
        LensTextFolder = (LensTextFolder ?? "").Trim();
        ExternalEditorPath = (ExternalEditorPath ?? "").Trim();
        FfmpegPath = (FfmpegPath ?? "").Trim();
        ColorFormatName = ColorFormat.Sanitize(ColorFormatName);
        LastCustomAnnotationColor = ColorFormat.TryParseRgbHex(LastCustomAnnotationColor, out var color)
            ? ColorFormat.Format("HTML", color.R, color.G, color.B) : null;
        ModeBarCenter = ModeBarLayout.SanitizeCenter(ModeBarCenter);
        WorkflowTrust ??= "";
        Workflows ??= new();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Workflows = Workflows
            .Where(w => w is not null)
            .Select(w => { w.Name = (w.Name ?? "").Trim(); w.ApplyTo = WorkflowPlan.SanitizeApplyTo(w.ApplyTo); w.Steps = WorkflowPlan.SanitizeSteps(w.Steps); return w; })
            .Where(w => w.Name.Length > 0 && seenNames.Add(w.Name))
            .Take(WorkflowPlan.MaxWorkflows)
            .ToList();
        CaptureWorkflow = WorkflowPlan.Find(Workflows, CaptureWorkflow)?.Name ?? "";
        RecordingWorkflow = WorkflowPlan.Find(Workflows, RecordingWorkflow)?.Name ?? "";
        if (PresetRect is not { Length: 4 } pr || pr[2] is < 1 or > 32767 || pr[3] is < 1 or > 32767) PresetRect = null;
        return this;
    }
}

/// <summary>Ignore a wrong JSON type for this optional preference without discarding the other settings.</summary>
internal sealed class LastAnnotationColorConverter : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String) return reader.GetString();
        reader.Skip();
        return null;
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
}

/// <summary>
/// The source-generated serializer for the settings file and its deep copy (the command-line
/// JSON has its own context in `MonitorInfo.cs`, because it is compact rather than indented).
/// Reflection-based JSON is avoided deliberately — it is the first thing to break under
/// trimming, and the generator emits the mapping at build time instead.
/// </summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(Preferences))]
[JsonSerializable(typeof(WorkflowDef))]
internal sealed partial class PrefsJson : JsonSerializerContext
{
}

/// <summary>Load/save with quarantine of unparseable files and atomic writes.</summary>
public static class PrefsStore
{
    /// <summary>Read settings without rewriting, quarantining or creating files.</summary>
    public static Preferences ReadOnly(string path) =>
        File.Exists(path) ? Parse(File.ReadAllText(path), out _, out _) : new Preferences();

    private static Preferences Parse(string text, out string upgraded, out int fromVersion)
    {
        if (!PrefsMigrations.TryUpgrade(text, out upgraded, out fromVersion, out string? migrationError))
            throw new JsonException(migrationError);
        return (JsonSerializer.Deserialize<Preferences>(upgraded, PrefsJson.Default.Preferences)
            ?? throw new JsonException("empty document")).Sanitize();
    }

    public static Preferences Load(string path, out string? warning)
    {
        warning = null;
        if (!File.Exists(path)) return new Preferences();
        try
        {
            string text = File.ReadAllText(path);
            var clean = Parse(text, out string upgraded, out int fromVersion);
            if (!string.Equals(upgraded, text, StringComparison.Ordinal))
            {
                // A migration ran: keep the pre-migration file beside the new
                // one, then write the upgraded settings back once. A failed
                // write-back never fails the load — the next load migrates again.
                try
                {
                    File.Copy(path, path + ".schema" + fromVersion + ".bak", overwrite: true);
                    Save(path, clean);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            return clean;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            string stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss");
            string bad = path + ".bad-" + stamp;
            // Two unreadable files inside one second must not collide:
            // the second move would fail and the file would be lost.
            for (int n = 2; File.Exists(bad); n++) bad = path + ".bad-" + stamp + "-" + n;
            try { File.Move(path, bad); warning = $"Settings unreadable ({ex.Message}); moved to {Path.GetFileName(bad)}, defaults loaded."; }
            catch (Exception) { warning = $"Settings unreadable ({ex.Message}); defaults loaded."; }
            return new Preferences();
        }
    }

    public static void Save(string path, Preferences prefs)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        string tmp = Path.Combine(dir, Path.GetFileName(path) + ".tmp");
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(fs, prefs.Sanitize(), PrefsJson.Default.Preferences);
            fs.Flush(true);
        }
        if (File.Exists(path)) File.Replace(tmp, path, null);
        else File.Move(tmp, path);
    }
}
