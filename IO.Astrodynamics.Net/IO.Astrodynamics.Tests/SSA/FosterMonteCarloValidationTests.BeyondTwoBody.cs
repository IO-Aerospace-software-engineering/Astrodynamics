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
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.SSA;

/// <summary>
/// Foster against a Monte Carlo of the probability beyond the two-body crossing encounters (#403, design PR #906,
/// decided by S. Guillet, 2026-12-04): slow encounters, the sagitta of the along-track spread, drag and the geopotential.
/// </summary>
/// <remarks>
/// <para>
/// Two-body Monte Carlo: pairs of initial states drawn from the two initial covariances (fixed seed), each propagated
/// exactly by the universal-variable Kepler solution of this file (Vallado, <i>Fundamentals of Astrodynamics and
/// Applications</i>, 4th ed., algorithm 8, confirmed by S. Guillet, 2026-12-05; independent of the library, checked against
/// <see cref="OrbitalParameters.OrbitalParameters.AtEpoch"/> by <see cref="Kepler_AgainstLibrary"/>), over the TT seconds
/// from the start (#501); a hit when the pair's minimum distance over the analysis window is below the combined radius,
/// the range rate sampled every 20 s over the window (slow encounters) or refined from the TCA alone (fast ones), each
/// change from negative to positive refined by Newton.
/// </para>
/// <para>
/// Full-force Monte Carlo: initial states (and Cd) drawn per object, each propagated by the library with the force model
/// of the analysis (independent of its linearisation, not of its force model), every pair of a protected and a
/// secondary sample counted (a two-sample U-statistic, its 99 % interval from its Hoeffding variance).
/// </para>
/// <para>
/// The assertion, the operational band of #403 (C3, decided by S. Guillet, 2026-12-04): |Foster/MC − 1| ≤ 10 % wherever
/// <see cref="EncounterQualityFlags.LowRelativeVelocityEncounter"/> is not raised, and a departure beyond the band
/// established at 99 % (the whole interval of Foster/MC outside [0.9, 1.1]) raised. The slow rows of θ between 2.6 and
/// 16.6 (1.5 and 2 m/s) are flagged by the default threshold; they record where Foster stands there, to place it.
/// </para>
/// </remarks>
public partial class FosterMonteCarloValidationTests
{
    private const int BeyondSeed = 20261204;
    private const double Band = 0.10;

    /// <summary>
    /// Slow encounters (#403): the secondary passes 200 m from the protected object (120 m radial, 160 m normal) at the
    /// TCA, drift-free relative to it (its inertial velocity the protected one − n x0 T̂, Clohessy–Wiltshire) plus a
    /// relative velocity of <paramref name="relativeSpeed"/> m/s along N or R, the position and velocity sigmas of P0
    /// (100 m, 0.1 m/s) scaled apart, the analysis and Monte Carlo windows ±45 min, wider than the encounter.
    /// </summary>
    [LongValidationTheory]
    [InlineData(1.0, 1.0, 'N', 3.0, 3_000_000)]
    [InlineData(10.0, 1.0, 'N', 3.0, 3_000_000)]
    [InlineData(1.0, 10.0, 'N', 3.0, 3_000_000)]
    [InlineData(10.0, 10.0, 'N', 3.0, 3_000_000)]
    [InlineData(1.0, 1.0, 'N', 2.0, 3_000_000)]
    [InlineData(1.0, 1.0, 'N', 1.5, 3_000_000)]
    [InlineData(1.0, 1.0, 'N', 0.3, 3_000_000)]
    [InlineData(1.0, 1.0, 'R', 3.0, 3_000_000)]
    [InlineData(10.0, 10.0, 'R', 3.0, 3_000_000)]
    public void Foster_SlowEncounter_AgainstMonteCarlo(double positionScale, double velocityScale, char direction,
        double relativeSpeed, int samples)
    {
        var start = ConjunctionCovarianceCase.Start;
        var tca = start.AddHours(24.0);
        var protectedOrbit = BeyondProtectedOrbit(start);
        var p = protectedOrbit.ToStateVector(tca);
        var (r, t, n) = Rtn(p);
        double angularRate = p.Velocity.Magnitude() / p.Position.Magnitude();
        var axis = direction == 'R' ? r : n;
        var secondaryAtTca = new StateVector(p.Position + r * 120.0 + n * 160.0,
            p.Velocity - t * (angularRate * 120.0) + axis * relativeSpeed, p.Observer, tca, p.Frame);
        var sigma = Sigma(positionScale, velocityScale);
        RunTwoBody($"slow pos×{positionScale} vel×{velocityScale} {direction} {relativeSpeed} m/s", protectedOrbit,
            secondaryAtTca.ToStateVector(start), sigma, sigma, tca, 500.0, samples, TimeSpan.FromMinutes(45.0), true);
    }

