// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.OrbitalParameters;

using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// The null arguments of <see cref="InitialOrbitDetermination.CreateFromGaussMethod"/> (#930):
/// <see cref="ArgumentNullException"/> naming the parameter, before any read, the check of the centre's GM of #913
/// included, where a <see cref="NullReferenceException"/> came from that check (a null centre) or from the first
/// ephemeris read (a null observer). The observations are <see cref="Equatorial"/> values, which cannot be null; the
/// observer and the centre are the only reference-type parameters.
/// </summary>
public class InitialOrbitDeterminationNullArgumentTests
{
    public InitialOrbitDeterminationNullArgumentTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private static readonly Time Epoch = new(2024, 3, 1, 12, 0, 0, TimeScale.TDB);

    private static Site Station() =>
        new(80, "MyStation", new CelestialBody(PlanetsAndMoons.Earth), new Planetodetic(0.0, 45.0 * Constants.DEG_RAD, 0.0));

    private static (Equatorial, Equatorial, Equatorial) Observations(Time epoch) =>
        (Equatorial.FromRightAscensionDeclination(0.1, 0.2, epoch),
            Equatorial.FromRightAscensionDeclination(0.15, 0.22, epoch.AddSeconds(120.0)),
            Equatorial.FromRightAscensionDeclination(0.2, 0.24, epoch.AddSeconds(240.0)));

    [Fact]
    public void NullObserver_ThrowsArgumentNullException()
    {
        var (o1, o2, o3) = Observations(Epoch);
        var exception = Assert.Throws<ArgumentNullException>(() =>
            InitialOrbitDetermination.CreateFromGaussMethod(o1, o2, o3, null, new CelestialBody(PlanetsAndMoons.Earth), 4.2e7));
        Assert.Equal("observer", exception.ParamName);
    }

    [Fact]
    public void NullCentre_ThrowsArgumentNullException_NotTheGmCheck()
    {
        // #913's check reads the centre's GM first: a null centre is refused before it, ArgumentNullException and not
        // InvalidOperationException (nor the NullReferenceException of its read)
        var (o1, o2, o3) = Observations(Epoch);
        var exception = Assert.Throws<ArgumentNullException>(() =>
            InitialOrbitDetermination.CreateFromGaussMethod(o1, o2, o3, Station(), null, 4.2e7));
        Assert.Equal("expectedCenterOfMotion", exception.ParamName);
    }

    [Fact]
    public void NullObserver_BeforeTheGmCheckOfTheCentre()
    {
        // A centre without a GM (a Lagrange point, #913's InvalidOperationException) with a null observer: the null
        // argument first
        var (o1, o2, o3) = Observations(Epoch);
        var exception = Assert.Throws<ArgumentNullException>(() =>
            InitialOrbitDetermination.CreateFromGaussMethod(o1, o2, o3, null, CelestialItem.Create(391), 4.2e7));
        Assert.Equal("observer", exception.ParamName);
    }

    [Fact]
    public void NullArgument_BeforeAnyObservationIsRead()
    {
        // Observations in 2300, outside the coverage of the Earth's ephemeris, whose read throws its own error: the null
        // argument is refused first
        var (o1, o2, o3) = Observations(new Time(2300, 1, 1, TimeScale.TDB));
        Assert.Equal("observer", Assert.Throws<ArgumentNullException>(() =>
            InitialOrbitDetermination.CreateFromGaussMethod(o1, o2, o3, null, new CelestialBody(PlanetsAndMoons.Earth), 4.2e7)).ParamName);
        Assert.Equal("expectedCenterOfMotion", Assert.Throws<ArgumentNullException>(() =>
            InitialOrbitDetermination.CreateFromGaussMethod(o1, o2, o3, Station(), null, 4.2e7)).ParamName);
        Assert.Throws<ArgumentNullException>(() => InitialOrbitDetermination.CreateFromGaussMethod(o1, o2, o3, null, null, 4.2e7));
    }

    [Fact]
    public void NonNullArguments_StillDetermineTheOrbit()
    {
        // A valid call passes the checks: a geosynchronous orbit seen from the site at ±2 min, its closed-form Keplerian
        // motion the reference, within the 0.02 % of InitialOrbitDeterminationTests.GeosynchronousObject
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var site = new Site(80, "MyStation", earth, new Planetodetic(0.0, 45.0 * Constants.DEG_RAD, 0.0));
        var e2 = new Time(2024, 1, 2, TimeScale.TDB);
        var reference = new KeplerianElements(42164000.0, 0.0, 15.0 * Constants.DEG_RAD, 45.0 * Constants.DEG_RAD, 0.0,
            45.0 * Constants.DEG_RAD, earth, e2, Frame.ICRF);
        var span = TimeSpan.FromMinutes(2.0);
        var obs1 = reference.AtEpoch(e2 - span).RelativeTo(site, Aberration.None).ToEquatorial();
        var obs2 = reference.AtEpoch(e2).RelativeTo(site, Aberration.None).ToEquatorial();
        var obs3 = reference.AtEpoch(e2 + span).RelativeTo(site, Aberration.None).ToEquatorial();

        var result = InitialOrbitDetermination.CreateFromGaussMethod(obs1, obs2, obs3, site, earth, 42000000.0);

        var expected = reference.ToStateVector();
        var determined = result.OrbitalParameters.ToStateVector();
        Assert.True((determined.Position - expected.Position).Magnitude() / expected.Position.Magnitude() < 2e-4);
        Assert.True((determined.Velocity - expected.Velocity).Magnitude() / expected.Velocity.Magnitude() < 2e-4);
    }
}
