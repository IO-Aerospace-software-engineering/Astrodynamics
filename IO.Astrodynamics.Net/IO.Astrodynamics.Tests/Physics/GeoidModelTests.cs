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
/// The thresholds of the geoid tests: twice the worst value measured, rounded up (Linux x64, 2026-12-17: rms 0.1329 m,
/// max 0.8260 m, bicubic 4.1e-14 m; to be confirmed on Windows x64 and macOS arm64 from the CI logs).
/// </summary>
internal static class GeoidThresholds
{
    internal const double California15Rms = 0.27;
    internal const double California15Max = 1.66;
    internal const double BicubicReference = 1.0e-13;
}
