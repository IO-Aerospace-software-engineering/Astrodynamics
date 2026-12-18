using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using IO.Astrodynamics.Physics;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Physics;

/// <summary>
/// The ISG reader and the bicubic of <see cref="GeoidModel"/> (#998), against NGA's EGM2008 test points of
/// <c>hsynth_WGS84</c> (as NRL's TrackerComponentLibrary quotes them), NGA's 2.5′ nodes and the numpy Catmull-Rom of
/// <c>tools/geoid_reference/geoid_measure.py</c>, on the frozen extracts of NGA's grid in <c>Data/Geoid</c>.
/// </summary>
public class GeoidModelTests
{
    internal const string California25 = "Data/Geoid/egm2008_california_2.5min.isg";
    internal const string California15 = "Data/Geoid/egm2008_california_15min.isg";
    internal const string Global2 = "Data/Geoid/egm2008_global_2deg.isg";
    private const string BicubicReference = "Data/Geoid/bicubic_reference_global_2deg.json";
    private const double Deg = IO.Astrodynamics.Constants.Deg2Rad;

    private readonly ITestOutputHelper _output;

    public GeoidModelTests(ITestOutputHelper output)
    {
        _output = output;
    }

    // NGA's EGM2008 test points of hsynth_WGS84 (degree 2190, isw = 82, tide free), latitude and longitude in degrees, N in m
    public static TheoryData<string, double, double, double> NgaTestPoints => new()
    {
        { California25, 37.0, 241.0, -26.151 },
        { California25, 37.0, -119.0, -26.151 },
        { California25, 36.0, 242.983333, -29.170 },
        { Global2, 90.0, 0.0, 14.899 },
        { Global2, -90.0, 359.983333, -30.150 },
        { Global2, -90.0, 0.0, -30.150 }
    };

    [Theory]
    [MemberData(nameof(NgaTestPoints))]
    public void NgaTestPoints_AreReadWithinTheirDigits(string file, double latitude, double longitude, double expected)
    {
        var model = GeoidModel.Load(file);
        double n = model.UndulationOnModelDatum(longitude * Deg, latitude * Deg);
        _output.WriteLine($"{file} ({latitude}, {longitude}): {n:F5} m, NGA {expected:F3} m, {n - expected:E2}");
        // NGA's values have three decimals (0.5 mm); the nodes four (%10.4f); (36°, 242.983333°) lies between nodes, where
        // the bicubic of the 2.5' grid was measured 0.2 mm from NGA's value (tools/geoid_reference)
        Assert.True(System.Math.Abs(n - expected) <= 0.0006, $"{n} against {expected}");
    }

    [Fact]
    public void Bicubic_MatchesTheIndependentReference()
    {
        var model = GeoidModel.Load(Global2);
        using var document = JsonDocument.Parse(File.ReadAllText(BicubicReference));
        double worst = 0.0;
        int count = 0;
        foreach (var point in document.RootElement.GetProperty("points").EnumerateArray())
        {
            double latitude = point.GetProperty("latitude").GetDouble();
            double longitude = point.GetProperty("longitude").GetDouble();
            double expected = point.GetProperty("undulation").GetDouble();
            double n = model.UndulationOnModelDatum(longitude * Deg, latitude * Deg);
            worst = System.Math.Max(worst, System.Math.Abs(n - expected));
            count++;
        }

        _output.WriteLine($"{count} points, worst {worst:E3} m");
        Assert.Equal(208, count);
        // The same arithmetic in another implementation: the rounding of the angles converted to radians and back
        Assert.True(worst <= GeoidThresholds.BicubicReference, $"worst {worst}");
    }

