using Snipit.Core;

namespace Snipit.SelfTest;

// Settings migration checks: the version gate and the load-level guard.
// The step table is empty while schema 1 is current; the first real step
// adds its own checks here in the same change that bumps CurrentSchema.
static partial class Tests
{
    internal static void Migrations()
    {
        Tests.Area("Settings migrations: version gate");
        Check(PrefsMigrations.TryUpgrade("{ \"SchemaVersion\": 1, \"ImageFormat\": \"jpg\" }", out var same, out int from1, out var e1)
              && e1 is null && from1 == 1 && same.Contains("\"jpg\""),
            "current schema passes through");
        Check(PrefsMigrations.TryUpgrade("{ \"ImageFormat\": \"jpg\" }", out _, out int fromMissing, out var e2)
              && e2 is null && fromMissing == 1,
            "a file with no version counts as schema 1");
        Check(!PrefsMigrations.TryUpgrade("{ \"SchemaVersion\": 99 }", out _, out _, out var e3)
              && e3 is not null && e3.Contains("newer"),
            "a newer schema is refused, with the reason named");
        Check(!PrefsMigrations.TryUpgrade("{ \"SchemaVersion\": 0 }", out _, out _, out var e4) && e4 is not null,
            "schema 0 is refused");
        Check(!PrefsMigrations.TryUpgrade("[1, 2]", out _, out _, out var e5) && e5 is not null,
            "a non-object root is refused");
        Check(!PrefsMigrations.TryUpgrade("{ not json", out _, out _, out var e6) && e6 is not null,
            "invalid JSON is refused");

        Tests.Area("Settings migrations: load guard");
        string dir = Path.Combine(Path.GetTempPath(), "snipit-selftest-mig-" + Guid.NewGuid().ToString("N"));
        string file = Path.Combine(dir, "prefs.json");
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(file, "{ \"SchemaVersion\": 99, \"ImageFormat\": \"jpg\" }");
            var prefs = PrefsStore.Load(file, out var warning);
            Check(warning is not null && prefs.ImageFormat == "png" && !File.Exists(file)
                  && Directory.GetFiles(dir, "prefs.json.bad-*").Length == 1,
                "a newer settings file is quarantined whole, defaults load, the file is never overwritten");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }
}
