// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;

namespace IO.Astrodynamics.Ssa;

/// <summary>
/// The uncertainty of two objects at one date, and the error of the density of the air that they share.
/// </summary>
/// <remarks>
/// With g1 and g2 what one sigma of the density moves of each object, the covariance of their relative state is
/// P = P1 + P2 − g1 g2ᵀ − g2 g1ᵀ. It is formed as (P1 − g1 g1ᵀ) + (P2 − g2 g2ᵀ) + (g2 − g1)(g2 − g1)ᵀ, three parts that are each
/// positive, whatever the rounding.
/// </remarks>
internal sealed class PairUncertainty
{
    private const int N = OrbitUncertainty.Dimension;

    /// <summary>
    /// The uncertainty of two states in one inertial frame, about one body.
    /// </summary>
    /// <param name="state1">The state of object 1.</param>
    /// <param name="covariance1">Its covariance, null when it is unknown; that of the state is not read.</param>
    /// <param name="atmosphere1">The part of it that comes from the density of the air, null when it is not known.</param>
    /// <param name="state2">The state of object 2.</param>
    /// <param name="covariance2">Its covariance, null when it is unknown.</param>
    /// <param name="atmosphere2">The part of it that comes from the density of the air.</param>
    internal PairUncertainty(StateVector state1, in Matrix? covariance1, AtmosphereError atmosphere1, StateVector state2, in Matrix? covariance2,
        AtmosphereError atmosphere2)
    {
        (State1, Covariance1, State2, Covariance2) = (state1, covariance1, state2, covariance2);
        Atmosphere = Treatment(covariance1.HasValue ? atmosphere1 : null, covariance2.HasValue ? atmosphere2 : null);
        if (Atmosphere == CommonAtmosphereError.Counted)
        {
            Shared1 = covariance1.HasValue ? atmosphere1.DisplacementOf(state1) : null;
            Shared2 = covariance2.HasValue ? atmosphere2.DisplacementOf(state2) : null;
        }
    }

    /// <summary>
    /// The uncertainty of two states that carry their own.
    /// </summary>
    internal PairUncertainty(StateVector state1, StateVector state2)
        : this(state1, state1.Covariance, state1.AtmosphereError, state2, state2.Covariance, state2.AtmosphereError)
    {
    }

    internal StateVector State1 { get; }

    internal Matrix? Covariance1 { get; }

    internal StateVector State2 { get; }

    internal Matrix? Covariance2 { get; }

    /// <summary>What is done of the error of the density of the air.</summary>
    internal CommonAtmosphereError Atmosphere { get; }

    /// <summary>What one sigma of the density moves of object 1, 6 values; null unless it is counted.</summary>
    internal double[] Shared1 { get; }

    /// <summary>The same for object 2.</summary>
    internal double[] Shared2 { get; }

    /// <summary>
    /// The covariance of the relative state; that of the object known when one alone is, without what the density of the air moves
    /// when it is counted; zero without any.
    /// </summary>
    internal Matrix Combined()
    {
        if (Atmosphere != CommonAtmosphereError.Counted)
        {
            return (Covariance1, Covariance2) switch
            {
                ({ } first, { } second) => first + second,
                ({ } first, null) => first,
                (null, { } second) => new Matrix(N, N) + second,
                _ => new Matrix(N, N)
            };
        }

        var sum = new double[N * N];
        Add(sum, Covariance1, Shared1);
        Add(sum, Covariance2, Shared2);
        if (Shared1 is not null && Shared2 is not null)
        {
            for (int i = 0; i < N; i++)
            {
                for (int j = 0; j < N; j++)
                {
                    sum[N * i + j] += (Shared2[i] - Shared1[i]) * (Shared2[j] - Shared1[j]);
                }
            }
        }

        return new Matrix(N, N, sum);
    }

    // The covariance of an object without what the density of the air moves of it
    private static void Add(double[] sum, in Matrix? covariance, double[] shared)
    {
        if (covariance is not { } known)
        {
            return;
        }

        var root = OrbitUncertainty.SquareRoot(known, shared);
        for (int i = 0; i < N; i++)
        {
            for (int j = 0; j < N; j++)
            {
                for (int k = 0; k < N; k++)
                {
                    sum[N * i + j] += root[N * i + k] * root[N * j + k];
                }
            }
        }
    }

    // An object known to share nothing settles the question, whatever is known of the other
    private CommonAtmosphereError Treatment(AtmosphereError atmosphere1, AtmosphereError atmosphere2)
    {
        if (atmosphere1 is { IsNone: true } || atmosphere2 is { IsNone: true })
        {
            return CommonAtmosphereError.None;
        }

        bool single = Covariance1.HasValue ^ Covariance2.HasValue;
        if (atmosphere1 is null || atmosphere2 is null)
        {
            return single && (atmosphere1 ?? atmosphere2) is not null ? CommonAtmosphereError.Counted : CommonAtmosphereError.NotKnown;
        }

        return atmosphere1.Body.NaifId == atmosphere2.Body.NaifId ? CommonAtmosphereError.Counted : CommonAtmosphereError.None;
    }
}
