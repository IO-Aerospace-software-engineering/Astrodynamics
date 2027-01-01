// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using System.Reflection;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.CCSDS;

/// <summary>
/// <c>Omm.GetEpoch</c>, <c>Opm.GetEpoch</c> and <c>Omm.ToMeanElements</c> (R22 of #668, lot L7): the epoch of a message in
/// its <c>TIME_SYSTEM</c>, and its mean elements in SI units about the centre <c>CENTER_NAME</c> names, in its
/// <c>REF_FRAME</c>, bit for bit the internal <c>KeplerianElements.FromOMM</c> (public before 11.0.0) on the same values.
/// </summary>
public class OmmMeanElementsAndEpochTests
{
    public OmmMeanElementsAndEpochTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private static readonly DateTime Epoch = new(2024, 1, 15, 12, 0, 0, DateTimeKind.Utc);

    // Bounds of #845's edge test from the rounding of the arithmetic, not a noise record: q = ∛(μ/n²) (1 − e), a cube root
    // and three products, within 8 ε relative as #759's semi-major axis; ν the last atan of the true anomaly near π, within
    // 4 ulps of π. Measured on Linux x64: 0.23 ε and 1.4e-16 rad (0.31 ulp of π), the doubles nearest the reference
    private const double PerigeeRadiusBound = 8.0 * 2.220446049250313e-16;
    private const double TrueAnomalyBound = 4.0 * 4.440892098500626e-16;

    private static Omm OmmWith(string centerName, string referenceFrame, string timeSystem, MeanElements elements) =>
        new(CcsdsHeader.CreateDefault(), new OmmMetadata("SAT", "2024-001A", centerName, referenceFrame, timeSystem, "SGP4"),
            new OmmData(elements));

    private static MeanElements WithMeanMotion() => MeanElements.CreateWithMeanMotion(Epoch, 15.5, 0.0007, 51.64, 120.0, 80.0, 30.0);

    [Fact]
    public void GetEpoch_IsTheEpochInItsTimeSystem()
    {
        // iss.omm: EPOCH 2026-01-13T05:00:55.752768 under TIME_SYSTEM UTC
        var iss = Omm.Load(NdmDocuments.IssOmmPath);
        LabelAssert.Equal(new IO.Astrodynamics.TimeSystem.Time(new DateTime(2026, 1, 13, 5, 0, 55).AddTicks(7527680), TimeScale.UTC), iss.GetEpoch());

        foreach (var (system, scale) in new[] { ("TDB", TimeScale.TDB), ("TT", TimeScale.TT), ("TAI", TimeScale.TAI), ("GPS", TimeScale.GPS) })
        {
            var expected = new IO.Astrodynamics.TimeSystem.Time(DateTime.SpecifyKind(Epoch, DateTimeKind.Unspecified), scale);
            LabelAssert.Equal(expected, OmmWith("EARTH", "TEME", system, WithMeanMotion()).GetEpoch());
            var opm = Opm.CreateMinimal("SAT", "2024-001A", "EARTH", "ICRF", system,
                new OpmStateVector(Epoch, 6778.137, 0.0, 0.0, 0.0, 7.5, 0.0));
            LabelAssert.Equal(expected, opm.GetEpoch());
        }
    }

    [Fact]
    public void GetEpoch_TimeSystemTimeLacks_Throws()
    {
        // UT1 loads (a warning of the validator) but no Time holds it
        Assert.Throws<InvalidOperationException>(() => OmmWith("EARTH", "TEME", "UT1", WithMeanMotion()).GetEpoch());
        var opm = Opm.CreateMinimal("SAT", "2024-001A", "EARTH", "ICRF", "UT1", new OpmStateVector(Epoch, 6778.137, 0.0, 0.0, 0.0, 7.5, 0.0));
        Assert.Throws<InvalidOperationException>(() => opm.GetEpoch());
    }

    [Fact]
    public void ToMeanElements_MeanMotion_IsFromOmmBitForBit()
    {
        var iss = Omm.Load(NdmDocuments.IssOmmPath);
        var epoch = iss.GetEpoch();
        var m = iss.Data.MeanElements;
        var expected = KeplerianElements.FromOMM(m.MeanMotion!.Value, m.Eccentricity, m.Inclination,
            m.RightAscensionOfAscendingNode, m.ArgumentOfPericenter, m.MeanAnomaly,
            new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, epoch), epoch, Frames.Frame.TEME);

        var actual = iss.ToMeanElements();

