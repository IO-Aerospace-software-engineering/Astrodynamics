// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using System.Threading.Tasks;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.TimeSystem;
using MathNet.Numerics.Distributions;
using MathNet.Numerics.LinearAlgebra;
using Xunit;
using Xunit.Abstractions;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.SSA;

/// <summary>
/// The probes of the design of #403: the Foster probability with the propagated covariance against a Monte Carlo of the
/// probability, beyond the two-body crossing encounters of <see cref="FosterMonteCarloValidationTests"/>. Not a test of
/// the implementation: each case writes its measurement; nothing is asserted but the run itself.
/// </summary>
/// <remarks>
/// <para>
/// Foster: <see cref="ConjunctionAssessment.Analyze(IO.Astrodynamics.Body.Spacecraft.Spacecraft, ILocalizable, Window, ConjunctionAnalysisOptions)"/>
/// on two participants propagated by RK7(8) at 1e-12 in the two-body problem, the covariance propagated by its variational
/// equations, the non-linearity index on.
/// </para>
/// <para>
/// Monte Carlo: pairs of initial states drawn from the two initial covariances (fixed seed), each propagated exactly in
/// the two-body problem by the universal-variable Kepler solution of this file (Vallado, <i>Fundamentals of Astrodynamics
/// and Applications</i>, 4th ed., algorithm 8; independent of the library), over the TT seconds from the start as the
/// library counts them about the Earth (#501); a hit when the pair's minimum distance over the analysis window is below
/// the combined radius. The minimum: the range rate sampled every 20 s over the window (slow encounters) or the nominal TCA
/// alone (fast ones), each change from negative to positive refined by Newton on the range rate, the window ends included.
/// </para>
/// </remarks>
[Trait("Category", "LongValidation")]
public class FosterBeyondTwoBodyProbe : IClassFixture<ConjunctionCovarianceCase>
{
    private const int Seed = 20261204;

    private readonly ConjunctionCovarianceCase _case;
    private readonly ITestOutputHelper _output;

    public FosterBeyondTwoBodyProbe(ConjunctionCovarianceCase @case, ITestOutputHelper output)
    {
        _case = @case;
        _output = output;
    }

    /// <summary>
    /// Slow encounters. The secondary passes 200 m from the protected object (120 m radial, 160 m normal) at the TCA, its
    /// velocity the protected velocity plus a relative velocity of <paramref name="relativeSpeed"/> m/s along the
    /// direction <paramref name="direction"/> of the protected RTN frame (R radial, N normal, T in-track).
    /// </summary>
    [LongValidationTheory]
    [InlineData(24.0, 1.0, 'N', 8000.0, 500.0, 2_000_000)]
    [InlineData(24.0, 1.0, 'N', 100.0, 500.0, 1_000_000)]
    [InlineData(24.0, 1.0, 'N', 10.0, 500.0, 1_000_000)]
    [InlineData(24.0, 1.0, 'N', 1.0, 500.0, 1_000_000)]
    [InlineData(24.0, 1.0, 'N', 0.3, 500.0, 1_000_000)]
    [InlineData(24.0, 1.0, 'R', 100.0, 500.0, 1_000_000)]
    [InlineData(24.0, 1.0, 'R', 10.0, 500.0, 1_000_000)]
    [InlineData(24.0, 1.0, 'R', 1.0, 500.0, 1_000_000)]
    [InlineData(24.0, 1.0, 'R', 0.3, 500.0, 1_000_000)]
    [InlineData(24.0, 10.0, 'N', 30.0, 500.0, 1_000_000)]
    [InlineData(24.0, 10.0, 'N', 10.0, 500.0, 10_000_000)]
    [InlineData(24.0, 10.0, 'N', 3.0, 500.0, 10_000_000)]
    [InlineData(24.0, 10.0, 'R', 30.0, 500.0, 1_000_000)]
    [InlineData(24.0, 10.0, 'R', 10.0, 500.0, 1_000_000)]
    [InlineData(24.0, 10.0, 'R', 3.0, 500.0, 10_000_000)]
    [InlineData(24.0, 10.0, 'N', 1.0, 500.0, 10_000_000)]
    public void SlowEncounter(double hours, double scale, char direction, double relativeSpeed, double radius, int samples)
    {
        var start = ConjunctionCovarianceCase.Start;
        var tca = start.AddHours(hours);
        var protectedOrbit = ProtectedOrbit(start);
        var p = protectedOrbit.ToStateVector(tca);
        var (r, t, n) = Rtn(p);
        var axis = direction switch { 'R' => r, 'T' => t, _ => n };
        var secondaryAtTca = new StateVector(p.Position + r * 120.0 + n * 160.0, p.Velocity + axis * relativeSpeed,
            p.Observer, tca, p.Frame);
        Run($"slow {direction} {relativeSpeed} m/s", hours, scale, protectedOrbit, secondaryAtTca.ToStateVector(start),
            tca, radius, samples, TimeSpan.FromMinutes(20.0), relativeSpeed < 1000.0);
    }

