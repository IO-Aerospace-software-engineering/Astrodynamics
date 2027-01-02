// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.TimeSystem;
using MathNet.Numerics.LinearAlgebra;

namespace IO.Astrodynamics.Ssa;

/// <summary>
/// The non-linearity index of the propagation of a covariance from the initial state to an encounter epoch (the guard
/// decided on 2026-10-16 for step 10).
/// </summary>
/// <remarks>
/// <para>
/// The index of Junkins and Singla (J. L. Junkins, P. Singla, <i>How nonlinear is it? A tutorial on nonlinearity of
/// orbit and attitude dynamics</i>, Journal of the Astronautical Sciences 52, 2004, confirmed by S. Guillet, 2026-10-18):
/// ν(t) = sup over δx on the 1σ boundary of the initial covariance P0 of
/// ‖Φ(t, t0; x̄0 + δx) − Φ(t, t0; x̄0)‖_F / ‖Φ(t, t0; x̄0)‖_F. It measures how much the linear map that carries P0 to
/// the encounter changes across the initial uncertainty: zero for a linear flow, so that the linear propagation
/// P = Φ P0 Φᵀ holds; larger as the trajectories of the uncertainty region depart from the tangent map.
/// </para>
/// <para>
/// The supremum is taken over the whole boundary, δx = S u with ‖u‖ = 1 and S = P0^(1/2) the symmetric square root
/// (V Λ^(1/2) Vᵀ, unique even when P0 has repeated eigenvalues), on the first-order variation of Φ:
/// Φ(x̄0 + S u) − Φ(x̄0) ≈ M u, the columns of M (36 × 6) being m_k = [Φ(x̄0 + s_k) − Φ(x̄0 − s_k)] / 2, central
/// differences along the columns s_k of S. Then ν = σ_max(M) / ‖Φ(x̄0)‖_F, the largest singular value of M. It does not
/// depend on the basis: along the columns of S Q, Q orthogonal, M becomes M Q, of the same singular values (H3 review of
/// step 10, N1, decision of S. Guillet, 2026-10-18; the twelve points ±√λ_k e_k on the principal axes, used before,
/// depended on the axes the eigensolver returned within a repeated eigenspace). The second-order part of the variation
/// cancels in the central differences and is not in the supremum.
/// </para>
/// <para>
/// Φ(t, t0; x̄0 ± s_k) is the state transition matrix of the RK7(8) propagation from the perturbed state, with the
/// forces, the integrator settings, the mass and the coefficients of the nominal propagation. Φ and its Frobenius norm
/// are taken in SI units, as the state transition matrix of the library.
/// </para>
/// <para>
/// The twelve propagations run once per participant and per analysis, to its last encounter epoch, under the lock of
/// the dynamics of the nominal propagation, whose forces they share; their solutions evaluate Φ under that lock too.
/// The index is computed for a propagation without a maneuver nor an event that restarts the integration: the perturbed
/// trajectories would need the maneuvers of the nominal one.
/// </para>
/// <para>
/// With <see cref="PropagationOptions.CarryInitialState"/> P0 is the covariance of the state at its own epoch, and an
/// encounter can be before it: the twelve propagations then go back in time from there, to the earliest encounter read.
/// </para>
/// </remarks>
internal sealed class NonlinearityIndex
{
    private readonly PropagationSolution _nominal;
    private readonly Time _stateEpoch;
    private readonly Time _end;
    private readonly Math.Vector3 _position;
    private readonly Math.Vector3 _velocity;
    private readonly Matrix<double> _root;
    private readonly CancellationToken _cancellation;

    // The perturbed propagations from the epoch of P0 to the last encounter, and back to the earliest one read before it
    private PropagationSolution[] _forwards;
    private PropagationSolution[] _backwards;

    private NonlinearityIndex(PropagationSolution nominal, in Time stateEpoch, in Time end, in Math.Vector3 position,
        in Math.Vector3 velocity, Matrix<double> root, CancellationToken cancellation)
    {
        _nominal = nominal;
        _stateEpoch = stateEpoch;
        _end = end;
        _position = position;
        _velocity = velocity;
        _root = root;
        _cancellation = cancellation;
    }