        Assert.Equal(OrbitalElementsType.Mean, actual.ElementsType);
        Assert.Equal(expected, actual);
        Assert.Equal(399, actual.Observer.NaifId);
        Assert.Equal(Frames.Frame.TEME, actual.Frame);
        Assert.Equal(expected.MeanMotion(), actual.MeanMotion());
        Assert.Equal(expected.SemiMajorAxis(), actual.SemiMajorAxis());
        LabelAssert.Equal(epoch, actual.Epoch);
    }

    [Fact]
    public void ToMeanElements_SemiMajorAxis_IsInSiUnits()
    {
        var omm = OmmWith("EARTH", "ICRF", "TDB", MeanElements.CreateWithSemiMajorAxis(Epoch, 6778.137, 0.0007, 51.64, 120.0, 80.0, 30.0));
        var epoch = omm.GetEpoch();

        var actual = omm.ToMeanElements();

        var d = IO.Astrodynamics.Constants.Deg2Rad;
        var expected = new KeplerianElements(6778137.0, 0.0007, 51.64 * d, 120.0 * d, 80.0 * d, 30.0 * d,
            new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, epoch), epoch, Frames.Frame.ICRF, OrbitalElementsType.Mean);
        Assert.Equal(expected, actual);
        Assert.Equal(6778137.0, actual.SemiMajorAxis());
    }

    [Fact]
    public void ToMeanElements_TheCentreCenterNameNames()
    {
        // The rules of Opm.ToStateVector (#679): the centre CENTER_NAME names, a contradicting observer and an unknown name
        // without an observer throwing ArgumentException (observer)
        var moon = OmmWith("MOON", "ICRF", "UTC", WithMeanMotion());
        Assert.Equal(301, moon.ToMeanElements().Observer.NaifId);
        var ssb = OmmWith("SOLAR SYSTEM BARYCENTER", "ICRF", "UTC", WithMeanMotion());
        Assert.Equal(0, ssb.ToMeanElements().Observer.NaifId);

        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        Assert.Equal("observer", Assert.Throws<ArgumentException>(() => moon.ToMeanElements(earth)).ParamName);
        var unknown = OmmWith("NOT A BODY", "ICRF", "UTC", WithMeanMotion());
        Assert.Equal("observer", Assert.Throws<ArgumentException>(() => unknown.ToMeanElements()).ParamName);
        Assert.Same(earth, unknown.ToMeanElements(earth).Observer);
    }

    // A mean motion defines an ellipse (n = √(μ/a³) needs a > 0, and a > 0 gives a conic only for e < 1): from MEAN_MOTION an
    // ECCENTRICITY of 1 or more is refused by FromOMM (#759: before, mean elements of a = ∛(μ/n²) > 0 and e ≥ 1), as the
    // SEMI_MAJOR_AXIS form, whose axis the data model holds above 0 (#708), is refused by the constructor's a (1 − e) > 0
    // (#738)
    [Theory]
    [InlineData(1.0)]
    [InlineData(1.0000000000000002)]
    [InlineData(1.2)]
    public void ToMeanElements_MeanMotionWithAnEccentricityOfOneOrMore_ThrowsNamingEccentricity(double eccentricity)
    {
        var omm = OmmWith("EARTH", "TEME", "UTC", MeanElements.CreateWithMeanMotion(Epoch, 15.5, eccentricity, 51.64, 120.0, 80.0, 30.0));

        Assert.Equal("eccentricity", Assert.Throws<ArgumentOutOfRangeException>(() => omm.ToMeanElements()).ParamName);

        var bySemiMajorAxis = OmmWith("EARTH", "ICRF", "UTC",
            MeanElements.CreateWithSemiMajorAxis(Epoch, 20000.0, 1.2, 51.64, 120.0, 80.0, 30.0));
        Assert.Equal("semiMajorAxis", Assert.Throws<ArgumentException>(() => bySemiMajorAxis.ToMeanElements()).ParamName);
    }

    #region #845, the near-parabolic band

    private static Omm WithMeanMotionAndEccentricity(double eccentricity) =>
        new(CcsdsHeader.CreateDefault(), new OmmMetadata("SAT", "2024-001A", "EARTH", "TEME", "UTC", "SGP4"),
            new OmmData(MeanElements.CreateWithMeanMotion(Epoch, 15.5, eccentricity, 51.64, 120.0, 80.0, 30.0),
                tleParameters: new TleParameters(bStar: 1e-4, meanMotionDot: 0.0, meanMotionDDot: 0.0, noradCatalogId: 25544,
                    elementSetNumber: 999, revolutionNumberAtEpoch: 10)));

    // Within 1e-6 of e = 1 the library defines an orbit by its perigee radius and reads its mean anomaly as Barker's (#368,
    // #459), which a mean motion and the mean anomaly of a theory do not give. Before #845, ToMeanElements returned elements
    // whose true anomaly read M = 30° as Barker's, 51.79°, where Kepler's equation of the message's theory gives 179.94° at
    // e = 0.9999995 (tools/near_parabolic_mean_elements/reference.py), and whose PerigeeRadius() threw. The band below 1 is
    // refused with the exception of the SEMI_MAJOR_AXIS form, ArgumentException (eccentricity), not #759's
    // ArgumentOutOfRangeException, which an e of 1 or more keeps
    public static TheoryData<double> EccentricitiesOfTheBandBelowOne =>
        [0.9999995, 0.9999999, 0.9999999999999999, System.Math.BitIncrement(1.0 - 1E-06)];

    [Theory]
    [MemberData(nameof(EccentricitiesOfTheBandBelowOne))]
    public void ToMeanElements_MeanMotionInTheNearParabolicBand_ThrowsNamingEccentricity(double eccentricity)
    {
        var exception = Assert.Throws<ArgumentException>(() => WithMeanMotionAndEccentricity(eccentricity).ToMeanElements());

        Assert.Equal("eccentricity", exception.ParamName);
        Assert.StartsWith($"ECCENTRICITY {eccentricity.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} is within 1e-6 of 1",
            exception.Message);
    }

    [Theory]
    [InlineData(0.9999995)]
    [InlineData(1.0)]
    [InlineData(1.0000005)]
    public void ToMeanElements_SemiMajorAxisInTheNearParabolicBand_ThrowsTheSameException(double eccentricity)
    {
        // The band on both sides of 1, refused before by the constructor with the same parameter and a message that pointed
        // to KeplerianElements.Parabolic, a factory of osculating elements
        var omm = OmmWith("EARTH", "ICRF", "UTC", MeanElements.CreateWithSemiMajorAxis(Epoch, 6778.137, eccentricity, 51.64, 120.0, 80.0, 30.0));

        var exception = Assert.Throws<ArgumentException>(() => omm.ToMeanElements());

        Assert.Equal("eccentricity", exception.ParamName);
        Assert.StartsWith($"ECCENTRICITY {eccentricity.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} is within 1e-6 of 1",
            exception.Message);
        Assert.DoesNotContain("Parabolic", exception.Message);
    }

    [Fact]
    public void ToMeanElements_SemiMajorAxisAtTheEdgeOfTheBand_IsAccepted()
    {
        // e = 1 − 1e-6 (the double 0.99999899999999997) is outside the band, |e − 1| = 1.0000000000287557e-6, on this form too
        var omm = OmmWith("EARTH", "ICRF", "UTC", MeanElements.CreateWithSemiMajorAxis(Epoch, 6778.137, 1.0 - 1E-06, 51.64, 120.0, 80.0, 30.0));

        var elements = omm.ToMeanElements();

        Assert.False(elements.IsParabolic());
        Assert.Equal(6778137.0, elements.SemiMajorAxis());
    }

    [Fact]
    public void ToMeanElements_MeanMotionAtTheEdgeOfTheBand_IsTheEllipseOfKeplersEquation()
    {
        // e = 1 − 1e-6, the double 0.99999899999999997 (1 − e = 1.0000000000287557e-6), is elliptical for the library
        // (IsElliptical) and accepted. Reference: tools/near_parabolic_mean_elements/reference.py at that double, 50 digits,
        // the GM of a geocentric orbit: q = a (1 − e) = 6.7948630677076888814 m, and the true anomaly of Kepler's equation at M = 30°,
        // 3.1401083279070511055 rad, the reading of the message's theory (the band's Barker reading gives 51.79°)
        var elements = WithMeanMotionAndEccentricity(1.0 - 1E-06).ToMeanElements();

        Assert.False(elements.IsParabolic());
        Assert.True(elements.IsElliptical());
        Assert.True(System.Math.Abs(elements.PerigeeRadius() - 6.7948630677076888814) <= PerigeeRadiusBound * 6.7948630677076888814,
            $"q = {elements.PerigeeRadius():R}");
        Assert.True(System.Math.Abs(elements.TrueAnomaly() - 3.1401083279070511055) <= TrueAnomalyBound,
            $"ν = {elements.TrueAnomaly():R}");
    }

    [Fact]
    public void ToTle_InTheNearParabolicBand_StillWritesTheMessage()
    {
        // FromOMM keeps the band, so that the TLE holds the message's numbers, its eccentricity rounded to its field; SGP4
        // refuses it (CSPICE's evsgp4_c "TLE elements suborbital" here, Vallado's sgp4init too)
        var tle = WithMeanMotionAndEccentricity(0.9999995).ToTle();

        Assert.Equal("9999995", tle.Line2.Substring(26, 7));
        Assert.Equal("15.50000000", tle.Line2.Substring(52, 11));
    }

    #endregion

    // FromOMM, whose angles are degrees and mean motion rev/day, is internal; the bool constructor of MeanElements is removed
    [Fact]
    public void FromOmmAndTheMeanMotionConstructor_AreNotPublic()
    {
        Assert.Null(typeof(KeplerianElements).GetMethod("FromOMM", BindingFlags.Public | BindingFlags.Static));
        Assert.DoesNotContain(typeof(MeanElements).GetConstructors(), c => c.GetParameters().Any(p => p.ParameterType == typeof(bool)));
    }
}
