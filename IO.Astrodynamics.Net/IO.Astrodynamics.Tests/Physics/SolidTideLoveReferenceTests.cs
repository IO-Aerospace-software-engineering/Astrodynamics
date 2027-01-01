// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Physics;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Physics;

/// <summary>
/// The tide of a body by its Love number against GMAT R2026a: orbits about the Moon (LP165P) and Mars (GMM-2B) to degree 20, with
/// the real axes of the two models (tools/solid_tide_reference/gmat_love_tides.py).
/// </summary>
[Collection(nameof(IO.Astrodynamics.Tests.Body.MarsEphemerisCollection))]
public sealed class SolidTideLoveReferenceTests : IDisposable
{
    private const string Data = "Data/SolidTideReference/";
    private static readonly FileInfo MarsCentre = new(Data + "mars_centre.bsp");
    private readonly ITestOutputHelper _output;

    public SolidTideLoveReferenceTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
        SpiceApi.Instance.LoadKernels(MarsCentre);
    }

    public void Dispose() => SpiceApi.Instance.UnloadKernels(MarsCentre);

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    private static IEnumerable<string[]> Lines(string name) => File.ReadLines(Data + name).Where(line => line[0] != '#')
        .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    [Theory]
    [InlineData("MOON-POLAR", -874001)]
    [InlineData("MOON-INCLINED", -874002)]
    [InlineData("MOON-ELLIPTIC", -874003)]
    [InlineData("MARS-SUNSYNC", -874004)]
    [InlineData("MARS-ELLIPTIC", -874005)]
    public void ATrajectory_WithTheTideOfALoveNumber_IsThatOfGmat(string orbit, int id)
    {
        // Arrange
        var given = Lines("love-orbits.txt").Single(words => words[0] == orbit);
        bool moon = given[1] == "Moon";
        var start = new TimeSystem.Time(DateTime.ParseExact(given[2], "dd_MMM_yyyy_HH:mm:ss.fff", CultureInfo.InvariantCulture), TimeScale.TDB);
        var naif = moon ? PlanetsAndMoons.Moon : PlanetsAndMoons.Mars;
        var sun = new CelestialBody(Stars.Sun);
        var model = moon
            ? new GeopotentialModelParameters(Data + "LP165P_to20", 20, naif, new Frames.Frame("MOON_PA"),
                new GravitationalParameter(4.902801056e12, TimeScale.TDB), 1738000.0,
                SolidTide.FromLoveNumber(0.02405, TideSystem.TideFree, PlanetsAndMoons.EarthBody, Stars.SunBody))
            : new GeopotentialModelParameters(Data + "GMM2B_to20", 20, naif, new Frames.Frame("IAU_MARS"),
                new GravitationalParameter(4.2828371901284e13, TimeScale.TDB), 3397000.0,
                SolidTide.FromLoveNumber(0.169, TideSystem.TideFree, Stars.SunBody));
        // The reference has one GM for the body, that of the model
        var body = new CelestialBody(naif, gravitationalParameter: model.GravitationalParameter);
        CelestialItem[] thirdBodies = moon ? [new CelestialBody(PlanetsAndMoons.Earth), sun] : [sun, new Barycenter(5)];
        double[] state = given[4..].Select(Number).ToArray();
        var initial = new StateVector(new Vector3(state[0], state[1], state[2]), new Vector3(state[3], state[4], state[5]), body, start, Frames.Frame.ICRF);
        var references = Lines("love-gmat.txt").Where(words => words[0] == orbit).ToLookup(words => words[1]);
        var end = start.AddDays(references["k2"].Max(words => Number(words[2])));

        PropagationSolution Run(int naifId, GeopotentialModelParameters field) =>
            new Spacecraft(naifId, $"LT{-naifId}", 1000.0, initial).Propagate(new Window(start, end), new PropagationOptions
            {
                Geopotential = field, ThirdBodies = thirdBodies,
                Integrator = new RK78IntegratorOptions { RelativeTolerance = 1e-13, AbsoluteTolerance = 1e-13 }
            });

        // Act
        var with = Run(id, model);
        var without = Run(id - 10, model.WithoutTides());

        // Assert: the trajectory, and what the tide changes of it
        foreach (var (reference, still) in references["k2"].Zip(references["none"]))
        {
            var epoch = start.AddDays(Number(reference[2]));
            var position = with.GetStateVector(epoch).Position;
            var stillPosition = without.GetStateVector(epoch).Position;
            var expected = Position(reference);
            var expectedStill = Position(still);
            double error = (position - expected).Magnitude();
            double stillError = (stillPosition - expectedStill).Magnitude();
            double effect = (expected - expectedStill).Magnitude();
            double effectError = (position - stillPosition - (expected - expectedStill)).Magnitude();
            _output.WriteLine(FormattableString.Invariant(
                $"MEASURE Love {orbit} {reference[2]} d: tide {effect:F3} m, with {error:E2} m, without {stillError:E2} m, effect {effectError:E2} m"));
            // Twice the largest measured. About Mars the two tools are 10 cm apart after 3 days without the tide
            Assert.InRange(error, 0.0, moon ? 0.01 : 0.21);
            Assert.InRange(effectError, 0.0, moon ? 0.0025 : 0.013);
        }

        static Vector3 Position(string[] words) => new(Number(words[3]), Number(words[4]), Number(words[5]));
    }
}
