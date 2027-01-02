// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.Propagator.Variational;
using MathNet.Numerics.LinearAlgebra;

namespace IO.Astrodynamics.OrbitalParameters;

/// <summary>
/// The part of the uncertainty of a state that comes from the density of the air: how well that density is known, and what it
/// moves of the state.
/// </summary>
/// <remarks>
/// <para>
/// Two objects that fly in one atmosphere are wrong together: an air denser than forecast slows both down. Their covariances alone
/// say nothing of it, and a sum of the two counts that error as if each had its own. A state that carries this part
/// (<see cref="StateVector.WithAtmosphereError"/>) lets the collision probability count it once
/// (<see cref="Ssa.CollisionProbability.Of"/>): up or down, by what the encounter is.
/// </para>
/// <para>
/// The covariance of the state holds this part already. It is a statement about it, not one more uncertainty: with σ the relative
/// error of the density and g = σ (G ; H) the displacement of the position and of the velocity that it makes, the covariance is
/// that of the other errors plus g gᵀ.
/// </para>
/// <para>
/// The displacements are along the RTN axes of the state, those of its inertial velocity whatever its frame
/// (<see cref="StateVector.CreateRtnRotation"/>), as in the messages of the services: a change of frame does not change them.
/// </para>
/// <para>
/// The method is that of S. Casali, D. Hall, D. Snow, M. Hejduk, L. Johnson, B. Skrehart, L. Baars, <i>Effect of cross-correlation
/// of orbital error on probability of collision determination</i>, AAS 18-272, 2018, as the NASA conjunction assessment
/// handbook gives it (volume 2, appendix N, equation N-10).
/// </para>
/// </remarks>
public sealed record AtmosphereError
{
    private const int N = 6;

    /// <summary>
    /// The error of the density of the air of a body, and what it moves of a state.
    /// </summary>
    /// <param name="body">The body whose air it is.</param>
    /// <param name="relativeDensityError">The relative error of the density, one sigma: 0.2 for 20 %. Zero when the air moves
    /// nothing, as on a high orbit, which is not the same as not knowing (a state without an <see cref="AtmosphereError"/>).</param>
    /// <param name="positionSensitivityRtn">The displacement of the position, in m along the RTN axes of the state, for a relative
    /// change of the density of 1.</param>
    /// <param name="velocitySensitivityRtn">That of the velocity, in m/s along the same axes.</param>
    /// <exception cref="ArgumentNullException"><paramref name="body"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The relative error is negative or not finite.</exception>
    /// <exception cref="ArgumentException">A sensitivity is not finite.</exception>
    public AtmosphereError(CelestialBody body, double relativeDensityError, in Vector3 positionSensitivityRtn, in Vector3 velocitySensitivityRtn)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (!(relativeDensityError >= 0.0 && double.IsFinite(relativeDensityError)))
        {
            throw new ArgumentOutOfRangeException(nameof(relativeDensityError), relativeDensityError,
                "The relative error of the density must be finite and not negative.");
        }