    [Fact]
    public void Grid15_AgainstTheSkippedNodesOf25_WithinTheMeasuredError()
    {
        var coarse = GeoidModel.Load(California15);
        var fine = GeoidModel.Load(California25);
        var nodes = Nodes(California25);
        double sumSquares = 0.0, worst = 0.0;
        int count = 0;
        for (int i = 0; i < nodes.GetLength(0); i++)
        {
            for (int j = 0; j < nodes.GetLength(1); j++)
            {
                if (i % 6 == 0 && j % 6 == 0)
                {
                    continue;
                }

                double latitude = 39.0 - i * 2.5 / 60.0, longitude = -121.0 + j * 2.5 / 60.0;
                double n = coarse.UndulationOnModelDatum(longitude * Deg, latitude * Deg);
                double d = n - nodes[i, j];
                sumSquares += d * d;
                worst = System.Math.Max(worst, System.Math.Abs(d));
                count++;
                // the 2.5' grid gives its own nodes
                Assert.True(System.Math.Abs(fine.UndulationOnModelDatum(longitude * Deg, latitude * Deg) - nodes[i, j]) <= 1e-5);
            }
        }

        double rms = System.Math.Sqrt(sumSquares / count);
        _output.WriteLine($"15' against 2.5' nodes: {count} nodes, rms {rms:F4} m, max {worst:F4} m");
        Assert.True(rms <= GeoidThresholds.California15Rms, $"rms {rms}");
        Assert.True(worst <= GeoidThresholds.California15Max, $"max {worst}");
    }

    [Fact]
    public void Header_IsRead()
    {
        var model = GeoidModel.Load(California25);
        Assert.Equal("EGM2008", model.Name);
        Assert.Equal(TideSystem.TideFree, model.TideSystem);
        Assert.False(model.IsQuasiGeoid);
        Assert.Null(model.ReferenceFrame);
        Assert.Null(model.HeightDatum);
        Assert.Same(IO.Astrodynamics.Coordinates.ReferenceEllipsoid.Wgs84, model.Datum);
    }

    [Fact]
    public void RegionalGrid_ValuesInsideOnly()
    {
        var model = GeoidModel.Load(California25);
        var nodes = Nodes(California25);
        // the corners and the edges are the nodes
        Assert.Equal(nodes[0, 0], model.UndulationOnModelDatum(-121.0 * Deg, 39.0 * Deg), 1e-5);
        Assert.Equal(nodes[96, 144], model.UndulationOnModelDatum(-115.0 * Deg, 35.0 * Deg), 1e-5);
        Assert.Equal(nodes[96, 0], model.UndulationOnModelDatum(239.0 * Deg, 35.0 * Deg), 1e-5);
        // outside: no value
        Assert.True(double.IsNaN(model.UndulationOnModelDatum(-121.01 * Deg, 37.0 * Deg)));
        Assert.True(double.IsNaN(model.UndulationOnModelDatum(-114.99 * Deg, 37.0 * Deg)));
        Assert.True(double.IsNaN(model.UndulationOnModelDatum(-118.0 * Deg, 39.01 * Deg)));
        Assert.True(double.IsNaN(model.UndulationOnModelDatum(-118.0 * Deg, 34.99 * Deg)));
        // in the first cell the stencil leaves the grid: the bilinear of the corners
        double u = 0.3, v = 0.6, step = 2.5 / 60.0;
        double expected = (1 - u) * ((1 - v) * nodes[0, 0] + v * nodes[0, 1]) + u * ((1 - v) * nodes[1, 0] + v * nodes[1, 1]);
        Assert.Equal(expected, model.UndulationOnModelDatum((-121.0 + v * step) * Deg, (39.0 - u * step) * Deg), 1e-6);
    }

    [Fact]
    public void GlobalGrid_WrapsAndCrossesThePoles()
    {
        var model = GeoidModel.Load(Global2);
        // the antimeridian and any turn of the longitude
        Assert.Equal(model.UndulationOnModelDatum(180.0 * Deg, 13.0 * Deg), model.UndulationOnModelDatum(-180.0 * Deg, 13.0 * Deg), 9);
        Assert.Equal(model.UndulationOnModelDatum(10.0 * Deg, -41.0 * Deg), model.UndulationOnModelDatum((10.0 + 720.0) * Deg, -41.0 * Deg), 9);
        Assert.Equal(model.UndulationOnModelDatum(10.0 * Deg, -41.0 * Deg), model.UndulationOnModelDatum((10.0 - 360.0) * Deg, -41.0 * Deg), 9);
        // a pole is one value whatever the longitude
        Assert.Equal(model.UndulationOnModelDatum(0.0, IO.Astrodynamics.Constants.HalfPi),
            model.UndulationOnModelDatum(2.0, IO.Astrodynamics.Constants.HalfPi), 4);
        Assert.False(double.IsNaN(model.UndulationOnModelDatum(1.0, -IO.Astrodynamics.Constants.HalfPi)));
    }

