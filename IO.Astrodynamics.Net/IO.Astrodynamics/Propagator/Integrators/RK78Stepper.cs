// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.TimeSystem;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Propagator.Integrators;

/// <summary>
/// The 13 stages of one Prince-Dormand 8(7) step (<see cref="RK78ButcherTableau"/>): the 8th-order solution and the
/// difference between the 8th- and 7th-order solutions, from which the integrator builds its error estimate.
/// </summary>
/// <remarks>
/// <para>
/// The step is shared by <see cref="RK78Integrator"/> and by the evaluations made after a propagation, so that both
/// compute exactly the same doubles: same stage states, same operation order.
/// </para>
/// <para>
/// After <see cref="Step"/> or <see cref="StepFromStartAcceleration"/>, <see cref="StageStates"/> holds the 13 stage
/// states of that step, each at its stage epoch. They stay valid until the next step or <see cref="Reset"/>.
/// </para>
/// <para>
/// Not thread-safe: the stage states and derivatives are reused from one step to the next.
/// </para>
/// </remarks>
internal sealed class RK78Stepper
{
    private readonly IReadOnlyList<ForceBase> _forces;
    private readonly Vector3[] _kPos = new Vector3[RK78ButcherTableau.Stages]; // velocity at stage s (dr/dt)
    private readonly Vector3[] _kVel = new Vector3[RK78ButcherTableau.Stages]; // acceleration at stage s (dv/dt)
    private StateVector[] _stageStates;
    private Vector3[] _extraPos; // stages 14 to 21 (#961), built at the first Extend (#965)
    private Vector3[] _extraVel;
    private StateVector[] _extraStates;
    private ILocalizable _observer; // the observer, frame and epoch of the last Reset, for the extra stage states (#965)
    private Frame _frame;
    private Time _resetEpoch;

    /// <summary>
    /// Create a stepper that sums the accelerations of <paramref name="forces"/>, in their order.
    /// </summary>
    /// <param name="forces">The forces. The list is read at each step, so forces added to it later are included.</param>
    /// <exception cref="ArgumentNullException"><paramref name="forces"/> is null.</exception>
    internal RK78Stepper(IReadOnlyList<ForceBase> forces)
    {
        _forces = forces ?? throw new ArgumentNullException(nameof(forces));
    }

    /// <summary>
    /// The context passed to <see cref="ForceBase.Apply(StateVector, in ForceEvaluationContext)"/>, or null to call
    /// <see cref="ForceBase.Apply(StateVector)"/>, which reads the live spacecraft.
    /// </summary>
    internal ForceEvaluationContext? Context { get; set; }

    /// <summary>
    /// The time argument that maps the offsets of the stages to their epochs (#501); TDB by default
    /// (<c>baseEpoch.AddSeconds</c>).
    /// </summary>
    internal PropagationTimeArgument TimeArgument { get; set; } = PropagationTimeArgument.Tdb;

    /// <summary>The 13 stage states of the last step, in stage order.</summary>
    internal IReadOnlyList<StateVector> StageStates => _stageStates;

    /// <summary>
    /// The 8 extra stage states of the last <see cref="Extend"/>, stages 14 to 21 in order (#970): the states at which the
    /// extension of the variational equations evaluates its extra stage Jacobians. Null after <see cref="Reset"/> until the
    /// first <see cref="Extend"/>, which builds them (#965): a run extends no step, so it builds none.
    /// </summary>
    internal IReadOnlyList<StateVector> ExtraStageStates => _extraStates;

    /// <summary>Acceleration at the first stage of the last step, at its start.</summary>
    internal Vector3 StartAcceleration => _kVel[0];

    /// <summary>Acceleration at the last stage of the last step (c = 1), used as the end acceleration for dense output.</summary>
    internal Vector3 EndAcceleration => _kVel[RK78ButcherTableau.Stages - 1];

    /// <summary>
    /// Create the stage states, relative to <paramref name="observer"/> and in <paramref name="frame"/>.
    /// </summary>
    /// <param name="observer">Observer of the integrated state.</param>
    /// <param name="frame">Frame of the integrated state.</param>
    /// <param name="epoch">Initial epoch of the stage states, overwritten by each step.</param>
    internal void Reset(ILocalizable observer, Frame frame, in Time epoch)
    {
        _stageStates = new StateVector[RK78ButcherTableau.Stages];
        for (int i = 0; i < RK78ButcherTableau.Stages; i++)
        {
            _stageStates[i] = new StateVector(Vector3.Zero, Vector3.Zero, observer, epoch, frame);
        }

        // The extra stage states of the extension are built at the first Extend after this reset (#965): a run extends no
        // step, so it builds none (before, 8 states at each reset, 11.6 KB a propagation with the two steppers it resets)
        _extraStates = null;
        _observer = observer;
        _frame = frame;
        _resetEpoch = epoch;
    }

