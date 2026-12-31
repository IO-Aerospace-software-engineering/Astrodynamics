// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.CCSDS.OEM;

using Frame = Frames.Frame;
using Time = TimeSystem.Time;

/// <summary>
/// The OEM written as space-track.org reads it: decimal notation and dates to the millisecond, each state that of its date.
/// </summary>
public class OemFixedDecimalsTests
{
    // Half the last decimal of each component of a state
    private static readonly double PositionRounding = 0.5e-6 * System.Math.Sqrt(3);
    private static readonly double VelocityRounding = 0.5e-9 * System.Math.Sqrt(3);
    private static readonly double[] Sigmas = [50, 200, 50, 0.2, 0.05, 0.05];
    private static readonly Time Start = new Time(2024, 6, 1, 0, 0, 0, 0, 0, TimeScale.UTC).AddMicroseconds(123.4);
    private static readonly Window Window = new(Start, Start.AddHours(3).AddMicroseconds(77.7));
    private static readonly CcsdsWriteOptions Fixed = new() { Format = CcsdsFormat.Kvn, NumberFormat = CcsdsNumberFormat.FixedDecimals };

    private static readonly OemExportOptions Milliseconds = new()
    {
        Originator = "EXAMPLE", ReferenceFrame = CcsdsReferenceFrame.EME2000, MillisecondDates = true
    };

    private readonly ITestOutputHelper _output;

    public OemFixedDecimalsTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    // Three burns: between two milliseconds, on a millisecond, and between two milliseconds near the end of the window
    private static readonly double[] BurnSeconds = [3333.3335557, 5400.250, 10700.0004999];

