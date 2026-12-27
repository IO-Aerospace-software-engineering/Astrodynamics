// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.CCSDS.OEM;

/// <summary>
/// The states of an OEM between two of its lines. The reference is the exact polynomial through the numbers of the document, solved in
/// rational numbers by <c>tools/oem_reference/interpolation.py</c>, on the states CSPICE takes for its SPK types 9 and 13.
/// </summary>
public class OemInterpolationTests
{
    private const string Folder = "Data/OemReference";
    private const string DateFormat = "yyyy-MM-ddTHH:mm:ss.fffffff";

    // Worst 1.47e-9 m and 7.9e-11 m/s on Linux x64, two units in the last place of a position of 5e6 m, and that rounding over the
    // interval in the velocity; twice the worst
    private const double Position = 3.0e-9;
    private const double Velocity = 1.6e-10;

    private readonly ITestOutputHelper _output;

    public OemInterpolationTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static string Document(string interpolation, string degree, string? document = null) =>
        (document ?? File.ReadAllText(Path.Combine(Folder, "interpolation.oem"))).ReplaceLineEndings("\n")
        .Replace("INTERPOLATION = HERMITE\nINTERPOLATION_DEGREE = 7\n",
            (interpolation.Length > 0 ? $"INTERPOLATION = {interpolation}\n" : "") + (degree.Length > 0 ? $"INTERPOLATION_DEGREE = {degree}\n" : ""));

    private static DateTime Date(string text) => DateTime.ParseExact(text, DateFormat, CultureInfo.InvariantCulture);

    [Fact]
    public void GetStateVector_IsThePolynomialThroughTheStatesAround()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var (position, velocity, count) = (0.0, 0.0, 0);
        foreach (var group in File.ReadLines(Path.Combine(Folder, "interpolation.csv")).Skip(1).Select(l => l.Split(',')).GroupBy(l => (l[0], l[1])))
        {
            // In any time scale, and through UTC
            var oem = Oem.Parse(Document(group.Key.Item1, group.Key.Item2));
            foreach (var line in group)
            {
                var values = line.Skip(3).Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
                var epoch = new TimeSystem.Time(Date(line[2]), TimeScale.TAI);
                foreach (var asked in new[] { epoch, epoch.ToUtc(), epoch.ConvertTo(TimeScale.GPS) })
                {
                    var state = oem.GetStateVector(asked, earth);
                    Assert.Equal(asked.Scale, state.Epoch.Scale);
                    position = System.Math.Max(position, (state.Position - new Astrodynamics.Math.Vector3(values[0], values[1], values[2])).Magnitude());
                    velocity = System.Math.Max(velocity, (state.Velocity - new Astrodynamics.Math.Vector3(values[3], values[4], values[5])).Magnitude());
                    count++;
                }
            }
        }