    /// <summary>
    /// Slow encounters separating the two candidate criteria: position and velocity sigmas scaled independently
    /// (<paramref name="positionScale"/>, <paramref name="velocityScale"/>), the secondary drift-free relative to the
    /// protected object (its inertial velocity the protected one − n x0 T̂ + v_rel along the axis, Clohessy–Wiltshire), the
    /// analysis and Monte Carlo windows ±45 min, wider than the encounter.
    /// </summary>
    [LongValidationTheory]
    [InlineData(10.0, 10.0, 'N', 3.0, 500.0, 3_000_000)]
    [InlineData(10.0, 1.0, 'N', 3.0, 500.0, 3_000_000)]
    [InlineData(1.0, 10.0, 'N', 3.0, 500.0, 3_000_000)]
    [InlineData(1.0, 1.0, 'N', 3.0, 500.0, 3_000_000)]
    [InlineData(1.0, 1.0, 'N', 0.3, 500.0, 3_000_000)]
    public void SlowEncounterSeparated(double positionScale, double velocityScale, char direction, double relativeSpeed,
        double radius, int samples)
    {
        var start = ConjunctionCovarianceCase.Start;
        var tca = start.AddHours(24.0);
        var protectedOrbit = ProtectedOrbit(start);
        var p = protectedOrbit.ToStateVector(tca);
        var (r, t, n) = Rtn(p);
        double meanMotion = p.Velocity.Magnitude() / p.Position.Magnitude();
        var axis = direction switch { 'R' => r, 'T' => t, _ => n };
        var secondaryAtTca = new StateVector(p.Position + r * 120.0 + n * 160.0,
            p.Velocity - t * (meanMotion * 120.0) + axis * relativeSpeed, p.Observer, tca, p.Frame);
        _sigmaOverride = new[] { 100.0 * positionScale, 100.0 * positionScale, 100.0 * positionScale,
            0.1 * velocityScale, 0.1 * velocityScale, 0.1 * velocityScale };
        try
        {
            Run($"separated pos×{positionScale} vel×{velocityScale} {direction} {relativeSpeed} m/s", 24.0, 1.0,
                protectedOrbit, secondaryAtTca.ToStateVector(start), tca, radius, samples, TimeSpan.FromMinutes(45.0), true);
        }
        finally
        {
            _sigmaOverride = null;
        }
    }

    [ThreadStatic] private static double[] _sigmaOverride;

    /// <summary>
    /// The sag of the along-track spread. The secondary crosses at 70° the orbit of the protected object at the point that
    /// lies <paramref name="k"/> in-track sigmas of the protected object ahead of it (on its orbit), 120 m above it,
    /// at the epoch the protected object would be there with no offset: the encounter point of the secondary lies on the
    /// curved spread of the protected object, below the tangent along which the linear covariance spreads it by the
    /// sagitta s²/(2r).
    /// </summary>
    [LongValidationTheory]
    [InlineData(24.0, 1.0, 1.0, 0.0, 500.0, 1_000_000)]
    [InlineData(24.0, 1.0, 1.0, 1.0, 500.0, 1_000_000)]
    [InlineData(72.0, 1.0, 1.0, 0.0, 500.0, 1_000_000)]
    [InlineData(72.0, 1.0, 1.0, 1.0, 500.0, 1_000_000)]
    [InlineData(72.0, 10.0, 1.0, 0.0, 500.0, 4_000_000)]
    [InlineData(72.0, 10.0, 1.0, 0.5, 500.0, 4_000_000)]
    [InlineData(72.0, 10.0, 0.01, 0.0, 5000.0, 2_000_000)]
    [InlineData(72.0, 10.0, 0.01, 0.25, 5000.0, 2_000_000)]
    [InlineData(72.0, 10.0, 0.01, 0.5, 5000.0, 2_000_000)]
    [InlineData(72.0, 10.0, 0.01, 1.0, 5000.0, 4_000_000)]
    [InlineData(72.0, 1.0, 0.01, 1.0, 2000.0, 2_000_000)]
    [InlineData(72.0, 1.0, 0.01, 2.0, 2000.0, 2_000_000)]
    [InlineData(168.0, 10.0, 0.01, 0.5, 5000.0, 2_000_000)]
    public void AlongTrackSag(double hours, double scale, double secondaryScale, double k, double radius, int samples)
    {
        var start = ConjunctionCovarianceCase.Start;
        var tca = start.AddHours(hours);
        var protectedOrbit = ProtectedOrbit(start);
        var sigma = Sigma(scale);
        // The in-track sigma of the protected object at the TCA, from its linear covariance propagated in RK7(8)
        var probe = ConjunctionCovarianceCase.WithRtnCovariance(protectedOrbit, sigma);
        var craft = ConjunctionCovarianceCase.NewSpacecraft(NextId(), probe);
        var solution = craft.Propagate(new Window(start, tca.AddHours(1.0)), Options(new CovariancePropagationOptions { Mode = CovariancePropagationMode.Covariance }));
        var covariance = solution.GetCovariance(tca);
        var nominal = protectedOrbit.ToStateVector(tca);
        var (_, tHat, _) = Rtn(nominal);
        double sigmaT = System.Math.Sqrt(Quadratic(covariance, tHat));
        double s = k * sigmaT;
        double ahead = s / nominal.Velocity.Magnitude();
        // The point of the protected orbit s ahead, reached at tca + ahead; the secondary is there at tca
        var point = protectedOrbit.ToStateVector(tca.AddSeconds(ahead));
        var (rP, _, _) = Rtn(point);
        double angle = 70.0 * IO.Astrodynamics.Constants.Deg2Rad;
        var v = point.Velocity;
        var velocity = v * System.Math.Cos(angle) + rP.Cross(v) * System.Math.Sin(angle) +
                       rP * rP.Dot(v) * (1.0 - System.Math.Cos(angle));
        var secondaryAtTca = new StateVector(point.Position + rP * 120.0, velocity, point.Observer, tca, point.Frame);
        double sag = s * s / (2.0 * nominal.Position.Magnitude());
        _output.WriteLine($"in-track sigma {sigmaT:F0} m, s {s:F0} m, sagitta s²/2r {sag:F1} m");
        Run($"sag k {k}, secondary P0 × {secondaryScale}²", hours, scale, protectedOrbit, secondaryAtTca.ToStateVector(start), tca, radius, samples,
            TimeSpan.FromMinutes(20.0), false, secondaryScale);
    }

