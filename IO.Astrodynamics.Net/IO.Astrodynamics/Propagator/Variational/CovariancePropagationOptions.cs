// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Propagator.Forces;

namespace IO.Astrodynamics.Propagator.Variational;

/// <summary>
/// What a propagation integrates besides the state.
/// </summary>
public enum CovariancePropagationMode
{
    /// <summary>
    /// The state transition matrix Φ(t, t0) and the sensitivity Ψ(t) to the force parameters, without a covariance.
    /// </summary>
    StateTransitionOnly,

    /// <summary>
    /// Φ, Ψ and the covariance P(t) = Φ P0 Φᵀ + Ψc Pp Ψcᵀ + Q(t), from the covariance P0 of the initial orbital parameters
    /// of the spacecraft.
    /// </summary>
    Covariance,

    /// <summary>
    /// Nothing: no partial derivative and no covariance (<see cref="CovariancePropagationOptions.None"/>). Turns the
    /// propagation off where a null value means another rule: Auto in <see cref="PropagationOptions"/>, and in
    /// <see cref="Ssa.ConjunctionAnalysisOptions"/> the covariance of the initial state held in RTN (R06 of #668,
    /// structuring choice 3, decided by S. Guillet, 2026-11-19).
    /// </summary>
    None
}

/// <summary>
/// The propagation of the state transition matrix and of the covariance by the variational equations, integrated by the
/// RK7(8) integrator with the state (<see cref="Integrators.RK78Integrator"/>).
/// </summary>
/// <remarks>
/// <para>
/// Off unless given on the paths that take these options alone: a propagation without them computes no partial
/// derivative, and an initial covariance is not propagated (the states of the solution carry none). On the options entry points
/// (<see cref="PropagationOptions.CovariancePropagation"/>) a null value is Auto: the covariance of the initial orbital
/// parameters is propagated when it can be (R06 of #668). See <c>docs/reference/covariance-propagation.md</c> for the equations,
/// the modeling assumptions and the units.
/// </para>
/// <para>
/// The columns of Ψ follow the forces of the propagation: Cd with atmospheric drag, Cr with a radiation force (solar
/// radiation, albedo or thermal radiation pressure), in that order (<see cref="PropagationSolution.SensitivityParameters"/>).
/// </para>
/// </remarks>
public sealed record CovariancePropagationOptions
{
    private readonly CovariancePropagationMode _mode;
    private readonly int? _geopotentialPartialsDegree;
    private readonly RtnProcessNoise _processNoise;
    private readonly ConsiderParameters _considerParameters;

    /// <summary>
    /// No propagation of the state transition matrix or of the covariance (<see cref="CovariancePropagationMode.None"/>):
    /// what a propagation gives without these options, and in a conjunction analysis the covariance of the initial state
    /// held in RTN (R06 of #668, structuring choice 3, decided by S. Guillet, 2026-11-19).
    /// </summary>
    public static CovariancePropagationOptions None { get; } = new() { Mode = CovariancePropagationMode.None };

    /// <summary>
    /// The options of every default, as <c>new()</c>: the state transition matrix and the sensitivity, without the
    /// covariance (<see cref="CovariancePropagationMode.StateTransitionOnly"/>; D1 of #668, lot L9).
    /// </summary>
    public static CovariancePropagationOptions Default { get; } = new();

