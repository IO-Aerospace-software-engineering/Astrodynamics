using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using TimeSystem_Time = IO.Astrodynamics.TimeSystem.Time;

namespace IO.Astrodynamics.Tests.Frame;

/// <summary>
/// The reader of the IERS finals2000A files (#340, #993), against the reference of <c>tools/sofa_reference/itrs_ref.c</c>
/// (Data/SofaReference/itrs_sweep.json: the IERS interp.f window of 4 points in long double, UT1 − TAI interpolated, SOFA's
/// iauDat, the sub-daily corrections of the IERS routines compiled with gfortran added, dX and dY by the same window, held
/// past their days) on the committed excerpts of finals2000A.all (Data/Eop, frozen: downloaded from the IERS RS/PC on
/// 2026-12-04).
/// </summary>
public class IersEarthOrientationParametersTests
{
    internal const string LeapExcerpt = "Data/Eop/finals2000A_2016-12_2017-01.all";
    internal const string RecentExcerpt = "Data/Eop/finals2000A_2025-01_end.all";
    private const string ReferencePath = "Data/SofaReference/itrs_sweep.json";

    private readonly ITestOutputHelper _output;

    public IersEarthOrientationParametersTests(ITestOutputHelper output)
    {
        _output = output;
    }

    internal static TimeSystem_Time Utc(string iso) =>
        new(DateTime.ParseExact(iso, "yyyy-MM-dd'T'HH:mm:ss.fffffff", CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal), TimeScale.UTC);