    [Fact]
    public void Angles_AreChecked()
    {
        Assert.Equal("longitude", Assert.Throws<ArgumentOutOfRangeException>(() => GeoidModel.CheckAngles(double.NaN, 0.0)).ParamName);
        Assert.Equal("longitude", Assert.Throws<ArgumentOutOfRangeException>(() => GeoidModel.CheckAngles(double.PositiveInfinity, 0.0)).ParamName);
        Assert.Equal("latitude", Assert.Throws<ArgumentOutOfRangeException>(() => GeoidModel.CheckAngles(0.0, double.NaN)).ParamName);
        Assert.Equal("latitude", Assert.Throws<ArgumentOutOfRangeException>(() => GeoidModel.CheckAngles(0.0, 1.6)).ParamName);
        Assert.Equal("latitude", Assert.Throws<ArgumentOutOfRangeException>(() => GeoidModel.CheckAngles(0.0, -1.6)).ParamName);
        GeoidModel.CheckAngles(1e6, IO.Astrodynamics.Constants.HalfPi);
        GeoidModel.CheckAngles(-1e6, -IO.Astrodynamics.Constants.HalfPi);
    }

    // ---- The reader ------------------------------------------------------------------------------------------------

    // A small grid: 3 rows (10° N to 8° N), 4 columns (20° E to 23° E), 1° steps
    private static readonly (string Key, string Sep, string Value)[] SmallHead =
    [
        ("model name", ":", "TEST"), ("model year", ":", "2026"), ("model type", ":", "gravimetric"),
        ("data type", ":", "geoid"), ("data units", ":", "meters"), ("data format", ":", "grid"),
        ("data ordering", ":", "N-to-S, W-to-E"), ("ref ellipsoid", ":", "GRS80"), ("ref frame", ":", "ITRF2014"),
        ("height datum", ":", "NGF-IGN69"), ("tide system", ":", "mean-tide"), ("coord type", ":", "geodetic"),
        ("coord units", ":", "deg"), ("map projection", ":", "---"), ("EPSG code", ":", "---"),
        ("lat min", "=", "8.000000"), ("lat max", "=", "10.000000"), ("lon min", "=", "20.000000"),
        ("lon max", "=", "23.000000"), ("delta lat", "=", "1.000000"), ("delta lon", "=", "1.000000"),
        ("nrows", "=", "3"), ("ncols", "=", "4"), ("nodata", "=", "-9999.0000"), ("creation date", "=", "17/12/2026"),
        ("ISG format", "=", "2.0")
    ];

    private static readonly string[] SmallData =
    [
        "   1.0000    2.0000    3.0000    4.0000",
        "   5.0000    6.0000    7.0000    8.0000",
        "   9.0000   10.0000   11.0000   12.0000"
    ];

    // The text of the small grid, a keyword replaced (null value: removed), the data replaced; the header starts at line 3
    private static string Small(string key = null, string value = null, string[] data = null, string extraHeader = null)
    {
        var text = new StringBuilder();
        text.Append("A comment.\nLicence: test data.\nbegin_of_head ====\n");
        foreach (var (k, s, v) in SmallHead)
        {
            if (k == key)
            {
                if (value != null)
                {
                    text.Append($"{k,-14} {s} {value}\n");
                }

                continue;
            }

            text.Append($"{k,-14} {s} {v}\n");
        }

        if (extraHeader != null)
        {
            text.Append(extraHeader).Append('\n');
        }

        text.Append("end_of_head ====\n");
        foreach (var line in data ?? SmallData)
        {
            text.Append(line).Append('\n');
        }

        return text.ToString();
    }

    // The text of the small grid with several keywords replaced
    private static string SmallWith(params (string Key, string Value)[] replaced)
    {
        var text = new StringBuilder("begin_of_head\n");
        foreach (var (k, s, v) in SmallHead)
        {
            var match = replaced.FirstOrDefault(r => r.Key == k);
            text.Append($"{k,-14} {s} {match.Value ?? v}\n");
        }

        text.Append("end_of_head\n");
        foreach (var line in SmallData)
        {
            text.Append(line).Append('\n');
        }

        return text.ToString();
    }

