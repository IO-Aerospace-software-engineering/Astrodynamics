// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Maneuver.Lambert;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.OrbitalParameters;

using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// The Lambert solver and Gauss's orbit determination about a centre whose GM is not finite and above 0 (#913): the
/// refusal of the conversions (#863), <see cref="InvalidOperationException"/> naming the centre, its identifier and its
/// <c>BODYnnn_GM</c>, before any state or observation is read. Before, <see cref="LambertSolver.Solve"/> threw
/// <see cref="ArgumentException"/> for a GM of 0 or below and ran on a GM not finite, and
/// <see cref="InitialOrbitDetermination.CreateFromGaussMethod"/> returned an orbit without meaning. The centres: a Lagrange
/// point (<c>CelestialItem.Create(391)</c>), ELARA (507), which SPICE names and <c>gm_de440.tpc</c> gives no
/// <c>BODY507_GM</c>, and a body built from custom parameters of a mass of 0, +Infinity or NaN.
/// </summary>
public class SolverCentreWithoutGravitationalParameterTests
{
    private readonly ITestOutputHelper _output;

    public SolverCentreWithoutGravitationalParameterTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static readonly Time Epoch = new(2024, 3, 1, 12, 0, 0, TimeScale.TDB);

    // A body built from custom parameters, of the identifier of the Earth: its GM is its mass times G, which the
    // constructor takes for any mass that is not negative
    private sealed class CustomBody : CelestialItem
    {
        public CustomBody(double mass) : base(399, "CUSTOM", mass, null)
        {
        }
    }

    public static TheoryData<string> Centres => new() { "L1", "ELARA", "mass 0", "mass +Infinity", "mass NaN" };

    private static CelestialItem Centre(string which) => which switch
    {
        "L1" => CelestialItem.Create(391),
        "ELARA" => new CelestialBody(507),
        "mass 0" => new CustomBody(0.0),
        "mass +Infinity" => new CustomBody(double.PositiveInfinity),
        _ => new CustomBody(double.NaN)
    };

    // The message of the check of #863: the centre's name, its identifier and its BODYnnn_GM
    private void AssertGravitationalParameterError(CelestialItem centre, string need, Func<object> call)
    {
        var exception = Assert.Throws<InvalidOperationException>(call);
        _output.WriteLine(exception.Message);
        Assert.Contains($"{centre.Name} ({centre.NaifId})", exception.Message);
        Assert.Contains($"BODY{centre.NaifId}_GM", exception.Message);
        Assert.Contains($"where {need} needs one finite and above 0", exception.Message);
    }

    [Theory]
    [MemberData(nameof(Centres))]
    public void LambertSolver_AboutACentreWithoutGm_Throws(string which)
    {
        var centre = Centre(which);
        Assert.False(double.IsFinite(centre.GM) && centre.GM > 0.0);
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var start = new StateVector(new Vector3(7.0e6, 0.0, 0.0), new Vector3(0.0, 7.5e3, 0.0), earth, Epoch, Frame.ICRF);
        var end = new StateVector(new Vector3(0.0, 7.0e6, 0.0), new Vector3(-7.5e3, 0.0, 0.0), earth, Epoch.AddSeconds(3000.0), Frame.ICRF);

        foreach (ushort revolutions in new ushort[] { 0, 2 })
        {
            foreach (bool retrograde in new[] { false, true })
            {
                AssertGravitationalParameterError(centre, "the Lambert solver",
                    () => new LambertSolver().Solve(retrograde, start, end, centre, revolutions));
            }
        }

        // Before any state is read: a time of flight that is not positive, refused after the states are read, gets the
        // centre's error all the same
        AssertGravitationalParameterError(centre, "the Lambert solver", () => new LambertSolver().Solve(false, end, start, centre, 0));

        // and so do states about the Moon in 2300, outside the coverage of its ephemeris, which the solver reads relative
        // to the centre
        var moon = new CelestialBody(PlanetsAndMoons.Moon);
        var late = new Time(2300, 1, 1, TimeScale.TDB);
        var lateStart = new StateVector(new Vector3(2.0e6, 0.0, 0.0), new Vector3(0.0, 1.5e3, 0.0), moon, late, Frame.ICRF);
        var lateEnd = new StateVector(new Vector3(0.0, 2.0e6, 0.0), new Vector3(-1.5e3, 0.0, 0.0), moon, late.AddSeconds(3000.0), Frame.ICRF);
        Assert.ThrowsAny<Exception>(() => lateStart.RelativeTo(earth, Aberration.None));
        AssertGravitationalParameterError(centre, "the Lambert solver", () => new LambertSolver().Solve(false, lateStart, lateEnd, centre, 0));
    }

    [Theory]
    [MemberData(nameof(Centres))]
    public void CreateFromGaussMethod_AboutACentreWithoutGm_Throws(string which)
    {
        var centre = Centre(which);
        Assert.False(double.IsFinite(centre.GM) && centre.GM > 0.0);
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var site = new Site(80, "MyStation", earth, new Planetodetic(0.0, 45.0 * Constants.DEG_RAD, 0.0));
        var observation1 = Equatorial.FromRightAscensionDeclination(0.1, 0.2, Epoch);
        var observation2 = Equatorial.FromRightAscensionDeclination(0.15, 0.22, Epoch.AddSeconds(120.0));
        var observation3 = Equatorial.FromRightAscensionDeclination(0.2, 0.24, Epoch.AddSeconds(240.0));

        AssertGravitationalParameterError(centre, "Gauss's method",
            () => InitialOrbitDetermination.CreateFromGaussMethod(observation1, observation2, observation3, site, centre, 4.2e7));

        // Before any observation is read: observations in 2300, outside the coverage of the Earth's ephemeris, whose read
        // throws its own error, get the centre's error
        var late = new Time(2300, 1, 1, TimeScale.TDB);
        AssertGravitationalParameterError(centre, "Gauss's method",
            () => InitialOrbitDetermination.CreateFromGaussMethod(Equatorial.FromRightAscensionDeclination(0.1, 0.2, late),
                Equatorial.FromRightAscensionDeclination(0.15, 0.22, late.AddSeconds(120.0)),
                Equatorial.FromRightAscensionDeclination(0.2, 0.24, late.AddSeconds(240.0)), site, centre, 4.2e7));
    }
}