    private static IEnumerable<(string File, TimeSystem_Time Epoch, double Xp, double Yp, double Dut1, double Dx, double Dy)> ReferenceEop()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(ReferencePath));
        foreach (var e in document.RootElement.GetProperty("eop").EnumerateArray())
        {
            yield return (e.GetProperty("file").GetString(), Utc(e.GetProperty("utc").GetString()), e.GetProperty("xp").GetDouble(),
                e.GetProperty("yp").GetDouble(), e.GetProperty("dut1").GetDouble(), e.GetProperty("dx").GetDouble(), e.GetProperty("dy").GetDouble());
        }
    }

    [Fact]
    public void InterpolationMatchesTheReference()
    {
        var series = new Dictionary<string, IersEarthOrientationParameters>
        {
            ["finals2000A_2016-12_2017-01.all"] = IersEarthOrientationParameters.Load(LeapExcerpt),
            ["finals2000A_2025-01_end.all"] = IersEarthOrientationParameters.Load(RecentExcerpt)
        };
        double worstPole = 0.0, worstUt1 = 0.0, worstOffsets = 0.0;
        foreach (var (file, epoch, xp, yp, dut1, dx, dy) in ReferenceEop())
        {
            var eop = series[file];
            worstPole = System.Math.Max(worstPole, System.Math.Max(System.Math.Abs(eop.GetXp(epoch) - xp), System.Math.Abs(eop.GetYp(epoch) - yp)));
            worstUt1 = System.Math.Max(worstUt1, System.Math.Abs(eop.GetDeltaUT1(epoch) - dut1));
            worstOffsets = System.Math.Max(worstOffsets, System.Math.Max(System.Math.Abs(eop.GetDX(epoch) - dx), System.Math.Abs(eop.GetDY(epoch) - dy)));
        }

        _output.WriteLine($"pole: {worstPole:E3} rad, UT1 - UTC: {worstUt1:E3} s, dX, dY: {worstOffsets:E3} rad");
        // The double arithmetic of the reader against the long double of the reference and the merged form of the sub-daily
        // terms against the IERS routines (IersSubdailyTermsTests), deterministic: a few ulps of values of 1e-6 rad and 1 s;
        // measured 2.0e-20 rad, 7.4e-15 s and 4.1e-22 rad on Linux, 2026-12-17, twice each
        Assert.True(worstPole < 4e-20, $"pole deviates by {worstPole:E3} rad");
        Assert.True(worstUt1 < 1.5e-14, $"UT1 - UTC deviates by {worstUt1:E3} s");
        Assert.True(worstOffsets < 8.2e-22, $"dX, dY deviate by {worstOffsets:E3} rad");
    }

    [Fact]
    public void CoverageAndPredictionStart()
    {
        var eop = IersEarthOrientationParameters.Load(RecentExcerpt);
        LabelAssert.Equal(new TimeSystem_Time(2025, 1, 1, TimeScale.UTC), eop.Coverage.StartDate);
        // The series ends at the first row without values: 2027-12-10 in the file of 2026-12-04
        LabelAssert.Equal(new TimeSystem_Time(2027, 12, 10, TimeScale.UTC), eop.Coverage.EndDate);
        Assert.NotNull(eop.PredictionStart);
        LabelAssert.Equal(new TimeSystem_Time(2026, 12, 4, TimeScale.UTC), eop.PredictionStart.Value);

        var leap = IersEarthOrientationParameters.Load(LeapExcerpt);
        Assert.Null(leap.PredictionStart);
    }

    [Fact]
    public void TheCoverageIsClosedAndAnEpochOutsideItThrows()
    {
        var eop = IersEarthOrientationParameters.Load(LeapExcerpt);
        Assert.True(double.IsFinite(eop.GetXp(eop.Coverage.StartDate)));
        Assert.True(double.IsFinite(eop.GetDeltaUT1(eop.Coverage.EndDate)));
        var before = eop.Coverage.StartDate.AddSeconds(-1.0);
        var after = eop.Coverage.EndDate.AddSeconds(1.0);
        Assert.Throws<InvalidOperationException>(() => eop.GetXp(before));
        Assert.Throws<InvalidOperationException>(() => eop.GetYp(after));
        var exception = Assert.Throws<InvalidOperationException>(() => eop.GetDeltaUT1(after));
        Assert.Contains("2017-01-31", exception.Message);
    }

    [Fact]
    public void UT1MinusTaiIsContinuousAcrossALeapSecond()
    {
        var eop = IersEarthOrientationParameters.Load(LeapExcerpt);
        // 2016-12-31T23:59:59.5 UTC (TAI - UTC 36 s) and 2017-01-01T00:00:00.5 UTC (37 s), two seconds of TAI apart
        double before = eop.GetDeltaUT1(Utc("2016-12-31T23:59:59.5000000"));
        double after = eop.GetDeltaUT1(Utc("2017-01-01T00:00:00.5000000"));
        Assert.Equal(1.0, after - before, 1e-4);
        Assert.Equal(before - 36.0, after - 37.0, 1e-4);

        // Inside the leap second, the instant 23:59:60.5 UTC, read at its label 23:59:59.5 as Frames/Ut1 reads it (#830)
        var inside = new TimeSystem_Time(new DateTime(2017, 1, 1, 0, 0, 36, 500, DateTimeKind.Unspecified), TimeScale.TAI);
        Assert.Equal(before, eop.GetDeltaUT1(inside), 1e-12);
    }

    [Fact]
    public void AnInstantReadsTheSameInEveryScale()
    {
        var eop = IersEarthOrientationParameters.Load(RecentExcerpt);
        var utc = Utc("2025-06-15T08:30:12.2500000");
        var tdb = utc.ConvertTo(TimeScale.TDB);
        Assert.Equal(eop.GetXp(utc), eop.GetXp(tdb));
        Assert.Equal(eop.GetYp(utc), eop.GetYp(tdb));
        Assert.Equal(eop.GetDeltaUT1(utc), eop.GetDeltaUT1(tdb));
    }

    [Fact]
    public void ParseOfTextAndReaderEqualsLoad()
    {
        var text = File.ReadAllText(LeapExcerpt);
        var epoch = Utc("2017-01-10T06:00:00.0000000");
        double expected = IersEarthOrientationParameters.Load(LeapExcerpt).GetDeltaUT1(epoch);
        Assert.Equal(expected, IersEarthOrientationParameters.Parse(text).GetDeltaUT1(epoch));
        Assert.Equal(expected, IersEarthOrientationParameters.Parse(new StringReader(text)).GetDeltaUT1(epoch));
        Assert.True(IersEarthOrientationParameters.TryParse(text, out var parsed));
        Assert.Equal(expected, parsed.GetDeltaUT1(epoch));
        Assert.True(IersEarthOrientationParameters.TryLoad(LeapExcerpt, out var loaded));
        Assert.Equal(expected, loaded.GetDeltaUT1(epoch));
    }

    private static string[] Lines() => File.ReadAllLines(LeapExcerpt);

    private static string WithField(string line, int first, int last, string value) =>
        line[..(first - 1)] + value.PadLeft(last - first + 1) + line[last..];

    public static TheoryData<string, string> MalformedTexts()
    {
        var lines = Lines();
        var data = new TheoryData<string, string>();
        // A field that is not a number, at line 3
        var notNumber = (string[])lines.Clone();
        notNumber[2] = WithField(notNumber[2], 19, 27, "abc");
        data.Add(string.Join('\n', notNumber), "Line 3, columns 19 to 27 (PM-x)");
        // A gap: line 5 removed
        data.Add(string.Join('\n', lines.Where((_, i) => i != 4)), "Line 5: MJD");
        // Two days out of order
        var swapped = (string[])lines.Clone();
        (swapped[5], swapped[6]) = (swapped[6], swapped[5]);
        data.Add(string.Join('\n', swapped), "Line 6: MJD");
        // A date that is not the day of its MJD
        var wrongDate = (string[])lines.Clone();
        wrongDate[7] = "16" + wrongDate[7][2..4] + "28" + wrongDate[7][6..];
        data.Add(string.Join('\n', wrongDate), "Line 8, columns 1 to 6 (date)");
        // A day with values after the end of the series
        var afterEnd = lines.Take(10).Append(string.Empty).Concat(lines.Skip(10)).ToArray();
        data.Add(string.Join('\n', afterEnd), "Line 12: a day with values after the end of the series");
        // A jump of 1 s of UT1 - UTC: a leap second the table does not hold
        var jump = (string[])lines.Clone();
        for (int i = 9; i < jump.Length; i++)
        {
            double value = double.Parse(jump[i].Substring(58, 10), CultureInfo.InvariantCulture) + 1.0;
            jump[i] = WithField(jump[i], 59, 68, value.ToString("F7", CultureInfo.InvariantCulture));
        }

        data.Add(string.Join('\n', jump), "Line 10: UT1 - TAI jumps by 0.998 s");
        // Fewer than 4 days
        data.Add(string.Join('\n', lines.Take(3)), "3 days");
        return data;
    }

    [Theory]
    [MemberData(nameof(MalformedTexts))]
    public void AMalformedTextThrowsNamingItsLine(string text, string expected)
    {
        var exception = Assert.Throws<FormatException>(() => IersEarthOrientationParameters.Parse(text));
        Assert.Contains(expected, exception.Message);
        Assert.False(IersEarthOrientationParameters.TryParse(text, out var result));
        Assert.Null(result);
    }

    [Fact]
    public void BlankLinesBeforeTheFirstDayAndAByteOrderMarkAreSkipped()
    {
        var text = File.ReadAllText(LeapExcerpt);
        var epoch = Utc("2017-01-10T06:00:00.0000000");
        double expected = IersEarthOrientationParameters.Parse(text).GetDeltaUT1(epoch);
        Assert.Equal(expected, IersEarthOrientationParameters.Parse("\n   \n" + text).GetDeltaUT1(epoch));
        Assert.Equal(expected, IersEarthOrientationParameters.Parse("\uFEFF" + text).GetDeltaUT1(epoch));
    }

    [Fact]
    public void TheCenturyOfTheDateFollowsTheMjd()
    {
        // Two-digit years: 1900 + yy up to MJD 51543 (1999-12-31), 2000 + yy from 51544 (2000-01-01), finals2000A's readme
        // The columns of the readme: date 1-6, MJD 8-15, flag 17, x_p 19-27, its error 28-36, y_p 38-46, its error 47-55,
        // flag 58, UT1 - UTC 59-68
        string Row(string date, int mjd, double ut1) =>
            FormattableString.Invariant($"{date} {mjd,8:F2} I {0.05,9:F6}{0.0,9:F6} {0.3,9:F6}{0.0,9:F6}  I{ut1,10:F7}");
        var rows = new[] { Row("991230", 51542, 0.3554), Row("991231", 51543, 0.3549), Row("000101", 51544, 0.3544), Row("000102", 51545, 0.3539) };
        var eop = IersEarthOrientationParameters.Parse(string.Join('\n', rows));
        LabelAssert.Equal(new TimeSystem_Time(1999, 12, 30, TimeScale.UTC), eop.Coverage.StartDate);
        LabelAssert.Equal(new TimeSystem_Time(2000, 1, 2, TimeScale.UTC), eop.Coverage.EndDate);
        // The value of the day plus the sub-daily terms at its MJD (#993), which IersSubdailyTermsTests checks against interp.f
        IersSubdailyTerms.Evaluate(51542.0, out double xpTide, out _, out _);
        Assert.Equal(0.05 * System.Math.PI / 648000.0 + xpTide, eop.GetXp(eop.Coverage.StartDate), 1e-20);

        // An MJD that is not a whole day, and one outside the calendar
        var fractional = (string[])rows.Clone();
        fractional[1] = Row("991231", 51543, 0.3549).Replace("51543.00", "51543.50");
        Assert.Contains("Line 2, columns 8 to 15 (MJD)", Assert.Throws<FormatException>(() => IersEarthOrientationParameters.Parse(string.Join('\n', fractional))).Message);
        var outside = (string[])rows.Clone();
        outside[0] = Row("991230", 51542, 0.3554).Replace("51542.00", "-1234.00");
        Assert.Contains("Line 1, columns 8 to 15 (MJD)", Assert.Throws<FormatException>(() => IersEarthOrientationParameters.Parse(string.Join('\n', outside))).Message);

        // A line that stops before UT1 - UTC ends the series
        var shortened = rows.Append(rows[3][..40]).ToArray();
        LabelAssert.Equal(new TimeSystem_Time(2000, 1, 2, TimeScale.UTC), IersEarthOrientationParameters.Parse(string.Join('\n', shortened)).Coverage.EndDate);
    }

    [Fact]
    public void NullAndMissingInputs()
    {
        Assert.Throws<ArgumentNullException>(() => IersEarthOrientationParameters.Load(null));
        Assert.Throws<ArgumentNullException>(() => IersEarthOrientationParameters.Parse((string)null));
        Assert.Throws<ArgumentNullException>(() => IersEarthOrientationParameters.Parse((TextReader)null));
        Assert.Throws<FileNotFoundException>(() => IersEarthOrientationParameters.Load("Data/Eop/missing.all"));
        Assert.False(IersEarthOrientationParameters.TryParse(null, out _));
        Assert.False(IersEarthOrientationParameters.TryLoad(null, out _));
        Assert.False(IersEarthOrientationParameters.TryLoad("Data/Eop/missing.all", out var missing));
        Assert.Null(missing);
    }
}
