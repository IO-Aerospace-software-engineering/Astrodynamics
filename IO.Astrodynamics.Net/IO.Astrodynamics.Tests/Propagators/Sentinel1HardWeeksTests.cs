// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// Two weeks of the measured orbit of Sentinel-1 that the quiet weeks of <see cref="Sentinel1MeasuredOrbitTests"/> leave out: one with two real
/// maneuvers, and the one of the campaign that is forecast worst, when a solar storm arrives on its fifth day.
/// </summary>
/// <remarks>The bounds are about 1.1 times what was measured on 2027-01-01, with the GM of a geocentric orbit (#1136), the solid tides and relativity.</remarks>
[Collection(nameof(EarthOrientationCollection))]
[Trait("Category", "Validation")]
public class Sentinel1HardWeeksTests(ITestOutputHelper output)
{
    /// <summary>
    /// Sentinel-1B, 2019-06-24 to 2019-07-01, with its two burns of 2019-06-26 of 8 mm/s and 5 mm/s, as its operator planned them: each a
    /// <see cref="DeltaVManeuver"/> at the middle of its thrust. The measured orbit says that they were done; without them, the forecast leaves it.
    /// </summary>
    [Fact]
    public void TheTwoManeuversOfJune2019()
    {
        using var _ = Prepare("2019-06-24");
        var measured = Measured("S1B_2019-06-24");
        var atmosphere = new Nrlmsise00Model(SpaceWeatherTable.Load("Data/Sentinel1/spaceweather_2019-06-24.txt"));

        var with = Errors("with the burns", measured, Propagate(measured, atmosphere, burns: true));

        // Three days are enough to see that they were done
        var days = measured[..145];
        var without = Errors("without, three days", days, Propagate(days, atmosphere, burns: false));

        Assert.True(with.Y <= 690.0, $"along-track {with.Y} m");
        Assert.True(with.X <= 23.0, $"radial {with.X} m");
        Assert.True(with.Z <= 9.1, $"cross-track {with.Z} m");
        Assert.True(without.Y >= 600.0, $"along-track without the burns {without.Y} m");
    }

    /// <summary>
    /// Sentinel-1A, 2023-11-01 to 2023-11-08, with the space weather measured each day: the Ap goes from 2 on 3 November to 61 on 5 November. The
    /// satellite is braked more than NRLMSISE-00 says with the usual drag, about 1.8 times before the storm, 2.2 times on its day
    /// and 2.7 times the day after.
    /// </summary>
    [Fact]
    public void TheStormOfNovember2023()
    {
        using var _ = Prepare("2023-11-01");
        var measured = Measured("S1A_2023-11-01");
        var atmosphere = new Nrlmsise00Model(SpaceWeatherTable.Load("Data/Sentinel1/spaceweather_2023-11-01.txt"));

        var error = Errors("storm", measured, Propagate(measured, atmosphere, burns: false));

        Assert.True(error.Y <= 7050.0, $"along-track {error.Y} m");
        Assert.True(error.X <= 28.0, $"radial {error.X} m");
        Assert.True(error.Z <= 5.1, $"cross-track {error.Z} m");
    }

    private static IDisposable Prepare(string day)
    {
        TestKernels.EnsureSolarSystem();
        return EarthOrientation.Set(Frames.IersEarthOrientationParameters.Load($"Data/Sentinel1/finals2000A_{day}.all"));
    }

    // The mass, the area and the coefficients that OKAPI:Orbits publishes for Sentinel-1B, and the two burns: the start of the thrust, its
    // duration and its acceleration in RTN
    private static PropagationSolution Propagate(StateVector[] measured, Nrlmsise00Model atmosphere, bool burns)
    {
        var spacecraft = new Spacecraft(-6263, "SENTINEL-1", 2151.964, measured[0], sectionalArea: 6.2, dragCoefficient: 2.2, solarRadiationCoefficient: 1.3);
        if (burns)
        {
            var tank = new FuelTank("TANK", 10.0, 1.0);
            var engine = new Engine("ENGINE", 220.0, 0.001, tank);
            spacecraft.AddFuelTank(tank);
            spacecraft.AddEngine(engine);
            spacecraft.SetManeuvers(
                Burn(new DateTime(2019, 6, 26, 21, 40, 41), 23.875, new Vector3(-0.21367128e-5, 0.34196316e-3, 0.24668746e-4)),
                Burn(new DateTime(2019, 6, 26, 22, 29, 45), 14.125, new Vector3(-0.14149311e-5, -0.37489161e-3, 0.26093520e-4)));

            DeltaVManeuver Burn(DateTime start, double seconds, Vector3 acceleration) =>
                new(new TimeSystem.Time(start, TimeScale.UTC).AddSeconds(seconds / 2.0), acceleration * seconds, DeltaVAxes.Rtn, engine);
        }

        var solution = spacecraft.Propagate(new Window(measured[0].Epoch, measured[^1].Epoch), new PropagationOptions
        {
            Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-10, RelativeTolerance = 1e-10 },
            Geopotential = GeopotentialModelParameters.Egm2008(70),
            ThirdBodies = [new CelestialBody(301), new CelestialBody(10)],
            SolarRadiationPressure = true,
            AtmosphericDrag = true,
            Atmosphere = atmosphere,
            RelativisticCorrection = true
        });
        Assert.Equal(burns ? 2 : 0, solution.Maneuvers.Count);
        return solution;
    }

    /// <summary>The measured states, turned from the ITRF, the frame of the file, to the axes of the ICRF.</summary>
    private static StateVector[] Measured(string week)
    {
        var earth = new CelestialBody(399);
        return File.ReadLines($"Data/Sentinel1/{week}.txt").Where(line => line[0] != '#').Select(line =>
        {
            var fields = line.Split(' ');
            var x = fields.Skip(1).Select(f => double.Parse(f, CultureInfo.InvariantCulture)).ToArray();
            var epoch = new TimeSystem.Time(DateTime.Parse(fields[0], CultureInfo.InvariantCulture), TimeScale.UTC);
            return new StateVector(new Vector3(x[0], x[1], x[2]), new Vector3(x[3], x[4], x[5]), earth, epoch, earth.Frame).ToFrame(Frames.Frame.ICRF);
        }).ToArray();
    }

    /// <summary>The largest error of the week along the radial, along-track and cross-track directions of the measured orbit, m.</summary>
    private Vector3 Errors(string name, StateVector[] measured, PropagationSolution solution)
    {
        var largest = new double[3];
        foreach (var m in measured)
        {
            var radial = m.Position.Normalize();
            var normal = m.Position.Cross(m.Velocity).Normalize();
            var difference = solution.GetStateVector(m.Epoch).Position - m.Position;
            Vector3[] axes = [radial, normal.Cross(radial), normal];
            for (int i = 0; i < 3; i++)
            {
                largest[i] = System.Math.Max(largest[i], System.Math.Abs(difference.Dot(axes[i])));
            }
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{name}: largest error radial {largest[0]:F2} m, along-track {largest[1]:F2} m, cross-track {largest[2]:F2} m"));
        return new Vector3(largest[0], largest[1], largest[2]);
    }
}
