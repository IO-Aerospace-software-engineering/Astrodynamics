// Design probe of #961, removed before the merge.

using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;

namespace Design961;

/// <summary>
/// The error of a read inside an accepted step, by the continuous extension (D) and by the shortened step of #955 (S),
/// against the solution of the same dynamics from the start of the step, converged by sub-steps (R).
/// </summary>
internal static class Accuracy
{
    internal sealed class Stats
    {
        public double Max, SumSq;
        public long N;
        public void Add(double x)
        {
            Max = System.Math.Max(Max, x);
            SumSq += x * x;
            N++;
        }

        public double Rms => N == 0 ? 0 : System.Math.Sqrt(SumSq / N);
        public override string ToString() => $"max {Max:E2} rms {Rms:E2}";
    }

    internal static void Run(string name, double tolerance, int substeps)
    {
        var (_, solution, _) = Cases.Propagate(name, tolerance);
        var dynamics = solution.Dynamics;
        var stepper = new RK78Stepper(dynamics.Forces) { TimeArgument = dynamics.TimeArgument };
        stepper.Reset(dynamics.Observer, dynamics.Frame, dynamics.Epoch);
        var switching = dynamics.Forces.Where(f => f.SwitchingFunctionCount > 0).ToArray();

        var dR = new Stats(); var sR = new Stats(); var dS = new Stats(); var dRv = new Stats(); var sRv = new Stats();
        var endR = new Stats(); var conv = new Stats();
        var dRc = new Stats(); var sRc = new Stats();
        var dRlast = new Stats(); var sRlast = new Stats(); var dRfirst = new Stats(); var sRfirst = new Stats();
        int steps = 0, contactSteps = 0, bitMismatch = 0;
        double hSum = 0, hMin = double.MaxValue, hMax = 0;
        var thetas = new[] { 0.05, 0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 0.95 };

        lock (dynamics.SyncRoot)
        using (Frame.UseOrientationCache(dynamics.OrientationCacheFrame, dynamics.OrientationCache))
        {
            for (int si = 0; si < solution.Segments.Count; si++)
            {
                var segment = solution.Segments[si];
                stepper.Context = segment.Context;
                for (int k = 0; k < segment.Steps.Count; k++)
                {
                    var step = segment.Steps[k];
                    double h = step.StepSizeSeconds;
                    if (h <= 0) continue;
                    steps++;
                    hSum += h; hMin = System.Math.Min(hMin, h); hMax = System.Math.Max(hMax, h);

                    // The full step reproduces the stored end bit for bit
                    stepper.StepFromStartAcceleration(step.StartPosition, step.StartVelocity, step.StartAcceleration,
                        segment.BaseEpoch, step.CumulativeTime, h, out var pEnd, out var vEnd, out _, out _);
                    if (!pEnd.Equals(step.EndPosition) || !vEnd.Equals(step.EndVelocity)) bitMismatch++;

                    bool contact = IsContact(switching, dynamics, segment, step, h);
                    if (contact) contactSteps++;
                    bool last = k == segment.Steps.Count - 1 && si < solution.Segments.Count - 1;
                    bool first = k == 0 && si > 0;

                    var dense = dynamics.DenseStep(segment, k);
                    var (rEndP, _) = Reference(stepper, segment, step, h, substeps);
                    endR.Add((rEndP - step.EndPosition).Magnitude());
                    foreach (var theta in thetas)
                    {
                        double tau = theta * h;
                        var (rP, rV) = Reference(stepper, segment, step, tau, substeps);
                        stepper.StepFromStartAcceleration(step.StartPosition, step.StartVelocity,
                            step.StartAcceleration, segment.BaseEpoch, step.CumulativeTime, tau, out var sP, out var sV,
                            out _, out _);
                        var (dP, dV) = RK78ContinuousExtension.Evaluate(step, dense, theta);
                        double ed = (dP - rP).Magnitude(), es = (sP - rP).Magnitude();
                        dR.Add(ed); sR.Add(es); dS.Add((dP - sP).Magnitude());
                        dRv.Add((dV - rV).Magnitude()); sRv.Add((sV - rV).Magnitude());
                        if (contact) { dRc.Add(ed); sRc.Add(es); }
                        if (last) { dRlast.Add(ed); sRlast.Add(es); }
                        if (first) { dRfirst.Add(ed); sRfirst.Add(es); }
                        if (steps <= 10 && theta == 0.5)
                        {
                            var (r2, _) = Reference(stepper, segment, step, tau, 2 * substeps);
                            conv.Add((r2 - rP).Magnitude());
                        }
                    }
                }
            }
        }

        Console.WriteLine($"## {name}, tolerance {tolerance:E0}: {solution.Segments.Count} segment(s), {steps} steps, " +
                          $"h mean {hSum / steps:F1} s, min {hMin:F3} s, max {hMax:F1} s; full step != stored end: {bitMismatch}");
        Console.WriteLine($"  reference R ({substeps} sub-steps) against {2 * substeps}: {conv}");
        Console.WriteLine($"  end of step, |y1 - R(h)|          position {endR}");
        Console.WriteLine($"  dense,     |D - R|                 position {dR}   velocity {dRv}");
        Console.WriteLine($"  shortened, |S - R|                 position {sR}   velocity {sRv}");
        Console.WriteLine($"  |D - S|                            position {dS}");
        if (contactSteps > 0)
            Console.WriteLine($"  steps at or across a shadow contact ({contactSteps}): D {dRc} | S {sRc}");
        if (dRlast.N > 0)
            Console.WriteLine($"  last step before an impulse: D {dRlast} | S {sRlast}; first step after: D {dRfirst} | S {sRfirst}");
    }