    /// <summary>
    /// The sagitta of the along-track spread (#403): the secondary crosses at 70° the protected orbit at the point that
    /// lies <paramref name="k"/> in-track sigmas of the protected object ahead of it, 120 m above it, at the epoch the
    /// protected object would be there with no offset, below the tangent of the linear spread by s²/2r.
    /// </summary>
    [LongValidationTheory]
    [InlineData(24.0, 1.0, 1.0, 1.0, 500.0, 1_000_000)]
    [InlineData(72.0, 1.0, 1.0, 1.0, 500.0, 1_000_000)]
    [InlineData(72.0, 1.0, 0.01, 1.0, 2000.0, 2_000_000)]
    [InlineData(72.0, 10.0, 0.01, 0.25, 5000.0, 2_000_000)]
    [InlineData(72.0, 10.0, 0.01, 0.5, 5000.0, 2_000_000)]
    [InlineData(72.0, 10.0, 0.01, 1.0, 5000.0, 4_000_000)]
    public void Foster_AlongTrackSagitta_AgainstMonteCarlo(double hours, double scale, double secondaryScale, double k,
        double radius, int samples)
    {
        var start = ConjunctionCovarianceCase.Start;
        var tca = start.AddHours(hours);
        var protectedOrbit = BeyondProtectedOrbit(start);
        var sigma = Sigma(scale, scale);
        // The in-track sigma of the protected object at the TCA, from its linear covariance propagated in RK7(8)
        var craft = ConjunctionCovarianceCase.NewSpacecraft(NextBeyondId(), ConjunctionCovarianceCase.WithRtnCovariance(protectedOrbit, sigma));
        var solution = craft.Propagate(new Window(start, tca.AddHours(1.0)),
            TwoBodyOptions(new CovariancePropagationOptions { Mode = CovariancePropagationMode.Covariance }));
        var nominal = protectedOrbit.ToStateVector(tca);
        var (_, tHat, _) = Rtn(nominal);
        double s = k * System.Math.Sqrt(Quadratic(solution.GetCovariance(tca), tHat));
        // The point of the protected orbit s ahead, reached at tca + s/v; the secondary is there at tca
        var point = protectedOrbit.ToStateVector(tca.AddSeconds(s / nominal.Velocity.Magnitude()));
        var (rP, _, _) = Rtn(point);
        double angle = 70.0 * IO.Astrodynamics.Constants.Deg2Rad;
        var v = point.Velocity;
        var velocity = v * System.Math.Cos(angle) + rP.Cross(v) * System.Math.Sin(angle) + rP * rP.Dot(v) * (1.0 - System.Math.Cos(angle));
        var secondaryAtTca = new StateVector(point.Position + rP * 120.0, velocity, point.Observer, tca, point.Frame);
        _output.WriteLine($"in-track offset {s:F0} m, sagitta s²/2r {s * s / (2.0 * nominal.Position.Magnitude()):F1} m");
        RunTwoBody($"sagitta k {k}, {hours} h, P0 × {scale}² (secondary × {secondaryScale}²)", protectedOrbit,
            secondaryAtTca.ToStateVector(start), sigma, Sigma(secondaryScale, secondaryScale), tca, radius, samples,
            TimeSpan.FromMinutes(20.0), false);
    }

