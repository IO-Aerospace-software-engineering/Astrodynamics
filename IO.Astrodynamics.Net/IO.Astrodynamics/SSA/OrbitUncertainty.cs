// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using MathNet.Numerics.LinearAlgebra;

namespace IO.Astrodynamics.Ssa;

/// <summary>
/// The orbit of an object and its uncertainty at the closest approach, in the six numbers where that uncertainty stays
/// Gaussian along the orbit: the equinoctial elements of a closed orbit (<see cref="EquinoctialUncertainty"/>), the state
/// itself on an open one (<see cref="CartesianUncertainty"/>).
/// </summary>
/// <remarks>
/// The covariance is kept as a square root, P = S Sᵀ, which no rounding can make negative. Around the encounter the object
/// moves on its two-body orbit about the center of its state, whatever that center is.
/// </remarks>
internal abstract class OrbitUncertainty
{
    /// <summary>The number of elements, and of the components of a state.</summary>
    internal const int Dimension = 6;

    private protected const double TwoPi = 2.0 * System.Math.PI;

    private protected OrbitUncertainty(double gm, double[] elements, double[] root, double[] common)
    {
        GM = gm;
        Elements = elements;
        Root = root;
        Common = common;
    }

    /// <summary>The gravitational parameter of the center, in m³/s².</summary>
    private protected double GM { get; }

    /// <summary>The elements at the closest approach.</summary>
    internal double[] Elements { get; }

    /// <summary>The square root S of the covariance of the elements, 6 × 6 row-major: that of the errors of this object alone
    /// when it shares one with the other (<see cref="Common"/>).</summary>
    internal double[] Root { get; }

    /// <summary>What one sigma of the error that the two objects share moves of the elements, 6 values; null without
    /// one.</summary>
    /// <remarks>The covariance of the elements is then S Sᵀ + g gᵀ.</remarks>
    internal double[] Common { get; }

    /// <summary>The period of the orbit, or for an open one that of a circular orbit at its distance,
    /// in s: the time that the encounter is read over.</summary>
    internal abstract double Period { get; }

    /// <summary>
    /// The orbit and the uncertainty of a state in an inertial frame; null when its covariance is not one, beyond what the
    /// rounding of its terms explains (<see cref="StateVector.WithRemediatedCovariance"/>).
    /// </summary>
    /// <remarks>
    /// About a center whose gravity is not known, a Lagrange point for instance, the object goes straight on.
    /// </remarks>
    /// <param name="state">The state.</param>
    /// <param name="covariance">Its covariance, 6 × 6, in the frame of the state.</param>
    /// <param name="remediated">Whether the rounding of its terms had made it negative.</param>
    /// <param name="common">What one sigma of the error that the two objects share moves of the state, 6 values in its frame,
    /// counted in <paramref name="covariance"/> too; null without one.</param>
    internal static OrbitUncertainty FromState(StateVector state, in Math.Matrix covariance, out bool remediated, double[] common = null)
    {
        remediated = false;
        if (PropagatorBase.RemediateInitialCovariance(covariance, state, out var clipped, out _) != null)
        {
            return null;
        }

        remediated = clipped is not null;
        double gm = state.Observer is CelestialItem { GM: > 0.0 and < double.PositiveInfinity } center ? center.GM : 0.0;
        return FromCartesian([state.Position.X, state.Position.Y, state.Position.Z], [state.Velocity.X, state.Velocity.Y, state.Velocity.Z],
            clipped ?? covariance, gm, common);
    }

    /// <summary>
    /// The orbit of a state whose uncertainty is not known, as one without any.
    /// </summary>
    internal static OrbitUncertainty FromState(StateVector state) => FromState(state, new Math.Matrix(Dimension, Dimension), out _);

    /// <summary>
    /// The orbit and the uncertainty of a position and a velocity, their covariance positive but for its rounding; null for a
    /// state that has no orbit.
    /// </summary>
    internal static OrbitUncertainty FromCartesian(double[] position, double[] velocity, Math.Matrix covariance, double gm, double[] common = null)
    {
        var root = SquareRoot(covariance, common);
        return (OrbitUncertainty)EquinoctialUncertainty.Of(position, velocity, root, gm, common) ??
               CartesianUncertainty.Of(position, velocity, root, gm, common);
    }

    /// <summary>The same orbit, its sigmas multiplied by a factor.</summary>
    internal OrbitUncertainty Scaled(double factor) => With(Array.ConvertAll(Root, value => value * factor),
        Common is null ? null : Array.ConvertAll(Common, value => value * factor));

    /// <summary>The same orbit without the error that it shares.</summary>
    internal OrbitUncertainty Alone() => With(Root);