    private void Run(string name, double hours, double scale, StateVector protectedOrbit, StateVector secondaryOrbit,
        TimeSystem.Time tca, double radius, int samples, TimeSpan halfWindow, bool slow, double secondaryScale = double.NaN)
    {
        var start = ConjunctionCovarianceCase.Start;
        var sigma = Sigma(scale);
        var protectedStart = ConjunctionCovarianceCase.WithRtnCovariance(protectedOrbit, sigma);
        var secondaryStart = ConjunctionCovarianceCase.WithRtnCovariance(secondaryOrbit, double.IsNaN(secondaryScale) ? sigma : Sigma(secondaryScale));
        var protectedCraft = ConjunctionCovarianceCase.NewSpacecraft(NextId(), protectedStart);
        var secondaryCraft = ConjunctionCovarianceCase.NewSpacecraft(NextId(), secondaryStart);
        var window = new Window(start, tca.Add(halfWindow).AddHours(1.0));
        foreach (var craft in new[] { protectedCraft, secondaryCraft })
        {
            craft.Propagate(window, Options(CovariancePropagationOptions.None));
        }

        var analysisWindow = new Window(tca - halfWindow, tca + halfWindow);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var encounter = ConjunctionAssessment.Analyze(protectedCraft, secondaryCraft, analysisWindow,
            new ConjunctionAnalysisOptions { SecondaryHardBodyRadiusMeters = radius, ComputeNonlinearityIndex = true });
        double foster = encounter.CollisionRisk.ProbabilityOfCollision!.Value;
        double nu = System.Math.Max(encounter.EncounterState.ProtectedCovariance.NonlinearityIndex ?? double.NaN,
            encounter.EncounterState.SecondaryCovariance.NonlinearityIndex ?? double.NaN);
        double analysis = watch.Elapsed.TotalSeconds;
        watch.Restart();
        // The combined radius: the protected hard-body radius plus the secondary's
        double combined = encounter.CollisionRisk.CombinedHardBodyRadiusMeters;
        var sampleTca = encounter.EncounterState.Epoch;
        double mu = _case.Earth.GM;
        double toTca = PropagationTimeArgument.Tt.SecondsBetween(start, sampleTca);
        double from = PropagationTimeArgument.Tt.SecondsBetween(start, analysisWindow.StartDate);
        double to = PropagationTimeArgument.Tt.SecondsBetween(start, analysisWindow.EndDate);
        long hits = MonteCarloHits(protectedStart, secondaryStart, mu, toTca, from, to, combined, samples, slow);
        var (low, high) = FosterMonteCarloValidationTests.ClopperPearson(hits, samples, 0.01);
        double monteCarlo = (double)hits / samples;
        bool agrees = foster >= low && foster <= high;
        var state = encounter.EncounterState;
        // The candidate criterion: the orbital arc of the protected object swept while the relative motion crosses the
        // hard-body radius and three combined sigmas along the relative velocity, θ = n (R + 3 σ_v) / v_rel
        var pp = encounter.ProtectedState;
        var ss = encounter.SecondaryState;
        var u = (ss.Velocity - pp.Velocity).Normalize();
        double sigmaV = System.Math.Sqrt(Quadratic(pp.Covariance.Value, u) + Quadratic(ss.Covariance.Value, u));
        double meanMotion = System.Math.Sqrt(mu / System.Math.Pow(pp.ToKeplerianElements().SemiMajorAxis(), 3));
        double arc = meanMotion * (combined + 3.0 * sigmaV) / encounter.RelativeSpeedMetersPerSecond;
        // The other candidate: the uncertainty of the direction of the relative velocity, σ of Δv across v_rel over v_rel
        double velocityVariance = 0.0;
        for (int i = 3; i < 6; i++) velocityVariance += pp.Covariance.Value.Get(i, i) + ss.Covariance.Value.Get(i, i);
        var uv = new[] { u.X, u.Y, u.Z };
        double along = 0.0;
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                along += uv[i] * (pp.Covariance.Value.Get(i + 3, j + 3) + ss.Covariance.Value.Get(i + 3, j + 3)) * uv[j];
        double directionRatio = System.Math.Sqrt(System.Math.Max(velocityVariance - along, 0.0)) / encounter.RelativeSpeedMetersPerSecond;
        _output.WriteLine($"CRITERIA σ along v_rel {sigmaV:F0} m, θ = n (R + 3σ_v)/v_rel {arc:F3} rad, σΔv⊥/v_rel {directionRatio:F3}");
        _output.WriteLine(
            $"{name}, {hours} h, P0 × {scale}²: ν {nu:E3}; Foster {foster:E4}; Monte Carlo {monteCarlo:E4} " +
            $"({hits} hits of {samples}, 99 % [{low:E4}, {high:E4}]); Foster/MC {foster / monteCarlo:F3}; " +
            $"{(agrees ? "agrees" : "departs")}; miss {state.MissDistanceMeters:F1} m, v_rel " +
            $"{encounter.RelativeSpeedMetersPerSecond:F3} m/s, σ R/T/N {encounter.CollisionRisk.RadialSigmaMeters:F0}/" +
            $"{encounter.CollisionRisk.InTrackSigmaMeters:F0}/{encounter.CollisionRisk.CrossTrackSigmaMeters:F0} m, " +
            $"flags {state.QualityFlags}, TCA − nominal {(sampleTca - tca).TotalSeconds:F3} s; analysis {analysis:F1} s, " +
            $"Monte Carlo {watch.Elapsed.TotalSeconds:F1} s");
        Assert.True(samples > 0);
    }

