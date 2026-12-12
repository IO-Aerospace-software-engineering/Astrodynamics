// TEMPORARY diagnostic of point 7 of #961 (kept in tools/design_961, removed before the merge): why the slow passes of
// ConjunctionDensePass leave their bounds once the reads inside a step are the continuous extension.

using System;
using System.Linq;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Ssa;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.SSA;

[Trait("Category", "Diagnostic961")]
public class DensePassCauseDiagnostics : IClassFixture<SlowPassEncounterCase>, IClassFixture<MixedStepSlowPassEncounterCase>,
    IClassFixture<CwPassMixedStep1490Case>
{
    private readonly ITestOutputHelper _output;
    private readonly SlowPassEncounterCase _slow;
    private readonly MixedStepSlowPassEncounterCase _slowx;
    private readonly CwPassMixedStep1490Case _cwm90;

    public DensePassCauseDiagnostics(ITestOutputHelper output, SlowPassEncounterCase slow,
        MixedStepSlowPassEncounterCase slowx, CwPassMixedStep1490Case cwm90)
    {
        _output = output;
        _slow = slow;
        _slowx = slowx;
        _cwm90 = cwm90;
    }

    [Fact]
    public void Diagnose()
    {
        foreach (var (name, crossing) in new (string, CrossingEncounterCase)[] { ("SLOW", _slow), ("SLOWX", _slowx), ("CWM90", _cwm90) })
        {
            var listed = ConjunctionAssessment.AnalyzeAll(crossing.Sat1, crossing.Solution1, crossing.Sat2,
                crossing.Solution2, crossing.Window, new ConjunctionAnalysisOptions { ReadRangeRateOverWindow = true });
            _output.WriteLine($"## {name}: {listed.Count} minima listed on the whole window; steps " +
                              $"{Steps(crossing.Solution1)} and {Steps(crossing.Solution2)}");
            foreach (var e in listed)
            {
                var t = e.EncounterState.Epoch;
                var (pd, vd) = Relative(crossing, t, shortened: false);
                var (ps, vs) = Relative(crossing, t, shortened: true);
                var (pc, vc) = Cspice(crossing, t);
                double gd = pd.Dot(vd), gs = ps.Dot(vs), gc = pc.Dot(vc);
                // the slope of g = ρ·ρ̇ at the TCA, by central differences of the extension over ±1 ms
                double slope = (G(crossing, t.AddSeconds(1e-3), false) - G(crossing, t.AddSeconds(-1e-3), false)) / 2e-3;
                double vrel = vd.Magnitude();
                double tcaD = Zero(crossing, tt => G(crossing, tt, false), t);
                double tcaS = Zero(crossing, tt => G(crossing, tt, true), t);
                double tcaC = Zero(crossing, tt => { var (p, v) = Cspice(crossing, tt); return p.Dot(v); }, t);
                _output.WriteLine(
                    $"  t0 + {(t - crossing.T0).TotalSeconds:F7} s: miss {pd.Magnitude():F9} m, |v_rel| {vrel:E3} m/s, " +
                    $"slope g' {slope:E3} m²/s²");
                _output.WriteLine(
                    $"    move of the read D - S: |Δρ| {(pd - ps).Magnitude():E3} m, |Δρ̇| {(vd - vs).Magnitude():E3} m/s, " +
                    $"Δg {gd - gs:E3} m²/s, predicted TCA shift -Δg/g' {-(gd - gs) / slope:E3} s");
                _output.WriteLine(
                    $"    zeros of g: extension − shortened {tcaD - tcaS:E3} s, extension − CSPICE {tcaD - tcaC:E3} s, " +
                    $"shortened − CSPICE {tcaS - tcaC:E3} s");
                // The SPK of the fixture is a degree-7 Lagrange interpolation of the reads every 60 s (type 9, the 8 nodes
                // nearest by index): that of the extension's reads (D), that of the shortened step's (S), at the TCA, and the
                // converged solution from the start of each step (R, 32 sub-steps)
                var (pld, vld) = Spk(crossing, t, shortened: false);
                var (pls, vls) = Spk(crossing, t, shortened: true);
                var (pr, vr) = Converged(crossing, t);
                double gld = pld.Dot(vld), gls = pls.Dot(vls), gr = pr.Dot(vr);
                _output.WriteLine(
                    $"    SPK of the reads − the reads: extension |Δρ| {(pld - pd).Magnitude():E3} m, g {gld - gd:E3} → " +
                    $"{-(gld - gd) / slope:E3} s; shortened |Δρ| {(pls - ps).Magnitude():E3} m, g {gls - gs:E3} → {-(gls - gs) / slope:E3} s; " +
                    $"our SPK of D against CSPICE's |Δρ| {(pld - pc).Magnitude():E3} m");
                _output.WriteLine(
                    $"    against the converged solution R: extension |Δρ| {(pd - pr).Magnitude():E3} m g {gd - gr:E3}; " +
                    $"shortened |Δρ| {(ps - pr).Magnitude():E3} m g {gs - gr:E3}");
                _output.WriteLine(
                    $"    miss at its zero: extension − CSPICE {Miss(crossing, tcaD, false) - CspiceMiss(crossing, tcaC):E3} m, " +
                    $"shortened − CSPICE {Miss(crossing, tcaS, true) - CspiceMiss(crossing, tcaC):E3} m; " +
                    $"g of CSPICE − extension at the TCA {gc - gd:E3}");
            }
        }
    }

    // The degree-7 Lagrange interpolation of the reads every 60 s from T0 at t, for each participant, relative
    private static (Vector3 Position, Vector3 Velocity) Spk(CrossingEncounterCase c, TimeSystem.Time t, bool shortened)
    {
        double x = (t - c.T0).TotalSeconds;
        int last = (int)System.Math.Floor((c.Window.EndDate - c.T0).TotalSeconds / 60.0);
        int j0 = System.Math.Clamp((int)System.Math.Floor(x / 60.0) - 3, 0, last - 7);
        var nodes = Enumerable.Range(j0, 8).Select(j => 60.0 * j).ToArray();
        (Vector3, Vector3) Lagrange(PropagationSolution s)
        {
            var p = Vector3.Zero;
            var v = Vector3.Zero;
            for (int i = 0; i < 8; i++)
            {
                double w = 1.0;
                for (int k = 0; k < 8; k++)
                    if (k != i) w *= (x - nodes[k]) / (nodes[i] - nodes[k]);
                var (pi, vi) = Read(s, c.T0.AddSeconds(nodes[i]), shortened);
                p += pi * w;
                v += vi * w;
            }

            return (p, v);
        }

        var (p1, v1) = Lagrange(c.Solution1);
        var (p2, v2) = Lagrange(c.Solution2);
        return (p2 - p1, v2 - v1);
    }

    // The solution of the dynamics from the start of the accepted step that holds t, in 32 RK7(8) sub-steps, relative
    private static (Vector3 Position, Vector3 Velocity) Converged(CrossingEncounterCase c, TimeSystem.Time t)
    {
        (Vector3, Vector3) One(PropagationSolution s)
        {
            var segment = s.Segments.LastOrDefault(x => s.TimeArgument.SecondsBetween(x.BaseEpoch, t) >= 0.0) ?? s.Segments[0];
            double local = s.TimeArgument.SecondsBetween(segment.BaseEpoch, t);
            int k = segment.FindStepIndex(System.Math.Min(local, segment.DurationSeconds));
            var step = segment.Steps[k];
            var d = s.Dynamics;
            var stepper = new RK78Stepper(d.Forces) { TimeArgument = d.TimeArgument, Context = segment.Context };
            stepper.Reset(d.Observer, d.Frame, d.Epoch);
            var p = step.StartPosition;
            var v = step.StartVelocity;
            double tt = step.CumulativeTime, dt = (local - step.CumulativeTime) / 32.0;
            lock (d.SyncRoot)
            using (Frames.Frame.UseOrientationCache(d.OrientationCacheFrame, d.OrientationCache))
            {
                for (int i = 0; i < 32; i++)
                {
                    Vector3 p1, v1;
                    if (i == 0)
                        stepper.StepFromStartAcceleration(p, v, step.StartAcceleration, segment.BaseEpoch, tt, dt, out p1, out v1, out _, out _);
                    else
                        stepper.Step(p, v, segment.BaseEpoch, tt, dt, out p1, out v1, out _, out _);
                    p = p1;
                    v = v1;
                    tt += dt;
                }
            }

            return (p, v);
        }

        var (a1, b1) = One(c.Solution1);
        var (a2, b2) = One(c.Solution2);
        return (a2 - a1, b2 - b1);
    }

    private static string Steps(PropagationSolution s)
    {
        var steps = s.Segments.SelectMany(x => x.Steps).Where(x => x.StepSizeSeconds > 0).ToArray();
        return $"{steps.Length} (mean {steps.Average(x => x.StepSizeSeconds):F1} s)";
    }

    private static double G(CrossingEncounterCase c, TimeSystem.Time t, bool shortened)
    {
        var (p, v) = Relative(c, t, shortened);
        return p.Dot(v);
    }

    private static double Miss(CrossingEncounterCase c, double offset, bool shortened) =>
        Relative(c, c.T0.AddSeconds(offset), shortened).Position.Magnitude();

    private static double CspiceMiss(CrossingEncounterCase c, double offset) =>
        Cspice(c, c.T0.AddSeconds(offset)).Position.Magnitude();

    // The zero of g near the offset of t from T0, in seconds from T0, by secants (the epochs on the grid of ticks, 1e-7 s)
    private static double Zero(CrossingEncounterCase c, Func<TimeSystem.Time, double> g, TimeSystem.Time near)
    {
        double x0 = (near - c.T0).TotalSeconds, x1 = x0 + 1e-3;
        double f0 = g(c.T0.AddSeconds(x0)), f1 = g(c.T0.AddSeconds(x1));
        for (int i = 0; i < 30 && f1 != f0; i++)
        {
            double x2 = x1 - f1 * (x1 - x0) / (f1 - f0);
            x0 = x1;
            f0 = f1;
            x1 = x2;
            f1 = g(c.T0.AddSeconds(x1));
            if (System.Math.Abs(x1 - x0) < 1e-8) break;
        }

        return x1;
    }

    private static (Vector3 Position, Vector3 Velocity) Relative(CrossingEncounterCase c, TimeSystem.Time t, bool shortened)
    {
        var (p1, v1) = Read(c.Solution1, t, shortened);
        var (p2, v2) = Read(c.Solution2, t, shortened);
        return (p2 - p1, v2 - v1);
    }

    private static (Vector3 Position, Vector3 Velocity) Cspice(CrossingEncounterCase c, TimeSystem.Time t)
    {
        var s1 = SpiceApi.Instance.ReadEphemeris(t, PlanetsAndMoons.EarthBody.NaifId, c.ProtectedId, Frames.Frame.ICRF, Aberration.None);
        var s2 = SpiceApi.Instance.ReadEphemeris(t, PlanetsAndMoons.EarthBody.NaifId, c.SecondaryId, Frames.Frame.ICRF, Aberration.None);
        return (s2.Position - s1.Position, s2.Velocity - s1.Velocity);
    }

    // The state of a solution at t: its read (the extension), or the shortened step from the start of the accepted step
    private static (Vector3 Position, Vector3 Velocity) Read(PropagationSolution s, TimeSystem.Time t, bool shortened)
    {
        if (!shortened) return s.InterpolateAt(t);
        var segment = s.Segments.LastOrDefault(x => s.TimeArgument.SecondsBetween(x.BaseEpoch, t) >= 0.0) ?? s.Segments[0];
        double local = s.TimeArgument.SecondsBetween(segment.BaseEpoch, t);
        if (local <= 0.0) return (segment.Steps[0].StartPosition, segment.Steps[0].StartVelocity);
        int k = segment.FindStepIndex(System.Math.Min(local, segment.DurationSeconds));
        var step = segment.Steps[k];
        if (local >= step.CumulativeTime + step.StepSizeSeconds) return (step.EndPosition, step.EndVelocity);
        var d = s.Dynamics;
        var stepper = new RK78Stepper(d.Forces) { TimeArgument = d.TimeArgument, Context = segment.Context };
        stepper.Reset(d.Observer, d.Frame, d.Epoch);
        lock (d.SyncRoot)
        using (Frames.Frame.UseOrientationCache(d.OrientationCacheFrame, d.OrientationCache))
        {
            stepper.StepFromStartAcceleration(step.StartPosition, step.StartVelocity, step.StartAcceleration,
                segment.BaseEpoch, step.CumulativeTime, local - step.CumulativeTime, out var p, out var v, out _, out _);
            return (p, v);
        }
    }
}
