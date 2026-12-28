using Snipit.SelfTest;

// Dependency-free logic tests. Run: dotnet run --project tests/Snipit.SelfTest
// Add a new area as Tests.<Area>.cs with one static method and list it here.
if (args is ["--picker-keyboard"])
{
    Tests.Hotkeys();
    Tests.PickerKeyboard();
    Console.WriteLine($"\n{Tests.Passed} passed, {Tests.Failed} failed");
    return Tests.Failed == 0 ? 0 : 1;
}
if (args is ["--capture-routing"])
{
    Tests.Commands();
    Console.WriteLine($"\n{Tests.Passed} passed, {Tests.Failed} failed");
    return Tests.Failed == 0 ? 0 : 1;
}
if (args is ["--recording-start"])
{
    Tests.RecordingStartOwnership();
    Console.WriteLine($"{Tests.Passed} passed, {Tests.Failed} failed");
    return Tests.Failed == 0 ? 0 : 1;
}
if (args is ["--recording-encoder"])
{
    Tests.RecordingEncoderSelection();
    Console.WriteLine($"{Tests.Passed} passed, {Tests.Failed} failed");
    return Tests.Failed == 0 ? 0 : 1;
}
Tests.Geometry();
Tests.Settings();
Tests.SettingsLayout();
Tests.Hotkeys();
Tests.PickerKeyboard();
Tests.StillSchedule();
Tests.Migrations();
Tests.Encoders();
Tests.Imaging();
Tests.Layout();
Tests.Media();
Tests.WasapiFormats();
Tests.RecordingArtifacts();
Tests.RecordingEncoderSelection();
Tests.RecordingStartOwnership();
Tests.RecordingCpuFrames();
Tests.RecordingCpuDuration();
Tests.RecorderScheduleControls();
Tests.Hardening();
Tests.CrashDump();
Tests.Launch();
Tests.Effects();
Tests.Commands();
Tests.Editor();
Tests.Text();
Tests.OcrEngines();
Tests.Canvas();
Tests.Perf();
Console.WriteLine($"\n{Tests.Passed} passed, {Tests.Failed} failed");
return Tests.Failed == 0 ? 0 : 1;