    /// <summary>
    /// The index of <paramref name="nominal"/> at any epoch up to <paramref name="end"/>, whose twelve perturbed
    /// propagations run at the first read; null when it cannot be computed (a propagation with maneuvers, without the
    /// dynamics of RK7(8), or an initial state without a covariance).
    /// </summary>
    /// <param name="nominal">The propagation of the participant, or the replay of its variational equations.</param>
    /// <param name="participant">The participant, whose initial state carries P0.</param>
    /// <param name="end">The last encounter epoch.</param>
    /// <param name="initialCovariance">P0 in place of the covariance of the initial state (a remediated one); null for
    /// that covariance.</param>
    /// <param name="cancellation">Stops the perturbed propagations.</param>
    internal static NonlinearityIndex Create(PropagationSolution nominal, ILocalizable participant, in Time end,
        Math.Matrix? initialCovariance = null, CancellationToken cancellation = default)
    {
        // One segment for the run that executed the plan, after the past when there is one
        int past = nominal.Segments.Count > 0 && nominal.Segments[0].Backward != null ? 1 : 0;
        if (nominal.Dynamics?.Integrator == null || nominal.Segments.Count is 0 || nominal.Segments.Count > past + 1 ||
            nominal.Segments[0].Context is null || nominal.Segments[^1].EntryManeuver != null ||
            participant.InitialOrbitalParameters is not StateVector { Covariance: not null })
        {
            return null;
        }

        // The state at the epoch of P0: the start of the first run
        var stateEpoch = nominal.StateEpoch ?? nominal.Segments[0].BaseEpoch;
        var first = (nominal.Carry ?? nominal.Segments[0]).Integrated.Steps[0];
        // P0 in the frame of the propagation: an osculating TEME state is propagated in ICRF (#675)
        var initial = (StateVector)PropagatorBase.InertialInitialOrbit(participant.InitialOrbitalParameters, stateEpoch);
        return new NonlinearityIndex(nominal, stateEpoch, end, first.StartPosition, first.StartVelocity,
            SquareRoot(initialCovariance ?? initial.Covariance.Value), cancellation);
    }

    // The twelve propagations that hold an epoch
    private PropagationSolution[] PerturbedAt(in Time epoch)
    {
        if (epoch >= _stateEpoch)
        {
            // Over a window that holds the epoch, whatever the last encounter
            return _forwards ??= Perturb(_nominal.Dynamics, _end > epoch ? _end : epoch);
        }

        if (_backwards == null || !_backwards[0].Covers(epoch, 0.0))
        {
            _backwards = Perturb((_nominal.Carry?.Backward != null ? _nominal.Carry : _nominal.Segments[0]).Dynamics, epoch);
        }

        return _backwards;
    }

    private PropagationSolution[] Perturb(PropagationDynamics dynamics, in Time to)
    {
        var context = _nominal.Segments[0].Context!.Value;
        var options = new CovariancePropagationOptions();
        var perturbed = new PropagationSolution[12];
        lock (dynamics.SyncRoot)
        {
            for (int k = 0; k < 6; k++)
            {
                var offsetPosition = new Math.Vector3(_root[0, k], _root[1, k], _root[2, k]);
                var offsetVelocity = new Math.Vector3(_root[3, k], _root[4, k], _root[5, k]);
                for (int sign = 0; sign < 2; sign++)
                {
                    var state = sign == 0
                        ? new StateVector(_position + offsetPosition, _velocity + offsetVelocity, dynamics.Observer,
                            _stateEpoch, dynamics.Frame)
                        : new StateVector(_position - offsetPosition, _velocity - offsetVelocity, dynamics.Observer,
                            _stateEpoch, dynamics.Frame);
                    perturbed[2 * k + sign] = to < _stateEpoch
                        ? CentralBodyPropagator.PropagateBackward(state, to, dynamics, context, options, _cancellation)
                        : Propagate(dynamics, context, state, new Window(_stateEpoch, to), options, _cancellation);
                }
            }
        }

        return perturbed;
    }