    [Fact]
    public void SmallGrid_IsReadWithItsHeader()
    {
        var model = GeoidModel.Parse(Small());
        Assert.Equal("TEST", model.Name);
        Assert.Same(IO.Astrodynamics.Coordinates.ReferenceEllipsoid.Grs80, model.Datum);
        Assert.Equal(TideSystem.MeanTide, model.TideSystem);
        Assert.Equal("ITRF2014", model.ReferenceFrame);
        Assert.Equal("NGF-IGN69", model.HeightDatum);
        Assert.Equal(1.0, model.UndulationOnModelDatum(20.0 * Deg, 10.0 * Deg), 6);
        Assert.Equal(12.0, model.UndulationOnModelDatum(23.0 * Deg, 8.0 * Deg), 6);
        // a plane is its own bicubic and bilinear: N = 1 + (10 − φ) 4 + (λ − 20)
        Assert.Equal(1.0 + 0.5 * 4 + 1.5, model.UndulationOnModelDatum(21.5 * Deg, 9.5 * Deg), 9);
        Assert.Equal(1.0 + 1.25 * 4 + 0.75, model.UndulationOnModelDatum(20.75 * Deg, 8.75 * Deg), 9);
    }

    [Theory]
    [InlineData("data type", "quasi-geoid", true)]
    [InlineData("data type", "Geoid", false)]
    public void DataType_GeoidOrQuasiGeoid(string key, string value, bool quasi)
    {
        Assert.Equal(quasi, GeoidModel.Parse(Small(key, value)).IsQuasiGeoid);
    }

    [Theory]
    [InlineData("tide-free", TideSystem.TideFree)]
    [InlineData("Tide Free", TideSystem.TideFree)]
    [InlineData("non-tidal", TideSystem.TideFree)]
    [InlineData("zero-tide", TideSystem.ZeroTide)]
    [InlineData("mean-tide", TideSystem.MeanTide)]
    public void TideSystems_AreRead(string value, TideSystem expected)
    {
        Assert.Equal(expected, GeoidModel.Parse(Small("tide system", value)).TideSystem);
    }

    [Theory]
    [InlineData("WGS84", "WGS84")]
    [InlineData("WGS 84", "WGS84")]
    [InlineData("wgs-84", "WGS84")]
    [InlineData("GRS 1980", "GRS80")]
    [InlineData("GRS80", "GRS80")]
    public void Ellipsoids_AreRead(string value, string expected)
    {
        Assert.Equal(expected, GeoidModel.Parse(Small("ref ellipsoid", value)).Datum.Name);
    }

    [Fact]
    public void Dms_IsRead()
    {
        var text = Small("coord units", "dms")
            .Replace("8.000000", "8°00'00\"").Replace("10.000000", "10°00'00\"").Replace("20.000000", "20°00'00\"")
            .Replace("23.000000", "23°00'00\"").Replace("1.000000", "1°00'00\"");
        var model = GeoidModel.Parse(text);
        Assert.Equal(6.0, model.UndulationOnModelDatum(21.0 * Deg, 9.0 * Deg), 6);
    }

    [Fact]
    public void Nodata_IsNoValue_AndTheBilinearNextToIt()
    {
        string[] data = ["   1.0000    2.0000    3.0000    4.0000", "   5.0000    6.0000    7.0000    8.0000", "   9.0000   10.0000   11.0000 -9999.0000"];
        var model = GeoidModel.Parse(Small(data: data));
        Assert.True(double.IsNaN(model.UndulationOnModelDatum(22.5 * Deg, 8.5 * Deg)));
        Assert.True(double.IsNaN(model.UndulationOnModelDatum(23.0 * Deg, 8.0 * Deg)));
        // a cell whose stencil touches the nodata knot: the bilinear of its corners, the plane
        Assert.Equal(1.0 + 1.5 * 4 + 1.5, model.UndulationOnModelDatum(21.5 * Deg, 8.5 * Deg), 9);
    }