    // The analysis and the two-body Monte Carlo of one pair; the band asserted
    private void RunTwoBody(string name, StateVector protectedOrbit, StateVector secondaryOrbit, double[] protectedSigma,
        double[] secondarySigma, TimeSystem.Time tca, double radius, int samples, TimeSpan halfWindow, bool slow)
    {
        var start = ConjunctionCovarianceCase.Start;
        var protectedStart = ConjunctionCovarianceCase.WithRtnCovariance(protectedOrbit, protectedSigma);
        var secondaryStart = ConjunctionCovarianceCase.WithRtnCovariance(secondaryOrbit, secondarySigma);
        var protectedCraft = ConjunctionCovarianceCase.NewSpacecraft(NextBeyondId(), protectedStart);
        var secondaryCraft = ConjunctionCovarianceCase.NewSpacecraft(NextBeyondId(), secondaryStart);
        var window = new Window(start, tca.Add(halfWindow).AddHours(1.0));
        foreach (var craft in new[] { protectedCraft, secondaryCraft })
        {
            craft.Propagate(window, TwoBodyOptions(CovariancePropagationOptions.None));
        }

        var analysisWindow = new Window(tca - halfWindow, tca + halfWindow);
        var encounter = ConjunctionAssessment.Analyze(protectedCraft, secondaryCraft, analysisWindow,
            new ConjunctionAnalysisOptions { SecondaryHardBodyRadiusMeters = radius, ComputeNonlinearityIndex = true });
        double foster = encounter.CollisionRisk.ProbabilityOfCollision!.Value;
        double mu = _case.Earth.GM;
        long hits = MinimumDistanceHits(protectedStart, secondaryStart, mu,
            PropagationTimeArgument.Tt.SecondsBetween(start, encounter.EncounterState.Epoch),
            PropagationTimeArgument.Tt.SecondsBetween(start, analysisWindow.StartDate),
            PropagationTimeArgument.Tt.SecondsBetween(start, analysisWindow.EndDate),
            encounter.CollisionRisk.CombinedHardBodyRadiusMeters, samples, slow);
        var (low, high) = ClopperPearson(hits, samples, 0.01);
        AssertBand(name, encounter, foster, (double)hits / samples, low, high, $"{hits} hits of {samples}");
    }

    // A departure beyond the band established at 99 % is flagged; written with ν, θ and the flags
    private void AssertBand(string name, EncounterCase encounter, double foster, double monteCarlo, double low, double high,
        string count)
    {
        var state = encounter.EncounterState;
        double nu = System.Math.Max(state.ProtectedCovariance.NonlinearityIndex ?? 0.0, state.SecondaryCovariance.NonlinearityIndex ?? 0.0);
        double arc = ConjunctionAssessment.EncounterArc(encounter.ProtectedState, state.RelativeState.RelativeVelocityRtn,
            state.CombinedCovarianceRtn, encounter.CollisionRisk.CombinedHardBodyRadiusMeters);
        bool flagged = state.QualityFlags.HasFlag(EncounterQualityFlags.LowRelativeVelocityEncounter);
        bool beyond = foster / low < 1.0 - Band || foster / high > 1.0 + Band;
        _output.WriteLine($"{name}: ν {nu:E2}, θ {arc:G3}, v_rel {encounter.RelativeSpeedMetersPerSecond:F3} m/s; Foster {foster:E4}, " +
                          $"Monte Carlo {monteCarlo:E4} ({count}, 99 % [{low:E4}, {high:E4}]); Foster/MC {foster / monteCarlo:F3} " +
                          $"([{foster / high:F3}, {foster / low:F3}]); flags {state.QualityFlags}");
        Assert.True(low > 0.0, "no hit: the row resolves nothing");
        // C3 of #403: wherever the flag is not raised, |Foster/MC − 1| ≤ 10 %; and a departure beyond the band
        // established at 99 % is flagged
        if (!flagged)
        {
            Assert.True(System.Math.Abs(foster / monteCarlo - 1.0) <= Band, $"{name}: Foster/MC {foster / monteCarlo:F3} unflagged, beyond the 10 % band");
        }

        Assert.True(!beyond || flagged, $"{name}: Foster/MC [{foster / high:F3}, {foster / low:F3}] beyond the 10 % band, unflagged");
    }

