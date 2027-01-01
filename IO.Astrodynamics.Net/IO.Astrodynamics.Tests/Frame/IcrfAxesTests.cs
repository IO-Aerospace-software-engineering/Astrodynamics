// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Converters;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Frame;

/// <summary>
/// The axes of the ICRF are one object of the library, whatever the name that built it, and their name follows the centre of the
/// positions: GCRF about the Earth, ICRF about any other body (#1105). A frame is not required where it is theirs.
/// </summary>
public class IcrfAxesTests
{
    private static readonly TimeSystem.Time Epoch = new(2024, 3, 1, 12, 0, 0, TimeScale.TDB);
    private static readonly Vector3 Position = new(6778137.0, 1234.5, -4321.0);
    private static readonly Vector3 Velocity = new(-1.5, 7668.6, 2.25);

    public IcrfAxesTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private static CelestialBody Moon() => new(PlanetsAndMoons.Moon);

    [Fact]
    public void Gcrf_IsIcrf()
    {
        Assert.Same(Frames.Frame.ICRF, Frames.Frame.GCRF);
        Assert.Equal("ICRF", Frames.Frame.ICRF.Name);
        Assert.Equal("ICRF", Frames.Frame.ICRF.ToString());
    }

    [Theory]
    [InlineData("ICRF")]
    [InlineData("icrf")]
    [InlineData("GCRF")]
    [InlineData("Gcrf")]
    [InlineData("J2000")]
    [InlineData(" j2000 ")]
    public void AFrameBuiltByOneOfTheThreeNames_IsIcrf(string name)
    {
        var frame = new Frames.Frame(name);
        Assert.Equal("ICRF", frame.Name);
        Assert.Equal("J2000", frame.SpiceName);
        Assert.True(frame == Frames.Frame.ICRF);
        Assert.Equal(Frames.Frame.ICRF.GetHashCode(), frame.GetHashCode());
        var orientation = frame.GetStateOrientationToIcrf(Epoch);
        Assert.Equal(Quaternion.Identity, orientation.Rotation);
        Assert.Equal(Vector3.Zero, orientation.AngularVelocity);

        // SPICE is handed the name it knows: its read of the Moon in J2000, bit for bit
        var expected = SpiceApi.Instance.ReadEphemeris(Epoch, PlanetsAndMoons.Earth.NaifId, PlanetsAndMoons.Moon.NaifId, Frames.Frame.ICRF, Aberration.LT);
        var actual = SpiceApi.Instance.ReadEphemeris(Epoch, PlanetsAndMoons.Earth.NaifId, PlanetsAndMoons.Moon.NaifId, frame, Aberration.LT);
        Assert.True(expected.Position.Magnitude() > 3.0e8);
        Assert.Equal(expected.Position, actual.Position);
        Assert.Equal(expected.Velocity, actual.Velocity);
    }

    [Theory]
    [InlineData("EME2000")]
    [InlineData("ECLIPJ2000")]
    [InlineData("ITRF93")]
    [InlineData("TEME")]
    public void AnotherFrame_KeepsItsNameForTheLibraryAndForSpice(string name)
    {
        var frame = new Frames.Frame(name);
        Assert.Equal(name, frame.Name);
        Assert.Equal(name, frame.SpiceName);
        Assert.False(frame == Frames.Frame.ICRF);
    }

    [Fact]
    public void WhatIsHandedToSpice_NamesTheAxesJ2000()
    {
        var earth = TestHelpers.EarthAtJ2000;
        var state = new StateVector(Position, Velocity, earth, Epoch);
        Assert.Equal("J2000", state.Convert().Frame);
        Assert.Equal("J2000", state.ToKeplerianElements().Convert().Frame);
        Assert.Equal("J2000", state.ToEquinoctial().Convert().Frame);
        Assert.Equal("J2000", new StateOrientation(Quaternion.Identity, Vector3.Zero, Epoch, Frames.Frame.GCRF).Convert().Frame);
    }

    [Fact]
    public void AStateWithoutAFrame_IsTheOneInIcrf()
    {
        var earth = TestHelpers.EarthAtJ2000;
        var covariance = Matrix.Identity(6);
        var state = new StateVector(Position, Velocity, earth, Epoch);
        Assert.Same(Frames.Frame.ICRF, state.Frame);
        Assert.Null(state.Covariance);
        Assert.Equal(new StateVector(Position, Velocity, earth, Epoch, Frames.Frame.GCRF), state);
        Assert.Equal(covariance, new StateVector(Position, Velocity, earth, Epoch, covariance: covariance).Covariance);
        Assert.Equal(covariance, new StateVector(Position, Velocity, earth, Epoch, covariance).Covariance);
    }

