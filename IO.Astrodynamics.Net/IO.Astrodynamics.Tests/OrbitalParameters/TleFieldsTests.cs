// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using IO.Astrodynamics.OrbitalParameters;
using Xunit;

namespace IO.Astrodynamics.Tests.OrbitalParameters;

/// <summary>
/// The text of a TLE (R21 of #668): every field checked against the format before any member reads it, a bad line throwing
/// <see cref="ArgumentException"/> (<c>line1</c> or <c>line2</c>) whose inner <see cref="TleFormatException"/> names the
/// line and the column of the field; the name of a set without one, the catalog field; the fields of line 1 and 2 the
/// properties read. The expected values are the columns of the format (CelesTrak's "NORAD Two-Line Element Set Format",
/// Vallado et al. 2006, appendix) and the text of the lines.
/// </summary>
public class TleFieldsTests
{
    private const string Line1 = "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054";
    private const string Line2 = "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703";

    public TleFieldsTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    // The line with the field at 1-based column `column` replaced by `text`, its checksum recomputed: the line passes every
    // check but that of the field
    private static string WithField(string line, int column, string text)
    {
        var body = line.Substring(0, column - 1) + text + line.Substring(column - 1 + text.Length, 68 - (column - 1 + text.Length));
        int sum = body.Sum(c => char.IsDigit(c) ? c - '0' : c == '-' ? 1 : 0);
        return body + (char)('0' + sum % 10);
    }

    public static TheoryData<int, int, string> MalformedFields => new()
    {
        // line, column of the field, the field's text
        { 1, 8, "X" }, // classification: U, C or S
        { 1, 10, "9X067A  " }, // international designator: YYNNNPPP or blank
        { 1, 19, "21X20.53488036" }, // epoch
        { 1, 19, "21000.53488036" }, // day 0
        { 1, 19, "21366.53488036" }, // day 366 of 2021
        { 1, 19, "21400.53488036" }, // day 400
        { 1, 19, "2102053488036 " }, // no decimal point
        { 1, 34, " .0001X717" }, // first derivative
        { 1, 45, " 0000X-0" }, // second derivative
        { 1, 54, " 10270*3" }, // B*
        { 1, 54, " 1027-03" }, // B*: a two-digit exponent
        { 1, 63, "X" }, // ephemeris type
        { 1, 65, " 9A5" }, // element set number
        { 2, 9, " 51.64X3" }, // inclination
        { 2, 18, "353,0312" }, // right ascension of the ascending node
        { 2, 27, "00004X3" }, // eccentricity
        { 2, 27, "0.00049" }, // eccentricity: no decimal point in the field
        { 2, 35, "320.87X5" }, // argument of perigee
        { 2, 44, " 39.23X0" }, // mean anomaly
        { 2, 53, "15.4930942X" }, // mean motion
        { 2, 64, "25X0" }, // revolution number
    };

    [Theory]
    [MemberData(nameof(MalformedFields))]
    public void AMalformedField_ThrowsArgumentException_WithTheLineAndColumn(int line, int column, string text)
    {
        string line1 = line == 1 ? WithField(Line1, column, text) : Line1;
        string line2 = line == 2 ? WithField(Line2, column, text) : Line2;

        var exception = Assert.Throws<ArgumentException>(() => new Tle("ISS", line1, line2));
        Assert.Equal(line == 1 ? "line1" : "line2", exception.ParamName);
        var format = Assert.IsType<TleFormatException>(exception.InnerException);
        Assert.Equal(line, format.Line);
        Assert.Equal(column, format.Column);
        Assert.IsAssignableFrom<FormatException>(format);
    }

