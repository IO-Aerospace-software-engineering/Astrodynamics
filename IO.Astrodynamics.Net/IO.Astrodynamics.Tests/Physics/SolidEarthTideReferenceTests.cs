// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Intrinsics;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Physics;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Tests.Frame;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Physics;

/// <summary>
/// The solid Earth tide, the pole tide and the relativistic correction against another program and GMAT
/// (<c>tools/solid_tide_reference</c>, whose README holds the distances): the corrections to the coefficients at nine dates over two weeks, and six orbits
/// propagated over 1, 3 and 7 days.
/// </summary>
[Trait("Category", "Validation")]
[Collection(nameof(EarthOrientationCollection))]
public class SolidEarthTideReferenceTests
{
    private const double Gm = 3.986004415e14;
    private const double Radius = 6378136.3;
    private static readonly TimeSystem.Time Epoch = TimeSystem.Time.Parse("2026-03-05T00:00:00Z", CultureInfo.InvariantCulture);
    private static readonly int[] Days = [1, 3, 7];
    // m, after each of these days. The reference: 2.4 mm, 1.1 cm and 5.0 cm at most on Linux (2027-01-01), as without the
    // effects, which are of 5 m to 200 m. GMAT: as another integration of the same field without the tides; its tide keeps the
    // Love numbers alone, without the steps of the Conventions that depend on the frequency, 2 to 6 % of the effect, and its
    // relativity has the terms of Lense-Thirring and de Sitter, which the library leaves out
    private static readonly double[] Near = [0.008, 0.035, 0.15];
    private static readonly double[] GmatAlone = [0.07, 0.2, 0.35];
    private static readonly double[] GmatTides = [1.8, 5.2, 12.5];
    private static readonly double[] GmatRelativity = [0.11, 0.3, 0.65];
    private static int _nextId = -871000;

    private readonly ITestOutputHelper _output;

    public SolidEarthTideReferenceTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    [Theory]
    [InlineData("solid", "free", 1e-14)]
    [InlineData("solid", "zero", 1e-14)]
    [InlineData("pole", "free", 5e-13)]
    [InlineData("pole", "zero", 5e-13)]
    public void TheCorrections_AreThoseOfTheReference(string tide, string system, double bound)
    {
        // Arrange
        var itrs = new ItrsFrame(EarthOrientation.From2025.Value);
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var moon = new CelestialBody(PlanetsAndMoons.Moon);
        var sun = new CelestialBody(Stars.Sun);
        var model = new SolidEarthTide(system == "free" ? TideSystem.TideFree : TideSystem.ZeroTide);
        // The axes that know no measured pole give the solid tide alone
        var axes = tide == "pole" ? (Frames.Frame)itrs : Frames.Frame.ITRF93;
        var zeros = new double[SolidEarthTide.Size];
        var dC = new double[SolidEarthTide.Size];
        var dS = new double[SolidEarthTide.Size];
        double worst = 0.0;

        foreach (var line in Lines("coefficients").Where(words => words[0] == tide && words[1] == system))
        {
            // Act
            var epoch = Epoch.AddSeconds(Number(line[2]));
            model.Evaluate([new TideRaiserPair(Position(moon, epoch), Position(sun, epoch), Vector128.Create(moon.GM, sun.GM))], Gm,
                Radius, epoch, axes, zeros, zeros, dC, dS);

            // Assert
            int word = 3;
            for (int n = 2; n <= 4; n++)
            {
                for (int m = 0; m <= n; m++)
                {
                    int i = GeodesyLegendreRecursion.Index(n, m);
                    double c = dC[i] - Number(line[word++]);
                    double s = dS[i] - Number(line[word++]);
                    worst = System.Math.Max(worst, System.Math.Max(System.Math.Abs(c), System.Math.Abs(s)));
                    _output.WriteLine(FormattableString.Invariant($"{line[2]} s, ({n},{m}): {dC[i]:E6} {c:E2}, {dS[i]:E6} {s:E2}"));
                }
            }
        }

        // The corrections reach 1e-8: 5e-15 from the reference for the tide, 2.4e-13 for the pole, whose terms of less than a day
        // are read every 3 hours (Linux, 2027-01-01)
        Assert.InRange(worst, 0.0, bound);

        Vector3 Position(CelestialBody body, in TimeSystem.Time at) =>
            body.GetEphemeris(at, earth, itrs, Aberration.None).ToStateVector().Position;
    }

    [Theory]
    [InlineData("states", "none")]
    [InlineData("states", "tides")]
    [InlineData("states", "relativity")]
    [InlineData("states", "both")]
    [InlineData("gmat", "none")]
    [InlineData("gmat", "tides")]
    [InlineData("gmat", "relativity")]
    [InlineData("gmat", "both")]
    public void TheOrbits_AreThoseOfTheReference(string reference, string forces)
    {
        // Arrange
        double[] bounds = (reference, forces) switch
        {
            ("states", _) => Near,
            (_, "none") => GmatAlone,
            (_, "relativity") => GmatRelativity,
            _ => GmatTides
        };
        using var _ = EarthOrientation.Set(EarthOrientation.From2025.Value);
        var states = Lines(reference).Where(words => words[1] == forces).ToDictionary(words => (words[0], int.Parse(words[2], CultureInfo.InvariantCulture)), Vector);
        bool tides = forces is "tides" or "both";
        var options = new PropagationOptions
        {
            Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 },
            Geopotential = tides ? GeopotentialModelParameters.Egm2008(10) : GeopotentialModelParameters.Egm2008(10).WithoutTides(),
            ThirdBodies = [new CelestialBody(PlanetsAndMoons.Moon), new CelestialBody(Stars.Sun)],
            RelativisticCorrection = forces is "relativity" or "both"
        };

        var failures = new List<string>();
        foreach (var line in Lines("orbits"))
        {
            var v = line.Skip(1).Select(Number).ToArray();
            int id = System.Threading.Interlocked.Decrement(ref _nextId);
            var spacecraft = new Spacecraft(id, $"ST{-id}", 1000.0, new StateVector(new Vector3(v[0], v[1], v[2]),
                new Vector3(v[3], v[4], v[5]), new CelestialBody(PlanetsAndMoons.Earth), Epoch, Frames.Frame.ICRF));

            // Act
            var solution = spacecraft.Propagate(new Window(Epoch, Epoch.AddDays(7.0)), options);

            // Assert
            var distances = Days.Select(day => (solution.GetStateVector(Epoch.AddDays(day)).Position - states[(line[0], day)]).Magnitude()).ToArray();
            failures.AddRange(distances.Where((distance, i) => !(distance <= bounds[i])).Select(distance => $"{line[0]}: {distance} m"));
            _output.WriteLine(FormattableString.Invariant($"{reference} {line[0]} {forces}: {distances[0]:F4} {distances[1]:F4} {distances[2]:F4} m"));
        }

        Assert.True(failures.Count == 0, string.Join("; ", failures));
    }

    private static Vector3 Vector(string[] words) => new(Number(words[3]), Number(words[4]), Number(words[5]));

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    private static IEnumerable<string[]> Lines(string name) =>
        File.ReadLines(Path.Combine("Data", "SolidTideReference", $"{name}.txt")).Where(line => !line.StartsWith('#')).Select(line => line.Split(' '));
}
