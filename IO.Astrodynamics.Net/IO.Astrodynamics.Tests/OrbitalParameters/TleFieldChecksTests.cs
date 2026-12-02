// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.OrbitalParameters;
using Xunit;
using CelestialBody = IO.Astrodynamics.Body.CelestialBody;

namespace IO.Astrodynamics.Tests.OrbitalParameters;

/// <summary>
/// The fields of a TLE besides its elements checked under their own names before any line is written or any fit runs
/// (#843): B* and n̈/6 finite and below 1e9 in magnitude once rounded to their five digits and one-digit exponent, ṅ/2
/// finite and below 1 in magnitude once rounded to its eight decimals, the classification a member of
/// <see cref="TleClassification"/>; and the eccentricity of the mean elements below 1 (#844, as <see cref="Omm.ToTle"/>
/// since #759).
/// </summary>
public class TleFieldChecksTests
{
    private static readonly TimeSystem.Time Epoch = new(2021, 1, 20, 12, 50, 14, TimeSystem.TimeScale.UTC);

    private static readonly string[] IssLines =
    [
        "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
        "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703"
    ];

    public TleFieldChecksTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private static CelestialBody EarthAtEpoch => new(399, Frames.Frame.ECLIPJ2000, Epoch);

    private static KeplerianElements MeanElements(double semiMajorAxis = 6_796_882.0, double eccentricity = 0.0000493) =>
        new(semiMajorAxis, eccentricity, 51.6423 * IO.Astrodynamics.Constants.Deg2Rad, 353.0312 * IO.Astrodynamics.Constants.Deg2Rad,
            320.8755 * IO.Astrodynamics.Constants.Deg2Rad, 39.2360 * IO.Astrodynamics.Constants.Deg2Rad, EarthAtEpoch, Epoch,
            Frames.Frame.TEME, elementsType: OrbitalElementsType.Mean);

    private static Tle Create(TleClassification classification = TleClassification.Unclassified, double bStar = 0.0001,
        double meanMotionDot = 0.0, double meanMotionDDot = 0.0) =>
        Tle.Create(MeanElements(), "ISS", 25544, "98067A", 2570, classification, bStar, meanMotionDot, meanMotionDDot);

    #region #843, B* and n̈/6

    public static TheoryData<double> ExponentValuesTheFieldCannotHold => new()
    {
        double.NaN, double.PositiveInfinity, double.NegativeInfinity, 1e9, -1e9, 999_996_000.0, -999_996_000.0, 1e300
    };