    public static TheoryData<string, int> Malformed => new()
    {
        { Small("ISG format", "1.01"), 29 },
        { Small("data format", "sparse"), 9 },
        { Small("coord type", "projected"), 15 },
        { Small("data units", "feet"), 8 },
        { Small("data ordering", "S-to-N, W-to-E"), 10 },
        { Small("data type", "gravity"), 7 },
        { Small("ref ellipsoid", "Clarke 1880"), 11 },
        { Small("tide system", "---"), 14 },
        { Small("coord units", "meters"), 16 },
        { Small("lat min", "abc"), 19 },
        { Small("nrows", "3.5"), 25 },
        { Small("nodata", "NaN"), 27 },
        { Small("nrows", "4"), 23 },
        { Small("ncols", "5"), 24 },
        { Small("delta lat", "0.900000"), 23 },
        { Small("lat max", "91.000000"), 20 },
        { Small("lon max", "390.000000"), 22 },
        { Small("nrows", "1", data: ["   1.0000    2.0000    3.0000    4.0000"]), 25 },
        { Small(extraHeader: "a line without separator"), 30 },
        { Small(extraHeader: "tide system : tide-free"), 30 },
        { Small(data: ["   1.0000    2.0000    3.0000", "   5.0000    6.0000    7.0000    8.0000", "   9.0000   10.0000   11.0000   12.0000"]), 31 },
        { Small(data: ["   1.0000    2.0000    3.0000    4.0000    5.0000", "   5.0000    6.0000    7.0000    8.0000", "   9.0000   10.0000   11.0000   12.0000"]), 31 },
        { Small(data: ["   1.0000    2.0000    x    4.0000", "   5.0000    6.0000    7.0000    8.0000", "   9.0000   10.0000   11.0000   12.0000"]), 31 },
        { Small(data: ["   1.0000    2.0000    3.0000    4.0000", "   5.0000    6.0000    7.0000    8.0000", "   9.0000   10.0000   11.0000   12.0000", "   1.0000    2.0000    3.0000    4.0000"]), 34 }
    };

    [Theory]
    [MemberData(nameof(Malformed))]
    public void Malformed_ThrowsNamingTheLine(string text, int line)
    {
        var exception = Assert.Throws<FormatException>(() => GeoidModel.Parse(text));
        _output.WriteLine(exception.Message);
        Assert.StartsWith($"Line {line}:", exception.Message);
        Assert.False(GeoidModel.TryParse(text, out var model));
        Assert.Null(model);
    }

    [Theory]
    [InlineData("data type")]
    [InlineData("tide system")]
    [InlineData("nodata")]
    [InlineData("isg format")]
    public void MissingKeyword_Throws(string key)
    {
        var exception = Assert.Throws<FormatException>(() => GeoidModel.Parse(Small(key == "isg format" ? "ISG format" : key, null)));
        Assert.Contains("lacks", exception.Message);
    }

    [Fact]
    public void TooFewRows_HeadOrEnd_Throw()
    {
        Assert.Contains("data rows", Assert.Throws<FormatException>(() => GeoidModel.Parse(Small(data: SmallData[..2]))).Message);
        Assert.Contains("begin_of_head", Assert.Throws<FormatException>(() => GeoidModel.Parse("no head\n")).Message);
        Assert.Contains("end_of_head", Assert.Throws<FormatException>(() => GeoidModel.Parse("begin_of_head\nmodel name : X\n")).Message);
    }

    [Fact]
    public void ByteOrderMark_BlankLines_AndKeysInAnyCase_AreAccepted()
    {
        string text = "\uFEFF" + Small().Replace("tide system", "Tide  System").Replace("end_of_head ====\n", "\nend_of_head ====\n\n") + "\n\n";
        Assert.Equal(TideSystem.MeanTide, GeoidModel.Parse(text).TideSystem);
    }

    [Fact]
    public void TryLoadAndTryParse()
    {
        Assert.True(GeoidModel.TryLoad(California15, out var loaded));
        Assert.Equal("EGM2008", loaded.Name);
        Assert.False(GeoidModel.TryLoad(null, out var none));
        Assert.Null(none);
        Assert.False(GeoidModel.TryLoad("Data/Geoid/missing.isg", out none));
        string bad = Path.Combine(Path.GetTempPath(), $"geoid-{Guid.NewGuid():N}.isg");
        File.WriteAllText(bad, Small("nrows", "7"));
        try
        {
            Assert.False(GeoidModel.TryLoad(bad, out none));
        }
        finally
        {
            File.Delete(bad);
        }

        Assert.True(GeoidModel.TryParse(Small(), out var parsed));
        Assert.Equal("TEST", parsed.Name);
        Assert.False(GeoidModel.TryParse((string)null, out none));
        Assert.False(GeoidModel.TryParse((TextReader)null, out none));
        Assert.True(GeoidModel.TryParse(new StringReader(Small()), out parsed));
        Assert.Throws<ArgumentNullException>(() => GeoidModel.Load(null));
        Assert.Throws<ArgumentNullException>(() => GeoidModel.Parse((string)null));
        Assert.Throws<ArgumentNullException>(() => GeoidModel.Parse((TextReader)null));
    }