    private static (Spacecraft Spacecraft, PropagationSolution Solution) Propagated(params double[] burns)
    {
        var earth = TestHelpers.EarthAtJ2000;
        var initial = new KeplerianElements(6778e3, 0.001, 0.9, 0.3, 4.7, 0.2, earth, Start, Frame.ICRF).ToStateVector();
        initial = new StateVector(initial.Position, initial.Velocity, earth, Start, Frame.ICRF, initial.RotateCovarianceFromRtn(Matrix.Diagonal(Sigmas.Select(s => s * s).ToArray())));
        var spacecraft = new Spacecraft(-1003, "SAT", 500, initial, cosparId: "2024-001A");
        spacecraft.AddEngine(new Engine("Engine", 300, 1e12, spacecraft.AddFuelTank(new FuelTank("Tank", 300, 200))));
        if (burns.Length > 0)
        {
            var midnight = new Time(2024, 6, 1, 0, 0, 0, 0, 0, TimeScale.UTC).ToTai();
            spacecraft.SetManeuvers(burns.Select(s => new DeltaVManeuver(midnight.AddSeconds(s), new Vector3(0, 5, 0), DeltaVAxes.Rtn)).ToArray<Astrodynamics.Maneuver.Maneuver>());
        }

        return (spacecraft, spacecraft.Propagate(Window, new PropagationOptions { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11 } }));
    }

    private static StateVector ToEme2000(StateVector state)
    {
        // EME2000 = B · ICRF, the frame bias of IAU 2006
        var bias = Astrodynamics.Frames.Iau2006Model.FrameBias();
        return new StateVector(bias * state.Position, bias * state.Velocity, state.Observer, state.Epoch, Frame.ICRF);
    }

    [Fact]
    public void EachLine_IsInDecimalsAndMilliseconds()
    {
        var text = Propagated(BurnSeconds).Spacecraft.ToOem(Window, TimeSpan.FromSeconds(60), Milliseconds).ToKvn(Fixed);
        int states = 0, covariances = 0;
        foreach (var line in text.Split('\n'))
        {
            Assert.All(Regex.Matches(line, @"\d{4}-\d{2}-\d{2}T\S+"), date => Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}$", date.Value));
            if (Regex.IsMatch(line, @"^\d{4}-"))
            {
                Assert.Matches(@"^\S+( +-?\d+\.\d{9}){3}( +-?\d+\.\d{12}){3}$", line);
                states++;
            }
            else if (Regex.IsMatch(line, @"^\s*-?\d"))
            {
                Assert.Matches(@"^\s*-?\d\.\d{7}e[+-]\d\d(\s+-?\d\.\d{7}e[+-]\d\d)*$", line);
                covariances++;
            }
        }

        Assert.Equal(covariances, 6 * states);
        Assert.InRange(states, 181, 260);
    }

    // The conversion that the handbook of space-track.org describes (version 1.7, pages 22 and 23), written here from its text and
    // apart from the readers of the library: the states and the covariances it finds are those of the solution at its dates
    [Fact]
    public void TheConversionOfTheHandbook_FindsTheStatesOfTheSolution()
    {
        var (spacecraft, solution) = Propagated(BurnSeconds);
        var found = Convert(spacecraft.ToOem(Window, TimeSpan.FromSeconds(60), Milliseconds).ToKvn(Fixed));
        double position = 0, velocity = 0, covariance = 0;
        foreach (var (epoch, values, terms) in found)
        {
            Assert.Contains(terms, term => term != 0.0);
            // At the date of a maneuver the text has the state before it, then the state after it
            if (BurnSeconds.Any(s => System.Math.Abs((epoch - Utc(s)).TotalSeconds) < 1e-6))
            {
                continue;
            }

            var expected = ToEme2000(solution.GetStateVector(epoch));
            position = System.Math.Max(position, (new Vector3(values[0], values[1], values[2]) * 1e3 - expected.Position).Magnitude());
            velocity = System.Math.Max(velocity, (new Vector3(values[3], values[4], values[5]) * 1e3 - expected.Velocity).Magnitude());

            var state = solution.GetStateVector(epoch);
            var rtn = state.RotateCovarianceToRtn(solution.GetCovariance(epoch));
            for (int row = 0, k = 0; row < 6; row++)
            {
                for (int column = 0; column <= row; column++, k++)
                {
                    covariance = System.Math.Max(covariance, System.Math.Abs(terms[k] * 1e6 - rtn[row, column]) / System.Math.Sqrt(rtn[row, row] * rtn[column, column]));
                }
            }
        }

        _output.WriteLine($"MEASURE oem-space-track position={position:E3} velocity={velocity:E3} covariance={covariance:E3}");
        Assert.InRange(position, 0, PositionRounding + 6e-9);
        Assert.InRange(velocity, 0, VelocityRounding + 1e-11);
        // Half the eighth digit of a term, 5e-8 of it at most
        Assert.InRange(covariance, 0, 5.1e-8);
    }

    private static Time Utc(double seconds) => new Time(2024, 6, 1, 0, 0, 0, 0, 0, TimeScale.TAI).AddSeconds(seconds + 37).ToUtc();

    // The steps of the handbook: the blank lines and the lines of the header are dropped; the text between COVARIANCE_START and
    // COVARIANCE_STOP is cut at each EPOCH; the others are split on blanks, their date on hyphens, colons and T, the day of the year
    // counted with the leap years; a covariance goes to the state of exactly the same date, and a state without one gets 21 zeros
    private static List<(Time Epoch, double[] State, double[] Covariance)> Convert(string text)
    {
        var covariances = new Dictionary<string, List<double>>();
        var states = new List<(string Date, double[] Values)>();
        string? epoch = null;
        bool inCovariance = false;
        foreach (var line in text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            if (line is "COVARIANCE_START" or "COVARIANCE_STOP")
            {
                inCovariance = line == "COVARIANCE_START";
            }
            else if (inCovariance && line.Contains('='))
            {
                if (line.StartsWith("EPOCH"))
                {
                    covariances[epoch = line.Split('=')[1].Trim()] = [];
                }
                else
                {
                    Assert.Equal("COV_REF_FRAME=RTN", line.Replace(" ", ""));
                }
            }
            else if (inCovariance)
            {
                covariances[epoch!].AddRange(Numbers(line));
            }
            else if (!line.Contains('=') && !line.StartsWith("META") && !line.StartsWith("COMMENT"))
            {
                var words = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                states.Add((words[0], Numbers(words[1])));
            }
        }

        return states.Select(s => (Date(s.Date), s.Values, covariances.TryGetValue(s.Date, out var c) ? c.ToArray() : new double[21])).ToList();

        static double[] Numbers(string line) =>
            line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => double.Parse(w, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();

        static Time Date(string date)
        {
            var parts = date.Split('T');
            var day = parts[0].Split('-').Select(int.Parse).ToArray();
            var clock = parts[1].Split(':');
            int[] lengths = [31, day[0] % 4 == 0 && (day[0] % 100 != 0 || day[0] % 400 == 0) ? 29 : 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31];
            int dayOfYear = lengths.Take(day[1] - 1).Sum() + day[2];
            var milliseconds = (int.Parse(clock[0]) * 60L + int.Parse(clock[1])) * 60_000 + (long)decimal.Parse(clock[2].Replace(".", ""), CultureInfo.InvariantCulture);
            return new Time(new DateTime(day[0], 1, 1).AddDays(dayOfYear - 1).AddMilliseconds(milliseconds), TimeScale.UTC);
        }
    }

    [Fact]
    public void ABurnBetweenTwoMilliseconds_EndsABlockBeforeItAndStartsTheNextAfterIt()
    {
        var (spacecraft, _) = Propagated(BurnSeconds);
        var oem = spacecraft.ToOem(Window, TimeSpan.FromSeconds(60), Milliseconds);
        Assert.Empty(oem.Validate().Issues);
        Assert.Equal(4, oem.Segments.Count);
        DateTime Day(double seconds) => new DateTime(2024, 6, 1).AddTicks((long)System.Math.Round(seconds * TimeSpan.TicksPerSecond));

        // The window from 123.4 µs after midnight to 3 h and 201.1 µs: the milliseconds inside it
        Assert.Equal((Day(0.001), Day(3333.333)), (oem.Segments[0].Metadata.StartTime, oem.Segments[0].Metadata.StopTime));
        Assert.Equal((Day(3333.334), Day(5400.250)), (oem.Segments[1].Metadata.StartTime, oem.Segments[1].Metadata.StopTime));
        Assert.Equal((Day(5400.250), Day(10700.000)), (oem.Segments[2].Metadata.StartTime, oem.Segments[2].Metadata.StopTime));
        Assert.Equal((Day(10700.001), Day(10800.000)), (oem.Segments[3].Metadata.StartTime, oem.Segments[3].Metadata.StopTime));

        // On a millisecond, the two states of one date, 5 m/s apart; the burn does not show inside a block
        var (before, after) = (oem.Segments[1].ToStateVectors()[^1], oem.Segments[2].ToStateVectors()[0]);
        Assert.InRange((after.Velocity - before.Velocity).Magnitude(), 5 - 1e-5, 5 + 1e-5);
        Assert.InRange((after.Position - before.Position).Magnitude(), 0, 1e-5);
        Assert.All(oem.Segments, segment =>
        {
            Assert.InRange(segment.States.Count, 8, int.MaxValue);
            Assert.Equal(segment.States.Select(s => s.Epoch), segment.Covariances.Select(c => c.Epoch));
            Assert.Equal(segment.States.Select(s => s.Epoch).Distinct().Order(), segment.States.Select(s => s.Epoch));
        });
    }

    // The interpolation of the message at a date of the solution, on each side of the burns: worst 8.0e-7 m on Linux x64, the last
    // decimal of the states; twice the worst
    [Fact]
    public void BetweenTheStates_TheMessageFollowsTheSolution()
    {
        var (spacecraft, solution) = Propagated(BurnSeconds);
        var oem = Oem.Parse(spacecraft.ToOem(Window, TimeSpan.FromSeconds(60), Milliseconds).ToKvn(Fixed));
        double worst = 0;
        foreach (var segment in oem.Segments)
        {
            var states = segment.ToStateVectors();
            for (int i = 1; i < states.Count; i++)
            {
                var middle = states[i - 1].Epoch + (states[i].Epoch - states[i - 1].Epoch) / 2;
                worst = System.Math.Max(worst, (oem.GetStateVector(middle).Position - solution.GetStateVector(middle).Position).Magnitude());
            }
        }

        _output.WriteLine($"MEASURE oem-space-track-between {worst:E3}");
        Assert.InRange(worst, 0, 1.7e-6);
    }

    [Fact]
    public void TheExactForm_StaysTheDefault()
    {
        var (spacecraft, _) = Propagated();
        var oem = spacecraft.ToOem(Window, TimeSpan.FromSeconds(60));
        Assert.Equal(Start.DateTime, oem.Segments[0].Metadata.StartTime);
        Assert.Equal(oem.ToKvn(), oem.ToKvn(new CcsdsWriteOptions { NumberFormat = CcsdsNumberFormat.Exact }));

        // Dates that are not whole milliseconds are written as they are, never moved
        Assert.Contains("START_TIME", oem.ToKvn(Fixed));
        Assert.Contains("2024-06-01T00:00:00.0001234", oem.ToKvn(Fixed));

        // The XML form takes the decimals too, and both forms hold the same numbers
        var xml = oem.ToXml(new CcsdsWriteOptions { NumberFormat = CcsdsNumberFormat.FixedDecimals });
        Assert.Equal(Oem.Parse(oem.ToKvn(Fixed)).Segments[0].States.Select(s => s.X), Oem.Parse(xml).Segments[0].States.Select(s => s.X));
        using var stream = new MemoryStream();
        oem.Save(stream, Fixed);
        Assert.Equal(oem.ToKvn(Fixed).Length, stream.Length);
    }

    [Fact]
    public void AWindowWithoutTwoMilliseconds_IsRefused()
    {
        var (spacecraft, _) = Propagated();
        Assert.Equal("window", Assert.Throws<ArgumentException>(() =>
            spacecraft.ToOem(new Window(Start, Start.AddMicroseconds(900)), TimeSpan.FromSeconds(60), Milliseconds)).ParamName);
        Assert.Equal(2, spacecraft.ToOem(new Window(Start, Start.AddMicroseconds(2000)), TimeSpan.FromSeconds(60), Milliseconds).Segments[0].States.Count);
    }
}