    [Theory]
    [MemberData(nameof(ExponentValuesTheFieldCannotHold))]
    public void Create_BStarTheFieldCannotHold_ThrowsNamingBStar(double bStar)
    {
        // Before #843: ArgumentOutOfRangeException naming "value" (NaN, 1e9), IndexOutOfRangeException for an infinity
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => Create(bStar: bStar));
        Assert.Equal("bStar", e.ParamName);
    }

    [Theory]
    [MemberData(nameof(ExponentValuesTheFieldCannotHold))]
    public void Create_MeanMotionDDotTheFieldCannotHold_ThrowsNamingMeanMotionDDot(double meanMotionDDot)
    {
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => Create(meanMotionDDot: meanMotionDDot));
        Assert.Equal("meanMotionDDot", e.ParamName);
    }

    [Theory]
    [InlineData(999_994_000.0, " 99999+9")]
    [InlineData(-999_994_000.0, "-99999+9")]
    [InlineData(0.0001027, " 10270-3")]
    [InlineData(4e-11, " 00000-0")]
    public void Create_BStarAndMeanMotionDDotTheFieldHolds_AreWritten(double value, string field)
    {
        var tle = Create(bStar: value, meanMotionDDot: value);
        Assert.Equal(field, tle.Line1.Substring(44, 8));
        Assert.Equal(field, tle.Line1.Substring(53, 8));
    }

    #endregion

    #region #843, ṅ/2

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(1.5)]
    [InlineData(1.0)]
    [InlineData(-1.0)]
    [InlineData(0.999999995)]
    [InlineData(-0.999999995)]
    [InlineData(1e300)]
    public void Create_MeanMotionDotTheFieldCannotHold_ThrowsNamingMeanMotionDot(double meanMotionDot)
    {
        // Before #843: the line parser's ArgumentException naming line1 (NaN; a line of 70 characters for 1.5)
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => Create(meanMotionDot: meanMotionDot));
        Assert.Equal("meanMotionDot", e.ParamName);
    }

    [Theory]
    [InlineData(0.99999999, " .99999999")]
    [InlineData(-0.99999999, "-.99999999")]
    [InlineData(0.00016717, " .00016717")]
    [InlineData(-4e-9, " .00000000")]
    public void Create_MeanMotionDotTheFieldHolds_IsWritten(double meanMotionDot, string field)
    {
        Assert.Equal(field, Create(meanMotionDot: meanMotionDot).Line1.Substring(33, 10));
    }

    #endregion

    #region #843, the classification

    [Theory]
    [InlineData(0)]
    [InlineData(99)]
    [InlineData((byte)'u')]
    [InlineData((byte)'X')]
    public void Create_UndefinedClassification_ThrowsNamingClassification(byte value)
    {
        // Before #843: the line parser's ArgumentException naming line1, "Invalid classification (U, C or S)"
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => Create(classification: (TleClassification)value));
        Assert.Equal("classification", e.ParamName);
    }

    [Theory]
    [InlineData(TleClassification.Unclassified, 'U')]
    [InlineData(TleClassification.Classified, 'C')]
    [InlineData(TleClassification.Secret, 'S')]
    public void Create_DefinedClassification_IsWritten(TleClassification classification, char column8)
    {
        Assert.Equal(column8, Create(classification: classification).Line1[7]);
    }

    #endregion

    #region #843, the options of the fit

    [Theory]
    [MemberData(nameof(ExponentValuesTheFieldCannotHold))]
    public void TleFitOptions_BStarTheFieldCannotHold_ThrowsAtInit(double bStar)
    {
        // Before #843: ToTle ran its fit and threw "TLE conversion ... failed after 15 iterations"
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => new TleFitOptions { BStar = bStar });
        Assert.Equal(nameof(TleFitOptions.BStar), e.ParamName);
    }

    [Theory]
    [MemberData(nameof(ExponentValuesTheFieldCannotHold))]
    public void TleFitOptions_MeanMotionDDotTheFieldCannotHold_ThrowsAtInit(double meanMotionDDot)
    {
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => new TleFitOptions { MeanMotionDDot = meanMotionDDot });
        Assert.Equal(nameof(TleFitOptions.MeanMotionDDot), e.ParamName);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(1.5)]
    [InlineData(-0.999999995)]
    public void TleFitOptions_MeanMotionDotTheFieldCannotHold_ThrowsAtInit(double meanMotionDot)
    {
        // Before #843: ToTle threw the line parser's ArgumentException naming line1 after the whole fit
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => new TleFitOptions { MeanMotionDot = meanMotionDot });
        Assert.Equal(nameof(TleFitOptions.MeanMotionDot), e.ParamName);
    }

    [Fact]
    public void TleFitOptions_UndefinedClassification_ThrowsAtInit()
    {
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => new TleFitOptions { Classification = (TleClassification)99 });
        Assert.Equal(nameof(TleFitOptions.Classification), e.ParamName);
    }

    [Fact]
    public void TleFitOptions_ValuesTheFieldsHold_AreWrittenByTheFit()
    {
        var state = new Tle("ISS", IssLines[0], IssLines[1]).ToOsculating();
        var options = new TleFitOptions
        {
            Classification = TleClassification.Secret, BStar = 0.0005, MeanMotionDot = -0.99999999,
            MeanMotionDDot = 999_994_000.0
        };

        var tle = state.ToTle("ISS", 25544, "98067A", options);

        Assert.Equal('S', tle.Line1[7]);
        Assert.Equal("-.99999999", tle.Line1.Substring(33, 10));
        Assert.Equal(" 99999+9", tle.Line1.Substring(44, 8));
        Assert.Equal(" 50000-3", tle.Line1.Substring(53, 8));
    }

    [Fact]
    public void Fit_BStarTheFieldCannotHold_ThrowsNamingBStar_NotANonConvergence()
    {
        // The fit itself checks the drag term before its first iteration, whose catch turned the field's exception into
        // "TLE conversion ... failed after N iterations" (#843)
        var state = new Tle("ISS", IssLines[0], IssLines[1]).ToOsculating();
        var e = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new MeanElementsConverter().Convert(state, 25544, "ISS", "98067A", 0, double.NaN, 15));
        Assert.Equal("bStar", e.ParamName);
    }

    #endregion

    #region #843, Omm.ToTle names the keyword

    private static Omm IssOmm(double bStar = 0.0001027, double meanMotionDot = 0.00016717, double meanMotionDDot = 0.0) =>
        Omm.CreateForTle("ISS", "1998-067A", new DateTime(2021, 1, 20, 12, 50, 14), 15.49309423, 0.0000493, 51.6423, 353.0312,
            320.8755, 39.2360, bStar, meanMotionDot, meanMotionDDot, noradCatalogId: 25544, revolutionNumber: 2570);

    [Theory]
    [InlineData(1e10, 0.0, 0.0, "BSTAR")]
    [InlineData(0.0001, 1.5, 0.0, "MEAN_MOTION_DOT")]
    [InlineData(0.0001, 0.0, -1e10, "MEAN_MOTION_DDOT")]
    public void OmmToTle_ValueItsTleFieldCannotHold_ThrowsNamingTheKeyword(double bStar, double meanMotionDot, double meanMotionDDot,
        string keyword)
    {
        // Omm.ToTle reports a value its TLE field cannot hold as InvalidOperationException naming the keyword, as it does
        // MEAN_MOTION (#729) and ECCENTRICITY (#759); before #843, the exception of Tle.Create naming value or line1
        var omm = IssOmm(bStar, meanMotionDot, meanMotionDDot);
        var e = Assert.Throws<InvalidOperationException>(() => omm.ToTle());
        Assert.StartsWith(keyword + " ", e.Message);
    }

    #endregion

    #region #844, a mean hyperbola

    [Theory]
    [InlineData(-2.0e7, 1.2)]
    [InlineData(-1.0e7, 3.0)]
    public void Create_MeanHyperbola_ThrowsNamingMeanElements(double semiMajorAxis, double eccentricity)
    {
        // Before #844 the eccentricity was clamped to 0.9999999 with no exception: a TLE of another orbit
        var e = Assert.Throws<ArgumentException>(() =>
            Tle.Create(MeanElements(semiMajorAxis, eccentricity), "HYP", 12345, "20001A", 10));
        Assert.Equal("meanElements", e.ParamName);
        Assert.IsNotType<ArgumentOutOfRangeException>(e);
    }

    [Fact]
    public void Create_MeanEquinoctialHyperbola_ThrowsNamingMeanElements()
    {
        // P = a (1 − e²) > 0 for a hyperbola, e = |(f, g)| = 1.5
        var elements = new EquinoctialElements(1.25e7, 1.5, 0.0, 0.1, 0.1, 0.3, EarthAtEpoch, Epoch, Frames.Frame.TEME,
            elementsType: OrbitalElementsType.Mean);
        var e = Assert.Throws<ArgumentException>(() => Tle.Create(elements, "HYP", 12345, "20001A", 10));
        Assert.Equal("meanElements", e.ParamName);
    }

    [Theory]
    [InlineData(0.999998, "9999980")]
    [InlineData(0.12345678, "1234568")]
    [InlineData(0.0, "0000000")]
    public void Create_EccentricityBelowOne_IsRoundedToItsField(double eccentricity, string field)
    {
        // #602: an e below 1 is written as the nearest value its seven digits hold
        var tle = Tle.Create(MeanElements(4.0e8, eccentricity), "ECC", 12345, "20001A", 10);
        Assert.Equal(field, tle.Line2.Substring(26, 7));
    }

    #endregion
}