    // The 8 extra stage states, built at the first call after Reset, relative to the observer and in the frame of Reset
    private StateVector[] ExtraStates()
    {
        if (_extraStates != null) return _extraStates;
        _extraPos ??= new Vector3[RK78ContinuousExtension.ExtraStages];
        _extraVel ??= new Vector3[RK78ContinuousExtension.ExtraStages];
        var states = new StateVector[RK78ContinuousExtension.ExtraStages];
        for (int i = 0; i < RK78ContinuousExtension.ExtraStages; i++)
        {
            states[i] = new StateVector(Vector3.Zero, Vector3.Zero, _observer, _resetEpoch, _frame);
        }

        return _extraStates = states;
    }

    /// <summary>
    /// The extension of the step the stepper last computed in full, from (<paramref name="pos0"/>, <paramref name="vel0"/>)
    /// to (<paramref name="pos1"/>, <paramref name="vel1"/>) in <paramref name="h"/> seconds, its 13 stages still in place
    /// (<see cref="RK78ContinuousExtension"/>, #961): stage 14 from <paramref name="endAcceleration"/>, f(t + h, y₁), or an
    /// evaluation of the forces when it is null, then stages 15 to 21, 7 evaluations.
    /// </summary>
    /// <param name="pos0">Position at the start of the step.</param>
    /// <param name="vel0">Velocity at the start of the step.</param>
    /// <param name="pos1">Position at the end of the step (8th-order solution).</param>
    /// <param name="vel1">Velocity at the end of the step (8th-order solution).</param>
    /// <param name="endAcceleration">The acceleration of the forces at the end of the step, at its stage time, or null.</param>
    /// <param name="baseEpoch">Base epoch of the segment.</param>
    /// <param name="tOffset">Start of the step, in seconds from <paramref name="baseEpoch"/>.</param>
    /// <param name="h">Step size, in seconds.</param>
    internal RK78StepExtension Extend(in Vector3 pos0, in Vector3 vel0, in Vector3 pos1, in Vector3 vel1,
        Vector3? endAcceleration, in Time baseEpoch, double tOffset, double h)
    {
        var a = RK78ContinuousExtension.A;
        var c = RK78ContinuousExtension.C;
        var d = RK78ContinuousExtension.D;
        const int stages = RK78ButcherTableau.Stages;

        var extraStates = ExtraStates();

        // Stage 14: f(t + h, y1), its row of A the weights b of the step; its stage state written in both cases, for the
        // extension of the variational equations (#970)
        _extraPos[0] = vel1;
        var label14 = TimeArgument.StageEpochAt(baseEpoch, tOffset + h, out var exact14);
        Integrator.UpdateStageState(extraStates[0], pos1, vel1, label14, exact14);
        _extraVel[0] = endAcceleration ?? ComputeAcceleration(extraStates[0]);

        // Stages 15 to 21
        for (int s = 1; s < RK78ContinuousExtension.ExtraStages; s++)
        {
            var row = a[s - 1];
            var rS = pos0;
            var vS = vel0;
            for (int j = 0; j < stages; j++)
            {
                double coefficient = row[j];
                if (coefficient != 0.0)
                {
                    double hA = h * coefficient;
                    rS += _kPos[j] * hA;
                    vS += _kVel[j] * hA;
                }
            }

            for (int j = stages; j < stages + s; j++)
            {
                double coefficient = row[j];
                if (coefficient != 0.0)
                {
                    double hA = h * coefficient;
                    rS += _extraPos[j - stages] * hA;
                    vS += _extraVel[j - stages] * hA;
                }
            }

            var label = TimeArgument.StageEpochAt(baseEpoch, tOffset + c[s - 1] * h, out var exact);
            Integrator.UpdateStageState(extraStates[s], rS, vS, label, exact);
            _extraPos[s] = vS;
            _extraVel[s] = ComputeAcceleration(extraStates[s]);
        }

        // r3 = r1 - r2 - h f1 = 2 (y1 - y0) - h f0 - h f1
        var r3Position = (pos1 - pos0) * 2.0 - vel0 * h - _extraPos[0] * h;
        var r3Velocity = (vel1 - vel0) * 2.0 - _kVel[0] * h - _extraVel[0] * h;

        // r4 to r8 over the 21 stages. The weights of each of these columns sum to zero, and so do their sums against c (to
        // the rationals of the tableau, 1e-16): the derivatives of the stages are taken relative to the line through
        // stages 1 (c = 0) and 14 (c = 1), the same polynomial without the cancellation of weights up to 1.1e4 on the
        // derivatives themselves, which left a rounding floor of nanometres in LEO (point 7 of #961)
        var slopePosition = _extraPos[0] - _kPos[0];
        var slopeVelocity = _extraVel[0] - _kVel[0];
        var rPosition = new Vector3[5];
        var rVelocity = new Vector3[5];
        for (int m = 3; m < 8; m++)
        {
            var position = Vector3.Zero;
            var velocity = Vector3.Zero;
            for (int i = 0; i < RK78ContinuousExtension.Stages; i++)
            {
                double coefficient = d[i][m];
                if (coefficient == 0.0) continue;
                double ci = i < stages ? RK78ButcherTableau.C[i] : i == stages ? 1.0 : c[i - stages - 1];
                var kPosition = i < stages ? _kPos[i] : _extraPos[i - stages];
                var kVelocity = i < stages ? _kVel[i] : _extraVel[i - stages];
                position += (kPosition - _kPos[0] - slopePosition * ci) * coefficient;
                velocity += (kVelocity - _kVel[0] - slopeVelocity * ci) * coefficient;
            }

            rPosition[m - 3] = position * h;
            rVelocity[m - 3] = velocity * h;
        }

        return new RK78StepExtension(r3Position, rPosition[0], rPosition[1], rPosition[2], rPosition[3], rPosition[4],
            r3Velocity, rVelocity[0], rVelocity[1], rVelocity[2], rVelocity[3], rVelocity[4]);
    }