    /// <summary>
    /// Drag and the geopotential (#403): two objects at 400 km (A/m 0.02 m²/kg, Cd 2.2), EGM2008 8×8 and NRLMSISE-00,
    /// crossing at 70° after 72 h, 200 m apart (120 m radial, 160 m normal) at the TCA of the full force model (the
    /// secondary's initial state shot through its state transition matrix). Foster with the covariance propagated, Cd
    /// considered with σ <paramref name="cdSigma"/> when not 0 (and drawn by the Monte Carlo); the Monte Carlo of the same
    /// force model, <paramref name="perSide"/> samples per object, every pair counted, the states read every 2 s over
    /// ±<paramref name="halfGridSeconds"/> s of the TCA, the motion rectilinear over those 2 s.
    /// </summary>
    [LongValidationTheory]
    [InlineData(0.0, 1500, 300.0)]
    [InlineData(0.22, 1500, 600.0)]
    public void Foster_DragAndGeopotential_AgainstMonteCarlo(double cdSigma, int perSide, double halfGridSeconds)
    {
        var start = ConjunctionCovarianceCase.Start;
        var tca = start.AddHours(72.0);
        var sigma = Sigma(1.0, 1.0);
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
        var secondaryOrbit = ShootSecondary(new StateVector(targetPosition, targetVelocity, _case.Earth, tca, Frames.Frame.ICRF)
            .ToStateVector(start), targetPosition, tca, window, options);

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
        var radii = new[] { 300.0, 1000.0 };
        var encounters = radii.Select(radius => ConjunctionAssessment.Analyze(protectedCraft, secondaryCraft,
            new Window(tca.AddMinutes(-20.0), tca.AddMinutes(20.0)),
            new ConjunctionAnalysisOptions { SecondaryHardBodyRadiusMeters = radius, ComputeNonlinearityIndex = radius == radii[0], CovariancePropagation = covariance })).ToArray();

        var center = encounters[0].EncounterState.Epoch;
        var grid = Enumerable.Range(0, (int)(halfGridSeconds) + 1).Select(i => center.AddSeconds(-halfGridSeconds + 2.0 * i)).ToArray();
        var protectedGrids = SampleGrids(protectedStart, cdSigma, perSide, BeyondSeed, window, options, grid);
        var secondaryGrids = SampleGrids(secondaryStart, cdSigma, perSide, BeyondSeed + 1, window, options, grid);
        var distances = new double[perSide, perSide];
        Parallel.For(0, perSide, i =>
        {
            for (int j = 0; j < perSide; j++)
                distances[i, j] = GridMinimum(protectedGrids[i], secondaryGrids[j]);
        });
        int outside = 0;
        foreach (double d in distances)
            if (double.IsNaN(d)) outside++;
        _output.WriteLine($"drag, σCd {cdSigma}: pairs whose minimum is not inside the grid {outside}");
        Assert.Equal(0, outside);
        for (int k = 0; k < radii.Length; k++)
        {
            double radius = encounters[k].CollisionRisk.CombinedHardBodyRadiusMeters;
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
            double probability = hits / ((double)perSide * perSide);
            double half = 2.576 * System.Math.Sqrt(Variance(rows) / perSide + Variance(columns) / perSide);
            AssertBand($"drag σCd {cdSigma} HBR {radius:F0} m", encounters[k], encounters[k].CollisionRisk.ProbabilityOfCollision!.Value,
                probability, probability - half, probability + half, $"{hits} pair hits of {perSide}²");
        }
    }

