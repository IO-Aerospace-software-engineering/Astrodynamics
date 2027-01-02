// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator.Forces;

namespace IO.Astrodynamics.Propagator.Variational;

/// <summary>
/// The propagated covariance from the variational values: P = Φ P0 Φᵀ + Ψc Pp Ψcᵀ + Q (C2), and the extended
/// covariance of the state and the consider parameters, [[P, Ψc Pp], [Pp Ψcᵀ, Pp]] (C4); with an initial
/// state–parameter covariance C0, P = Φ P0 Φᵀ + Φ C0 Ψcᵀ + Ψc C0ᵀ Φᵀ + Ψc Pp Ψcᵀ + Q and the cross block Φ C0 + Ψc Pp.
/// </summary>
/// <remarks>
/// <para>
/// The state deviation is linear in the initial deviation, the consider parameters and the noise:
/// δx(t) = Φ δx0 + Ψ δp + w(t), the three independent, so its covariance is the sum of their covariances through the
/// linear maps, Cov(J x) = J Cov(x) Jᵀ (Tapley, Schutz and Born, <i>Statistical Orbit Determination</i>, 2004,
/// chapter 4). Ψc holds the columns of Ψ of the consider parameters and Pp = diag(σ²) their covariance, the parameters
/// being constant. The extended covariance is that of (δx, δp) = M (δx0, δp) + (w, 0), M = [[Φ, Ψc], [0, I]].
/// </para>
/// <para>
/// The initial deviation and the parameters are independent at the start of a propagation from an initial state
/// (C0 = 0). A propagation that starts from a state already propagated with the same consider parameters, such as an
/// avoidance option from the state at its burn (step 10, E4), starts from the extended covariance
/// [[P0, C0], [C0ᵀ, Pp]] instead, C0 = cov(δx0, δp): the same relation Cov(J x) = J Cov(x) Jᵀ with J = M gives the
/// cross terms Φ C0 Ψcᵀ + Ψc C0ᵀ Φᵀ in P and Φ C0 in the cross block.
/// </para>
/// <para>
/// The density of the air is a consider parameter of its own, on the column of Cd: the drag is proportional to both, so one more
/// relative unit of density moves the state by Cd ψ_Cd. What one sigma of it moves, γ(t) = Φ γ0 + σ Cd ψ_Cd, is the
/// <see cref="AtmosphereError"/> of the propagated states, γ0 that of the initial state: the density is wrong by the same share
/// before and after the start, so C0 = γ0 σ.
/// </para>
/// <para>
/// Each matrix is symmetrized, (P + Pᵀ) / 2. Nothing else is corrected: a published covariance that is not positive
/// semi-definite is a defect, checked by the tests (C6).
/// </para>
/// <para>
/// Thread-safe: its work buffers are those of each call, so the reads of an extended step compute P without the lock of
/// the solution (#970, D4). <see cref="SetInitialCrossCovariance"/> is called before the reads.
/// </para>
/// </remarks>
internal sealed class CovarianceModel
{
    private const int N = VariationalEquations.StateDimension;

    private readonly double[] _initialCovariance;
    private readonly int[] _considerColumns;
    private readonly double[] _considerVariances;

    // What a consider parameter moves, per unit, in its column of Ψ: 1, and Cd for the density on the column of Cd
    private readonly double[] _considerScales;

    // The density of the air: its body (null when nothing is known of its error), its sigma, the part of γ of the initial state
    // (null for none), and its place among the consider parameters (-1 when it is not one)
    private readonly CelestialBody _atmosphereBody;
    private readonly double _densityError;
    private readonly double[] _initialDisplacement;
    private readonly int _density = -1;

    // The initial state–parameter covariance C0, 6 × the number of consider parameters, row-major; null when zero
    private double[] _initialCross;

