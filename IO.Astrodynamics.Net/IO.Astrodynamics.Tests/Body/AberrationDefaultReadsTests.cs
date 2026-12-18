// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Body;

/// <summary>
/// The default aberration of the public readers (#1012, decided by S. Guillet, 2026-12-18): a reader called without its
/// aberration reads with <see cref="Aberration.None"/>, bit for bit the explicit call, on every kind of target and
/// observer and through <see cref="ILocalizable"/>, and the window form of <c>GetEphemeris</c> takes the aberration after
/// the step. The Moon read from the Earth with <see cref="Aberration.LT"/> is kilometres away from it, so the default is
/// geometric and not the light time. <see cref="AberrationDefaultTests"/> checks the declarations by reflection.
/// </summary>
public class AberrationDefaultReadsTests
{
    private static readonly TimeSystem.Time Epoch = new(2021, 1, 1, 0, 0, 0, TimeScale.TDB);
    private static readonly Frames.Frame Ecliptic = new("ECLIPJ2000");
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(60.0);

    public AberrationDefaultReadsTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private static void AssertBitForBit(double expected, double actual) =>
        Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(actual));

    private static void AssertBitForBit(StateVector expected, StateVector actual)
    {
        AssertBitForBit(expected.Position.X, actual.Position.X);
        AssertBitForBit(expected.Position.Y, actual.Position.Y);
        AssertBitForBit(expected.Position.Z, actual.Position.Z);
        AssertBitForBit(expected.Velocity.X, actual.Velocity.X);
        AssertBitForBit(expected.Velocity.Y, actual.Velocity.Y);
        AssertBitForBit(expected.Velocity.Z, actual.Velocity.Z);
        Assert.True(expected.Epoch.EqualsExact(actual.Epoch));
        Assert.Equal(expected.Frame, actual.Frame);
        Assert.Equal(expected.Observer.NaifId, actual.Observer.NaifId);
    }

    // The default reads of a target through ILocalizable against its explicit reads, at one epoch and over a window
    private static void AssertDefaultEphemeris(ILocalizable target, ILocalizable observer, TimeSystem.Time epoch)
    {
        AssertBitForBit(target.GetEphemeris(epoch, observer, Ecliptic, Aberration.None), target.GetEphemeris(epoch, observer, Ecliptic));

        var window = new Window(epoch, epoch.AddSeconds(120.0));
        var expected = target.GetEphemeris(window, observer, Ecliptic, Step, Aberration.None).ToArray();
        var actual = target.GetEphemeris(window, observer, Ecliptic, Step).ToArray();
        Assert.Equal(3, expected.Length);
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
        {
            AssertBitForBit(expected[i], actual[i]);
        }

        var sun = new CelestialBody(Stars.Sun);
        AssertBitForBit(target.AngularSeparation(epoch, observer, sun, Aberration.None), target.AngularSeparation(epoch, observer, sun));
    }

    [Fact]
    public void Body_ReadsAreGeometricByDefault()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var moon = new CelestialBody(PlanetsAndMoons.Moon);
        AssertDefaultEphemeris(moon, earth, Epoch);

        // The declared overloads of the class, as well as the interface
        var sun = new CelestialBody(Stars.Sun);
        AssertBitForBit(moon.GetEphemeris(Epoch, earth, Ecliptic, Aberration.None), moon.GetEphemeris(Epoch, earth, Ecliptic));
        AssertBitForBit(earth.AngularSeparation(Epoch, moon, sun, Aberration.None), earth.AngularSeparation(Epoch, moon, sun));
        var from = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7656.0, 0.0), earth, Epoch, Frames.Frame.ICRF);
        AssertBitForBit(earth.AngularSeparation(Epoch, moon, from, Aberration.None), earth.AngularSeparation(Epoch, moon, from));

        // The default is not the light time: the light-time read moves the Moon by its barycentric velocity times 1.3 s, about 38 km
        var corrected = moon.GetEphemeris(Epoch, earth, Ecliptic, Aberration.LT);
        Assert.True((corrected.Position - moon.GetEphemeris(Epoch, earth, Ecliptic).Position).Magnitude() > 100.0);
    }

    [Fact]
    public void PropagatedSpacecraft_ReadsAreGeometricByDefault()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var spacecraft = new Spacecraft(-2012, "AberrationDefaults", 100.0,
            new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7656.0, 1000.0), earth, Epoch, Frames.Frame.ICRF), 1000.0,
            new Clock("AberrationDefaultsClk", 65536));
        spacecraft.Propagate(new Window(Epoch, Epoch.AddSeconds(600.0)),
            new PropagationOptions { Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(10.0) }, ThirdBodies = [earth] });

        AssertDefaultEphemeris(spacecraft, earth, Epoch.AddSeconds(100.0));
        AssertDefaultEphemeris(spacecraft, new CelestialBody(PlanetsAndMoons.Moon), Epoch.AddSeconds(100.0));
        var spacecraftAsItem = (CelestialItem)spacecraft;
        AssertBitForBit(spacecraftAsItem.GetEphemeris(Epoch.AddSeconds(100.0), earth, Ecliptic, Aberration.None),
            spacecraftAsItem.GetEphemeris(Epoch.AddSeconds(100.0), earth, Ecliptic));

        // An instrument's field of view, the identity attitude added by hand to a spacecraft without one
        var host = new Spacecraft(-2013, "AberrationDefaultsHost", 100.0,
            new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7656.0, 0.0), earth, Epoch, Frames.Frame.ICRF), 1000.0,
            new Clock("AberrationDefaultsHostClk", 65536));
        var instrument = host.AddCircularInstrument("CAM", 0.75, Vector3.VectorZ, Vector3.VectorY, new Vector3(0.0, System.Math.PI * 0.5, 0.0),
            naifId: -2013789, model: "mod1");
        host.Frame.AddStateOrientationToIcrf(new StateOrientation(Quaternion.Identity, Vector3.Zero, Epoch, host.Frame));
        var moon = new CelestialBody(PlanetsAndMoons.Moon);
        Assert.Equal(instrument.IsInFov(Epoch, moon, Aberration.None), instrument.IsInFov(Epoch, moon));
        Assert.Equal(instrument.IsInFov(Epoch, earth, Aberration.None), instrument.IsInFov(Epoch, earth));
    }

    [Fact]
    public void StarAndTrackedObject_ReadsAreGeometricByDefault()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var star = new Star(4472833, "AberrationDefaultsStar", 2.9e29, "M4V", 9.5, 0.5469759,
            Equatorial.FromRightAscensionDeclination(4.7028, 0.0819, Epoch), 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, Epoch);
        AssertDefaultEphemeris(star, earth, Epoch);
        AssertBitForBit(star.GetEphemeris(Epoch, earth, Ecliptic, Aberration.None), star.GetEphemeris(Epoch, earth, Ecliptic));

        var tracked = TrackedObject.FromState(
            new StateVector(new Vector3(7000000.0, 0.0, 0.0), new Vector3(0.0, 7546.0, 0.0), earth, Epoch, Frames.Frame.ICRF), "AberrationDefaultsDebris", naifId: -2014);
        AssertDefaultEphemeris(tracked, earth, Epoch.AddSeconds(100.0));
        AssertBitForBit(tracked.GetEphemeris(Epoch, earth, Ecliptic, Aberration.None), tracked.GetEphemeris(Epoch, earth, Ecliptic));
    }

    private static void AssertDefaultsOfSite(Site site, ILocalizable observer)
    {
        AssertDefaultEphemeris(site, observer, Epoch);
        AssertBitForBit(site.GetEphemeris(Epoch, observer, Ecliptic, Aberration.None), site.GetEphemeris(Epoch, observer, Ecliptic));

        var sun = new CelestialBody(Stars.Sun);
        var moon = new CelestialBody(PlanetsAndMoons.Moon);
        AssertBitForBit(site.AngularSeparation(Epoch, moon, sun, Aberration.None), site.AngularSeparation(Epoch, moon, sun));

        var expected = site.GetHorizontalCoordinates(Epoch, moon, Aberration.None);
        var actual = site.GetHorizontalCoordinates(Epoch, moon);
        AssertBitForBit(expected.Azimuth, actual.Azimuth);
        AssertBitForBit(expected.Elevation, actual.Elevation);
        AssertBitForBit(expected.Range, actual.Range);

        AssertBitForBit(site.IlluminationIncidence(Epoch, sun, Aberration.None), site.IlluminationIncidence(Epoch, sun));
        AssertBitForBit(site.IlluminationEmission(Epoch, moon, Aberration.None), site.IlluminationEmission(Epoch, moon));
        AssertBitForBit(site.IlluminationPhase(Epoch, sun, moon, Aberration.None), site.IlluminationPhase(Epoch, sun, moon));
    }

    [Fact]
    public void KernelSite_ReadsAreGeometricByDefault()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        AssertDefaultsOfSite(new Site(13, "DSS-13", earth), earth);
    }

    [Fact]
    public void CoordinateSite_ReadsAreGeometricByDefault()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var site = new Site(338, "AberrationDefaultsSite", earth,
            new Planetodetic(longitude: 30.0 * Astrodynamics.Constants.Deg2Rad, latitude: 10.0 * Astrodynamics.Constants.Deg2Rad, altitude: 1000.0));
        AssertDefaultsOfSite(site, earth);
        AssertDefaultsOfSite(site, new CelestialBody(PlanetsAndMoons.Moon));
    }

    [Fact]
    public void RelativeTo_IsGeometricByDefault()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var moon = new CelestialBody(PlanetsAndMoons.Moon);
        var state = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7656.0, 0.0), earth, Epoch, Frames.Frame.ICRF);
        AssertBitForBit(state.RelativeTo(moon, Aberration.None), state.RelativeTo(moon));

        Astrodynamics.OrbitalParameters.OrbitalParameters elements = state.ToKeplerianElements();
        AssertBitForBit(elements.RelativeTo(moon, Aberration.None).ToStateVector(), elements.RelativeTo(moon).ToStateVector());
    }
}