    /// <summary>
    /// Compute one step from (<paramref name="pos0"/>, <paramref name="vel0"/>) at
    /// <paramref name="baseEpoch"/> + <paramref name="tOffset"/>, advancing by <paramref name="h"/> seconds.
    /// </summary>
    /// <param name="pos0">Position at the start of the step.</param>
    /// <param name="vel0">Velocity at the start of the step.</param>
    /// <param name="baseEpoch">Base epoch of the segment.</param>
    /// <param name="tOffset">Start of the step, in seconds from <paramref name="baseEpoch"/>.</param>
    /// <param name="h">Step size, in seconds.</param>
    /// <param name="posNew">Position at the end of the step (8th-order solution).</param>
    /// <param name="velNew">Velocity at the end of the step (8th-order solution).</param>
    /// <param name="errPos">Difference between the 8th- and 7th-order positions.</param>
    /// <param name="errVel">Difference between the 8th- and 7th-order velocities.</param>
    internal void Step(in Vector3 pos0, in Vector3 vel0, in Time baseEpoch, double tOffset, double h,
        out Vector3 posNew, out Vector3 velNew, out Vector3 errPos, out Vector3 errVel)
    {
        _kVel[0] = StartStageAcceleration(pos0, vel0, baseEpoch, tOffset);
        CompleteStep(pos0, vel0, baseEpoch, tOffset, h, out posNew, out velNew, out errPos, out errVel);
    }

    /// <summary>
    /// The same step as <see cref="Step"/>, bit for bit, with <paramref name="startAcceleration"/> as the acceleration of
    /// its first stage in place of an evaluation of the forces (#956): a step shortened from the start of an accepted
    /// step, whose <see cref="AcceptedStep.StartAcceleration"/> is that acceleration, so 12 evaluations of the forces.
    /// </summary>
    /// <remarks>Stage state 0 is still written: the variational equations read every stage state.</remarks>
    /// <param name="pos0">Position at the start of the step.</param>
    /// <param name="vel0">Velocity at the start of the step.</param>
    /// <param name="startAcceleration">Acceleration of the forces at the start of the step, at its stage time.</param>
    /// <param name="baseEpoch">Base epoch of the segment.</param>
    /// <param name="tOffset">Start of the step, in seconds from <paramref name="baseEpoch"/>.</param>
    /// <param name="h">Step size, in seconds.</param>
    /// <param name="posNew">Position at the end of the step (8th-order solution).</param>
    /// <param name="velNew">Velocity at the end of the step (8th-order solution).</param>
    /// <param name="errPos">Difference between the 8th- and 7th-order positions.</param>
    /// <param name="errVel">Difference between the 8th- and 7th-order velocities.</param>
    internal void StepFromStartAcceleration(in Vector3 pos0, in Vector3 vel0, in Vector3 startAcceleration,
        in Time baseEpoch, double tOffset, double h, out Vector3 posNew, out Vector3 velNew, out Vector3 errPos,
        out Vector3 errVel)
    {
        WriteStartStage(pos0, vel0, baseEpoch, tOffset);
        _kVel[0] = startAcceleration;
        CompleteStep(pos0, vel0, baseEpoch, tOffset, h, out posNew, out velNew, out errPos, out errVel);
    }