    /// <summary>
    /// Create the model.
    /// </summary>
    /// <param name="initialCovariance">P0, 6×6 row-major, symmetric and positive semi-definite, in the frame of the
    /// propagation (m², m²/s, m²/s²).</param>
    /// <param name="options">The options of the variational equations: the columns of Ψ and the consider
    /// parameters.</param>
    /// <param name="dragCoefficient">Cd, what the density moves of the column of Cd; read when the density is a consider
    /// parameter.</param>
    /// <param name="initialState">The initial state, for its <see cref="StateVector.AtmosphereError"/>; null for none.</param>
    /// <exception cref="ArgumentException"><paramref name="initialCovariance"/> does not hold 36 values, a consider
    /// parameter has no column in Ψ, or the error of the density of the initial state is that of the air of another body than
    /// that of the drag.</exception>
    internal CovarianceModel(ReadOnlySpan<double> initialCovariance, VariationalOptions options, double dragCoefficient = 1.0,
        StateVector initialState = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (initialCovariance.Length != N * N)
        {
            throw new ArgumentException($"P0 must hold 36 values; it holds {initialCovariance.Length}.",
                nameof(initialCovariance));
        }

        var consider = options.ConsiderParameters?.Parameters ?? ForceParameters.None;
        if ((consider & ~options.Parameters) != 0)
        {
            throw new ArgumentException(
                $"A consider parameter needs its column of Ψ: the parameters are {options.Parameters}, the consider " +
                $"parameters {consider}.", nameof(options));
        }

        _initialCovariance = initialCovariance.ToArray();
        ColumnCount = N + (options.Parameters.HasFlag(ForceParameters.DragCoefficient) ? 1 : 0) +
                      (options.Parameters.HasFlag(ForceParameters.ReflectivityCoefficient) ? 1 : 0);

        // The columns of Ψ: Cd first, then Cr
        var columns = new List<int>();
        var variances = new List<double>();
        int column = N;
        if (options.Parameters.HasFlag(ForceParameters.DragCoefficient))
        {
            if (options.ConsiderParameters?.DragCoefficientSigma is { } sigma)
            {
                columns.Add(column);
                variances.Add(sigma * sigma);
            }

            column++;
        }

        if (options.ConsiderParameters?.ReflectivityCoefficientSigma is { } sigmaCr)
        {
            columns.Add(column);
            variances.Add(sigmaCr * sigmaCr);
        }

        var initialError = initialState?.AtmosphereError;
        _atmosphereBody = initialError?.Body;
        _densityError = initialError?.RelativeDensityError ?? 0.0;
        if (initialError is { IsNone: false })
        {
            _initialDisplacement = initialError.DisplacementOf(initialState);
        }

        if (options.ConsiderParameters?.RelativeDensitySigma is { } sigmaDensity)
        {
            if (_initialDisplacement != null && _atmosphereBody.NaifId != options.AtmosphereBody.NaifId)
            {
                throw new ArgumentException(
                    $"The initial state holds an error of the air of {_atmosphereBody.Name}, and the drag is that of " +
                    $"{options.AtmosphereBody.Name}: a state carries the error of the air of one body.", nameof(options));
            }

            _atmosphereBody = options.AtmosphereBody;
            _density = columns.Count;
            columns.Add(N);
            variances.Add(sigmaDensity * sigmaDensity);
            if (sigmaDensity > 0.0)
            {
                _densityError = sigmaDensity;
            }
        }

        _considerColumns = columns.ToArray();
        _considerVariances = variances.ToArray();
        _considerScales = new double[columns.Count];
        Array.Fill(_considerScales, 1.0);
        if (_density >= 0)
        {
            _considerScales[_density] = dragCoefficient;
            if (_initialDisplacement != null && _considerVariances[_density] > 0.0)
            {
                _initialCross = new double[N * ConsiderCount];
                for (int i = 0; i < N; i++)
                {
                    _initialCross[i * ConsiderCount + _density] = _initialDisplacement[i] * _densityError;
                }
            }
        }
    }

    /// <summary>Whether the error of the density of the air is known, that of the initial state or that of the options.</summary>
    internal bool KnowsAtmosphereError => _atmosphereBody != null;

