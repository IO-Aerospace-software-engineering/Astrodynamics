// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Atmosphere;

/// <summary>
/// The space weather day by day: the values of the days measured, the rule of the days to come against closed forms and against the
/// means that CelesTrak publishes, the reading of GFZ's layout, and NRLMSISE-00 against the same model given the values of the day.
/// </summary>
public class SpaceWeatherTableTests
{
    private static readonly DateOnly First = new(2020, 1, 1);
    private const string Excerpt = "Data/Sentinel1/spaceweather_2019-06-26.txt"; // 2019-03-18 to 2019-07-04

    public SpaceWeatherTableTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    // The flux of day i is 100 + i and its Ap i: the mean of consecutive days is the middle of its ends
    private static SpaceWeatherTable Ramp(int count) => new(Enumerable.Range(0, count).Select(i => new SpaceWeatherDay(First.AddDays(i), 100.0 + i, i)));

    private static TimeSystem.Time Noon(int day) => new(First.AddDays(day).ToDateTime(new TimeOnly(12, 0)), TimeScale.UTC);

    [Theory]
    [InlineData(1, 100.0, 100.0 + 41.0 / 2.0, 1.0)] // the window starts at the first day: days 0 to 41
    [InlineData(100, 199.0, 200.0, 100.0)] // days 60 to 140
    [InlineData(180, 279.0, 100.0 + (140.0 + 199.0) / 2.0, 180.0)] // days 140 to 199, the last measured
    [InlineData(199, 298.0, 100.0 + (159.0 + 199.0) / 2.0, 199.0)]
    [InlineData(200, 299.0, 100.0 + (159.0 + 199.0) / 2.0, (119.0 + 199.0) / 2.0)] // to come: the last flux and mean, the Ap of 81 days
    [InlineData(500, 299.0, 100.0 + (159.0 + 199.0) / 2.0, (119.0 + 199.0) / 2.0)]
    public void Rule_ClosedForm(int day, double flux, double mean, double ap)
    {
        var weather = Ramp(200).GetSpaceWeather(Noon(day));

        Assert.Equal(flux, weather.F107);
        Assert.Equal(mean, weather.F107A, 1e-12);
        Assert.Equal(ap, weather.Ap);
        Assert.Equal(Enumerable.Repeat(ap, 7), weather.ApArray.A);
    }

    [Fact]
    public void FewerThan81Days_TheMeansOfTheDaysThereAre()
    {
        var weather = Ramp(3).GetSpaceWeather(Noon(10));

        Assert.Equal(102.0, weather.F107);
        Assert.Equal(101.0, weather.F107A);
        Assert.Equal(1.0, weather.Ap);
    }

    [Fact]
    public void TheDayIsThatOfTheUtcLabel()
    {
        var table = Ramp(200);
        var midnight = new TimeSystem.Time(First.AddDays(50).ToDateTime(default), TimeScale.UTC);

        // One tick before 0 h UTC and at 0 h UTC, given in TDB, whose label is 69 s later
        Assert.Equal(49.0, table.GetSpaceWeather(midnight.Add(TimeSpan.FromMicroseconds(-1)).ToTdb()).Ap);
        Assert.Equal(50.0, table.GetSpaceWeather(midnight.Add(TimeSpan.FromMicroseconds(1)).ToTdb()).Ap);
        Assert.Equal(50.0, table.GetSpaceWeather(midnight).Ap);
    }

    [Fact]
    public void AnEpochNotAfterTheFirstDay_Throws()
    {
        var table = Ramp(200);

        Assert.Equal(First, table.FirstDay);
        var exception = Assert.Throws<InvalidOperationException>(() => table.GetSpaceWeather(Noon(0)));
        Assert.Contains("2020-01-01", exception.Message);
        Assert.Throws<InvalidOperationException>(() => table.GetSpaceWeather(Noon(-10)));
    }

    [Fact]
    public void MissingValues_ThoseOfTheDayBefore_AndTheIncompleteEndsIgnored()
    {
        SpaceWeatherDay Day(int i, double? flux, double? ap) => new(First.AddDays(i), flux, ap);
        var table = new SpaceWeatherTable([
            Day(0, null, 50.0), Day(1, 100.0, 10.0), Day(2, null, 20.0), Day(3, 130.0, null), Day(4, 140.0, 40.0), Day(5, null, 90.0), Day(6, 150.0, null)
        ]);

        Assert.Equal(First.AddDays(1), table.FirstDay);
        Assert.Equal(First.AddDays(4), table.LastMeasuredDay);
        Assert.Equal((100.0, 20.0), (table.GetSpaceWeather(Noon(3)).F107, table.GetSpaceWeather(Noon(3)).Ap));
        var ahead = table.GetSpaceWeather(Noon(5));
        Assert.Equal(140.0, ahead.F107);
        Assert.Equal((100.0 + 100.0 + 130.0 + 140.0) / 4.0, ahead.F107A);
        Assert.Equal((10.0 + 20.0 + 20.0 + 40.0) / 4.0, ahead.Ap);

        // A day is known once both its values are
        Assert.Equal(First.AddDays(1), table.KnownUntil(First.AddDays(3)).LastMeasuredDay);
    }

