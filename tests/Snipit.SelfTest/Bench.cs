using System.Diagnostics;

namespace Snipit.SelfTest;

/// <summary>
/// A dependency-free timing harness. Three projects and a charter of zero NuGet packages rule
/// out BenchmarkDotNet, so this does the one thing the regression checks need: run a body enough
/// times to be measurable, report the median, and fail when it is slower than a recorded ceiling.
/// Ceilings are deliberately loose (they run on shared CI machines); the point is to catch an
/// order-of-magnitude mistake, not to police microseconds.
/// </summary>
internal static class Bench
{
    /// <summary>One measured case: name, iteration count, body, and a per-iteration ceiling in milliseconds.</summary>
    internal readonly record struct Result(string Name, int Iterations, double MedianMs, double CeilingMs)
    {
        public bool WithinCeiling => MedianMs <= CeilingMs;
        public string Line => $"{Name}: median {MedianMs:F3} ms over {Iterations} runs (ceiling {CeilingMs:F3} ms)";
    }

    /// <summary>
    /// Times <paramref name="body"/> and returns the median of its runs. The median ignores the
    /// JIT warm-up run and any single hiccup from a background process on the build machine.
    /// </summary>
    internal static Result Measure(string name, int iterations, double ceilingMs, Action body)
    {
        var samples = new double[iterations];
        var clock = new Stopwatch();
        body();                       // warm up: first-call JIT and static initialisation are not the cost
        for (int i = 0; i < iterations; i++)
        {
            clock.Restart();
            body();
            clock.Stop();
            samples[i] = clock.Elapsed.TotalMilliseconds;
        }
        Array.Sort(samples);
        double median = samples[samples.Length / 2];
        return new Result(name, iterations, median, ceilingMs);
    }
}