    /// <summary>
    /// What one sigma of the density of the air moves of the state, γ = Φ γ0 + σ Cd ψ_Cd, 6 values in the frame of the propagation.
    /// </summary>
    /// <param name="y">The cumulative Y = [Φ | Ψ], 6 × (6 + p).</param>
    /// <param name="displacement">γ, 6 values.</param>
    internal void AtmosphereDisplacement(ReadOnlySpan<double> y, Span<double> displacement)
    {
        int n = ColumnCount;
        double sigma = _density >= 0 && _considerVariances[_density] > 0.0 ? _densityError * _considerScales[_density] : 0.0;
        for (int i = 0; i < N; i++)
        {
            double sum = sigma != 0.0 ? sigma * y[i * n + N] : 0.0;
            for (int k = 0; _initialDisplacement != null && k < N; k++)
            {
                sum += y[i * n + k] * _initialDisplacement[k];
            }

            displacement[i] = sum;
        }
    }

    /// <summary>
    /// The error of the density of the air of a state of the propagation, from what it moves
    /// (<see cref="AtmosphereDisplacement"/>).
    /// </summary>
    internal AtmosphereError AtmosphereErrorOf(StateVector state, ReadOnlySpan<double> displacement) => _densityError > 0.0
        ? AtmosphereError.FromDisplacement(_atmosphereBody, _densityError, state, displacement)
        : new AtmosphereError(_atmosphereBody, 0.0, Math.Vector3.Zero, Math.Vector3.Zero);

    /// <summary>Number of columns of Y, 6 + p.</summary>
    internal int ColumnCount { get; }

    /// <summary>
    /// Set the initial state–parameter covariance C0 = cov(δx0, δp), 6 × the number of consider parameters, row-major, the
    /// consider parameters in the order of the extended covariance (Cd, Cr, then the density); in the frame of P0.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="cross"/> does not hold 6 × the number of consider parameters
    /// values, or a value is not finite.</exception>
    internal void SetInitialCrossCovariance(ReadOnlySpan<double> cross)
    {
        if (cross.Length != N * ConsiderCount)
        {
            throw new ArgumentException(
                $"C0 holds {N * ConsiderCount} values (6 × {ConsiderCount} consider parameters); got {cross.Length}.",
                nameof(cross));
        }

        foreach (var value in cross)
        {
            if (!double.IsFinite(value))
            {
                throw new ArgumentException("C0 must hold finite values.", nameof(cross));
            }
        }

        _initialCross = cross.ToArray();
    }

    /// <summary>Number of consider parameters.</summary>
    internal int ConsiderCount => _considerColumns.Length;

    /// <summary>Dimension of the extended covariance, 6 + the number of consider parameters.</summary>
    internal int ExtendedDimension => N + ConsiderCount;

    /// <summary>
    /// P = Φ P0 Φᵀ + Ψc Pp Ψcᵀ + Q, symmetrized.
    /// </summary>
    /// <param name="y">The cumulative Y = [Φ | Ψ], 6 × (6 + p).</param>
    /// <param name="q">The cumulative Q, its 21 upper elements.</param>
    /// <param name="covariance">P, 6×6 row-major.</param>
    internal void Covariance(ReadOnlySpan<double> y, ReadOnlySpan<double> q, Span<double> covariance)
    {
        ValidateLengths(y, q);
        if (covariance.Length != N * N)
        {
            throw new ArgumentException($"P holds 36 values; got {covariance.Length}.", nameof(covariance));
        }

        Span<double> cross = stackalloc double[N * ConsiderCount];
        Compute(y, q, covariance, N, cross);
    }

