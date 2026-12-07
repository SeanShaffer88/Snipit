using Snipit.Core;

namespace Snipit.SelfTest;

static partial class Tests
{
    internal static int Passed, Failed;

    /// <summary>The area being run, so a failure line says where it came from.</summary>
    private static string _area = "?";

    /// <summary>Marks the section that follows (every test method calls this via Console.WriteLine).</summary>
    internal static void Area(string name) => _area = name;

    static void Check(bool ok, string name)
    {
        if (ok) { Passed++; Console.WriteLine("  ok   " + name); return; }
        Failed++;
        Console.WriteLine("  FAIL " + name);
        // GitHub Actions turns this into an annotation on the job (the console log is not
        // reachable from every environment, the annotation is).
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
            Console.WriteLine($"::error title=Self-test failed ({_area})::{name.Replace("%", "%25").Replace("\r", "%0D").Replace("\n", "%0A")}");
    }

    // Mixed-DPI, L-shaped layout: 1920x1080@100% at origin, 2560x1440@150% to the right, raised by 300px.
    static readonly MonitorInfo m1 = new(1, new RectPx(0, 0, 1920, 1080), 96, true, "A");
    static readonly MonitorInfo m2 = new(2, new RectPx(1920, -300, 2560, 1440), 144, false, "B");
    static readonly MonitorInfo[] mons = { m1, m2 };
}
