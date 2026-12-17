using System;
using System.Globalization;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using TimeSystem_Time = IO.Astrodynamics.TimeSystem.Time;

namespace IO.Astrodynamics.Tests.Frame;

/// <summary>
/// The celestial pole offsets dX, dY of the IERS reader (#993), its refusals, and the one read of the five values of an
/// epoch, on the committed excerpts of finals2000A.all (Data/Eop, downloaded 2026-12-04). The interpolated values between
/// the days are checked against the reference of <c>tools/sofa_reference/itrs_ref.c</c> by
/// <see cref="IersEarthOrientationParametersTests"/> and <see cref="ItrsFrameTests"/>;
/// here, the values at the days, which are the file's numbers exactly, and the rules around them.
/// </summary>
public class IersEarthOrientationOffsetsTests
{
    private const double MasToRad = System.Math.PI / 648000.0 / 1000.0;

    private static string[] Lines(string path) => File.ReadAllLines(path);

    private static string WithField(string line, int first, int last, string value) =>
        line[..(first - 1)] + value.PadLeft(last - first + 1) + line[last..];

    private static double Field(string line, int first, int last) =>
        double.Parse(line.Substring(first - 1, last - first + 1), CultureInfo.InvariantCulture);

    private static TimeSystem_Time DayOf(string line) =>
        new(new DateTime(1858, 11, 17, 0, 0, 0, DateTimeKind.Utc).AddDays(Field(line, 8, 15)), TimeScale.UTC);

    [Fact]
    public void AtTheirDaysTheOffsetsAreTheFileValues()
    {
        var lines = Lines(IersEarthOrientationParametersTests.RecentExcerpt);
        var eop = IersEarthOrientationParameters.Load(IersEarthOrientationParametersTests.RecentExcerpt);
        // The first day, a day in the middle and the last day with offsets (2027-02-22 in the file of 2026-12-04, line 783)
        foreach (int index in new[] { 0, 400, 782 })
        {
            var day = DayOf(lines[index]);
            Assert.Equal(Field(lines[index], 98, 106) * MasToRad, eop.GetDX(day));
            Assert.Equal(Field(lines[index], 117, 125) * MasToRad, eop.GetDY(day));
        }
    }

    [Fact]
    public void PastTheirLastDayTheLastValueIsHeld()
    {
        var lines = Lines(IersEarthOrientationParametersTests.RecentExcerpt);
        var eop = IersEarthOrientationParameters.Load(IersEarthOrientationParametersTests.RecentExcerpt);
        // Line 784 has the pole and UT1 but no offsets: the series goes on to 2027-12-10, the offsets are held
        Assert.Equal(string.Empty, lines[783].Substring(97, 28).Trim());
        double lastDx = Field(lines[782], 98, 106) * MasToRad, lastDy = Field(lines[782], 117, 125) * MasToRad;
        foreach (var epoch in new[] { DayOf(lines[782]).AddHours(6.0), DayOf(lines[783]), eop.Coverage.EndDate })
        {
            Assert.Equal(lastDx, eop.GetDX(epoch));
            Assert.Equal(lastDy, eop.GetDY(epoch));
        }

        // The coverage stays that of the pole and UT1, and an epoch outside it throws for the offsets too
        LabelAssert.Equal(new TimeSystem_Time(2027, 12, 10, TimeScale.UTC), eop.Coverage.EndDate);
        Assert.Throws<InvalidOperationException>(() => eop.GetDX(eop.Coverage.EndDate.AddSeconds(1.0)));
        Assert.Throws<InvalidOperationException>(() => eop.GetDY(eop.Coverage.StartDate.AddSeconds(-1.0)));
    }

    [Fact]
    public void BeforeTheirFirstDayTheFirstValueIsHeld()
    {
        // The offsets of the first two days removed: the first value given, that of the third day, holds before it
        var lines = Lines(IersEarthOrientationParametersTests.LeapExcerpt);
        for (int i = 0; i < 2; i++)
        {
            lines[i] = WithField(WithField(lines[i], 98, 106, string.Empty), 117, 125, string.Empty);
        }

        var eop = IersEarthOrientationParameters.Parse(string.Join('\n', lines));
        double thirdDx = Field(lines[2], 98, 106) * MasToRad;
        Assert.Equal(thirdDx, eop.GetDX(eop.Coverage.StartDate));
        Assert.Equal(thirdDx, eop.GetDX(DayOf(lines[1]).AddHours(12.0)));
        Assert.Equal(thirdDx, eop.GetDX(DayOf(lines[2])));
    }

    [Fact]
    public void AFileWithoutOffsetsGivesZero()
    {
        // The pole and UT1 alone (the columns of the readme up to UT1 - UTC)
        var lines = Lines(IersEarthOrientationParametersTests.LeapExcerpt).Select(l => l[..68]).ToArray();
        var eop = IersEarthOrientationParameters.Parse(string.Join('\n', lines));
        var epoch = DayOf(lines[10]).AddHours(5.0);
        Assert.Equal(0.0, eop.GetDX(epoch));
        Assert.Equal(0.0, eop.GetDY(epoch));
    }