    // The secondary's initial state corrected until its full-force position at the TCA is the target: minimum-norm
    // corrections of the six components through the state transition matrix (velocity scaled by the horizon), halved
    // while the miss grows
    private StateVector ShootSecondary(StateVector guess, Vector3 targetPosition, TimeSystem.Time tca, Window window,
        PropagationOptions options)
    {
        double scaleV = PropagationTimeArgument.Tt.SecondsBetween(guess.Epoch, tca);
        double previousMiss = double.PositiveInfinity;
        for (int iteration = 0; iteration < 12; iteration++)
        {
            var shot = NewCraft(guess, 2.2).Propagate(window, options with { CovariancePropagation = new CovariancePropagationOptions { Mode = CovariancePropagationMode.StateTransitionOnly } });
            var miss = targetPosition - shot.GetStateVector(tca).Position;
            if (miss.Magnitude() < 1.0)
                return guess;
            var phi = shot.GetStateTransitionMatrix(tca);
            var a = Matrix<double>.Build.Dense(3, 6, (i, j) => j < 3 ? phi.Get(i, j) : phi.Get(i, j) * scaleV);
            var y = a.Transpose() * (a * a.Transpose()).Solve(MathNet.Numerics.LinearAlgebra.Vector<double>.Build.Dense(new[] { miss.X, miss.Y, miss.Z }));
            double damping = miss.Magnitude() < previousMiss ? 1.0 : 0.5;
            previousMiss = miss.Magnitude();
            guess = new StateVector(guess.Position + new Vector3(y[0], y[1], y[2]) * damping,
                guess.Velocity + new Vector3(y[3], y[4], y[5]) * (scaleV * damping), guess.Observer, guess.Epoch, guess.Frame);
        }

        throw new InvalidOperationException("The shooting of the secondary did not converge.");
    }

    private static PropagationOptions TwoBodyOptions(CovariancePropagationOptions covariance) => new()
    {
        Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 },
        OutputStep = TimeSpan.FromSeconds(600.0),
        ThirdBodies = Array.Empty<CelestialItem>(),
        CovariancePropagation = covariance
    };

    private StateVector BeyondProtectedOrbit(TimeSystem.Time start) => new KeplerianElements(7078137.0, 0.001,
        98.2 * IO.Astrodynamics.Constants.Deg2Rad, 0.4, 1.1, 0.3, _case.Earth, start, Frames.Frame.ICRF).ToStateVector();

    private static double[] Sigma(double positionScale, double velocityScale) => new[]
    {
        100.0 * positionScale, 100.0 * positionScale, 100.0 * positionScale,
        0.1 * velocityScale, 0.1 * velocityScale, 0.1 * velocityScale
    };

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

    private static int _beyondId = -7400;
    private static int NextBeyondId() => System.Threading.Interlocked.Decrement(ref _beyondId);

    // --- Two-body Monte Carlo ---

    private static long MinimumDistanceHits(StateVector protectedStart, StateVector secondaryStart, double mu, double toTca,
        double from, double to, double radius, int samples, bool slow)
    {
        var protectedFactor = Cholesky(protectedStart);
        var secondaryFactor = Cholesky(secondaryStart);
        const int chunks = 100;
        long total = 0;
        Parallel.For(0, chunks, chunk =>
        {
            var random = new Random(BeyondSeed + chunk);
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

    private static Spacecraft NewCraft(StateVector start, double dragCoefficient) =>
        new(NextBeyondId(), "FOSTERMC" + _beyondId, 100.0, start, 1000.0, new Clock("fostermc" + _beyondId, 65536), 2.0, dragCoefficient);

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
        var orbit = BeyondProtectedOrbit(start);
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