    /// <summary>
    /// What is integrated: Φ and Ψ only (the default), also the covariance, or nothing
    /// (<see cref="CovariancePropagationMode.None"/>, <see cref="None"/>).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined mode.</exception>
    public CovariancePropagationMode Mode
    {
        get => _mode;
        init
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(Mode), value, "Undefined covariance propagation mode.");
            }

            if (value == CovariancePropagationMode.None && (_processNoise != null || _considerParameters != null))
            {
                throw new ArgumentException(NoneWithCovarianceSettings, nameof(Mode));
            }

            _mode = value;
        }
    }

    /// <summary>
    /// The process noise, a white acceleration noise in RTN whose covariance Q is added to P; null (the default) for none,
    /// in which case P is the linear propagation of P0 and of the consider parameters only, which is often optimistic.
    /// Covariance mode only.
    /// </summary>
    /// <exception cref="ArgumentException">Set with <see cref="CovariancePropagationMode.None"/>.</exception>
    public RtnProcessNoise ProcessNoise
    {
        get => _processNoise;
        init => _processNoise = value != null && _mode == CovariancePropagationMode.None
            ? throw new ArgumentException(NoneWithCovarianceSettings, nameof(ProcessNoise))
            : value;
    }

    /// <summary>
    /// The standard deviations of the consider parameters, Pp = diag(σ²); null (the default) for none. Covariance mode
    /// only, and each needs its force in the propagation (Cd and the density: drag; Cr: a radiation force).
    /// </summary>
    /// <exception cref="ArgumentException">Set with <see cref="CovariancePropagationMode.None"/>.</exception>
    public ConsiderParameters ConsiderParameters
    {
        get => _considerParameters;
        init => _considerParameters = value != null && _mode == CovariancePropagationMode.None
            ? throw new ArgumentException(NoneWithCovarianceSettings, nameof(ConsiderParameters))
            : value;
    }

    private const string NoneWithCovarianceSettings =
        "Process noise and consider parameters act on the propagated covariance: they cannot be set with " +
        "CovariancePropagationMode.None.";

    /// <summary>Whether these options propagate anything (<see cref="Mode"/> other than None).</summary>
    internal bool IsActive => _mode != CovariancePropagationMode.None;

    /// <summary>
    /// Whether the error of Φ and Ψ takes part in the step-size control of the integrator. False by default: the steps
    /// are controlled on the state only, so the trajectory is the same, bit for bit, with and without these options.
    /// True changes the steps, and so the trajectory, within the tolerance of the integrator. Without effect with a
    /// fixed-step integrator (<see cref="Integrators.RK78Integrator(double)"/>), which controls no step.
    /// </summary>
    /// <remarks>
    /// Off, Ψ carries an integration error that the control of the state does not see, largest for Cr across the shadow
    /// crossings of solar radiation pressure: in an eclipsing LEO over 6 h at a tolerance of 1e-12, the error of Ψ_Cr
    /// over the arc, relative to its largest value on the arc, is 1.1e-3 to 3.5e-3 depending on where the steps fall,
    /// against 1.2e-5 at most at 1e-14 (measured 2026-10-24, at deb26b9; 9.6e-4 to 2.3e-3 and 2.5e-5 with the TT time
    /// argument of #501, 2026-11-01); relative to the local Ψ_Cr, it reached 1.5e-2
    /// at 1e-12 (just after the first shadow exit, where Ψ_Cr is below a millimetre, and 1.2e-2 at a later crossing,
    /// where it is 0.28 m) and 1.6e-4 at 1e-14 (measured 2026-10-15, before #423 and #434). With this option, 7.7e-8 at
    /// 1e-12 relative to the local Ψ_Cr (2.7e-8 with the TT time argument). When Ψ_Cr matters (Cr as a consider parameter, with eclipses), turn it on: a
    /// tighter tolerance alone does not hold Ψ_Cr to 1e-4 at every shadow crossing.
    /// <para>
    /// On, the step follows the error of Φ and Ψ, so it needs partials that are smooth along the trajectory. The density
    /// gradient of the drag partials is taken in geodetic coordinates, without rounding noise of its own, so the steps
    /// stay ordinary in dense air (US 1976 at 200 km over 2 min: 3 to 5 steps from 1e-11 to 1e-13, against 107 290 at
    /// 1e-11 and no end at 1e-13 before #420). The SRP partials take the analytic derivative of the shadow function in
    /// the penumbra, so the steps stay ordinary through eclipses too (a Sun-synchronous LEO over one day: 884 to 2 583
    /// steps from 1e-11 to 1e-14, against 23 967 at 1e-13 and a failure at 1e-14 before #423). At the minimum step size
    /// of <see cref="Integrators.RK78Integrator"/> (below 10 ms), a step that only the error of Φ and Ψ rejects, the
    /// state meeting its tolerance, is accepted on the error of the state: on the first steps of a segment in dense air
    /// that error is the rounding noise of the drag Jacobian, which no smaller step lowers (#468, decided by S. Guillet,
    /// 2026-10-26). When the step collapses all the same, the propagation stops with an
    /// <see cref="InvalidOperationException"/> after 10 000 consecutive accepted steps within 100 s of flight, whose
    /// message names this option. Each entry of Φ and Ψ, scaled by the perturbation its column stands for, is measured
    /// against the largest entry of its 3×3 block (#904, decided by S. Guillet, 2026-12-05): an entry the geometry holds
    /// at zero at a segment start (an equatorial orbit, a node) was measured against the absolute tolerance alone before
    /// 11.3.0, and in SSB mode about a planet, where the rounding of the heliocentric coordinates dominates its error,
    /// collapsed the step (an hour of an equatorial LEO at every tolerance on 2024-03-01; 21, 26, 56 steps at 1e-9 to
    /// 1e-11 since). In SSB mode about a planet, at 1e-12, the step control follows the rounding of the heliocentric
    /// position (574 to 2 071 steps for an hour of LEO), and a trajectory does not converge below a few millimetres per
    /// hour whatever the tolerance: propagate about the planet for better.
    /// </para>
    /// </remarks>
    public bool IncludeInStepControl { get; init; }

    /// <summary>
    /// The highest degree of the geopotential harmonics in the partials, at least 2; null (the default) for the degree of
    /// the field. Internal until the decision B3 of the specification.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 2.</exception>
    internal int? GeopotentialPartialsDegree
    {
        get => _geopotentialPartialsDegree;
        init
        {
            if (value < 2)
            {
                throw new ArgumentOutOfRangeException(nameof(GeopotentialPartialsDegree), value,
                    "The degree of the geopotential partials must be at least 2.");
            }

            _geopotentialPartialsDegree = value;
        }
    }

    /// <summary>
    /// The internal options of the variational equations for a propagation with <paramref name="forces"/>.
    /// </summary>
    /// <exception cref="ArgumentException">Process noise or consider parameters without the covariance, or a consider
    /// parameter without its force.</exception>
    internal VariationalOptions ToVariationalOptions(IEnumerable<ForceBase> forces)
    {
        ArgumentNullException.ThrowIfNull(forces);
        bool covariance = Mode == CovariancePropagationMode.Covariance;
        if (!covariance && (ProcessNoise != null || ConsiderParameters != null))
        {
            throw new ArgumentException(
                "Process noise and consider parameters act on the covariance only: set Mode to " +
                $"{nameof(CovariancePropagationMode.Covariance)}, or remove them.");
        }

        var parameters = ForceParameters.None;
        CelestialBody atmosphereBody = null;
        int drags = 0;
        foreach (var force in forces)
        {
            parameters |= force.Parameters;
            if (force is AtmosphericDrag drag)
            {
                atmosphereBody = drag.CelestialBody;
                drags++;
            }
        }

        var consider = ConsiderParameters?.Parameters ?? ForceParameters.None;
        if ((consider & ~parameters) != 0)
        {
            throw new ArgumentException(
                $"A consider parameter needs its force in the propagation: the consider parameters are {consider}, the " +
                $"parameters of the forces {parameters} (Cd and the density need atmospheric drag, Cr a radiation force).");
        }

        if (ConsiderParameters?.RelativeDensitySigma != null && drags != 1)
        {
            throw new ArgumentException(
                $"The density is that of the air of one body: this propagation has the drag of {drags} bodies.");
        }

        return new VariationalOptions(parameters, ProcessNoise, IncludeInStepControl, GeopotentialPartialsDegree,
            covariance, ConsiderParameters, drags == 1 ? atmosphereBody : null);
    }
}