    private static PropagationOptions Options(CovariancePropagationOptions covariance) => new()
    {
        Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 },
        OutputStep = TimeSpan.FromSeconds(600.0),
        ThirdBodies = Array.Empty<CelestialItem>(),
        CovariancePropagation = covariance
    };

    private StateVector ProtectedOrbit(TimeSystem.Time start) => new KeplerianElements(7078137.0, 0.001,
        98.2 * IO.Astrodynamics.Constants.Deg2Rad, 0.4, 1.1, 0.3, _case.Earth, start, Frames.Frame.ICRF).ToStateVector();

    private static double[] Sigma(double scale) => _sigmaOverride ??
        new[] { 100.0, 100.0, 100.0, 0.1, 0.1, 0.1 }.Select(s => s * scale).ToArray();

    private static (Vector3 R, Vector3 T, Vector3 N) Rtn(StateVector state)
    {
        var r = state.Position.Normalize();
        var n = state.Position.Cross(state.Velocity).Normalize();
        return (r, n.Cross(r), n);
    }

    private static double Quadratic(IO.Astrodynamics.Math.Matrix p, Vector3 u)
    {
        var x = new[] { u.X, u.Y, u.Z };
        double sum = 0.0;
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                sum += x[i] * p.Get(i, j) * x[j];
        return sum;
    }

    private static int _id = -7400;
    private static int NextId() => System.Threading.Interlocked.Decrement(ref _id);

    // --- Monte Carlo ---

    private static long MonteCarloHits(StateVector protectedStart, StateVector secondaryStart, double mu, double toTca,
        double from, double to, double radius, int samples, bool slow)
    {
        var protectedFactor = Cholesky(protectedStart);
        var secondaryFactor = Cholesky(secondaryStart);
        const int chunks = 100;
        long total = 0;
        Parallel.For(0, chunks, chunk =>
        {
            var random = new Random(Seed + chunk);
            long hits = 0;
            var p = new double[6];
            var s = new double[6];
            for (int i = 0; i < samples / chunks; i++)
            {
                Sample(protectedStart, protectedFactor, random, p);
                Sample(secondaryStart, secondaryFactor, random, s);
                if (MinimumDistance(p, s, mu, toTca, from, to, slow) < radius)
                    hits++;
            }

            System.Threading.Interlocked.Add(ref total, hits);
        });
        return total;
    }

    // The minimum distance of one pair over [from, to] (TT seconds from the start)
    private static double MinimumDistance(double[] p, double[] s, double mu, double toTca, double from, double to, bool slow)
    {
        double best = System.Math.Min(Distance(p, s, mu, from), Distance(p, s, mu, to));
        if (!slow)
        {
            return System.Math.Min(best, Refine(p, s, mu, toTca, from, to));
        }

        const double step = 20.0;
        double previous = RangeRate(p, s, mu, from, out _);
        for (double t = from + step; t < to + step; t += step)
        {
            double tk = System.Math.Min(t, to);
            double current = RangeRate(p, s, mu, tk, out _);
            if (previous < 0.0 && current >= 0.0)
            {
                best = System.Math.Min(best, Refine(p, s, mu, tk - step / 2.0, tk - step, tk));
            }

            previous = current;
        }

        return best;
    }

    // Newton on the range rate from t, kept within [low, high]; the distance at the root
    private static double Refine(double[] p, double[] s, double mu, double t, double low, double high)
    {
        for (int iteration = 0; iteration < 8; iteration++)
        {
            double f = RangeRate(p, s, mu, t, out double derivative);
            double next = System.Math.Clamp(t - f / derivative, low, high);
            if (System.Math.Abs(next - t) < 1e-7)
            {
                t = next;
                break;
            }

            t = next;
        }

        return Distance(p, s, mu, t);
    }

    private static double Distance(double[] p, double[] s, double mu, double t)
    {
        Span<double> a = stackalloc double[6];
        Span<double> b = stackalloc double[6];
        Kepler(p, mu, t, a);
        Kepler(s, mu, t, b);
        double dx = b[0] - a[0], dy = b[1] - a[1], dz = b[2] - a[2];
        return System.Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    // r·v of the relative state, and its derivative v·v + r·Δa
    private static double RangeRate(double[] p, double[] s, double mu, double t, out double derivative)
    {
        Span<double> a = stackalloc double[6];
        Span<double> b = stackalloc double[6];
        Kepler(p, mu, t, a);
        Kepler(s, mu, t, b);
        double rx = b[0] - a[0], ry = b[1] - a[1], rz = b[2] - a[2];
        double vx = b[3] - a[3], vy = b[4] - a[4], vz = b[5] - a[5];
        double ra = System.Math.Sqrt(a[0] * a[0] + a[1] * a[1] + a[2] * a[2]);
        double rb = System.Math.Sqrt(b[0] * b[0] + b[1] * b[1] + b[2] * b[2]);
        double ka = -mu / (ra * ra * ra), kb = -mu / (rb * rb * rb);
        double ax = kb * b[0] - ka * a[0], ay = kb * b[1] - ka * a[1], az = kb * b[2] - ka * a[2];
        derivative = vx * vx + vy * vy + vz * vz + rx * ax + ry * ay + rz * az;
        return rx * vx + ry * vy + rz * vz;
    }

    // The universal-variable solution of Kepler's problem (Vallado, algorithm 8): the state dt seconds after x0
    internal static void Kepler(double[] x0, double mu, double dt, Span<double> x)
    {
        double r0 = System.Math.Sqrt(x0[0] * x0[0] + x0[1] * x0[1] + x0[2] * x0[2]);
        double v2 = x0[3] * x0[3] + x0[4] * x0[4] + x0[5] * x0[5];
        double rv = x0[0] * x0[3] + x0[1] * x0[4] + x0[2] * x0[5];
        double sqrtMu = System.Math.Sqrt(mu);
        double alpha = 2.0 / r0 - v2 / mu;
        double chi = sqrtMu * dt * alpha;
        double c2 = 0.5, c3 = 1.0 / 6.0, psi = 0.0, r = r0;
        for (int iteration = 0; iteration < 50; iteration++)
        {
            psi = chi * chi * alpha;
            Stumpff(psi, out c2, out c3);
            double chi2 = chi * chi;
            r = chi2 * c2 + rv / sqrtMu * chi * (1.0 - psi * c3) + r0 * (1.0 - psi * c2);
            double delta = (sqrtMu * dt - chi2 * chi * c3 - rv / sqrtMu * chi2 * c2 - r0 * chi * (1.0 - psi * c3)) / r;
            chi += delta;
            if (System.Math.Abs(delta) < 1e-12 * System.Math.Max(1.0, System.Math.Abs(chi)))
                break;
        }

        psi = chi * chi * alpha;
        Stumpff(psi, out c2, out c3);
        double c = chi * chi;
        r = c * c2 + rv / sqrtMu * chi * (1.0 - psi * c3) + r0 * (1.0 - psi * c2);
        double f = 1.0 - c / r0 * c2;
        double g = dt - c * chi / sqrtMu * c3;
        double gDot = 1.0 - c / r * c2;
        double fDot = sqrtMu / (r * r0) * chi * (psi * c3 - 1.0);
        for (int i = 0; i < 3; i++)
        {
            x[i] = f * x0[i] + g * x0[i + 3];
            x[i + 3] = fDot * x0[i] + gDot * x0[i + 3];
        }
    }

    private static void Stumpff(double psi, out double c2, out double c3)
    {
        if (psi > 1e-6)
        {
            double sq = System.Math.Sqrt(psi);
            c2 = (1.0 - System.Math.Cos(sq)) / psi;
            c3 = (sq - System.Math.Sin(sq)) / (sq * psi);
        }
        else if (psi < -1e-6)
        {
            double sq = System.Math.Sqrt(-psi);
            c2 = (1.0 - System.Math.Cosh(sq)) / psi;
            c3 = (System.Math.Sinh(sq) - sq) / (sq * -psi);
        }
        else
        {
            c2 = 0.5 - psi / 24.0 + psi * psi / 720.0;
            c3 = 1.0 / 6.0 - psi / 120.0 + psi * psi / 5040.0;
        }
    }

    private static Matrix<double> Cholesky(StateVector state)
    {
        var p0 = state.Covariance.Value;
        return Matrix<double>.Build.Dense(6, 6, (i, j) => 0.5 * (p0.Get(i, j) + p0.Get(j, i))).Cholesky().Factor;
    }

    private static void Sample(StateVector mean, Matrix<double> factor, Random random, double[] x)
    {
        Span<double> z = stackalloc double[6];
        for (int k = 0; k < 6; k++)
            z[k] = Normal.Sample(random, 0.0, 1.0);
        x[0] = mean.Position.X;
        x[1] = mean.Position.Y;
        x[2] = mean.Position.Z;
        x[3] = mean.Velocity.X;
        x[4] = mean.Velocity.Y;
        x[5] = mean.Velocity.Z;
        for (int i = 0; i < 6; i++)
        {
            for (int k = 0; k <= i; k++)
                x[i] += factor[i, k] * z[k];
        }
    }

    /// <summary>
    /// Drag and the geopotential. Two objects at 400 km (A/m 0.02 m²/kg, Cd 2.2), EGM2008 8×8 and NRLMSISE-00 drag,
    /// crossing at 70° after <paramref name="hours"/> h, 200 m apart (120 m radial, 160 m normal) at the TCA of the full
    /// force model (the secondary's initial velocity shot through its state transition matrix). Foster with the
    /// covariance propagated (and Cd considered with σ <paramref name="cdSigma"/> when not 0). Monte Carlo of the same
    /// force model: <paramref name="perSide"/> initial states (and Cd) drawn per object, each propagated by RK7(8) at
    /// 1e-10, its states read every 2 s over ±<paramref name="halfGridSeconds"/> s of the TCA, every pair of a protected
    /// and a secondary sample counted (a two-sample U-statistic of perSide² pairs, its 99 % interval from its Hoeffding
    /// variance), the minimum distance of a pair from the grid point that brackets its range-rate zero, the motion
    /// rectilinear over those 2 s.
    /// </summary>
    [LongValidationTheory]
    [InlineData(72.0, 1.0, 0.0, 1500, 300.0)]
    [InlineData(72.0, 1.0, 0.22, 1500, 600.0)]
    [InlineData(72.0, 10.0, 0.0, 1500, 900.0)]
    public void FullForceModel(double hours, double scale, double cdSigma, int perSide, double halfGridSeconds)
    {
        var start = ConjunctionCovarianceCase.Start;
        var tca = start.AddHours(hours);
        var sigma = Sigma(scale);
        var options = new PropagationOptions
        {
            Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-10, RelativeTolerance = 1e-10 },
            OutputStep = TimeSpan.FromSeconds(3600.0),
            ThirdBodies = Array.Empty<CelestialItem>(),
            AtmosphericDrag = true,
            Geopotential = IO.Astrodynamics.Body.GeopotentialModelParameters.Egm2008(8),
            CovariancePropagation = CovariancePropagationOptions.None
        };
        var window = new Window(start, tca.AddSeconds(System.Math.Max(halfGridSeconds, 1200.0) + 600.0));
        var protectedOrbit = new KeplerianElements(6778137.0, 0.001, 98.2 * IO.Astrodynamics.Constants.Deg2Rad, 0.4, 1.1,
            0.3, _case.Earth, start, Frames.Frame.ICRF).ToStateVector();
        var nominal = NewCraft(protectedOrbit, 2.2).Propagate(window, options).GetStateVector(tca);
        var (r, _, n) = Rtn(nominal);
        double angle = 70.0 * IO.Astrodynamics.Constants.Deg2Rad;
        var v = nominal.Velocity;
        var targetPosition = nominal.Position + r * 120.0 + n * 160.0;
        var targetVelocity = v * System.Math.Cos(angle) + r.Cross(v) * System.Math.Sin(angle) + r * r.Dot(v) * (1.0 - System.Math.Cos(angle));
        // The secondary: from the two-body guess, its initial velocity shot until its full-force position at the TCA is the target
        var secondaryOrbit = new StateVector(targetPosition, targetVelocity, _case.Earth, tca, Frames.Frame.ICRF).ToStateVector(start);
        // Minimum-norm corrections of the six initial components (velocity scaled by the horizon), halved while the miss grows
        double scaleV = PropagationTimeArgument.Tt.SecondsBetween(start, tca);
        double previousMiss = double.PositiveInfinity;
        for (int iteration = 0; iteration < 12; iteration++)
        {
            var shot = NewCraft(secondaryOrbit, 2.2).Propagate(window, options with { CovariancePropagation = new CovariancePropagationOptions { Mode = CovariancePropagationMode.StateTransitionOnly } });
            var miss = targetPosition - shot.GetStateVector(tca).Position;
            _output.WriteLine($"shot {iteration}: miss {miss.Magnitude():E3} m");
            if (miss.Magnitude() < 1.0)
                break;
            var phi = shot.GetStateTransitionMatrix(tca);
            var a = Matrix<double>.Build.Dense(3, 6, (i, j) => j < 3 ? phi.Get(i, j) : phi.Get(i, j) * scaleV);
            var y = a.Transpose() * (a * a.Transpose()).Solve(MathNet.Numerics.LinearAlgebra.Vector<double>.Build.Dense(new[] { miss.X, miss.Y, miss.Z }));
            double damping = miss.Magnitude() < previousMiss ? 1.0 : 0.5;
            previousMiss = miss.Magnitude();
            secondaryOrbit = new StateVector(secondaryOrbit.Position + new Vector3(y[0], y[1], y[2]) * damping,
                secondaryOrbit.Velocity + new Vector3(y[3], y[4], y[5]) * (scaleV * damping),
                secondaryOrbit.Observer, secondaryOrbit.Epoch, secondaryOrbit.Frame);
        }

        var protectedStart = ConjunctionCovarianceCase.WithRtnCovariance(protectedOrbit, sigma);
        var secondaryStart = ConjunctionCovarianceCase.WithRtnCovariance(secondaryOrbit, sigma);
        var protectedCraft = NewCraft(protectedStart, 2.2);
        var secondaryCraft = NewCraft(secondaryStart, 2.2);
        // The stored states the analysis reads, every 60 s
        protectedCraft.Propagate(window, options with { OutputStep = TimeSpan.FromSeconds(60.0) });
        secondaryCraft.Propagate(window, options with { OutputStep = TimeSpan.FromSeconds(60.0) });
        var covariance = cdSigma > 0.0
            ? new CovariancePropagationOptions { Mode = CovariancePropagationMode.Covariance, ConsiderParameters = new ConsiderParameters(dragCoefficientSigma: cdSigma) }
            : new CovariancePropagationOptions { Mode = CovariancePropagationMode.Covariance };
        var radii = new[] { 100.0, 300.0, 1000.0 };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var fosters = radii.Select(radius => ConjunctionAssessment.Analyze(protectedCraft, secondaryCraft,
            new Window(tca.AddMinutes(-20.0), tca.AddMinutes(20.0)),
            new ConjunctionAnalysisOptions { SecondaryHardBodyRadiusMeters = radius, ComputeNonlinearityIndex = radius == radii[0], CovariancePropagation = covariance })).ToArray();
        double analysis = watch.Elapsed.TotalSeconds;
        var encounter = fosters[0];
        double nu = System.Math.Max(encounter.EncounterState.ProtectedCovariance.NonlinearityIndex ?? double.NaN,
            encounter.EncounterState.SecondaryCovariance.NonlinearityIndex ?? double.NaN);
        var center = encounter.EncounterState.Epoch;
        _output.WriteLine($"full force {hours} h, P0 × {scale}², σCd {cdSigma}: ν {nu:E3}, miss {encounter.EncounterState.MissDistanceMeters:F1} m, " +
                          $"v_rel {encounter.RelativeSpeedMetersPerSecond:F0} m/s, σ R/T/N {encounter.CollisionRisk.RadialSigmaMeters:F0}/" +
                          $"{encounter.CollisionRisk.InTrackSigmaMeters:F0}/{encounter.CollisionRisk.CrossTrackSigmaMeters:F0} m, flags {encounter.EncounterState.QualityFlags}; analysis {analysis:F1} s");

        // The Monte Carlo of the full force model
        watch.Restart();
        var grid = Enumerable.Range(0, (int)(2.0 * halfGridSeconds / 2.0) + 1).Select(i => center.AddSeconds(-halfGridSeconds + 2.0 * i)).ToArray();
        var protectedGrids = SampleGrids(protectedStart, cdSigma, perSide, Seed, window, options, grid);
        var secondaryGrids = SampleGrids(secondaryStart, cdSigma, perSide, Seed + 1, window, options, grid);
        double propagation = watch.Elapsed.TotalSeconds;
        var distances = new double[perSide, perSide];
        Parallel.For(0, perSide, i =>
        {
            for (int j = 0; j < perSide; j++)
                distances[i, j] = GridMinimum(protectedGrids[i], secondaryGrids[j]);
        });
        int edge = 0;
        for (int i = 0; i < perSide; i++)
            for (int j = 0; j < perSide; j++)
                if (double.IsNaN(distances[i, j])) edge++;
        for (int k = 0; k < radii.Length; k++)
        {
            double radius = fosters[k].CollisionRisk.CombinedHardBodyRadiusMeters;
            var rows = new double[perSide];
            var columns = new double[perSide];
            double hits = 0;
            for (int i = 0; i < perSide; i++)
                for (int j = 0; j < perSide; j++)
                    if (distances[i, j] < radius)
                    {
                        rows[i] += 1.0 / perSide;
                        columns[j] += 1.0 / perSide;
                        hits++;
                    }
            double p = hits / ((double)perSide * perSide);
            double variance = Variance(rows) / perSide + Variance(columns) / perSide;
            double half = 2.576 * System.Math.Sqrt(variance);
            double foster = fosters[k].CollisionRisk.ProbabilityOfCollision!.Value;
            _output.WriteLine($"  HBR {radius:F0} m: Foster {foster:E4}; Monte Carlo {p:E4} ({hits} pair hits of {perSide}², 99 % [{p - half:E4}, {p + half:E4}]); " +
                              $"Foster/MC {foster / p:F3}; {(System.Math.Abs(foster - p) <= half ? "agrees" : "departs")}");
        }

        _output.WriteLine($"  pairs whose minimum is not inside the grid: {edge}; propagations {propagation:F0} s, pairs {watch.Elapsed.TotalSeconds - propagation:F0} s");
        Assert.True(perSide > 0);
    }

    private static Spacecraft NewCraft(StateVector start, double dragCoefficient) =>
        new(NextId(), "PROBE" + _id, 100.0, start, 1000.0, new Clock("probe" + _id, 65536), 2.0, dragCoefficient);

    private static double Variance(double[] x)
    {
        double mean = x.Average();
        return x.Sum(e => (e - mean) * (e - mean)) / (x.Length - 1);
    }

    // perSide samples of the initial state (and Cd), each propagated with the options, read on the grid (x, y, z, vx, vy, vz per epoch)
    private static double[][] SampleGrids(StateVector start, double cdSigma, int perSide, int seed, Window window,
        PropagationOptions options, TimeSystem.Time[] grid)
    {
        var factor = Cholesky(start);
        var random = new Random(seed);
        var states = new StateVector[perSide];
        var cds = new double[perSide];
        var x = new double[6];
        for (int i = 0; i < perSide; i++)
        {
            Sample(start, factor, random, x);
            states[i] = new StateVector(new Vector3(x[0], x[1], x[2]), new Vector3(x[3], x[4], x[5]), start.Observer, start.Epoch, start.Frame);
            cds[i] = 2.2 + cdSigma * Normal.Sample(random, 0.0, 1.0);
        }

        var grids = new double[perSide][];
        Parallel.For(0, perSide, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, i =>
        {
            var solution = NewCraft(states[i], cds[i]).Propagate(window, options);
            var g = new double[6 * grid.Length];
            for (int k = 0; k < grid.Length; k++)
            {
                var s = solution.GetStateVector(grid[k]);
                g[6 * k] = s.Position.X; g[6 * k + 1] = s.Position.Y; g[6 * k + 2] = s.Position.Z;
                g[6 * k + 3] = s.Velocity.X; g[6 * k + 4] = s.Velocity.Y; g[6 * k + 5] = s.Velocity.Z;
            }

            grids[i] = g;
        });
        return grids;
    }

    // The minimum distance of a pair over the grid: the first change of the range rate from negative to positive, the
    // rectilinear closest approach from the grid point before it (within 2 s); NaN when the minimum is at a grid end
    private static double GridMinimum(double[] a, double[] b)
    {
        int count = a.Length / 6;
        double best = double.NaN;
        double previous = RangeRateAt(a, b, 0);
        for (int k = 1; k < count; k++)
        {
            double current = RangeRateAt(a, b, k);
            if (previous < 0.0 && current >= 0.0)
            {
                int o = 6 * (k - 1);
                double rx = b[o] - a[o], ry = b[o + 1] - a[o + 1], rz = b[o + 2] - a[o + 2];
                double vx = b[o + 3] - a[o + 3], vy = b[o + 4] - a[o + 4], vz = b[o + 5] - a[o + 5];
                double vv = vx * vx + vy * vy + vz * vz;
                double tau = System.Math.Clamp(-(rx * vx + ry * vy + rz * vz) / vv, 0.0, 2.0);
                double dx = rx + vx * tau, dy = ry + vy * tau, dz = rz + vz * tau;
                double d = System.Math.Sqrt(dx * dx + dy * dy + dz * dz);
                best = double.IsNaN(best) ? d : System.Math.Min(best, d);
            }

            previous = current;
        }

        return best;
    }

    private static double RangeRateAt(double[] a, double[] b, int k)
    {
        int o = 6 * k;
        return (b[o] - a[o]) * (b[o + 3] - a[o + 3]) + (b[o + 1] - a[o + 1]) * (b[o + 4] - a[o + 4]) +
               (b[o + 2] - a[o + 2]) * (b[o + 5] - a[o + 5]);
    }

    /// <summary>The independent Kepler solution against the library's two-body motion, 72 h: the reference holds.</summary>
    [LongValidationFact]
    public void Kepler_AgainstLibrary()
    {
        var start = ConjunctionCovarianceCase.Start;
        var orbit = ProtectedOrbit(start);
        var epoch = start.AddHours(72.0);
        var expected = orbit.ToStateVector(epoch);
        var x0 = new[] { orbit.Position.X, orbit.Position.Y, orbit.Position.Z, orbit.Velocity.X, orbit.Velocity.Y, orbit.Velocity.Z };
        var x = new double[6];
        Kepler(x0, _case.Earth.GM, PropagationTimeArgument.Tt.SecondsBetween(start, epoch), x);
        double error = (new Vector3(x[0], x[1], x[2]) - expected.Position).Magnitude();
        _output.WriteLine($"Kepler against AtEpoch after 72 h: {error:E3} m");
        Assert.True(error < 1e-3, $"{error:E3}");
    }
}
