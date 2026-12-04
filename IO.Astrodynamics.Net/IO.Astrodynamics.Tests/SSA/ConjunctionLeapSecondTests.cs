// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.SSA;

/// <summary>
/// A close approach inside the leap second 2016-12-31T23:59:60 UTC on a UTC window (#830, LS1): two orbits that meet at
/// 23:59:60.5 UTC, 100 m apart along the radial, both velocities horizontal, so that the range rate is exactly zero there
/// and the TCA is that instant. Its label is TDB, the one label of a leap-second instant in the analyses (LS1); on both
/// paths, the sampled search of two-body orbits and the polynomial search of two RK7(8) propagations.
/// </summary>
public class ConjunctionLeapSecondTests
{
    // 2017-01-01T00:00:36.5 TAI is 23:59:60.5 UTC
    private static readonly TimeSystem.Time Meeting = TimeSystem.Time.Parse("2017-01-01T00:00:36.5 TAI").ToTdb();

    private readonly ITestOutputHelper _output;
    private readonly CelestialBody _earth;

    public ConjunctionLeapSecondTests(ITestOutputHelper output)
    {
        TestKernels.EnsureSolarSystem();
        _output = output;
        _earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Meeting);
    }

    private (StateVector Protected, StateVector Secondary) AtMeeting()
    {
        double r = 7000000.0;
        double speed = System.Math.Sqrt(_earth.GM / r);
        var protectedState = new StateVector(new Vector3(r, 0.0, 0.0), new Vector3(0.0, speed, 0.0), _earth, Meeting, Frames.Frame.ICRF);
        double angle = 40.0 * IO.Astrodynamics.Constants.Deg2Rad;
        double secondarySpeed = 1.05 * System.Math.Sqrt(_earth.GM / (r + 100.0));
        var secondaryState = new StateVector(new Vector3(r + 100.0, 0.0, 0.0),
            new Vector3(0.0, secondarySpeed * System.Math.Cos(angle), secondarySpeed * System.Math.Sin(angle)), _earth, Meeting, Frames.Frame.ICRF);
        return (protectedState, secondaryState);
    }

    private static Spacecraft Spacecraft(int naifId, string name, StateVector state) =>
        new(naifId, name, 100.0, state, 1000.0, new Clock(name, 65536), 1.0);

    private void AssertTca(EncounterCase encounter, double tolerance)
    {
        var tca = encounter.EncounterState.Epoch;
        double error = (tca - Meeting).TotalSeconds;
        _output.WriteLine($"TCA {tca} ({tca.ConvertTo(TimeScale.TAI)}), {error:E3} s from 23:59:60.5 UTC, miss {encounter.MissDistanceMeters:F3} m");
        Assert.InRange(error, -tolerance, tolerance);
        Assert.Equal(TimeScale.TDB, tca.Scale);
    }

    [Fact]
    public void SampledSearch_TwoBodyOrbits_TheTcaInsideTheLeapSecond()
    {
        var (p, s) = AtMeeting();
        var window = new Window(TimeSystem.Time.Parse("2016-12-31T23:30:00Z"), TimeSystem.Time.Parse("2017-01-01T00:30:00Z"));
        var encounter = ConjunctionAssessment.Analyze(Spacecraft(-1991, "LSP", p), Spacecraft(-1992, "LSS", s), window);
        // The bisection of the sampled search to its tolerance, 1 µs by default, and half a tick of the TDB label (measured:
        // 1e-7 s)
        AssertTca(encounter, 1.05e-6);
    }

    [Theory]
    [InlineData("2016-12-31T23:30:00Z")]
    [InlineData("2016-12-31T23:59:30Z")]
    public void DenseSearch_Rk78Trajectories_TheTcaInsideTheLeapSecond(string start)
    {
        var (p, s) = AtMeeting();
        // A start 30 s before the leap second puts it inside the first integration step (review of #830: the seeds and
        // bisections from the UTC start stepped the UTC calendar there, 1.5 s off, a miss of 7.9 km)
        var window = new Window(TimeSystem.Time.Parse(start), TimeSystem.Time.Parse("2017-01-01T00:30:00Z"));
        // The states at the window start along the two-body orbits, then a point-mass RK7(8) propagation over the window
        var protectedSpacecraft = Spacecraft(-1993, "LSDP", (StateVector)p.AtEpoch(window.StartDate.ToTdb()).ToStateVector());
        var secondarySpacecraft = Spacecraft(-1994, "LSDS", (StateVector)s.AtEpoch(window.StartDate.ToTdb()).ToStateVector());
        var options = new PropagationOptions
        {
            Integrator = RK78IntegratorOptions.Default, OutputStep = TimeSpan.FromSeconds(60.0), ThirdBodies = new CelestialItem[] { _earth },
            CovariancePropagation = CovariancePropagationOptions.None
        };
        var protectedTrajectory = protectedSpacecraft.Propagate(window, options);
        var secondaryTrajectory = secondarySpacecraft.Propagate(window, options);
        // The refinement to the tick nearer the zero of the range rate, the TDB label (half a tick) and the integration
        // against two-body (measured: 0 and 1e-7 s on Linux): two ticks and a half
        var encounter = ConjunctionAssessment.Analyze(protectedSpacecraft, protectedTrajectory, secondarySpacecraft, secondaryTrajectory, window);
        AssertTca(encounter, 2.5e-7);
        var all = ConjunctionAssessment.AnalyzeAll(protectedSpacecraft, protectedTrajectory, secondarySpacecraft, secondaryTrajectory, window);
        AssertTca(Assert.Single(all), 2.5e-7);
    }
}