    // ---- The examples of the format and the review of #998 -------------------------------------------------------

    private const string ExampleData =
        "   30.1234    31.2222    32.3456    33.4444    34.5678    36.6666\n" +
        "   41.1111    42.2345    43.3333    44.4567    45.5555    46.6789\n" +
        "   51.4321    52.9753    53.6543    54.8642 -9999.0000 -9999.0000\n" +
        "   61.9999    62.8888    63.7777    64.6666 -9999.0000 -9999.0000\n";

    private static string Example(string ordering, string units, string latMin, string latMax, string lonMin, string lonMax, string delta) =>
        "These data are freely available under a Creative Commons Attribution 4.0\nInternational Licence (CC BY 4.0)\n\n" +
        "begin_of_head ================================================\n" +
        "model name     : EXAMPLE\nmodel year     : 2020\nmodel type     : gravimetric\ndata type      : geoid\n" +
        "data units     : meters\ndata format    : grid\n" +
        $"data ordering  : {ordering}\n" +
        "ref ellipsoid  : GRS80\nref frame      : ITRF2014\nheight datum   : ---\ntide system    : mean-tide\n" +
        "coord type     : geodetic\n" +
        $"coord units    : {units}\n" +
        "map projection : ---\nEPSG code      : 7912\n" +
        $"lat min        = {latMin}\nlat max        = {latMax}\nlon min        = {lonMin}\nlon max        = {lonMax}\n" +
        $"delta lat      = {delta}\ndelta lon      = {delta}\n" +
        "nrows          =           4\nncols          =           6\nnodata         =  -9999.0000\n" +
        "creation date  =  31/05/2020\nISG format     =         2.0\n" +
        "end_of_head ==================================================\n" + ExampleData + "\n\n";

    // Examples 1 (dms, the extent of the cells) and 2 (deg, "N-S, W-E", the extent of the nodes) of the ISG format v2.0:
    // the same data, the same values at the nodes 40° N to 41° N, 120° E to 121.667° E, nodata in the last two columns of
    // the two southern rows
    [Fact]
    public void FormatExamples1And2_AreTheSameGrid()
    {
        var example1 = GeoidModel.Parse(Example("N-to-S, W-to-E", "dms", "  39°50'00\"", "  41°10'00\"", " 119°50'00\"", " 121°50'00\"", "   0°20'00\""));
        var example2 = GeoidModel.Parse(Example("N-S, W-E", "deg", "  40.000000", "  41.000000", " 120.000000", " 121.666667", "   0.333333"));
        double third = 1.0 / 3.0;
        for (int i = 0; i < 4; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                double latitude = (41.0 - i * third) * Deg, longitude = (120.0 + j * third) * Deg;
                double one = example1.UndulationOnModelDatum(longitude, latitude);
                double two = example2.UndulationOnModelDatum(longitude, latitude);
                if (i >= 2 && j >= 4)
                {
                    Assert.True(double.IsNaN(one) && double.IsNaN(two));
                    continue;
                }

                double expected = double.Parse(ExampleData.Split('\n')[i].Split(' ', StringSplitOptions.RemoveEmptyEntries)[j], CultureInfo.InvariantCulture);
                Assert.Equal(expected, one, 4);
                Assert.Equal(expected, two, 4);
            }
        }