    [Fact]
    public void KnownUntil_TheTableOfThatDay()
    {
        var table = Ramp(200);
        var known = table.KnownUntil(First.AddDays(119));
        var built = Ramp(120);

        Assert.Equal(First.AddDays(119), known.LastMeasuredDay);
        foreach (int day in new[] { 1, 60, 100, 119, 120, 150, 250 })
        {
            var (expected, actual) = (built.GetSpaceWeather(Noon(day)), known.GetSpaceWeather(Noon(day)));
            Assert.Equal((expected.F107, expected.F107A, expected.Ap), (actual.F107, actual.F107A, actual.Ap));
        }

        Assert.Same(table, table.KnownUntil(First.AddDays(199)));
        Assert.Same(table, table.KnownUntil(First.AddDays(1000)));
        Assert.Equal("day", Assert.Throws<ArgumentOutOfRangeException>(() => table.KnownUntil(First.AddDays(-1))).ParamName);
    }

    [Fact]
    public void Constructor_RefusesWhatIsNoTable()
    {
        SpaceWeatherDay Day(int i, double? flux = 100.0, double? ap = 5.0) => new(First.AddDays(i), flux, ap);

        Assert.Throws<ArgumentNullException>(() => new SpaceWeatherTable(null));
        foreach (var days in new SpaceWeatherDay[][]
                 {
                     [], [Day(0, null), Day(1, ap: null)], [Day(0), Day(2)], [Day(1), Day(0)], [Day(0), Day(0)], [Day(0, 0.0)], [Day(0, -1.0)],
                     [Day(0, double.NaN)], [Day(0, double.PositiveInfinity)], [Day(0, ap: -1.0)], [Day(0, ap: double.NaN)]
                 })
        {
            Assert.Equal("days", Assert.Throws<ArgumentException>(() => new SpaceWeatherTable(days)).ParamName);
        }
    }

    // The means that CelesTrak publishes beside the values, over the 81 days centred on the day, to 0.1 (F10.7_OBS_CENTER81)
    [Theory]
    [InlineData("2019-06-26", "2019-05-10", 71.0)]
    [InlineData("2019-06-26", "2019-05-20", 70.3)]
    [InlineData("2021-09-29", "2021-08-20", 81.5)]
    [InlineData("2023-06-07", "2023-05-01", 153.1)]
    public void Load_TheMeansThatCelesTrakPublishes(string week, string day, double mean)
    {
        var table = SpaceWeatherTable.Load($"Data/Sentinel1/spaceweather_{week}.txt");

        Assert.Equal(mean, table.GetSpaceWeather(TimeSystem.Time.Parse($"{day}T06:00:00Z")).F107A, 0.0501);
    }

    [Fact]
    public void Load_TheValuesOfTheFile()
    {
        var table = SpaceWeatherTable.Load(Excerpt);
        var weather = table.GetSpaceWeather(TimeSystem.Time.Parse("2019-06-26T06:00:00Z"));

        Assert.Equal(new DateOnly(2019, 3, 18), table.FirstDay);
        Assert.Equal(new DateOnly(2019, 7, 4), table.LastMeasuredDay);
        Assert.Equal(67.9, weather.F107); // observed on the 25th, not the 70.2 adjusted to 1 au
        Assert.Equal(5.0, weather.Ap);
    }

    [Fact]
    public void Parse_TheCurrentDayOfGfz_IsIgnored()
    {
        // The last line of GFZ's file while the day runs: Kp, ap, Ap and F10.7 missing
        var text = File.ReadAllText(Excerpt) + "2019 07 05 31962 31962.5 2536  4 -1.000 -1.000 -1.000 -1.000 -1.000 -1.000 -1.000 -1.000" +
                   "   -1   -1   -1   -1   -1   -1   -1   -1    -1  68     -1.0     -1.0 0\n";

        Assert.True(SpaceWeatherTable.TryParse(text, out var table));
        Assert.Equal(new DateOnly(2019, 7, 4), table.LastMeasuredDay);
        Assert.True(table.HasSameValues(SpaceWeatherTable.Load(Excerpt)));
    }