    /// <summary>
    /// ν at <paramref name="epoch"/>: σ_max(M) / ‖Φ(x̄0)‖_F, M of the central differences of Φ along the columns of
    /// P0^(1/2).
    /// </summary>
    internal double At(PropagationSolution nominal, in Time epoch)
    {
        double norm = Frobenius(nominal.GetStateTransitionMatrix(epoch));
        var perturbed = PerturbedAt(epoch);
        var m = Matrix<double>.Build.Dense(36, 6);
        for (int k = 0; k < 6; k++)
        {
            var plus = perturbed[2 * k].GetStateTransitionMatrix(epoch);
            var minus = perturbed[2 * k + 1].GetStateTransitionMatrix(epoch);
            for (int i = 0; i < 6; i++)
            {
                for (int j = 0; j < 6; j++)
                {
                    m[6 * i + j, k] = 0.5 * (plus.Get(i, j) - minus.Get(i, j));
                }
            }
        }

        // σ_max(M)² is the largest eigenvalue of Mᵀ M, 6 × 6
        double largest = m.TransposeThisAndMultiply(m).Evd(Symmetricity.Symmetric).EigenValues.Max(e => e.Real);
        return System.Math.Sqrt(System.Math.Max(largest, 0.0)) / norm;
    }

    // The symmetric square root V Λ^(1/2) Vᵀ of P0, unique whatever the eigenvectors within a repeated eigenspace; the
    // negative eigenvalues of rounding clipped to zero
    private static Matrix<double> SquareRoot(Math.Matrix p0)
    {
        var matrix = Matrix<double>.Build.Dense(6, 6, (i, j) => 0.5 * (p0.Get(i, j) + p0.Get(j, i)));
        var evd = matrix.Evd(Symmetricity.Symmetric);
        var roots = Vector<double>.Build.Dense(6, k => System.Math.Sqrt(System.Math.Max(evd.EigenValues[k].Real, 0.0)));
        return evd.EigenVectors * Matrix<double>.Build.DenseOfDiagonalVector(roots) * evd.EigenVectors.Transpose();
    }

    // The STM-only propagation from a perturbed initial state, with the forces, settings and context of the nominal one
    private static PropagationSolution Propagate(PropagationDynamics dynamics, in ForceEvaluationContext context,
        StateVector state, in Window window, CovariancePropagationOptions options, CancellationToken cancellation)
    {
        var spacecraft = new Spacecraft(NextId(), "NONLINEARITY_INDEX", System.Math.Max(context.TotalMass, 1e-9),
            state, System.Math.Max(context.TotalMass, 1e-9), new Clock("NONLINEARITY_INDEX", 65536), 1.0,
            context.DragCoefficient, null, context.ReflectivityCoefficient);
        // The state integrated with the mass and coefficients of the propagation, as its variational equations, not the
        // spacecraft the forces were built for as it is now (#418)
        var integrator = dynamics.Integrator.WithSameSettings();
        integrator.EvaluateForcesWith(ForceEvaluationContext.FromSpacecraft(spacecraft));
        foreach (var force in dynamics.Forces)
        {
            integrator.AddForce(force);
        }

        var propagator = new CentralBodyPropagator(window, spacecraft, integrator, options,
            dynamics.OrientationCache, dynamics.SyncRoot);
        return propagator.Propagate(cancellation);
    }

    // The NAIF ids of the perturbed propagations, cycling over [-2 147 483, -2 100 000] (#676): inside the range whose
    // frame id NaifId × 1000 is an int, where -9 500 001 and below wrapped around before; nothing keys on them
    private const int FirstId = -2_100_000;
    private const int IdCount = 2_147_483 - 2_100_000 + 1;
    private static int _nextId = -1;

    private static int NextId() => FirstId - (int)((uint)System.Threading.Interlocked.Increment(ref _nextId) % IdCount);

    // ‖A‖_F
    private static double Frobenius(Math.Matrix a)
    {
        double sum = 0.0;
        for (int i = 0; i < 6; i++)
        {
            for (int j = 0; j < 6; j++)
            {
                sum += a.Get(i, j) * a.Get(i, j);
            }
        }

        return System.Math.Sqrt(sum);
    }
}
