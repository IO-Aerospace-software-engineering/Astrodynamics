// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.OrbitalParameters;
using Xunit;
using Xunit.Abstractions;
using CelestialBody = IO.Astrodynamics.Body.CelestialBody;

namespace IO.Astrodynamics.Tests.OrbitalParameters;

/// <summary>
/// The fields of a TLE besides its elements checked under their own names before any line is written or any fit runs
/// (#843): B* and n̈/6 finite and below 1e9 in magnitude once rounded to their five digits and one-digit exponent, ṅ/2
/// finite and below 1 in magnitude once rounded to its eight decimals, the classification a member of
/// <see cref="TleClassification"/>; and the eccentricity of the mean elements below 1 (#844, as <see cref="Omm.ToTle"/>
/// since #759); the epoch field within the years 1957 to 2056 and the mean motion field below 100 rev/day (#880, decided
/// by S. Guillet, 2026-12-05).
/// </summary>
public class TleFieldChecksTests
{
    private readonly ITestOutputHelper _output;

    private static readonly TimeSystem.Time Epoch = new(2021, 1, 20, 12, 50, 14, TimeSystem.TimeScale.UTC);

    private static readonly string[] IssLines =
    [
        "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
        "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703"
    ];

    public TleFieldChecksTests(ITestOutputHelper output)
    {
        _output = output;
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

    #region #880, the epoch field

    // A UTC instant of a whole second plus a number of ticks, so that ToUtc() shifts no tick
    private static TimeSystem.Time Utc(int year, int month, int day, int hour, int minute, int second, long ticks = 0) =>
        new(new DateTime(year, month, day, hour, minute, second, DateTimeKind.Utc).AddTicks(ticks), TimeSystem.TimeScale.UTC);

    private static KeplerianElements MeanElementsAt(TimeSystem.Time epoch) =>
        new(6_796_882.0, 0.0000493, 51.6423 * IO.Astrodynamics.Constants.Deg2Rad, 353.0312 * IO.Astrodynamics.Constants.Deg2Rad,
            320.8755 * IO.Astrodynamics.Constants.Deg2Rad, 39.2360 * IO.Astrodynamics.Constants.Deg2Rad, EarthAtEpoch, epoch,
            Frames.Frame.TEME, elementsType: OrbitalElementsType.Mean);

    public static TheoryData<TimeSystem.Time> EpochsTheFieldCannotHold => new()
    {
        // The carry of #600 is at a time of day of 86400 s − 432 µs or more (the 1e-8 day is 864 µs, 8640 ticks): from
        // 2056-12-31T23:59:59.9995680Z the field rounds to 57001.00000000, which reads 1957-01-01
        Utc(2056, 12, 31, 23, 59, 59, 9_995_680),
        Utc(2057, 1, 1, 0, 0, 0),
        Utc(2060, 1, 1, 0, 0, 0),
        Utc(2099, 12, 31, 23, 59, 59, 9_995_680),
        // Up to 1956-12-31T23:59:59.9995679Z the field stays in 1956, which reads 2056
        Utc(1956, 12, 31, 23, 59, 59, 9_995_679),
        Utc(1950, 1, 1, 0, 0, 0),
        Utc(1900, 6, 1, 0, 0, 0)
    };

    [Theory]
    [MemberData(nameof(EpochsTheFieldCannotHold))]
    public void Create_EpochTheFieldCannotHold_ThrowsNamingMeanElements(TimeSystem.Time epoch)
    {
        // Before #880 the two-digit year was written as it was, and read back a century off: 2060-01-01 as 1960-01-01
        var e = Assert.Throws<ArgumentException>(() => Tle.Create(MeanElementsAt(epoch), "ISS", 25544, "98067A", 2570));
        Assert.Equal("meanElements", e.ParamName);
        Assert.IsNotType<ArgumentOutOfRangeException>(e);
        Assert.Contains("1957 to 2056", e.Message);
    }

    public static TheoryData<TimeSystem.Time, string, TimeSystem.Time> EpochsTheFieldHolds => new()
    {
        // The epoch given, the field, the instant the field states: the epoch to the nearest 1e-8 day (864 µs)
        { Utc(2056, 12, 31, 23, 59, 59, 9_995_679), "56366.99999999", Utc(2056, 12, 31, 23, 59, 59, 9_991_360) },
        { Utc(1956, 12, 31, 23, 59, 59, 9_995_680), "57001.00000000", Utc(1957, 1, 1, 0, 0, 0) },
        { Utc(1957, 1, 1, 0, 0, 0), "57001.00000000", Utc(1957, 1, 1, 0, 0, 0) },
        { Utc(2056, 6, 1, 0, 0, 0), "56153.00000000", Utc(2056, 6, 1, 0, 0, 0) },
        { Utc(1999, 12, 31, 12, 0, 0), "99365.50000000", Utc(1999, 12, 31, 12, 0, 0) },
        { Utc(2000, 1, 1, 0, 0, 0), "00001.00000000", Utc(2000, 1, 1, 0, 0, 0) }
    };

    [Theory]
    [MemberData(nameof(EpochsTheFieldHolds))]
    public void Create_EpochTheFieldHolds_IsWrittenAndReadBackInItsCentury(TimeSystem.Time epoch, string field,
        TimeSystem.Time stated)
    {
        var tle = Tle.Create(MeanElementsAt(epoch), "ISS", 25544, "98067A", 2570);
        Assert.Equal(field, tle.Line1.Substring(18, 14));

        // The reader (two-digit years 57 to 99 are 19xx, 00 to 56 20xx, the pivot of Vallado's twoline2rv) reads back the
        // instant the field states, in its century
        Assert.Equal(TimeSystem.TimeScale.UTC, tle.Epoch.Scale);
        Assert.Equal(stated.DateTime.Ticks, tle.Epoch.DateTime.Ticks);
    }

    [Fact]
    public void Create_EpochTheFieldHolds_IsTheEpochOfSgp4()
    {
        // SGP4's own epoch, getelm_c's (FRSTYR 1957) in ET, the independent reference: the instant the field states, in its
        // century, not a century off
        double worst = 0.0;
        foreach (var row in EpochsTheFieldHolds)
        {
            var epoch = (TimeSystem.Time)row[0];
            var stated = (TimeSystem.Time)row[2];
            var tle = Tle.Create(MeanElementsAt(epoch), "ISS", 25544, "98067A", 2570);
            double sgp4Epoch = SpiceApi.Instance.ReadTleEpoch("ISS", tle.Line1, tle.Line2);
            worst = System.Math.Max(worst, System.Math.Abs(sgp4Epoch - stated.ToTdb().TimeSpanFromJ2000().TotalSeconds));
        }

        _output.WriteLine($"MEASURE #880 getelm_c epoch minus the instant the epoch field states, worst: {worst:R} s");
        Assert.InRange(worst, 0.0, GetelmEpochTolerance);
    }

    // The getelm_c epoch against the instant the field states, s (#880): provisional, twice the worst value measured on
    // Linux x64 (4.76837158203125e-7 s, at 2056-06-01, two units of the last place of an ET of 1.8e9 s), to be confirmed
    // from the CI logs of Linux x64, Windows x64 and macOS arm64
    private const double GetelmEpochTolerance = 9.5367431640625e-7;

    [Fact]
    public void Create_TleAtTheEndsOfTheFields_IsWrittenAgainAsItIs()
    {
        // A TLE given as mean elements (its ToMeanKeplerianElements branch) at the last epoch and the largest mean motion its
        // fields hold is written again with the same lines
        string line1 = WithChecksum("1 25544U 98067A   56366.99999999  .00016717  00000-0  10270-3 0  905");
        string line2 = WithChecksum("2 25544  51.6423 353.0312 0000493 320.8755  39.2360 99.99999999 2570");
        var tle = new Tle("ISS", line1, line2);

        var again = Tle.Create(tle, "ISS", 25544, "98067A", 2570, bStar: 0.0001027, meanMotionDot: 0.00016717, elementSetNumber: 905);

        Assert.Equal(line1, again.Line1);
        Assert.Equal(line2, again.Line2);
    }

    private static string WithChecksum(string line)
    {
        int sum = 0;
        foreach (char c in line)
        {
            if (char.IsDigit(c)) sum += c - '0';
            else if (c == '-') sum += 1;
        }

        return line + (sum % 10).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public void Create_EpochAndAnotherField_ReportsTheOtherFieldFirst()
    {
        // The checks of #843 and #844 keep their order: the epoch and the mean motion are checked after them
        var e = Assert.Throws<ArgumentOutOfRangeException>(() =>
            Tle.Create(MeanElementsAt(Utc(2060, 1, 1, 0, 0, 0)), "ISS", 25544, "98067A", 2570, bStar: double.NaN));
        Assert.Equal("bStar", e.ParamName);

        var hyperbola = new KeplerianElements(-2.0e7, 1.2, 0.9, 0.1, 0.2, 0.3, EarthAtEpoch, Utc(2060, 1, 1, 0, 0, 0),
            Frames.Frame.TEME, elementsType: OrbitalElementsType.Mean);
        var eccentricity = Assert.Throws<ArgumentException>(() => Tle.Create(hyperbola, "HYP", 12345, "20001A", 10));
        Assert.Equal("meanElements", eccentricity.ParamName);
        Assert.Contains("eccentricity", eccentricity.Message);
    }

    [Theory]
    [InlineData(2060)]
    [InlineData(2057)]
    [InlineData(1950)]
    public void ToTle_EpochTheFieldCannotHold_ThrowsBeforeTheFit(int year)
    {
        // Before #880 the fit ran SGP4 a century off: "Best position error: 1.797e308 m" at 2060
        var state = new KeplerianElements(6_796_882.0, 0.0005, 0.9, 0.1, 0.2, 0.3, EarthAtEpoch, Utc(year, 1, 1, 0, 0, 0),
            Frames.Frame.TEME);
        var e = Assert.Throws<InvalidOperationException>(() => state.ToTle("ISS", 25544, "98067A"));
        Assert.Contains("1957 to 2056", e.Message);
        Assert.DoesNotContain("Best position error", e.Message);
    }

    [Theory]
    [InlineData(2060)]
    [InlineData(1950)]
    public void OmmToTle_EpochTheFieldCannotHold_ThrowsNamingEpoch(int year)
    {
        // Before #880 the TLE was written a century off: an EPOCH of 2060 read back as 1960, 1950 as 2050
        var omm = Omm.CreateForTle("ISS", "1998-067A", new DateTime(year, 1, 20, 12, 50, 14), 15.49309423, 0.0000493, 51.6423,
            353.0312, 320.8755, 39.2360, 0.0001027, 0.00016717, 0.0, noradCatalogId: 25544, revolutionNumber: 2570);
        var e = Assert.Throws<InvalidOperationException>(() => omm.ToTle());
        Assert.StartsWith("EPOCH ", e.Message);
        Assert.Contains(year.ToString(System.Globalization.CultureInfo.InvariantCulture), e.Message);
    }

    [Fact]
    public void OmmToTle_EpochAndAnotherField_ReportsTheOtherFieldFirst()
    {
        // The EPOCH is checked after the other fields, as in Tle.Create, so an OMM with several faults reports as before #880
        var omm = Omm.CreateForTle("ISS", "1998-067A", new DateTime(2060, 1, 20, 12, 50, 14), 15.49309423, 0.0000493, 51.6423,
            353.0312, 320.8755, 39.2360, 0.0001027, 0.00016717, 0.0, noradCatalogId: 400000, revolutionNumber: 2570);
        var e = Assert.Throws<InvalidOperationException>(() => omm.ToTle());
        Assert.StartsWith("NORAD catalog ID 400000", e.Message);
    }

    [Fact]
    public void TrackedObjectFromOmm_EpochTheFieldCannotHold_ThrowsNamingEpoch()
    {
        var omm = Omm.CreateForTle("ISS", "1998-067A", new DateTime(2060, 1, 20, 12, 50, 14), 15.49309423, 0.0000493, 51.6423,
            353.0312, 320.8755, 39.2360, 0.0001027, 0.00016717, 0.0, noradCatalogId: 25544, revolutionNumber: 2570);
        var e = Assert.Throws<InvalidOperationException>(() => TrackedObject.FromOmm(omm));
        Assert.StartsWith("EPOCH ", e.Message);
    }

    #endregion

    #region #880, the mean motion field

    private static KeplerianElements MeanElementsOfMeanMotion(double revolutionsPerDay) =>
        KeplerianElements.FromOMM(revolutionsPerDay, 0.0000493, 51.6423, 353.0312, 320.8755, 39.2360, EarthAtEpoch, Epoch,
            Frames.Frame.TEME);

    [Theory]
    [InlineData(99.999999995)]
    [InlineData(100.0)]
    [InlineData(104.83)]
    public void Create_MeanMotionTheFieldCannotHold_ThrowsNamingMeanElements(double revolutionsPerDay)
    {
        // Before #880 the line of 70 characters was refused by the line check, naming line2, after it was written
        var e = Assert.Throws<ArgumentException>(() =>
            Tle.Create(MeanElementsOfMeanMotion(revolutionsPerDay), "FAST", 12345, "20001A", 10));
        Assert.Equal("meanElements", e.ParamName);
        Assert.DoesNotContain("line2", e.Message);
        Assert.Contains("99.99999999", e.Message);
    }

    [Theory]
    [InlineData(99.99999999, "99.99999999")]
    [InlineData(99.999999994, "99.99999999")]
    [InlineData(15.49309423, "15.49309423")]
    [InlineData(1.00273791, " 1.00273791")]
    public void Create_MeanMotionTheFieldHolds_IsWritten(double revolutionsPerDay, string field)
    {
        var tle = Tle.Create(MeanElementsOfMeanMotion(revolutionsPerDay), "SAT", 12345, "20001A", 10);
        Assert.Equal(field, tle.Line2.Substring(52, 11));
    }

    #endregion
}