    /// <summary>The same orbit with another square root of the covariance of its elements.</summary>
    private protected abstract OrbitUncertainty With(double[] root, double[] common = null);

    /// <summary>Whether elements are those of an orbit of this kind.</summary>
    internal abstract bool IsValid(double[] elements);

    /// <summary>
    /// The state of an orbit some seconds after the closest approach, and its derivatives by the elements.
    /// </summary>
    /// <param name="elements">The elements of the orbit, at the closest approach.</param>
    /// <param name="seconds">The seconds since the closest approach.</param>
    /// <param name="state">The position then the velocity, written.</param>
    /// <param name="derivatives">The derivative of component i by element j at 6 i + j, written.</param>
    internal abstract void Evaluate(double[] elements, double seconds, double[] state, double[] derivatives);

    /// <summary>
    /// The same orbit known but along one line of the orbits: the one that goes through the orbit where the object is at a
    /// given place at a date, its velocity turned with its position from where it is now.
    /// </summary>
    /// <param name="seconds">The date, in seconds since the closest approach.</param>
    /// <param name="place">The position at that date.</param>
    /// <param name="length">The sigma along the line, over the distance from this orbit to that one.</param>
    /// <returns>The orbit, or null when the line leads to no orbit of this kind.</returns>
    internal OrbitUncertainty Towards(double seconds, ReadOnlySpan<double> place, double length)
    {
        var state = new double[Dimension];
        Evaluate(Elements, seconds, state, new double[Dimension * Dimension]);
        double[] from = [state[0], state[1], state[2]], velocity = [state[3], state[4], state[5]], to = [place[0], place[1], place[2]];

        // The rotation from one direction to the other (Rodrigues)
        double scale = 1.0 / (Norm(from) * Norm(to)), cos = Dot(from, to) * scale;
        var axis = Cross(from, to);
        for (int i = 0; i < 3; i++)
        {
            axis[i] *= scale;
        }

        var across = Cross(axis, velocity);
        double along = Dot(axis, velocity) / (1.0 + cos);
        for (int i = 0; i < 3; i++)
        {
            velocity[i] = velocity[i] * cos + across[i] + axis[i] * along;
        }

        var root = new double[Dimension * Dimension];
        if (DifferenceTo(to, velocity, seconds) is not { } difference)
        {
            return null;
        }

        for (int i = 0; i < Dimension; i++)
        {
            root[Dimension * i] = length * difference[i];
        }

        return Array.TrueForAll(root, double.IsFinite) ? With(root) : null;
    }

    /// <summary>
    /// What the elements of the orbit through a state at a date have more than those of this orbit; null when that orbit is
    /// of another kind.
    /// </summary>
    private protected abstract double[] DifferenceTo(double[] position, double[] velocity, double seconds);

    /// <summary>
    /// S = D V √Λ of a covariance D (V Λ Vᵀ) D, D its sigmas: the correlations, free of units, are decomposed. With an error that
    /// two objects share, g for one sigma, that of the covariance without it, P − g gᵀ, in the units of P: what rounding leaves
    /// under zero is taken as zero.
    /// </summary>
    internal static double[] SquareRoot(Math.Matrix covariance, double[] common = null)
    {
        var sigmas = new double[Dimension];
        for (int i = 0; i < Dimension; i++)
        {
            sigmas[i] = System.Math.Sqrt(covariance.Get(i, i));
        }

        var correlation = Matrix<double>.Build.Dense(Dimension, Dimension, (i, j) => i == j ? 1.0
            : sigmas[i] > 0.0 && sigmas[j] > 0.0 ? 0.5 * (covariance.Get(i, j) + covariance.Get(j, i)) / sigmas[i] / sigmas[j] : 0.0);
        if (common is not null)
        {
            var shared = Vector<double>.Build.Dense(Dimension, i => sigmas[i] > 0.0 ? common[i] / sigmas[i] : 0.0);
            correlation -= shared.OuterProduct(shared);
        }

        var decomposition = correlation.Evd(Symmetricity.Symmetric);
        var root = new double[Dimension * Dimension];
        for (int i = 0; i < Dimension; i++)
        {
            for (int j = 0; j < Dimension; j++)
            {
                root[Dimension * i + j] = sigmas[i] * decomposition.EigenVectors[i, j] *
                                          System.Math.Sqrt(System.Math.Max(decomposition.EigenValues[j].Real, 0.0));
            }
        }

        return root;
    }

    private protected static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
    private protected static double Norm(double[] a) => System.Math.Sqrt(Dot(a, a));

    private protected static double[] Cross(double[] a, double[] b) =>
        [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
}