    /// <summary>
    /// The acceleration of the forces at the start of a step from (<paramref name="pos0"/>, <paramref name="vel0"/>) at
    /// <paramref name="baseEpoch"/> + <paramref name="tOffset"/>: the first stage of <see cref="Step"/>, its stage state
    /// written.
    /// </summary>
    /// <param name="pos0">Position at the start of the step.</param>
    /// <param name="vel0">Velocity at the start of the step.</param>
    /// <param name="baseEpoch">Base epoch of the segment.</param>
    /// <param name="tOffset">Start of the step, in seconds from <paramref name="baseEpoch"/>.</param>
    internal Vector3 StartStageAcceleration(in Vector3 pos0, in Vector3 vel0, in Time baseEpoch, double tOffset)
    {
        WriteStartStage(pos0, vel0, baseEpoch, tOffset);
        return ComputeAcceleration(_stageStates[0]);
    }

    // Stage 0: the state at the start of the step, at its stage epoch
    private void WriteStartStage(in Vector3 pos0, in Vector3 vel0, in Time baseEpoch, double tOffset)
    {
        var label0 = TimeArgument.StageEpochAt(baseEpoch, tOffset, out var exact0);
        Integrator.UpdateStageState(_stageStates[0], pos0, vel0, label0, exact0);
        _kPos[0] = vel0;
    }

    // Stages 1 to 12, the 8th-order solution and the error estimate, from stage 0 in _kPos[0] and _kVel[0]
    private void CompleteStep(in Vector3 pos0, in Vector3 vel0, in Time baseEpoch, double tOffset, double h,
        out Vector3 posNew, out Vector3 velNew, out Vector3 errPos, out Vector3 errVel)
    {
        var a = RK78ButcherTableau.A;
        var c = RK78ButcherTableau.C;
        var b = RK78ButcherTableau.B;
        var e = RK78ButcherTableau.E;

        // Stages 1..12
        for (int s = 1; s < RK78ButcherTableau.Stages; s++)
        {
            var rS = pos0;
            var vS = vel0;
            var aS = a[s];

            for (int j = 0; j < s; j++)
            {
                double aCoeff = aS[j];
                if (aCoeff != 0.0) // skip zero coefficients for performance
                {
                    double hA = h * aCoeff;
                    rS += _kPos[j] * hA;
                    vS += _kVel[j] * hA;
                }
            }

            var label = TimeArgument.StageEpochAt(baseEpoch, tOffset + c[s] * h, out var exact);
            Integrator.UpdateStageState(_stageStates[s], rS, vS, label, exact);
            _kPos[s] = vS;
            _kVel[s] = ComputeAcceleration(_stageStates[s]);
        }

        // 8th-order solution
        posNew = pos0;
        velNew = vel0;

        for (int j = 0; j < RK78ButcherTableau.Stages; j++)
        {
            if (b[j] != 0.0)
            {
                double hB = h * b[j];
                posNew += _kPos[j] * hB;
                velNew += _kVel[j] * hB;
            }
        }

        // Error estimate (difference between 8th and 7th order)
        errPos = Vector3.Zero;
        errVel = Vector3.Zero;

        for (int j = 0; j < RK78ButcherTableau.Stages; j++)
        {
            if (e[j] != 0.0)
            {
                double hE = h * e[j];
                errPos += _kPos[j] * hE;
                errVel += _kVel[j] * hE;
            }
        }
    }

    // Same sum, in the same order, as Integrator.ComputeAcceleration, without the enumerator of the collection.
    private Vector3 ComputeAcceleration(StateVector stateVector)
    {
        // The caches read the bodies and the orientation at the exact time of the stage (#389)
        using var stageTime = StageTime.Enter(stateVector);
        Vector3 res = Vector3.Zero;
        if (Context is { } context)
        {
            for (int i = 0; i < _forces.Count; i++)
            {
                res += _forces[i].Apply(stateVector, context);
            }
        }
        else
        {
            for (int i = 0; i < _forces.Count; i++)
            {
                res += _forces[i].Apply(stateVector);
            }
        }

        return res;
    }
}