    [Fact]
    public void ElementsWithoutAFrame_AreThoseInIcrf()
    {
        var earth = TestHelpers.EarthAtJ2000;
        var icrf = Frames.Frame.ICRF;
        var pairs = new (IO.Astrodynamics.OrbitalParameters.OrbitalParameters Without, IO.Astrodynamics.OrbitalParameters.OrbitalParameters With)[]
        {
            (new KeplerianElements(7.0e6, 0.01, 0.9, 1.0, 2.0, 3.0, earth, Epoch), new KeplerianElements(7.0e6, 0.01, 0.9, 1.0, 2.0, 3.0, earth, Epoch, icrf)),
            (KeplerianElements.FromTrueAnomaly(7.0e6, 0.01, 0.9, 1.0, 2.0, 3.0, earth, Epoch), KeplerianElements.FromTrueAnomaly(7.0e6, 0.01, 0.9, 1.0, 2.0, 3.0, earth, Epoch, icrf)),
            (KeplerianElements.Parabolic(7.0e6, 0.9, 1.0, 2.0, 0.3, earth, Epoch), KeplerianElements.Parabolic(7.0e6, 0.9, 1.0, 2.0, 0.3, earth, Epoch, icrf)),
            (KeplerianElements.Parabolic(7.0e6, 0.9, 1.0, 2.0, 0.3, earth, Epoch, 1.0 - 5.0e-7), KeplerianElements.Parabolic(7.0e6, 0.9, 1.0, 2.0, 0.3, earth, Epoch, icrf, 1.0 - 5.0e-7)),
            (new EquinoctialElements(7.0e6, 0.01, 0.02, 0.1, 0.2, 1.0, earth, Epoch), new EquinoctialElements(7.0e6, 0.01, 0.02, 0.1, 0.2, 1.0, earth, Epoch, icrf))
        };
        foreach (var (without, with) in pairs)
        {
            Assert.Same(icrf, without.Frame);
            Assert.Equal(OrbitalElementsType.Osculating, without.ElementsType);
            Assert.Equal(with, without);
            Assert.Equal(with.ToStateVector().Position, without.ToStateVector().Position);
            Assert.Equal(with.ToStateVector().Velocity, without.ToStateVector().Velocity);
        }
    }

    [Fact]
    public void AFrameGivenNull_IsStillRefused()
    {
        // A frame missing by accident, a body without one for instance, is not taken for the default
        var earth = TestHelpers.EarthAtJ2000;
        Frames.Frame none = null;
        Assert.Throws<ArgumentNullException>("frame", () => new StateVector(Position, Velocity, earth, Epoch, none));
        Assert.Throws<ArgumentNullException>("frame", () => new KeplerianElements(7.0e6, 0.01, 0.9, 1.0, 2.0, 3.0, earth, Epoch, none));
        Assert.Throws<ArgumentNullException>("frame", () => new EquinoctialElements(7.0e6, 0.01, 0.02, 0.1, 0.2, 1.0, earth, Epoch, none));
    }

    [Fact]
    public void AnOrbit_ShowsTheNameOfItsCentre()
    {
        foreach (var (center, name) in new (ILocalizable, string)[]
                 {
                     (TestHelpers.EarthAtJ2000, "GCRF"), (Moon(), "ICRF"), (TestHelpers.Sun, "ICRF"), (Barycenters.EarthBarycenter, "ICRF")
                 })
        {
            foreach (var frame in new[] { Frames.Frame.ICRF, Frames.Frame.GCRF, new Frames.Frame("J2000") })
            {
                var state = new StateVector(Position, Velocity, center, Epoch, frame);
                Assert.EndsWith($"Frame : {name}", state.ToString());
            }
        }

        var orbit = new StateVector(Position, Velocity, TestHelpers.EarthAtJ2000, Epoch);
        Assert.EndsWith("Frame : GCRF", orbit.ToKeplerianElements().ToString());
        Assert.EndsWith("Frame : GCRF", orbit.ToEquinoctial().ToString());
        Assert.EndsWith("Frame : ECLIPJ2000", orbit.ToFrame(Frames.Frame.ECLIPJ2000).ToString());
        Assert.EndsWith("Frame : TEME", orbit.ToFrame(Frames.Frame.TEME).ToString());

        // An orientation has no centre
        Assert.EndsWith("Frame : ICRF", new StateOrientation(Quaternion.Identity, Vector3.Zero, Epoch, Frames.Frame.GCRF).ToString());
    }

    [Fact]
    public void AGcrfStateTakenFromTheMoon_ShowsIcrf()
    {
        // Before 14.0.0 a GCRF state relative to the Moon still said GCRF, a frame centred on the Earth
        var moon = Moon();
        var fromMoon = new StateVector(Position, Velocity, TestHelpers.EarthAtJ2000, Epoch, Frames.Frame.GCRF).RelativeTo(moon);
        Assert.Equal(moon, fromMoon.Observer);
        Assert.EndsWith("Frame : ICRF", fromMoon.ToString());
        Assert.Equal(moon.ReferenceSystem.InertialFrameName, ReferenceSystem.FrameNameOf(moon, fromMoon.Frame));
    }

    [Fact]
    public void NoFrameOfTheLibraryIsNamedGcrf()
    {
        Assert.DoesNotContain(typeof(Frames.Frame).Assembly.GetTypes(), t => typeof(Frames.Frame).IsAssignableFrom(t) && t.Name.StartsWith("Gcrf", StringComparison.Ordinal));
        Assert.DoesNotContain(typeof(Frames.Frame).GetFields().Where(f => f.IsStatic).Select(f => (Frames.Frame)f.GetValue(null)), f => f!.Name is "GCRF" or "J2000");
    }
}