    [Theory]
    [InlineData("2019 06 26 31953", "2019 06 26", "line 104", "27 fields")]
    [InlineData("2019 06 26 31953", "2019 13 26 31953", "line 104", "not a date")]
    [InlineData("2019 06 26 31953", "2019 06 27 31953", "line 104", "2019-06-27 follows 2019-06-25")]
    [InlineData("     5  -1     68.0     70.3 2\n", "     x  -1     68.0     70.3 2\n", "line 104", "Ap 'x'")]
    [InlineData("     5  -1     68.0     70.3 2\n", "     5  -1      NaN     70.3 2\n", "line 104", "F10.7 'NaN'")]
    public void Parse_RefusesAnotherFormat_NamingTheLine(string text, string by, params string[] expected)
    {
        var file = File.ReadAllText(Excerpt).ReplaceLineEndings("\n"); // CRLF in a checkout on Windows
        Assert.Contains(text, file);
        var changed = file.Replace(text, by);

        var message = Assert.Throws<FormatException>(() => SpaceWeatherTable.Parse(changed)).Message;
        Assert.All(expected, part => Assert.Contains(part, message));
        Assert.False(SpaceWeatherTable.TryParse(changed, out var table));
        Assert.Null(table);
    }

    [Fact]
    public void NoTable()
    {
        Assert.Throws<FormatException>(() => SpaceWeatherTable.Parse("# a header only\n"));
        Assert.Throws<ArgumentNullException>(() => SpaceWeatherTable.Load(null));
        Assert.Throws<ArgumentNullException>(() => SpaceWeatherTable.Parse((string)null));
        Assert.Throws<ArgumentNullException>(() => SpaceWeatherTable.Parse((TextReader)null));
        Assert.Throws<FileNotFoundException>(() => SpaceWeatherTable.Load("Data/none.txt"));
        Assert.False(SpaceWeatherTable.TryLoad(null, out _));
        Assert.False(SpaceWeatherTable.TryLoad("Data/none.txt", out _));
        Assert.False(SpaceWeatherTable.TryParse((string)null, out _));
        Assert.False(SpaceWeatherTable.TryParse((TextReader)null, out _));
        Assert.True(SpaceWeatherTable.TryLoad(Excerpt, out _));
        Assert.Throws<ArgumentNullException>(() => new Nrlmsise00Model((SpaceWeatherTable)null));
    }

    [Fact]
    public void Model_TheValuesOfTheDay_BitForBit()
    {
        var table = SpaceWeatherTable.Load(Excerpt).KnownUntil(new DateOnly(2019, 6, 27));
        var model = new Nrlmsise00Model(table);
        var start = TimeSystem.Time.Parse("2019-06-25T00:00:00Z").ToTdb();

        // Every 5 h, forwards then backwards, across the last day measured
        foreach (int k in Enumerable.Range(0, 24).Concat(Enumerable.Range(0, 24).Reverse()))
        {
            var epoch = start.AddHours(5 * k);
            var context = AtmosphericContext.FromPlanetodetic(new Planetodetic(0.3 * k, 0.05 * k - 0.6, 700e3), epoch);
            var expected = new Nrlmsise00Model(table.GetSpaceWeather(epoch));

            Assert.Equal(expected.GetAtmosphere(context), model.GetAtmosphere(context));
            Assert.Equal(expected.GetDensity(context), model.GetDensity(context));
            Assert.Equal(expected.GetTemperature(context), model.GetTemperature(context));
            Assert.Equal(expected.GetPressure(context), model.GetPressure(context));
        }
    }

    [Fact]
    public void Model_SharedByThreads_BitForBit()
    {
        var table = Ramp(200);
        var shared = new Nrlmsise00Model(table);
        double Density(Nrlmsise00Model model, int i) =>
            model.GetDensity(AtmosphericContext.FromPlanetodetic(new Planetodetic(0.1, 0.2, 500e3), Noon(1 + i % 7)));
        var expected = Enumerable.Range(0, 7).Select(i => Density(new Nrlmsise00Model(table), i)).ToArray();

        // Each thread asks another day at each call: the day kept by the model changes under the others
        Parallel.For(0, 4000, i => Assert.Equal(expected[i % 7], Density(shared, i)));
        Assert.Equal(7, expected.Distinct().Count());
    }

    [Fact]
    public void Models_AreEquivalentByTheValuesOfTheirTables()
    {
        var model = new Nrlmsise00Model(Ramp(200));

        Assert.True(AtmosphericModelComparer.AreEquivalent(model, new Nrlmsise00Model(Ramp(200))));
        Assert.True(AtmosphericModelComparer.AreEquivalent(new Nrlmsise00Model(Ramp(120)), new Nrlmsise00Model(Ramp(200).KnownUntil(First.AddDays(119)))));
        Assert.False(AtmosphericModelComparer.AreEquivalent(model, new Nrlmsise00Model(Ramp(199))));
        Assert.False(AtmosphericModelComparer.AreEquivalent(model, new Nrlmsise00Model()));
        Assert.False(AtmosphericModelComparer.AreEquivalent(new Nrlmsise00Model(), model));
        var other = Enumerable.Range(0, 200).Select(i => new SpaceWeatherDay(First.AddDays(i), 100.0 + i, i == 150 ? 151 : i));
        Assert.False(AtmosphericModelComparer.AreEquivalent(model, new Nrlmsise00Model(new SpaceWeatherTable(other))));
    }
}