    public static TheoryData<string, string> MalformedOffsets()
    {
        var lines = Lines(IersEarthOrientationParametersTests.LeapExcerpt);
        var data = new TheoryData<string, string>();
        // dX without dY at line 3
        var half = (string[])lines.Clone();
        half[2] = WithField(half[2], 117, 125, string.Empty);
        data.Add(string.Join('\n', half), "Line 3: dX without dY");
        // dY without dX at line 4
        var otherHalf = (string[])lines.Clone();
        otherHalf[3] = WithField(otherHalf[3], 98, 106, string.Empty);
        data.Add(string.Join('\n', otherHalf), "Line 4: dY without dX");
        // A day without offsets at line 5, then offsets again at line 6
        var gap = (string[])lines.Clone();
        gap[4] = WithField(WithField(gap[4], 98, 106, string.Empty), 117, 125, string.Empty);
        data.Add(string.Join('\n', gap), "Line 6: a day with dX, dY after a day of the series without them");
        // Three days of offsets
        var few = lines.Select((l, i) => i < 3 ? l : WithField(WithField(l, 98, 106, string.Empty), 117, 125, string.Empty)).ToArray();
        data.Add(string.Join('\n', few), "3 days of dX, dY");
        // An offset above 20 mas: a finals.all file
        var large = (string[])lines.Clone();
        large[1] = WithField(large[1], 98, 106, "-21.000");
        data.Add(string.Join('\n', large), "Line 2, columns 98 to 125: an offset of 21 mas");
        // An offset that is not a number
        var notNumber = (string[])lines.Clone();
        notNumber[6] = WithField(notNumber[6], 117, 125, "abc");
        data.Add(string.Join('\n', notNumber), "Line 7, columns 117 to 125 (dY)");
        return data;
    }

    [Theory]
    [MemberData(nameof(MalformedOffsets))]
    public void MalformedOffsetsThrowNamingTheirLine(string text, string expected)
    {
        var exception = Assert.Throws<FormatException>(() => IersEarthOrientationParameters.Parse(text));
        Assert.Contains(expected, exception.Message);
        Assert.False(IersEarthOrientationParameters.TryParse(text, out var result));
        Assert.Null(result);
    }

    [Fact]
    public void AFinalsAllFileIsRefused()
    {
        // finals.all (IAU 1980) holds dpsi, deps in the columns of dX, dY: -112.7 mas on its first day
        var exception = Assert.Throws<FormatException>(() => IersEarthOrientationParameters.Load("Data/Eop/finals_2025-01.all"));
        Assert.Contains("finals.all", exception.Message);
        Assert.Contains("Line 1, columns 98 to 125", exception.Message);
        Assert.False(IersEarthOrientationParameters.TryLoad("Data/Eop/finals_2025-01.all", out var result));
        Assert.Null(result);
    }

    [Fact]
    public void TheGettersAreTheComponentsOfTheOneRead()
    {
        var eop = IersEarthOrientationParameters.Load(IersEarthOrientationParametersTests.RecentExcerpt);
        foreach (var epoch in new[]
                 {
                     IersEarthOrientationParametersTests.Utc("2025-03-14T07:21:13.1234567"),
                     IersEarthOrientationParametersTests.Utc("2027-06-01T23:00:00.0000000"),
                     new TimeSystem_Time(2026, 2, 2, 2, 2, 2, TimeScale.TDB)
                 })
        {
            var values = eop.Read(epoch);
            Assert.Equal(values.Xp, eop.GetXp(epoch));
            Assert.Equal(values.Yp, eop.GetYp(epoch));
            Assert.Equal(values.DeltaUt1, eop.GetDeltaUT1(epoch));
            Assert.Equal(values.DX, eop.GetDX(epoch));
            Assert.Equal(values.DY, eop.GetDY(epoch));
            Assert.Equal(values, EarthOrientationValues.Of(eop, epoch));
        }
    }

    [Fact]
    public void AProviderWithoutOffsetsGivesZeroThroughTheInterface()
    {
        IEarthOrientationParameters constant = new ConstantProvider();
        var epoch = new TimeSystem_Time(2025, 1, 1, TimeScale.UTC);
        Assert.Equal(0.0, constant.GetDX(epoch));
        Assert.Equal(0.0, constant.GetDY(epoch));
        Assert.Equal(0.0, ((IEarthOrientationParameters)NullEop.Instance).GetDX(epoch));
        Assert.Equal(0.0, ((IEarthOrientationParameters)NullEop.Instance).GetDY(epoch));
        Assert.Equal(new EarthOrientationValues(1e-6, 2e-6, 0.1, 0.0, 0.0), EarthOrientationValues.Of(constant, epoch));
    }

    private sealed class ConstantProvider : IEarthOrientationParameters
    {
        public double GetDeltaUT1(TimeSystem_Time utcEpoch) => 0.1;
        public double GetXp(TimeSystem_Time utcEpoch) => 1e-6;
        public double GetYp(TimeSystem_Time utcEpoch) => 2e-6;
    }
}
