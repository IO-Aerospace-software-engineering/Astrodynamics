// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.OrbitalParameters;

/// <summary>
/// The orbital elements of a state in a frame that rotates with the Earth are those of its inertial velocity (#1131). The
/// references are CSPICE (<c>sxform_c</c>, <c>oscltx_c</c>, <c>prop2b_c</c>) and the closed form of a geostationary orbit.
/// </summary>
public class RotatingFrameElementsTests
{
    private readonly CelestialBody _earth;

    public RotatingFrameElementsTests()
    {
        TestKernels.EnsureSolarSystem();
        _earth = new CelestialBody(PlanetsAndMoons.Earth);
    }

    // The state of ICON in the message published by NASA (NASA/SP-20205011318 Rev. 2, volume 2, appendix N), in ITRF: with
    // its relative velocity taken for an inertial one, a = 6252.4 km and e = 0.112, for 6974.6 km and 0.0033
    private StateVector Icon(Frames.Frame frame) => new(
        new Vector3(-5771809.181165332, 3716587.497753967, 1098406.950424937),
        new Vector3(-2995.090631353614, -5615.424864506517, 3227.036277207582), _earth,
        new TimeSystem.Time(2022, 3, 13, 18, 14, 20, 971, scale: TimeScale.UTC), frame);

    private static double Apart(double a, double b) => System.Math.Abs(System.Math.IEEERemainder(a - b, 2.0 * System.Math.PI));

    private static void AssertElements(KeplerianElements expected, double a, double e, double i, double node, double periapsis, double mean)
    {
        // The double state carries 1e-9 m and 1e-12 m/s; the angles in the plane are divided by e = 0.003
        Assert.Equal(expected.SemiMajorAxis(), a, 1e-5);
        Assert.Equal(expected.Eccentricity(), e, 1e-12);
        Assert.Equal(expected.Inclination(), i, 1e-12);
        Assert.True(Apart(expected.AscendingNode(), node) < 1e-12);
        Assert.True(Apart(expected.ArgumentOfPeriapsis(), periapsis) < 1e-9);
        Assert.True(Apart(expected.MeanAnomaly(), mean) < 1e-9);
    }