    // The blank columns between the fields (CelesTrak's format, Space-Track's lines): line 1 columns 2, 9, 18, 33, 44, 53,
    // 62 and 64, line 2 columns 2, 8, 17, 26, 34, 43 and 52, each with the names of the fields it separates (#950)
    public static TheoryData<int, int, string> Separators => new()
    {
        { 1, 2, "between the line number and the catalog number" },
        { 1, 9, "between the classification and the international designator" },
        { 1, 18, "between the international designator and the epoch" },
        { 1, 33, "between the epoch and the first derivative of the mean motion" },
        { 1, 44, "between the first derivative of the mean motion and the second derivative of the mean motion" },
        { 1, 53, "between the second derivative of the mean motion and the B*" },
        { 1, 62, "between the B* and the ephemeris type" },
        { 1, 64, "between the ephemeris type and the element set number" },
        { 2, 2, "between the line number and the catalog number" },
        { 2, 8, "between the catalog number and the inclination" },
        { 2, 17, "between the inclination and the right ascension of the ascending node" },
        { 2, 26, "between the right ascension of the ascending node and the eccentricity" },
        { 2, 34, "between the eccentricity and the argument of perigee" },
        { 2, 43, "between the argument of perigee and the mean anomaly" },
        { 2, 52, "between the mean anomaly and the mean motion" },
    };

    /// <summary>
    /// A character in a blank separator column, a letter, a digit, a newline or a tab, throws <see cref="ArgumentException"/>
    /// naming the line, with the <see cref="TleFormatException"/> of that column and the fields it separates (#950: before,
    /// any character was accepted there, the checksum counting digits and minus signs only).
    /// </summary>
    [Theory]
    [MemberData(nameof(Separators))]
    public void ACharacterInASeparatorColumn_ThrowsArgumentException_WithTheLineAndColumn(int line, int column, string between)
    {
        foreach (var character in new[] { "X", "0", "-", "\n", "\t" })
        {
            string line1 = line == 1 ? WithField(Line1, column, character) : Line1;
            string line2 = line == 2 ? WithField(Line2, column, character) : Line2;

            var exception = Assert.Throws<ArgumentException>(() => new Tle("ISS", line1, line2));
            Assert.Equal(line == 1 ? "line1" : "line2", exception.ParamName);
            var format = Assert.IsType<TleFormatException>(exception.InnerException);
            Assert.Equal((line, column), (format.Line, format.Column));
            Assert.StartsWith($"Invalid separator '{character}' in TLE line {line}, column {column}, {between}: the column must be blank",
                format.Message);
        }
    }

    /// <summary>The separators of the lines <see cref="Tle.Create"/> writes are blank, for an Alpha-5 catalog number, a
    /// blank designator, blank derivatives and a negative B* (#950: the writer is the one the new checks must not refuse).</summary>
    [Fact]
    public void TheSeparatorsWrittenByCreate_AreBlank()
    {
        var iss = new Tle("ISS", Line1, Line2);
        foreach (var (noradId, cosparId, bStar, elementSetNumber) in new[] { (275544, (string)null, -0.0001, 1), (25544, "98067A", 0.0, 999) })
        {
            var created = Tle.Create(iss.ToMeanKeplerianElements(), "SET", noradId, cosparId, 0, TleClassification.Unclassified, bStar, 0.0, 0.0,
                elementSetNumber);

            Assert.All(new[] { 2, 9, 18, 33, 44, 53, 62, 64 }, column => Assert.Equal(' ', created.Line1[column - 1]));
            Assert.All(new[] { 2, 8, 17, 26, 34, 43, 52 }, column => Assert.Equal(' ', created.Line2[column - 1]));
        }
    }

    /// <summary>
    /// <see cref="Tle.Parse(string)"/> and <see cref="Tle.ParseAll(string)"/> report a separator at its line of the text and
    /// its column (#950).
    /// </summary>
    [Fact]
    public void Parse_ACharacterInASeparatorColumn_ThrowsAtItsLineAndColumn()
    {
        var parse = Assert.Throws<TleFormatException>(() => Tle.Parse($"ISS\n{Line1}\n{WithField(Line2, 34, "X")}"));
        Assert.Equal((3, 34), (parse.Line, parse.Column));

        var parseAll = Assert.Throws<TleFormatException>(() =>
            Tle.ParseAll($"{Line1}\n{Line2}\n{WithField(Line1, 62, "\t")}\n{Line2}"));
        Assert.Equal((3, 62), (parseAll.Line, parseAll.Column));
    }

    [Fact]
    public void TheDayOfALeapYear_IsAccepted()
    {
        // Day 366 of 2020, the last of a leap year
        var tle = new Tle("ISS", WithField(Line1, 19, "20366.53488036"), Line2);
        Assert.Equal(new DateTime(2020, 12, 31), tle.Epoch.DateTime.Date);
    }