    private static bool IsContact(ForceBase[] switching, PropagationDynamics dynamics, PropagationSegment segment,
        in AcceptedStep step, double h)
    {
        if (switching.Length == 0) return false;
        var signs = new System.Collections.Generic.List<double>();
        foreach (var (p, v, t) in new[] { (step.StartPosition, step.StartVelocity, step.CumulativeTime),
                     (step.EndPosition, step.EndVelocity, step.CumulativeTime + h) })
        {
            var epoch = dynamics.TimeArgument.EpochAt(segment.BaseEpoch, t);
            var sv = new StateVector(p, v, dynamics.Observer, epoch, dynamics.Frame);
            foreach (var f in switching)
            {
                Span<double> values = stackalloc double[f.SwitchingFunctionCount];
                f.EvaluateSwitchingFunctions(sv, values);
                foreach (var x in values)
                {
                    if (System.Math.Abs(x) < 1e-7) return true;
                    signs.Add(x);
                }
            }
        }

        // A contact inside the step (fixed step): a switching function of another sign at its end
        int half = signs.Count / 2;
        for (int i = 0; i < half; i++)
            if (System.Math.Sign(signs[i]) != System.Math.Sign(signs[half + i])) return true;
        return false;
    }

    // The solution of the dynamics from the start of the step to tau seconds after it, in n equal RK7(8) sub-steps
    internal static (Vector3, Vector3) Reference(RK78Stepper stepper, PropagationSegment segment, in AcceptedStep step,
        double tau, int n)
    {
        var p = step.StartPosition;
        var v = step.StartVelocity;
        double t = step.CumulativeTime;
        double dt = tau / n;
        for (int i = 0; i < n; i++)
        {
            Vector3 p1, v1;
            if (i == 0)
                stepper.StepFromStartAcceleration(p, v, step.StartAcceleration, segment.BaseEpoch, t, dt, out p1,
                    out v1, out _, out _);
            else
                stepper.Step(p, v, segment.BaseEpoch, t, dt, out p1, out v1, out _, out _);
            p = p1;
            v = v1;
            t += dt;
        }

        return (p, v);
    }
}
