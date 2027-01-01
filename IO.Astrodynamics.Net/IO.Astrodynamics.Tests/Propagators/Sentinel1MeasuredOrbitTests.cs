// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// Three weeks of the measured orbit of Sentinel-1 (the precise orbits of the Copernicus POD service, 5 cm), without a maneuver, against
/// propagations from the first measured state of each, with what was known that day only: the space weather of the day before, held fixed,
/// and the usual drag, or the drag that fitted the quiet week before. The whole campaign, of which these are three weeks, is
/// <c>tools/sentinel1_reference</c>; its figures and its method are in <c>docs/guides/validation.md</c>.
/// </summary>
/// <remarks>
/// The bounds of the along-track error are about 1.1 times what was measured, set again with the GM of a geocentric orbit (#1136,
/// 2027-01-01): it moves each of these orbits by about 20 m a day, five of the six errors below are smaller and the sixth, the fitted drag
/// of 2019, goes from about 100 m to 122 m, the drag of its factor having been fitted with the former GM. The solid tides and relativity,
/// which the library does not model, pull the other way.
/// </remarks>
[Collection(nameof(EarthOrientationCollection))]
[Trait("Category", "Validation")]
public class Sentinel1MeasuredOrbitTests(ITestOutputHelper output)
{
    private const double DragCoefficient = 2.2;

    /// <param name="week">The satellite and the first day of the week.</param>
    /// <param name="f107">The F10.7 of the day before, <paramref name="f107A"/> its mean over the 81 days that end there and <paramref name="ap"/> the Ap of that day.</param>
    /// <param name="dragFactor">The factor of the usual drag that fitted the quiet week before (the campaign's <c>factors.txt</c>).</param>
    /// <param name="usual">The bound of the along-track error with the usual drag, m, and <paramref name="tuned"/> with the drag of the week before.</param>
    /// <param name="radial">The bound of the radial error and <paramref name="crossTrack"/> that of the cross-track error, m, with both.</param>
    [Theory]
    [InlineData("S1B_2019-06-26", 67.9, 70.8, 3, 1.679, 290.0, 135.0, 24.0, 33.0)]
    [InlineData("S1A_2021-09-29", 88.9, 81.2, 9, 1.435, 480.0, 50.0, 6.0, 31.0)]
    [InlineData("S1A_2023-06-07", 171.8, 152.3, 5, 1.152, 1820.0, 1010.0, 23.0, 21.0)]
    public void SevenDaysFromAMeasuredState(string week, double f107, double f107A, double ap, double dragFactor, double usual, double tuned, double radial,
        double crossTrack)
    {
        TestKernels.EnsureSolarSystem();
        using var _ = EarthOrientation.Set(IersEarthOrientationParameters.Load($"Data/Sentinel1/finals2000A_{week[4..]}.all"));
        var measured = Measured(week);
        var atmosphere = new Nrlmsise00Model(new SpaceWeather { F107 = f107, F107A = f107A, Ap = ap, ApArray = ApArray.Default });

        foreach (var (drag, bound) in new[] { (DragCoefficient, usual), (DragCoefficient * dragFactor, tuned) })
        {
            var solution = Propagate(measured, atmosphere, drag);
            var errors = measured.Select(m => RtnError(solution.GetStateVector(m.Epoch), m)).ToArray();
            double Largest(Func<Vector3, double> axis) => errors.Max(e => System.Math.Abs(axis(e)));
            var (r, t, n) = (Largest(e => e.X), Largest(e => e.Y), Largest(e => e.Z));
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{week}, Cd {drag:F3}: largest error radial {r:F2} m, along-track {t:F2} m, cross-track {n:F2} m"));

            Assert.True(t <= bound, $"along-track {t} m");
            Assert.True(r <= radial, $"radial {r} m");
            Assert.True(n <= crossTrack, $"cross-track {n} m");
        }
    }

    /// <summary>The usual drag, with the space weather known two days after the start, then the rule of <see cref="SpaceWeatherTable"/>.</summary>
    [Theory]
    [InlineData("S1B_2019-06-26", 285.0)]
    [InlineData("S1A_2021-09-29", 345.0)]
    [InlineData("S1A_2023-06-07", 1010.0)]
    public void SevenDaysWithTheSpaceWeatherOfEachDay(string week, double bound)
    {
        TestKernels.EnsureSolarSystem();
        using var _ = EarthOrientation.Set(IersEarthOrientationParameters.Load($"Data/Sentinel1/finals2000A_{week[4..]}.all"));
        var measured = Measured(week);
        var table = SpaceWeatherTable.Load($"Data/Sentinel1/spaceweather_{week[4..]}.txt")
            .KnownUntil(DateOnly.ParseExact(week[4..], "yyyy-MM-dd", CultureInfo.InvariantCulture).AddDays(1));

        var solution = Propagate(measured, new Nrlmsise00Model(table), DragCoefficient);
        var error = measured.Max(m => System.Math.Abs(RtnError(solution.GetStateVector(m.Epoch), m).Y));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{week}, space weather measured up to {table.LastMeasuredDay:yyyy-MM-dd}: along-track {error:F2} m"));

        Assert.True(error <= bound, $"along-track {error} m");
    }

    // The mass, the area and the coefficients that OKAPI:Orbits publishes for Sentinel-1B
    private static PropagationSolution Propagate(StateVector[] measured, Nrlmsise00Model atmosphere, double dragCoefficient)
    {
        var spacecraft = new Spacecraft(-6262, "SENTINEL-1", 2151.964, measured[0], sectionalArea: 6.2, dragCoefficient: dragCoefficient,
            solarRadiationCoefficient: 1.3);
        return spacecraft.Propagate(new Window(measured[0].Epoch, measured[^1].Epoch), new PropagationOptions
        {
            Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-10, RelativeTolerance = 1e-10 },
            Geopotential = GeopotentialModelParameters.Egm2008(70),
            ThirdBodies = [new CelestialBody(301), new CelestialBody(10)],
            SolarRadiationPressure = true,
            AtmosphericDrag = true,
            Atmosphere = atmosphere
        });
    }

    /// <summary>The measured states, turned from the ITRF, the frame of the file, to the GCRF.</summary>
    private static StateVector[] Measured(string week)
    {
        var earth = new CelestialBody(399);
        return File.ReadLines($"Data/Sentinel1/{week}.txt").Where(line => line[0] != '#').Select(line =>
        {
            var fields = line.Split(' ');
            var x = fields.Skip(1).Select(f => double.Parse(f, CultureInfo.InvariantCulture)).ToArray();
            var epoch = new TimeSystem.Time(DateTime.Parse(fields[0], CultureInfo.InvariantCulture), TimeScale.UTC);
            return new StateVector(new Vector3(x[0], x[1], x[2]), new Vector3(x[3], x[4], x[5]), earth, epoch, earth.Frame).ToFrame(Frames.Frame.GCRF);
        }).ToArray();
    }

    private static Vector3 RtnError(StateVector computed, StateVector measured)
    {
        var radial = measured.Position.Normalize();
        var normal = measured.Position.Cross(measured.Velocity).Normalize();
        var difference = computed.Position - measured.Position;
        return new Vector3(difference.Dot(radial), difference.Dot(normal.Cross(radial)), difference.Dot(normal));
    }
}