    [Fact]
    public void TheChecksLeadingTheFields_GiveArgumentException_WithTheLineAndColumn()
    {
        // The checks of #675 (length, line number, catalog number, the catalog of both lines, checksum), ArgumentException
        // since R21 of #668 (the checksum and the catalog mismatch threw InvalidOperationException before)
        Expect(Line1.Substring(0, 60), Line2, "line1", 1, 61, "TLE line 1 must be exactly 69 characters long");
        Expect(Line1, Line2 + " ", "line2", 2, 70, "TLE line 2 must be exactly 69 characters long");
        Expect("3" + Line1.Substring(1), Line2, "line1", 1, 1, "TLE line 1 must start with '1'");
        Expect(Line1, "1" + Line2.Substring(1), "line2", 2, 1, "TLE line 2 must start with '2'");
        Expect(WithField(Line1, 3, "2I544"), Line2, "line1", 1, 3, "Invalid NORAD catalog number");
        Expect(Line1, WithField(Line2, 3, "25545"), "line2", 2, 3, "NORAD catalog numbers differ");
        Expect(Line1.Substring(0, 68) + "5", Line2, "line1", 1, 69, "Checksum validation failed for TLE line 1");
        Expect(Line1, Line2.Substring(0, 68) + "X", "line2", 2, 69, "Invalid checksum character in line 2");
    }

    private static void Expect(string line1, string line2, string parameter, int line, int column, string message)
    {
        var exception = Assert.Throws<ArgumentException>(() => new Tle("ISS", line1, line2));
        Assert.Equal(parameter, exception.ParamName);
        Assert.StartsWith(message, exception.Message);
        var format = Assert.IsType<TleFormatException>(exception.InnerException);
        Assert.Equal((line, column), (format.Line, format.Column));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void WithoutAName_TheNameIsTheCatalogField(string name)
    {
        Assert.Equal("25544", new Tle(name, Line1, Line2).Name);
        Assert.Equal("T5544", new Tle(name, "1 T5544U 98067A   24173.50000000  .00016717  00000-0  10270-3 0  9052",
            "2 T5544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25701").Name);
    }

    [Fact]
    public void TheFieldsOfTheLines_AreProperties()
    {
        var tle = new Tle("ISS", Line1, Line2);
        Assert.Equal("98067A", tle.CosparId);
        Assert.Equal(905, tle.ElementSetNumber);
        Assert.Equal(2570, tle.RevolutionNumberAtEpoch);
        Assert.Equal(TleClassification.Unclassified, tle.Classification);
        Assert.Equal(TleClassification.Classified, new Tle("C", WithField(Line1, 8, "C"), Line2).Classification);
        Assert.Equal(TleClassification.Secret, new Tle("S", WithField(Line1, 8, "S"), Line2).Classification);

        // Vallado's 11801: no designator, a blank ephemeris type, an element set number and a revolution number of 1
        var vallado = new Tle("11801", "1 11801U          80230.29629788  .01431103  00000-0  14311-1      13",
            "2 11801  46.7916 230.4354 7318036  47.4722  10.4117  2.28537848    13");
        Assert.Null(vallado.CosparId);
        Assert.Equal(1, vallado.ElementSetNumber);
        Assert.Equal(1, vallado.RevolutionNumberAtEpoch);

        // Blank count columns read 0
        var blank = new Tle("ISS", WithField(Line1, 65, "    "), WithField(Line2, 64, "     "));
        Assert.Equal(0, blank.ElementSetNumber);
        Assert.Equal(0, blank.RevolutionNumberAtEpoch);
    }

    [Fact]
    public void Create_FromTheProperties_RebuildsTheLines()
    {
        var tle = new Tle("ISS", Line1, Line2);
        var again = Tle.Create(tle.ToMeanKeplerianElements(), tle.Name, tle.NoradCatalogId, tle.CosparId, tle.RevolutionNumberAtEpoch,
            tle.Classification, tle.BStar, tle.MeanMotionDot, tle.MeanMotionDDot, tle.ElementSetNumber);
        Assert.Equal(Line1, again.Line1);
        Assert.Equal(Line2, again.Line2);
    }
}