        Body = body;
        RelativeDensityError = relativeDensityError;
        PositionSensitivityRtn = Finite(positionSensitivityRtn, nameof(positionSensitivityRtn));
        VelocitySensitivityRtn = Finite(velocitySensitivityRtn, nameof(velocitySensitivityRtn));
    }

    /// <summary>The body whose air it is. Two objects share an error of the air of one body only.</summary>
    public CelestialBody Body { get; }

    /// <summary>The relative error of the density of the air, one sigma.</summary>
    public double RelativeDensityError { get; }

    /// <summary>The displacement of the position for a relative change of the density of 1, in m along the RTN axes of the
    /// state.</summary>
    public Vector3 PositionSensitivityRtn { get; }

    /// <summary>The displacement of the velocity for a relative change of the density of 1, in m/s along the RTN axes of the
    /// state.</summary>
    public Vector3 VelocitySensitivityRtn { get; }

    /// <summary>Whether the air moves nothing of the state: an error known to be none.</summary>
    public bool IsNone => RelativeDensityError == 0.0 || PositionSensitivityRtn == Vector3.Zero && VelocitySensitivityRtn == Vector3.Zero;

    /// <summary>What one sigma of the density moves of a state in an inertial frame, along the axes of its frame: 3 values in m,
    /// 3 in m/s.</summary>
    internal double[] DisplacementOf(StateVector state)
    {
        var position = state.FromRtn(PositionSensitivityRtn) * RelativeDensityError;
        var velocity = state.FromRtn(VelocitySensitivityRtn) * RelativeDensityError;
        return [position.X, position.Y, position.Z, velocity.X, velocity.Y, velocity.Z];
    }

    /// <summary>
    /// The error that moves a state in an inertial frame by <paramref name="displacement"/>, 6 values along the axes of its
    /// frame, for one sigma of the density, <paramref name="relativeDensityError"/>, above 0.
    /// </summary>
    internal static AtmosphereError FromDisplacement(CelestialBody body, double relativeDensityError, StateVector state,
        ReadOnlySpan<double> displacement)
    {
        double scale = 1.0 / relativeDensityError;
        return new AtmosphereError(body, relativeDensityError,
            state.ToRtn(new Vector3(displacement[0], displacement[1], displacement[2]) * scale),
            state.ToRtn(new Vector3(displacement[3], displacement[4], displacement[5]) * scale));
    }

    /// <summary>The same displacements, of <paramref name="state"/>, along the RTN axes of another state of the same date and frame:
    /// after a change of velocity, or about another observer.</summary>
    internal AtmosphereError Along(StateVector state, StateVector other) =>
        IsNone ? this : FromDisplacement(Body, RelativeDensityError, other, DisplacementOf(state));

    /// <summary>The same displacements for a state whose position and velocity are the opposite ones: its R and T axes turn
    /// round, not its N axis, and the displacements turn round with the state.</summary>
    internal AtmosphereError Opposite() => new(Body, RelativeDensityError,
        new Vector3(PositionSensitivityRtn.X, PositionSensitivityRtn.Y, -PositionSensitivityRtn.Z),
        new Vector3(VelocitySensitivityRtn.X, VelocitySensitivityRtn.Y, -VelocitySensitivityRtn.Z));

    /// <summary>
    /// Why this error cannot be a part of a covariance: the other errors would have a negative variance, beyond what the rounding of
    /// its terms explains, the bound of <see cref="StateVector.WithRemediatedCovariance"/>; null when it can.
    /// </summary>
    /// <param name="covarianceRtn">The covariance of the state, 6 × 6, along its RTN axes.</param>
    internal string? RefusalFor(in Math.Matrix covarianceRtn) =>
        RefusalFor(covarianceRtn, RelativeDensityError, PositionSensitivityRtn, VelocitySensitivityRtn);

    /// <summary>The same for the values of a message.</summary>
    internal static string? RefusalFor(in Math.Matrix covarianceRtn, double relativeDensityError, in Vector3 positionSensitivityRtn,
        in Vector3 velocitySensitivityRtn)
    {
        double[] moved =
        [
            positionSensitivityRtn.X, positionSensitivityRtn.Y, positionSensitivityRtn.Z, velocitySensitivityRtn.X,
            velocitySensitivityRtn.Y, velocitySensitivityRtn.Z
        ];
        var sigmas = new double[N];
        for (int i = 0; i < N; i++)
        {
            sigmas[i] = System.Math.Sqrt(covarianceRtn.Get(i, i));
            moved[i] *= relativeDensityError;
            if (!(sigmas[i] > 0.0) && moved[i] != 0.0)
            {
                return $"the density of the air moves the state by {Component(i)} = {moved[i]:G4}, which the covariance says is known exactly";
            }
        }

        var matrix = covarianceRtn;
        var others = Matrix<double>.Build.Dense(N, N, (i, j) => sigmas[i] > 0.0 && sigmas[j] > 0.0
            ? (0.5 * (matrix.Get(i, j) + matrix.Get(j, i)) - moved[i] * moved[j]) / sigmas[i] / sigmas[j]
            : 0.0);
        double smallest = others.Evd(Symmetricity.Symmetric).EigenValues[0].Real;
        return smallest >= -CovarianceChecks.RemediationDepthBound * N
            ? null
            : "the density of the air moves the state by more than its covariance holds: what is left for the other errors is " +
              $"negative by {-smallest:G3} of the variances, where the rounding of a message explains {CovarianceChecks.RemediationDepthBound * N:G1}";
    }

    private static string Component(int i) => i switch { 0 => "R", 1 => "T", 2 => "N", 3 => "R_DOT", 4 => "T_DOT", _ => "N_DOT" };

    private static Vector3 Finite(in Vector3 vector, string name) =>
        double.IsFinite(vector.X) && double.IsFinite(vector.Y) && double.IsFinite(vector.Z)
            ? vector
            : throw new ArgumentException("A sensitivity to the density must be finite.", name);
}
