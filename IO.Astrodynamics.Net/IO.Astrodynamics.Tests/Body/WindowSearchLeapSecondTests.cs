// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Body;

/// <summary>
/// The library's window search of a real geometry across the leap second 2016-12-31T23:59:60 UTC (#830): the distance
/// of the Moon from the Earth, read from the kernels, over a UTC window, the threshold its value at 23:59:60.5 UTC, so
/// that the crossing is that instant (the distance is monotone there). Cross-checked against CSPICE's <c>gfdist_c</c>
/// on the same window (ET, its 1 µs convergence), which resolves no better than the search: the reference is the instant.
/// </summary>
public class WindowSearchLeapSecondTests
{
    private readonly ITestOutputHelper _output;

    public WindowSearchLeapSecondTests(ITestOutputHelper output)
    {
        TestKernels.EnsureSolarSystem();
        _output = output;
    }

    [Fact]
    public void MoonDistance_CrossingInsideTheLeapSecond_AtItsInstant_LabelledTdb()
    {
        var t0 = TimeSystem.Time.Parse("2017-01-01T00:00:36.5 TAI");
        var window = new Window(TimeSystem.Time.Parse("2016-12-31T23:00:00Z"), TimeSystem.Time.Parse("2017-01-01T01:00:00Z"));
        var moon = PlanetsAndMoons.MoonBody;
        var earth = PlanetsAndMoons.EarthBody;
        double Distance(TimeSystem.Time t) => moon.GetEphemeris(t, earth, Frames.Frame.ICRF, Aberration.None).Position.Magnitude();
        double threshold = Distance(t0);
        bool increasing = Distance(t0.AddSeconds(1.0)) > threshold;
        var relation = increasing ? RelationalOperator.GreaterThan : RelationalOperator.LessThan;

        var windows = GeometryFinder.FindWindows(window, Distance, relation, threshold, new WindowSearchOptions { Step = TimeSpan.FromSeconds(600.0) });
        var start = Assert.Single(windows).StartDate;
        double error = (start - t0).TotalSeconds;

        var cspice = SpiceApi.Instance.FindWindowsOnDistanceConstraint(window, earth.NaifId, moon.NaifId, relation, threshold, Aberration.None,
            TimeSpan.FromSeconds(600.0));
        double cspiceError = (Assert.Single(cspice).StartDate - t0).TotalSeconds;
        _output.WriteLine($"library {start} ({error:E3} s), gfdist_c {cspice[0].StartDate} ({cspiceError:E3} s), distance rate {Distance(t0.AddSeconds(1.0)) - threshold:F3} m/s");

        // The convergence tolerance, 1 µs, and half a tick (main: 00:00:00Z, 0.5 s off)
        Assert.InRange(error, -1.05e-6, 1.05e-6);
        Assert.Equal(TimeScale.TDB, start.Scale);
        Assert.InRange(cspiceError, -1.05e-6, 1.05e-6);
    }
}