        _output.WriteLine($"MEASURE oem-interpolation position={position:E3} velocity={velocity:E3} count={count}");
        Assert.Equal(6 * 12 * 3, count);
        Assert.InRange(position, 0, Position);
        Assert.InRange(velocity, 0, Velocity);
    }

    // Without INTERPOLATION, and without a degree, the library takes HERMITE of degree 7; the values are read in any case
    [Theory]
    [InlineData("", "")]
    [InlineData("HERMITE", "")]
    [InlineData(" Hermite ", "7")]
    [InlineData("HERMITE", "6")]
    public void TheDefaultInterpolation_IsHermiteOfDegreeSeven(string interpolation, string degree)
    {
        var epoch = new TimeSystem.Time(Date("2026-03-01T12:06:37.2500000"), TimeScale.TAI);
        var expected = Oem.Parse(Document("HERMITE", "7")).GetStateVector(epoch);
        var state = Oem.Parse(Document(interpolation, degree), new CcsdsReadOptions { ValidateSchema = false }).GetStateVector(epoch);
        Assert.Equal(expected.Position, state.Position);
        Assert.Equal(expected.Velocity, state.Velocity);
    }

    [Fact]
    public void AtTheDateOfAState_ItIsThatState()
    {
        foreach (var interpolation in new[] { "HERMITE", "LAGRANGE", "LINEAR" })
        {
            var oem = Oem.Parse(Document(interpolation, "7"));
            var expected = oem.Segments[0].ToStateVectors();
            Assert.Equal(14, expected.Count);
            Assert.All(expected, state =>
            {
                Assert.Equal(state.Position, oem.GetStateVector(state.Epoch).Position);
                Assert.Equal(state.Velocity, oem.GetStateVector(state.Epoch).Velocity);
            });
        }
    }

    // A block of two states: every method on what there is, the cubic of Hermite and the line of the others
    [Theory]
    [InlineData("HERMITE", 1.0e3 * (7.0 * 0.5 + 10.0 * 0.5 + (1.0 - 3.0) * 60.0 / 8.0))]
    [InlineData("LAGRANGE", 8500.0)]
    [InlineData("LINEAR", 8500.0)]
    public void ABlockOfTwoStates_IsReadWithBoth(string interpolation, double middle)
    {
        var head = Document(interpolation, "7");
        head = head[..(head.IndexOf("META_STOP\n", StringComparison.Ordinal) + 10)].Replace("T12:13:00.0000000", "T12:01:00.0000000");
        var oem = Oem.Parse(head + "2026-03-01T12:00:00 7.0 0.0 0.0 1.0 0.0 0.0\n2026-03-01T12:01:00 10.0 0.0 0.0 3.0 0.0 0.0\n");
        Assert.Equal(interpolation != "LINEAR", oem.Validate().Warnings.Any());
        Assert.Equal(middle, oem.GetStateVector(new TimeSystem.Time(new DateTime(2026, 3, 1, 12, 0, 30), TimeScale.TAI)).Position.X, 1e-9);
    }

    [Fact]
    public void TheUseableSpan_BoundsTheReads()
    {
        var text = Document("HERMITE", "7").Replace("STOP_TIME = 2026-03-01T12:13:00.0000000", "USEABLE_START_TIME = 2026-03-01T12:01:00\nUSEABLE_STOP_TIME = 2026-03-01T12:12:00\nSTOP_TIME = 2026-03-01T12:13:00");
        var oem = Oem.Parse(text);
        TimeSystem.Time At(int minutes, long ticks = 0) => new(new DateTime(2026, 3, 1, 12, minutes, 0).AddTicks(ticks), TimeScale.TAI);
        Assert.Equal(new Window(At(1), At(12)), oem.Segments[0].GetUseableWindow());

        // The states outside it serve the interpolation: the same numbers as without it
        var whole = Oem.Parse(Document("HERMITE", "7"));
        Assert.Equal(new Window(At(0), At(13)), whole.Segments[0].GetUseableWindow());
        foreach (var epoch in new[] { At(1), At(1, 1), At(11), At(12, -1), At(12) })
        {
            Assert.Equal(whole.GetStateVector(epoch).Position, oem.GetStateVector(epoch).Position);
        }

        foreach (var epoch in new[] { At(1, -1), At(12, 1), At(0), At(13) })
        {
            Assert.Equal("epoch", Assert.Throws<ArgumentOutOfRangeException>(() => oem.GetStateVector(epoch)).ParamName);
            Assert.Equal("epoch", Assert.Throws<ArgumentOutOfRangeException>(() => oem.Segments[0].GetStateVector(epoch)).ParamName);
        }

        // Spans wider than the states: nothing is extrapolated
        var wide = Oem.Parse(Document("HERMITE", "7").Replace("STOP_TIME = 2026-03-01T12:13:00.0000000", "STOP_TIME = 2026-03-01T12:14:00"));
        Assert.Equal(At(13), wide.Segments[0].GetUseableWindow().EndDate);
        Assert.Throws<ArgumentOutOfRangeException>(() => wide.GetStateVector(At(13, 1)));
        var nowhere = Oem.Parse(Document("HERMITE", "7").Replace("START_TIME = 2026-03-01T12:00:00.0000000", "START_TIME = 2026-03-01T13:00:00").Replace("STOP_TIME = 2026-03-01T12:13:00.0000000", "STOP_TIME = 2026-03-01T14:00:00"));
        Assert.Throws<InvalidOperationException>(() => nowhere.Segments[0].GetUseableWindow());
    }

    [Fact]
    public void AtTheDateTwoBlocksShare_TheLaterOneIsRead()
    {
        var oem = Oem.Parse(OemKvnTests.Text.Replace("REF_FRAME = TOD\nREF_FRAME_EPOCH = 2026-01-01T00:00:00", "REF_FRAME = EME2000"));
        var epoch = new TimeSystem.Time(new DateTime(2026, 3, 1, 12, 2, 0, 500), TimeScale.UTC);
        Assert.Equal(oem.Segments[1].GetStateVector(epoch).Velocity, oem.GetStateVector(epoch).Velocity);
        Assert.Equal(7310.0, oem.GetStateVector(epoch).Velocity.Y, 0.01);
        Assert.Equal(7300.0, oem.Segments[0].GetStateVector(epoch).Velocity.Y, 0.01);
        Assert.Contains("no block", Assert.Throws<ArgumentOutOfRangeException>(() => oem.GetStateVector(epoch.AddSeconds(3600))).Message);
    }

    [Fact]
    public void WhatTheLibraryCannotInterpolate_IsSaid()
    {
        var epoch = new TimeSystem.Time(new DateTime(2026, 3, 1, 12, 0, 30), TimeScale.TAI);
        var loose = new CcsdsReadOptions { ValidateContent = false };

        var spline = Oem.Parse(Document("SPLINE", "3"));
        Assert.Null(spline.Segments[0].Metadata.InterpolationEnum);
        Assert.Contains("SPLINE", Assert.Throws<InvalidOperationException>(() => spline.GetStateVector(epoch)).Message);
        Assert.Equal(14, spline.Segments[0].ToStateVectors().Count);

        Assert.Contains("29", Assert.Throws<InvalidOperationException>(() => Oem.Parse(Document("LAGRANGE", "29")).GetStateVector(epoch)).Message);
        Assert.NotNull(Oem.Parse(Document("LAGRANGE", "27")).GetStateVector(epoch));
        Assert.NotNull(Oem.Parse(Document("LINEAR", "29")).GetStateVector(epoch));

        var disordered = Oem.Parse(Document("HERMITE", "7").Replace("2026-03-01T12:05", "2026-03-01T12:03").Replace("2026-03-01T12:04:59", "2026-03-01T12:01:00"), loose);
        Assert.Contains("increasing order", Assert.Throws<InvalidOperationException>(() => disordered.GetStateVector(epoch)).Message);

        var martian = Oem.Parse(Document("HERMITE", "7").Replace("TIME_SYSTEM = TAI", "TIME_SYSTEM = MRT"));
        Assert.Contains("MRT", Assert.Throws<InvalidOperationException>(() => martian.GetStateVector(epoch)).Message);
        Assert.Contains("MRT", Assert.Throws<InvalidOperationException>(() => martian.Segments[0].ToStateVectors()).Message);

        var nowhere = Oem.Parse(Document("HERMITE", "7").Replace("CENTER_NAME = EARTH", "CENTER_NAME = VULCAN"));
        Assert.Throws<ArgumentException>(() => nowhere.GetStateVector(epoch));
        Assert.Throws<ArgumentException>(() => Oem.Parse(Document("HERMITE", "7")).GetStateVector(epoch, PlanetsAndMoons.MoonBody));
    }
}