    [Theory]
    [Trait("Category", "Validation")] // sxform_c of CspiceDirect: the Linux build exports it
    [InlineData("ITRF93")]
    [InlineData("IAU_EARTH")]
    public void Elements_OfAStateInARotatingFrame_AreThoseOfCspiceInJ2000(string frame)
    {
        // Arrange: the state to J2000 by sxform_c, its elements by oscltx_c
        var state = Icon(new Frames.Frame(frame));
        var x = Body.CspiceDirect.Sxform(frame, "J2000", state.Epoch.ToTdb().TimeSpanFromJ2000().TotalSeconds);
        double[] given = [state.Position.X, state.Position.Y, state.Position.Z, state.Velocity.X, state.Velocity.Y, state.Velocity.Z];
        var inertial = new double[6];
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                inertial[i] += x[6 * i + j] * given[j];
            }
        }

        var expected = SpiceApi.Instance.ConvertStateVectorToConicOrbitalElement(new StateVector(
            new Vector3(inertial[0], inertial[1], inertial[2]), new Vector3(inertial[3], inertial[4], inertial[5]), _earth, state.Epoch,
            Frames.Frame.ICRF));

        // Act
        var elements = state.ToKeplerianElements();
        var equinoctial = state.ToEquinoctial();

        // Assert
        Assert.Equal(6_974_597.0, expected.SemiMajorAxis(), 1e3); // the orbit of ICON, 575 to 625 km high
        Assert.Equal(Frames.Frame.ICRF, elements.Frame);
        Assert.Equal(Frames.Frame.ICRF, equinoctial.Frame);
        AssertElements(expected, elements.SemiMajorAxis(), elements.Eccentricity(), elements.Inclination(), elements.AscendingNode(),
            elements.ArgumentOfPeriapsis(), elements.MeanAnomaly());
        AssertElements(expected, state.SemiMajorAxis(), state.Eccentricity(), state.Inclination(), state.AscendingNode(),
            state.ArgumentOfPeriapsis(), state.MeanAnomaly());
        AssertElements(expected, equinoctial.SemiMajorAxis(), equinoctial.Eccentricity(), equinoctial.Inclination(), equinoctial.AscendingNode(),
            equinoctial.ArgumentOfPeriapsis(), equinoctial.MeanAnomaly());

        // The conic they describe is the trajectory: its state is the state given (1200 m/s apart before)
        var back = elements.ToStateVector().ToFrame(state.Frame);
        Assert.True((back.Position - state.Position).Magnitude() < 1e-4);
        Assert.True((back.Velocity - state.Velocity).Magnitude() < 1e-7);
    }

    [Fact]
    public void Members_OfAStateInARotatingFrame_AreThoseOfTheInertialState_TheVectorsOnItsOwnAxes()
    {
        // Arrange
        var state = Icon(Frames.Frame.ITRF93);
        var inertial = state.ToFrame(Frames.Frame.ICRF);
        var toIcrf = state.Frame.ToFrame(Frames.Frame.ICRF, state.Epoch).Rotation;

        // Assert: the numbers
        void Same(Func<StateVector, double> member) => Assert.Equal(1.0, member(state) / member(inertial), 1e-11);
        Same(s => s.SpecificOrbitalEnergy());
        Same(s => s.Period().TotalSeconds);
        Same(s => s.MeanMotion());
        Same(s => s.PerigeeRadius());
        Same(s => s.SemiLatusRectum());
        Same(s => s.PerigeeVelocity());
        Same(s => s.ApogeeVelocity());
        Same(s => s.TrueAnomaly());
        Same(s => s.EccentricAnomaly());
        Same(s => s.TrueLongitude());
        Same(s => s.MeanLongitude());
        Same(s => s.TrueAnomaly(s.Epoch.AddSeconds(600.0)));

        // The vectors, turned to the axes of the ICRF
        void SameVector(Func<StateVector, Vector3> member)
        {
            var expected = member(inertial);
            var actual = member(state).Rotate(toIcrf);
            Assert.True((actual - expected).Magnitude() < 1e-11 * System.Math.Max(1.0, expected.Magnitude() / state.Eccentricity()),
                $"{(actual - expected).Magnitude():E3} of {expected.Magnitude():E3}");
        }

        SameVector(s => s.SpecificAngularMomentum());
        SameVector(s => s.EccentricityVector());
        SameVector(s => s.AscendingNodeVector());
        SameVector(s => s.DescendingNodeVector());
        SameVector(s => s.PerigeeVector());
        SameVector(s => s.ApogeeVector());

        // The dates
        Assert.True((state.EpochAtMeanAnomaly(1.0) - inertial.EpochAtMeanAnomaly(1.0)).Duration() < TimeSpan.FromMicroseconds(1));
        Assert.True((state.TimeToRadius(6_975_000.0) - inertial.TimeToRadius(6_975_000.0)).Duration() < TimeSpan.FromMicroseconds(10));
    }

    [Fact]
    public void Elements_OfASatelliteAtRestInTheRotatingFrame_AreThoseOfItsCircularOrbit()
    {
        // Arrange: at rest above the equator in TIRS, which turns at a constant rate about its z axis: a circular orbit of that
        // rate at the radius (GM / ω²)^(1/3). Its velocity there is zero, so it had no orbit plane before #1131
        const double rate = 7.292115146706979e-5; // the rate of the Earth rotation angle, IAU 2000 (1.00273781191135448 rev/day)
        double radius = System.Math.Cbrt(_earth.GM / (rate * rate));
        var (sin, cos) = System.Math.SinCos(0.4);
        var epoch = new TimeSystem.Time(2026, 3, 1, 12, 0, 0, scale: TimeScale.UTC);
        var state = new StateVector(new Vector3(radius * cos, radius * sin, 0.0), Vector3.Zero, _earth, epoch, Frames.Frame.TIRS);

        // Assert
        Assert.Equal(radius, state.SemiMajorAxis(), radius * 1e-8);
        Assert.True(state.Eccentricity() < 1e-8);
        Assert.Equal(2.0 * System.Math.PI / rate, state.Period().TotalSeconds, 1e-3);
        Assert.True(state.SpecificAngularMomentum().Z > 0.999999999 * state.SpecificAngularMomentum().Magnitude());

        // The equator of date is inclined on that of the ICRF by the precession since 2000, 20.04" a year
        Assert.Equal(26.16 * 20.04 / 3600.0, state.Inclination() * Astrodynamics.Constants.Rad2Deg, 0.005);
    }

    [Fact]
    public void AtEpoch_OfAStateInARotatingFrame_IsTheMotionOfCspice()
    {
        // Arrange: prop2b_c from the state in ICRF; the seconds of a TT epoch, those of the two-body motion about the Earth
        var message = Icon(Frames.Frame.ITRF93);
        var epoch = message.Epoch.ToTT();
        var state = new StateVector(message.Position, message.Velocity, _earth, epoch, message.Frame);
        var expected = SpiceApi.Instance.Propagate2Bodies(state.ToFrame(Frames.Frame.ICRF), TimeSpan.FromSeconds(600.0));

        // Act
        var moved = state.AtEpoch(epoch.AddSeconds(600.0));
        var elements = state.ToKeplerianElements(epoch.AddSeconds(600.0));

        // Assert
        Assert.Equal(Frames.Frame.ICRF, moved.Frame);
        Assert.Equal(Frames.Frame.ICRF, elements.Frame);
        Assert.True((moved.ToStateVector().Position - expected.Position).Magnitude() < 1e-3);
        Assert.True((elements.ToStateVector().Position - expected.Position).Magnitude() < 1e-3);
    }

    [Theory]
    [InlineData("ECLIPJ2000")]
    [InlineData("TEME")]
    public void Elements_OfAStateInAnInertialFrame_StayInThatFrame(string frame)
    {
        // Arrange: the same state read on the axes of an inertial frame; oscltx_c knows the numbers only
        var state = Icon(new Frames.Frame(frame));
        var expected = SpiceApi.Instance.ConvertStateVectorToConicOrbitalElement(Icon(Frames.Frame.ICRF));

        // Act
        var elements = state.ToKeplerianElements();

        // Assert
        Assert.Equal(state.Frame, elements.Frame);
        Assert.Equal(expected.SemiMajorAxis(), elements.SemiMajorAxis(), 1e-5);
        Assert.Equal(expected.Inclination(), elements.Inclination(), 1e-12);
        Assert.Equal(expected.AscendingNode(), elements.AscendingNode(), 1e-12);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ToOpm_OfAStateInARotatingFrame_WritesElementsOnInertialAxesOnly(bool icrfAsked)
    {
        // Arrange
        var state = Icon(Frames.Frame.ITRF93);
        var spacecraft = new Spacecraft(-1131, "ICON", 280.0, state, cosparId: "2019-068A");

        // Act: the message keeps the frame of the orbit unless the axes of the ICRF are asked
        var opm = spacecraft.ToOpm(options: icrfAsked ? new OpmExportOptions { ReferenceFrame = CcsdsReferenceFrame.GCRF } : null);

        // Assert: REF_FRAME is the only frame the message names for the elements, and no conic describes the motion
        // in a rotating one
        Assert.Equal(icrfAsked ? "GCRF" : "ITRF93", opm.Metadata.ReferenceFrame);
        Assert.Equal(icrfAsked, opm.Data.HasKeplerianElements);
        if (icrfAsked)
        {
            Assert.Equal(state.SemiMajorAxis() / 1000.0, opm.Data.KeplerianElements!.SemiMajorAxis, 1e-6);
        }
    }
}
