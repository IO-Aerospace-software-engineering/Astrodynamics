// Temporary probe of #980, option (d), not committed.
using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Propagators;

using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

public class Probe980D
{
    private readonly ITestOutputHelper _output;
    public Probe980D(ITestOutputHelper output) { _output = output; TestKernels.EnsureSolarSystem(); }

    [Theory]
    [InlineData("UTC", 1e-11)]
    [InlineData("UTC", 1e-9)]
    [InlineData("TT", 1e-11)]
    public void Probe(string scaleName, double tol)
    {
        var scale = Enum.Parse<TimeScale>(scaleName);
        double worstPos = 0, worstVel = 0, worstPhi = 0, worstCov = 0, worstPhiMove = 0, worstCovMove = 0, worstD = 0;
        for (int k = 0; k < 16; k++)
        {
            var start = new Time(2025, 8, 25, 11, 55, 44, TimeScale.UTC).AddSeconds(k * 0.1234567).ConvertTo(scale);
            var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, start,
                new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10));
            double r = 6778e3, v = System.Math.Sqrt(earth.GM / r);
            var orbit = new StateVector(new Vector3(r, 0, 0), new Vector3(0, v * 0.8, v * 0.6), earth, start, Frame.ICRF,
                IO.Astrodynamics.Math.Matrix.Diagonal(new double[] { 100, 100, 100, 1e-2, 1e-2, 1e-2 }));
            var spc = new Spacecraft(-1001 - k, "P980D", 1000.0, orbit, 10000.0);
            var window = new Window(start, TimeSpan.FromSeconds(5581.5723786 + k * 0.01));
            var solution = new CentralBodyPropagator(window, spc, new PropagationOptions
            {
                Integrator = new RK78IntegratorOptions { AbsoluteTolerance = tol, RelativeTolerance = tol },
                ThirdBodies = new CelestialItem[] { PlanetsAndMoons.MoonBody, Stars.SunBody }
            }).Propagate();
            var last = solution.Segments[^1];
            var step = last.Steps[^1];
            double dur = last.DurationSeconds;
            double t = solution.TimeArgument.SecondsBetween(last.BaseEpoch, solution.Window.EndDate);
            double d = t - dur;
            worstD = System.Math.Max(worstD, System.Math.Abs(d));
            var (pe, ve) = solution.InterpolateAtElapsed(t);
            var pt = step.EndPosition + step.EndVelocity * d + step.EndAcceleration * (0.5 * d * d);
            var vt = step.EndVelocity + step.EndAcceleration * d;
            worstPos = System.Math.Max(worstPos, (pe - pt).Magnitude());
            worstVel = System.Math.Max(worstVel, (ve - vt).Magnitude());
            // Φ and P at t (extension) and at the end (one tick after the label: clamped to the end)
            var phiT = solution.GetStateTransitionMatrix(solution.Window.EndDate);
            var phiE = solution.GetStateTransitionMatrix(solution.Window.EndDate.AddSeconds(1e-7));
            var covT = solution.GetCovariance(solution.Window.EndDate);
            var covE = solution.GetCovariance(solution.Window.EndDate.AddSeconds(1e-7));
            // Φ at t by its first-order kinematic rows: position rows move by the velocity rows times d
            double phiHeld = 0, phiKin = 0, phiNorm = 0, covHeld = 0, covKin = 0, covNorm = 0;
            for (int i = 0; i < 6; i++)
            for (int j = 0; j < 6; j++)
            {
                double kin = phiE[i, j] + (i < 3 ? phiE[i + 3, j] * d : 0.0);
                phiHeld = System.Math.Max(phiHeld, System.Math.Abs(phiT[i, j] - phiE[i, j]));
                phiKin = System.Math.Max(phiKin, System.Math.Abs(phiT[i, j] - kin));
                phiNorm = System.Math.Max(phiNorm, System.Math.Abs(phiE[i, j]));
                double ck = covE[i, j] + (i < 3 ? covE[i + 3, j] * d : 0.0) + (j < 3 ? covE[i, j + 3] * d : 0.0);
                covHeld = System.Math.Max(covHeld, System.Math.Abs(covT[i, j] - covE[i, j]));
                covKin = System.Math.Max(covKin, System.Math.Abs(covT[i, j] - ck));
                covNorm = System.Math.Max(covNorm, System.Math.Abs(covE[i, j]));
            }
            worstPhiMove = System.Math.Max(worstPhiMove, phiHeld / phiNorm);
            worstPhi = System.Math.Max(worstPhi, phiKin / phiNorm);
            worstCovMove = System.Math.Max(worstCovMove, covHeld / covNorm);
            worstCov = System.Math.Max(worstCov, covKin / covNorm);
            _output.WriteLine($"k={k} d={d:E3} ext-taylor pos={(pe - pt).Magnitude():E3} m vel={(ve - vt).Magnitude():E3} m/s " +
                              $"phi held={phiHeld / phiNorm:E2} kin={phiKin / phiNorm:E2} cov held={covHeld / covNorm:E2} kin={covKin / covNorm:E2} " +
                              $"ext-end={(pe - step.EndPosition).Magnitude():E3} m");
        }
        _output.WriteLine($"SUMMARY {scaleName} {tol}: |d|<={worstD:E3} ext-taylor pos {worstPos:E3} m vel {worstVel:E3} m/s; " +
                          $"phi rel held {worstPhiMove:E2} kin {worstPhi:E2}; cov rel held {worstCovMove:E2} kin {worstCov:E2}");
    }
}
