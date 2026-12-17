using System;
using System.Diagnostics;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using TimeSystem_Time = IO.Astrodynamics.TimeSystem.Time;

namespace IO.Astrodynamics.Tests.Frame;

/// <summary>
/// The cost of the ITRS of the IERS parameters (#1018), measured alone (a collection without parallelization), Release in
/// the CI, whose MEASURE lines report the three platforms.
/// </summary>
[Collection(nameof(ItrsCostCollection))]
public class ItrsCostTests
{
    private readonly ITestOutputHelper _output;

    public ItrsCostTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void MeasuresTheCostOfTheItrs()
    {
        // The cost the design of #1018 targets: an orientation of the ITRS of the IERS parameters at an epoch the frame has
        // not read (a 60 s sequence), and the 60 s grid of a day of a propagation's orientation cache (#994's build), a
        // fresh frame for each grid, beside the same grid of SPICE's ITRF93. Measured, no threshold: the MEASURE lines of
        // the CI report the three platforms (Release)
        TestKernels.EnsureSolarSystem();
        var eop = IersEarthOrientationParameters.Load(IersEarthOrientationParametersTests.RecentExcerpt);
        var start = new TimeSystem_Time(2025, 9, 3, 0, 0, 0, TimeScale.TDB);
        var window = new Window(start, start.AddDays(1.0));

        // Runs for 2 s first, then the best of 10: the JIT promotes a method to tier 1 only once its calls have not
        // stopped for the call-counting delay, which runs of 1440 reads, each a few ms, do not leave it (measured: a
        // short warm-up kept the time conversions and the parameters' read at 2.5 to 3.5 times their tier-1 cost)
        double Best(Func<double> run)
        {
            var warmUp = Stopwatch.StartNew();
            while (warmUp.Elapsed.TotalSeconds < 2.0)
            {
                run();
            }

            double best = double.MaxValue;
            for (int r = 0; r < 10; r++)
            {
                best = System.Math.Min(best, run());
            }

            return best;
        }

        double perOrientation = Best(() =>
        {
            var frame = new ItrsFrame(eop);
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < 1440; i++)
            {
                frame.GetStateOrientationToIcrf(start.AddSeconds(60.0 * i));
            }

            return sw.Elapsed.TotalMilliseconds * 1000.0 / 1440;
        });

        double Grid(Func<Frames.Frame> frame) => Best(() =>
        {
            var cache = new PropagationFrameOrientationCache(window, frame(), TimeSpan.FromSeconds(60.0));
            var sw = Stopwatch.StartNew();
            cache.ReadGrid();
            return sw.Elapsed.TotalMilliseconds;
        });

        double itrsGrid = Grid(() => new ItrsFrame(eop));
        double itrf93Grid = Grid(() => Frames.Frame.ITRF93);
        _output.WriteLine($"MEASURE #1018 ITRS of the IERS parameters: {perOrientation:F3} µs an orientation (60 s sequence); a day's 60 s grid (1445 points) {itrsGrid:F3} ms, {itrsGrid * 1000.0 / 1445:F3} µs a point; ITRF93 {itrf93Grid:F3} ms");
        Assert.True(perOrientation > 0.0);
    }
}

[CollectionDefinition(nameof(ItrsCostCollection), DisableParallelization = true)]
public class ItrsCostCollection;