    /// <summary>
    /// The extended covariance [[P, Ψc Pp], [Pp Ψcᵀ, Pp]], m = 6 + the number of consider parameters.
    /// </summary>
    /// <param name="y">The cumulative Y = [Φ | Ψ], 6 × (6 + p).</param>
    /// <param name="q">The cumulative Q, its 21 upper elements.</param>
    /// <param name="extended">The extended covariance, m×m row-major.</param>
    internal void ExtendedCovariance(ReadOnlySpan<double> y, ReadOnlySpan<double> q, Span<double> extended)
    {
        ValidateLengths(y, q);
        int m = ExtendedDimension;
        if (extended.Length != m * m)
        {
            throw new ArgumentException($"The extended covariance holds {m * m} values; got {extended.Length}.",
                nameof(extended));
        }

        Span<double> cross = stackalloc double[N * ConsiderCount];
        Compute(y, q, extended, m, cross);
        int n = ColumnCount;
        for (int c = 0; c < ConsiderCount; c++)
        {
            int column = _considerColumns[c];
            double variance = _considerVariances[c];
            double scale = _considerScales[c];
            for (int i = 0; i < N; i++)
            {
                // Ψc Pp, and Φ C0 with an initial cross covariance
                double value = y[i * n + column] * scale * variance;
                if (_initialCross != null)
                {
                    value += cross[i * ConsiderCount + c];
                }

                extended[i * m + N + c] = value;
                extended[(N + c) * m + i] = value;
            }

            for (int d = 0; d < ConsiderCount; d++)
            {
                extended[(N + c) * m + N + d] = c == d ? variance : 0.0;
            }
        }
    }

    // P into the upper-left 6×6 block of a matrix of stride m, and Φ C0 into crossWork with an initial cross covariance
    private void Compute(ReadOnlySpan<double> y, ReadOnlySpan<double> q, Span<double> p, int m, Span<double> crossWork)
    {
        int n = ColumnCount;

        // T = Φ P0
        Span<double> t = stackalloc double[N * N];
        for (int i = 0; i < N; i++)
        {
            for (int j = 0; j < N; j++)
            {
                double sum = 0.0;
                for (int k = 0; k < N; k++)
                {
                    sum += y[i * n + k] * _initialCovariance[N * k + j];
                }

                t[N * i + j] = sum;
            }
        }

        // With an initial cross covariance, Φ C0, kept for the cross block of the extended covariance
        if (_initialCross != null)
        {
            for (int i = 0; i < N; i++)
            {
                for (int c = 0; c < ConsiderCount; c++)
                {
                    double sum = 0.0;
                    for (int k = 0; k < N; k++)
                    {
                        sum += y[i * n + k] * _initialCross[k * ConsiderCount + c];
                    }

                    crossWork[i * ConsiderCount + c] = sum;
                }
            }
        }

        // P = T Φᵀ + Σ σ² ψ ψᵀ + Q, on the upper triangle, then mirrored: the symmetrization of the specification
        for (int i = 0; i < N; i++)
        {
            for (int j = i; j < N; j++)
            {
                double sum = 0.0;
                for (int k = 0; k < N; k++)
                {
                    sum += t[N * i + k] * y[j * n + k];
                }

                double symmetric = sum;
                if (j > i)
                {
                    double lower = 0.0;
                    for (int k = 0; k < N; k++)
                    {
                        lower += t[N * j + k] * y[i * n + k];
                    }

                    symmetric = 0.5 * (sum + lower);
                }

                for (int c = 0; c < _considerColumns.Length; c++)
                {
                    int column = _considerColumns[c];
                    double left = y[i * n + column] * _considerScales[c];
                    double right = y[j * n + column] * _considerScales[c];
                    symmetric += _considerVariances[c] * left * right;
                    if (_initialCross != null)
                    {
                        // Φ C0 Ψcᵀ + Ψc C0ᵀ Φᵀ, symmetric by construction
                        symmetric += crossWork[i * ConsiderCount + c] * right + left * crossWork[j * ConsiderCount + c];
                    }
                }

                symmetric += q[VariationalEquations.CovarianceIndex(i, j)];
                p[i * m + j] = symmetric;
                p[j * m + i] = symmetric;
            }
        }
    }

    private void ValidateLengths(ReadOnlySpan<double> y, ReadOnlySpan<double> q)
    {
        if (y.Length != N * ColumnCount)
        {
            throw new ArgumentException($"Y holds {N * ColumnCount} values; got {y.Length}.", nameof(y));
        }

        if (q.Length != VariationalEquations.CovarianceLength)
        {
            throw new ArgumentException($"Q holds {VariationalEquations.CovarianceLength} values; got {q.Length}.",
                nameof(q));
        }
    }
}