        Assert.True(double.IsNaN(example1.UndulationOnModelDatum(119.9 * Deg, 40.5 * Deg)));
        Assert.Equal(example1.UndulationOnModelDatum(120.5 * Deg, 40.5 * Deg), example2.UndulationOnModelDatum(120.5 * Deg, 40.5 * Deg), 6);
    }

    // The separators of dms other than ASCII: the typographic ones of the format's text and a Latin-1 degree sign read
    // as UTF-8 (U+FFFD)
    [Theory]
    [InlineData("\u2019", "\u201D")]
    [InlineData("\u2032", "\u2033")]
    public void Dms_TypographicSeparators(string minute, string second)
    {
        string text = Example("N-to-S, W-to-E", "dms", $"  39\uFFFD50{minute}00{second}", $"  41º10{minute}00{second}", $" 119°50{minute}00{second}",
            $" 121°50{minute}00{second}", $"   0°20{minute}00{second}");
        Assert.Equal(30.1234, GeoidModel.Parse(text).UndulationOnModelDatum(120.0 * Deg, 41.0 * Deg), 4);
    }

    // A global grid in deg without the column of +360°: the rounding of %11.6f over thousands of columns
    [Theory]
    [InlineData(0.0, 359.958333, 8640, 2.5)]
    [InlineData(-179.979167, 179.979167, 8640, 2.5)]
    [InlineData(0.0, 359.983333, 21600, 1.0)]
    public void GlobalGridInDeg_WithoutTheRepeatedColumn_Wraps(double lonMin, double lonMax, int columns, double minutes)
    {
        var text = new StringBuilder();
        text.Append("begin_of_head\n");
        foreach (var (k, s, v) in SmallHead)
        {
            string value = k switch
            {
                "lat min" => "-1.000000", "lat max" => "1.000000",
                "lon min" => lonMin.ToString("F6", CultureInfo.InvariantCulture), "lon max" => lonMax.ToString("F6", CultureInfo.InvariantCulture),
                "delta lat" => "1.000000", "delta lon" => (minutes / 60.0).ToString("F6", CultureInfo.InvariantCulture),
                "nrows" => "3", "ncols" => columns.ToString(CultureInfo.InvariantCulture), _ => v
            };
            text.Append($"{k,-14} {s} {value}\n");
        }

        text.Append("end_of_head\n");
        // N = the column index: the seam lies between the last column and the first
        string row = string.Join(' ', Enumerable.Range(0, columns).Select(j => j.ToString("F4", CultureInfo.InvariantCulture)));
        for (int i = 0; i < 3; i++)
        {
            text.Append(row).Append('\n');
        }

        var model = GeoidModel.Parse(text.ToString());
        double seam = lonMin + 360.0 - 0.5 * minutes / 60.0;
        double n = model.UndulationOnModelDatum(seam * Deg, 0.0);
        Assert.False(double.IsNaN(n));
        // the bilinear of the two columns across the seam would be (columns − 1) / 2; the bicubic of the stencil on both sides
        Assert.InRange(n, 0.0, columns - 1.0);
        Assert.True(model.Covers(seam * Deg, 0.0));
    }

    // A regional grid written in 0..360 across the antimeridian, a grid that stops short of the poles
    [Fact]
    public void RegionalAcrossTheAntimeridian_AndShortOfThePoles()
    {
        var model = GeoidModel.Parse(SmallWith(("lon min", "179.000000"), ("lon max", "182.000000"), ("lat min", "87.000000"),
            ("lat max", "89.000000")));
        // N = 1 + (89 − φ) 4 + (λ − 179), a plane, across 180°
        Assert.Equal(1.0 + 0.5 * 4 + 1.5, model.UndulationOnModelDatum(-179.5 * Deg, 88.5 * Deg), 9);
        Assert.Equal(1.0 + 0.5 * 4 + 0.5, model.UndulationOnModelDatum(179.5 * Deg, 88.5 * Deg), 9);
        Assert.True(double.IsNaN(model.UndulationOnModelDatum(0.0, 89.5 * Deg)));
        Assert.True(double.IsNaN(model.UndulationOnModelDatum(-177.5 * Deg, 88.0 * Deg)));
    }

    // A header that agrees with itself but announces more nodes than an array holds, or rows the text lacks
    [Fact]
    public void OversizedHeader_IsAFormatException()
    {
        string huge = SmallWith(("delta lat", "0.000010"), ("delta lon", "0.000010"), ("nrows", "200001"), ("ncols", "300001"));
        Assert.Contains("more than an array holds", Assert.Throws<FormatException>(() => GeoidModel.Parse(huge)).Message);
        Assert.False(GeoidModel.TryParse(huge, out _));
        string announced = SmallWith(("delta lat", "0.000200"), ("delta lon", "0.000200"), ("nrows", "10001"), ("ncols", "15001"));
        // the first data line of 4 values refuses it, before any of the 10001 x 15001 nodes is allocated
        Assert.Contains("values where ncols gives 15001", Assert.Throws<FormatException>(() => GeoidModel.Parse(announced)).Message);
    }

    // A global grid of a plane in latitude (N = latitude in degrees), its rows short of the poles or reaching one with two
    // rows: the stencil that would cross a pole it does not reach, or mirror a row it does not hold, takes the bilinear
    [Theory]
    [InlineData(-80.0, 80.0, 17)]
    [InlineData(89.0, 90.0, 2)]
    public void GlobalGrid_ThePolesItDoesNotReach(double latMin, double latMax, int rows)
    {
        double step = (latMax - latMin) / (rows - 1);
        var text = new StringBuilder();
        text.Append("begin_of_head\n");
        foreach (var (k, sep, v) in SmallHead)
        {
            string value = k switch
            {
                "lat min" => latMin.ToString("F6", CultureInfo.InvariantCulture), "lat max" => latMax.ToString("F6", CultureInfo.InvariantCulture),
                "lon min" => "-180.000000", "lon max" => "180.000000", "delta lat" => step.ToString("F6", CultureInfo.InvariantCulture),
                "delta lon" => "90.000000", "nrows" => rows.ToString(CultureInfo.InvariantCulture), "ncols" => "5", _ => v
            };
            text.Append($"{k,-14} {sep} {value}\n");
        }

        text.Append("end_of_head\n");
        for (int i = 0; i < rows; i++)
        {
            double latitude = latMax - i * step;
            text.Append(string.Join(' ', Enumerable.Repeat(latitude.ToString("F4", CultureInfo.InvariantCulture), 5))).Append('\n');
        }

        var model = GeoidModel.Parse(text.ToString());
        double near = latMax - 0.25 * step;
        // a plane in latitude: the bilinear and the bicubic both give the latitude
        Assert.Equal(near, model.UndulationOnModelDatum(10.0 * Deg, near * Deg), 9);
        if (latMax < 90.0)
        {
            Assert.True(double.IsNaN(model.UndulationOnModelDatum(0.0, 85.0 * Deg)));
        }
    }

    [Theory]
    [InlineData("1°2'3\"4")]
    [InlineData("10°75'00\"")]
    [InlineData("10°20'60\"")]
    [InlineData("°'\"")]
    public void Dms_Malformed_NamesTheLine(string value)
    {
        string text = Example("N-to-S, W-to-E", "dms", "  39°50'00\"", value, " 119°50'00\"", " 121°50'00\"", "   0°20'00\"");
        var exception = Assert.Throws<FormatException>(() => GeoidModel.Parse(text));
        Assert.Contains("lat max", exception.Message);
        Assert.Contains("is not an angle in dms", exception.Message);
    }

    [Fact]
    public void Dms_WithoutTheSecondsMark_IsRead()
    {
        var model = GeoidModel.Parse(Example("N-to-S, W-to-E", "dms", "  39°50'00", "  41°10'00", " 119°50'00", " 121°50'00", "   0°20'00"));
        Assert.Equal(30.1234, model.UndulationOnModelDatum(120.0 * Deg, 41.0 * Deg), 4);
    }

    // The nodes of an ISG file written by geoid_measure.py isg, read independently of GeoidModel
    internal static double[,] Nodes(string path)
    {
        var lines = File.ReadAllText(path).Split("end_of_head")[1].Split('\n').Skip(1).Where(l => l.Trim().Length > 0).ToArray();
        var rows = lines.Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray()).ToArray();
        var nodes = new double[rows.Length, rows[0].Length];
        for (int i = 0; i < rows.Length; i++)
        {
            for (int j = 0; j < rows[i].Length; j++)
            {
                nodes[i, j] = rows[i][j];
            }
        }

        return nodes;
    }
}

/// <summary>
/// The thresholds of the geoid tests: twice the worst value of Linux x64, Windows x64 and macOS arm64, rounded up (CI run
/// 50047612875, 2026-12-17, the same on the three: the 15′ grid against the 2.5′ nodes rms 0.1327 m, max 0.8260 m; the
/// bicubic against the numpy reference 4.086e-14 m).
/// </summary>
internal static class GeoidThresholds
{
    internal const double California15Rms = 0.27;
    internal const double California15Max = 1.66;
    internal const double BicubicReference = 8.2e-14;
}
