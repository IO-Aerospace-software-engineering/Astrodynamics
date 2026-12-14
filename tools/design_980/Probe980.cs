// Temporary probe of #980, not committed.

using System;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Propagators;

using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

public class Probe980
{
    private readonly ITestOutputHelper _output;

    public Probe980(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    [Theory]
    [InlineData("leo-egm10", "UTC", "rk")]
    [InlineData("leo-egm10", "TT", "rk")]
    [InlineData("leo-egm10", "TAI", "rk")]
    [InlineData("leo-egm10", "GPS", "rk")]
    [InlineData("leo-egm10", "TDB", "rk")]
    [InlineData("leo-egm10", "UTC", "vv")]
    [InlineData("leo-egm10", "TDB", "vv")]
    [InlineData("geo", "UTC", "rk")]
    [InlineData("geo", "TDB", "rk")]
    [InlineData("moon", "UTC", "rk")]
    [InlineData("moon", "TDB", "rk")]
    [InlineData("leo-cov", "UTC", "rk")]
    [InlineData("leo-man", "UTC", "rk")]
    [InlineData("leo-man", "TDB", "rk")]
    [InlineData("leo-man", "TDB", "vv")]
    public void Probe(string orbitCase, string scaleName, string integrator)
    {
        var scale = Enum.Parse<TimeScale>(scaleName);
        // Several starts, so the sub-tick roundings vary
        int inside = 0, after = 0, exact = 0;
        double worstDist = 0, worstT = 0;
        int runs = 16;
        for (int k = 0; k < runs; k++)
        {
            var utcStart = new Time(2025, 8, 25, 11, 55, 44, TimeScale.UTC).AddSeconds(k * 0.1234567 + 0.00000003 * k);
            var start = utcStart.ConvertTo(scale);
            CelestialBody center = orbitCase == "moon"
                ? PlanetsAndMoons.MoonBody
                : orbitCase.StartsWith("leo-egm")
                    ? new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, start,
                        new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10))
                    : PlanetsAndMoons.EarthBody;
            double r = orbitCase == "geo" ? 42164e3 : orbitCase == "moon" ? 1837e3 : 6778e3;
            double v = System.Math.Sqrt(center.GM / r);
            var orbit = new StateVector(new Vector3(r, 0, 0), new Vector3(0, v * 0.8, v * 0.6), center, start, Frame.ICRF);
            if (orbitCase == "leo-cov")
                orbit = new StateVector(orbit.Position, orbit.Velocity, center, start, Frame.ICRF,
                    IO.Astrodynamics.Math.Matrix.Diagonal(new double[] { 100, 100, 100, 1e-2, 1e-2, 1e-2 }));
            var spc = new Spacecraft(-1001 - k, "P980", 1000.0, orbit, 10000.0);
            if (orbitCase == "leo-man")
            {
                var tank = new FuelTank("ft", 1000.0, 1000.0);
                spc.AddFuelTank(tank);
                var engine = new Engine("eng", 300.0, 10.0, tank);
                spc.AddEngine(engine);
                spc.SetManeuvers(new IO.Astrodynamics.Maneuver.ApogeeHeightManeuver(8378137.0, engine, start, TimeSpan.Zero, center));
            }
            var window = new Window(start, TimeSpan.FromSeconds(orbitCase == "geo" ? 86164.1 : 5581.5723786 + k * 0.01));
            var options = new PropagationOptions
            {
                Integrator = integrator == "rk"
                    ? new RK78IntegratorOptions { AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11 }
                    : new VVIntegratorOptions { Step = TimeSpan.FromSeconds(10) },
                ThirdBodies = Array.Empty<CelestialItem>(),
                CovariancePropagation = orbitCase == "leo-cov" ? null : CovariancePropagationOptions.None
            };
            var propagator = new CentralBodyPropagator(window, spc, options);
            var solution = propagator.Propagate();
            var last = solution.Segments[^1];
            var lastStep = last.Steps[^1];
            double t = solution.TimeArgument.SecondsBetween(last.BaseEpoch, solution.Window.EndDate);
            double tGiven = solution.TimeArgument.SecondsBetween(last.BaseEpoch, window.EndDate);
            double stepEnd = lastStep.CumulativeTime + lastStep.StepSizeSeconds;
            var read = solution.GetStateVector(solution.Window.EndDate);
            double dist = (read.Position - lastStep.EndPosition).Magnitude();
            int extended = last.ExtendedStepCount;
            if (orbitCase == "leo-cov")
            {
                solution.GetCovariance(solution.Window.EndDate);
                extended = last.ExtendedStepCount;
            }

            if (t < stepEnd) inside++;
            else if (t > stepEnd) after++;
            else exact++;
            worstDist = System.Math.Max(worstDist, dist);
            worstT = System.Math.Max(worstT, System.Math.Abs(t - stepEnd));
            _output.WriteLine(
                $"{orbitCase} {scaleName} {integrator} k={k}: dur={last.DurationSeconds:R} stepEnd={stepEnd:R} t(label)={t:R} " +
                $"t(given)={tGiven:R} dt={t - stepEnd:E3} extended={extended} dist={dist:E3} m " +
                $"startRound={solution.TimeArgument.SecondsBetween(window.StartDate, solution.Window.StartDate):E3}");
        }

        _output.WriteLine($"SUMMARY {orbitCase} {scaleName} {integrator}: inside={inside} exact={exact} after={after} " +
                          $"worst|dt|={worstT:E3} s worstDist={worstDist:E3} m");
    }
}
