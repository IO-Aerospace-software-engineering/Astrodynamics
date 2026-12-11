// Copyright 2024. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.OrbitalParameters;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Propagator.Forces;

public abstract class ForceBase
{
    /// <summary>
    /// Relative step δ_r of the default central differences on the position: h_r = δ_r max(L, 1 m), L the length scale
    /// of the force (<see cref="PositionStepScale"/>), |r| by default.
    /// </summary>
    /// <remarks>
    /// Chosen by the plateau study of phase 2, step 2 (<c>FiniteDifferenceStepStudyTests</c>, and the provenance matrix of
    /// the documentation): the worst error of the built-in forces, scaled by the point-mass block of the central body, is
    /// below 1e-9 from 3e-7 to 1e-5 and smallest at 3e-6, in line with the ε^(1/3) of a central difference.
    /// </remarks>
    internal const double DefaultPositionRelativeStep = 3e-6;

    /// <summary>
    /// Relative step δ_v of the default central differences on the velocity: h_v = δ_v max(|v|, 1 m/s).
    /// </summary>
    /// <remarks>
    /// Chosen by the plateau study of phase 2, step 2 (<c>FiniteDifferenceStepStudyTests</c>, and the provenance matrix of
    /// the documentation): the relative error of the drag velocity block is below 1e-9 from 1e-7 to 1e-4 and smallest
    /// at 3e-6.
    /// </remarks>
    internal const double DefaultVelocityRelativeStep = 3e-6;

    private StateVector _partialsWorkState;

    /// <summary>
    /// Optional ephemeris cache for avoiding repeated SPICE calls during propagation.
    /// Set by the propagator before integration begins.
    /// </summary>
    internal PropagationEphemerisCache EphemerisCache { get; set; }

    /// <summary>
    /// Geometric position of <paramref name="body"/> relative to the observer of <paramref name="stateVector"/>, in
    /// its frame, at its epoch: zero when the body is that observer, from the ephemeris cache when it holds the body,
    /// otherwise from SPICE with <see cref="Aberration.None"/>.
    /// </summary>
    /// <remarks>
    /// The radiation forces combine these positions with the position of the spacecraft. Geometric positions make the
    /// acceleration independent of the observer the state is expressed relative to; a light time from that observer
    /// moved the bodies by their velocity times the light time, about 15,000 km for the Earth seen from the Sun (#360).
    /// The light time and the aberration from the spacecraft, of order v/c, are neglected, as in the cannonball model
    /// of Montenbruck and Gill, <i>Satellite Orbits</i>, §3.4 (confirmed by S. Guillet, 2026-10-13): the shadow axis of
    /// the Earth is off by the annual aberration, about 20", some 680 m at 7000 km. The positions do not depend on the
    /// state of the spacecraft, so the radiation forces do not depend on its velocity.
    /// </remarks>
    /// <param name="body">The Sun, or an occulting, reflecting or emitting body.</param>
    /// <param name="stateVector">The state of the spacecraft; the ephemeris cache, when set, is relative to its
    /// observer and in its frame.</param>
    /// <returns>The position of the body, in m.</returns>
    private protected Vector3 GeometricPosition(CelestialItem body, StateVector stateVector)
    {
        if (body.Equals(stateVector.Observer))
            return Vector3.Zero;

        // One lookup of the body in the cache (#956: two before, Contains then the indexer)
        if (EphemerisCache is { } cache && cache.TryGetBody(body.NaifId, Aberration.None, out var cached))
            return cached.GetPosition(stateVector.Epoch);

        return body.GetEphemeris(stateVector.Epoch, stateVector.Observer, stateVector.Frame, Aberration.None).Position;
    }

    /// <summary>
    /// The points of <paramref name="body"/> (<see cref="Aberration.None"/>) in the ephemeris cache of the force, null when
    /// it has no cache or the cache does not hold the body: resolved once per cache into <paramref name="resolved"/>, the
    /// field of the force that keeps them, read and written once (#956: before, two lookups at each read).
    /// </summary>
    /// <remarks>
    /// The points carry their cache, so the field holds one immutable pair: a force given another cache (a force added to
    /// two integrators, those of the avoidance options and of the non-linearity index) resolves the points of that cache
    /// and never reads one cache with the points of another.
    /// </remarks>
    private protected PropagationEphemerisCache.BodyPoints CachedPoints(CelestialItem body,
        ref PropagationEphemerisCache.BodyPoints resolved)
    {
        var cache = EphemerisCache;
        if (cache == null)
            return null;

        var held = resolved;
        if (held != null && ReferenceEquals(held.Cache, cache))
            return held;

        if (!cache.TryGetBody(body.NaifId, Aberration.None, out held))
            return null;

        resolved = held;
        return held;
    }

    public abstract Vector3 Apply(StateVector stateVector);

    /// <summary>
    /// Acceleration with the spacecraft quantities read from <paramref name="context"/> instead of the spacecraft.
    /// </summary>
    /// <remarks>
    /// The default ignores the context and calls <see cref="Apply(StateVector)"/>: a force written outside the library
    /// depends on no context quantity as far as the partials are concerned. A built-in force that reads the mass or a
    /// coefficient overrides it, and its <see cref="Apply(StateVector)"/> calls it with
    /// <see cref="ForceEvaluationContext.FromSpacecraft"/>, so that both give the same <c>double</c>.
    /// </remarks>
    /// <param name="stateVector">The state, relative to the observer of the propagation.</param>
    /// <param name="context">Mass and coefficients.</param>
    /// <returns>The acceleration, in m/s².</returns>
    internal virtual Vector3 Apply(StateVector stateVector, in ForceEvaluationContext context)
    {
        return Apply(stateVector);
    }

    /// <summary>
    /// Whether the acceleration depends on the velocity. When false, the default state partials skip the velocity
    /// columns, which are zero.
    /// </summary>
    internal virtual bool DependsOnVelocity => true;

    /// <summary>
    /// The coefficients of the context the acceleration depends on.
    /// </summary>
    internal virtual ForceParameters Parameters => ForceParameters.None;

    /// <summary>
    /// The spacecraft whose total mass the acceleration divides by (the area-to-mass ratio of drag and of solar, albedo
    /// and thermal radiation pressure), null for a force that reads no mass: a run refuses a total mass of 0 of that
    /// spacecraft before anything changes (#813, step 10 of #850).
    /// </summary>
    internal virtual Body.Spacecraft.Spacecraft MassDivisor => null;

    /// <summary>
    /// The number of switching functions of the force: functions of the position and the epoch whose zeros are the
    /// points where the acceleration is not smooth, at which the adaptive RK7(8) ends a step (#445). None by default.
    /// </summary>
    internal virtual int SwitchingFunctionCount => 0;

    /// <summary>
    /// Writes the <see cref="SwitchingFunctionCount"/> switching functions of the force at <paramref name="stateVector"/>
    /// into <paramref name="values"/>: each changes sign where the acceleration changes regime, and is a smooth function
    /// of the position and the epoch on either side (#445).
    /// </summary>
    /// <param name="stateVector">The state, relative to the observer of the propagation; only its position and epoch are
    /// read.</param>
    /// <param name="values">The values, of length <see cref="SwitchingFunctionCount"/> at least.</param>
    internal virtual void EvaluateSwitchingFunctions(StateVector stateVector, Span<double> values)
    {
    }

    /// <summary>
    /// The switching function <paramref name="index"/> of the force at <paramref name="stateVector"/>: the value
    /// <see cref="EvaluateSwitchingFunctions"/> writes at that index, bit for bit. A probe of the root search on one
    /// function reads it alone (#956); a force whose functions can be computed one at a time overrides it, the default
    /// computes them all.
    /// </summary>
    /// <param name="stateVector">The state, relative to the observer of the propagation; only its position and epoch are
    /// read.</param>
    /// <param name="index">The index of the function, in [0, <see cref="SwitchingFunctionCount"/>).</param>
    /// <returns>Its value.</returns>
    internal virtual double EvaluateSwitchingFunction(StateVector stateVector, int index)
    {
        Span<double> values = stackalloc double[SwitchingFunctionCount];
        EvaluateSwitchingFunctions(stateVector, values);
        return values[index];
    }

    /// <summary>
    /// Number of calls to <see cref="AccumulateStatePartials"/> and <see cref="AccumulateParameterPartials"/>: the proof
    /// that a propagation without the variational equations evaluates no partial (D6). Not synchronized, like the
    /// partials path itself.
    /// </summary>
    internal long PartialsEvaluations { get; private set; }

    /// <summary>
    /// Adds ∂a/∂r and ∂a/∂v at <paramref name="stateVector"/>, at its fixed epoch, to <paramref name="dadr"/> and
    /// <paramref name="dadv"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The blocks are 3×3, row-major (element (i, j) at index 3i + j is ∂a_i/∂r_j), in the frame of the state. They are
    /// added to the buffers, so a caller sums over the forces by passing the same buffers to each.
    /// </para>
    /// <para>
    /// Precondition: <paramref name="stateVector"/> is the state the integrator propagates, relative to the observer of
    /// the propagation and in its frame, the observer and frame of the ephemeris cache. The partials differentiate
    /// <see cref="Apply(StateVector, in ForceEvaluationContext)"/>, which shares that precondition: the third bodies
    /// read body positions relative to the central body, the observer of the propagation. The radiation forces (SRP,
    /// albedo, thermal) read geometric positions relative to the observer of the state, so they give the same
    /// acceleration whatever that observer (#360).
    /// </para>
    /// </remarks>
    /// <param name="stateVector">The state, relative to the observer of the propagation.</param>
    /// <param name="context">Mass and coefficients.</param>
    /// <param name="dadr">∂a/∂r, 9 values, in 1/s².</param>
    /// <param name="dadv">∂a/∂v, 9 values, in 1/s.</param>
    /// <exception cref="ArgumentException">A buffer does not hold exactly 9 values.</exception>
    internal void AccumulateStatePartials(StateVector stateVector, in ForceEvaluationContext context,
        Span<double> dadr, Span<double> dadv)
    {
        ValidateLength(dadr, 9, nameof(dadr));
        ValidateLength(dadv, 9, nameof(dadv));
        PartialsEvaluations++;
        AccumulateStatePartialsCore(stateVector, context, dadr, dadv);
    }

    /// <summary>
    /// Adds ∂a/∂Cd and ∂a/∂Cr at <paramref name="stateVector"/> to <paramref name="dadCd"/> and
    /// <paramref name="dadCr"/>. A coefficient missing from <see cref="Parameters"/> adds nothing.
    /// </summary>
    /// <param name="stateVector">The state, relative to the observer of the propagation.</param>
    /// <param name="context">Mass and coefficients.</param>
    /// <param name="dadCd">∂a/∂Cd, 3 values, in m/s².</param>
    /// <param name="dadCr">∂a/∂Cr, 3 values, in m/s².</param>
    /// <exception cref="ArgumentException">A buffer does not hold exactly 3 values.</exception>
    internal void AccumulateParameterPartials(StateVector stateVector, in ForceEvaluationContext context,
        Span<double> dadCd, Span<double> dadCr)
    {
        ValidateLength(dadCd, 3, nameof(dadCd));
        ValidateLength(dadCr, 3, nameof(dadCr));
        PartialsEvaluations++;
        AccumulateParameterPartialsCore(stateVector, context, dadCd, dadCr);
    }

    /// <summary>
    /// <see cref="AccumulateStatePartials"/> then <see cref="AccumulateParameterPartials"/> at one state, in one call, so
    /// that a force computes the terms both share once (#956): drag, whose ∂a/∂Cd takes the density and the relative
    /// velocity of its state partials.
    /// </summary>
    /// <remarks>
    /// The same checks, count and doubles as the two calls in turn: the force adds to the four buffers what each of them
    /// adds.
    /// </remarks>
    /// <param name="stateVector">The state, relative to the observer of the propagation.</param>
    /// <param name="context">Mass and coefficients.</param>
    /// <param name="dadr">∂a/∂r, 9 values, in 1/s².</param>
    /// <param name="dadv">∂a/∂v, 9 values, in 1/s.</param>
    /// <param name="dadCd">∂a/∂Cd, 3 values, in m/s².</param>
    /// <param name="dadCr">∂a/∂Cr, 3 values, in m/s².</param>
    /// <exception cref="ArgumentException">A buffer does not hold exactly its number of values.</exception>
    internal void AccumulatePartials(StateVector stateVector, in ForceEvaluationContext context, Span<double> dadr,
        Span<double> dadv, Span<double> dadCd, Span<double> dadCr)
    {
        ValidateLength(dadr, 9, nameof(dadr));
        ValidateLength(dadv, 9, nameof(dadv));
        ValidateLength(dadCd, 3, nameof(dadCd));
        ValidateLength(dadCr, 3, nameof(dadCr));
        PartialsEvaluations += 2;
        AccumulatePartialsCore(stateVector, context, dadr, dadv, dadCd, dadCr);
    }

    /// <summary>
    /// Adds the state partials, then the parameter partials: by default
    /// <see cref="AccumulateStatePartialsCore"/> then <see cref="AccumulateParameterPartialsCore"/>; a force that
    /// shares terms between them overrides it, and adds the same doubles.
    /// </summary>
    private protected virtual void AccumulatePartialsCore(StateVector stateVector, in ForceEvaluationContext context,
        Span<double> dadr, Span<double> dadv, Span<double> dadCd, Span<double> dadCr)
    {
        AccumulateStatePartialsCore(stateVector, context, dadr, dadv);
        AccumulateParameterPartialsCore(stateVector, context, dadCd, dadCr);
    }

    /// <summary>
    /// The default state partials with given relative steps, whatever the force overrides. Used by the step study and
    /// by the tests.
    /// </summary>
    /// <param name="stateVector">The state, relative to the observer of the propagation.</param>
    /// <param name="context">Mass and coefficients.</param>
    /// <param name="dadr">∂a/∂r, 9 values, in 1/s².</param>
    /// <param name="dadv">∂a/∂v, 9 values, in 1/s.</param>
    /// <param name="positionRelativeStep">δ_r.</param>
    /// <param name="velocityRelativeStep">δ_v.</param>
    /// <exception cref="ArgumentException">A buffer does not hold exactly 9 values.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A step is not positive.</exception>
    internal void AccumulateStatePartialsByCentralDifferences(StateVector stateVector,
        in ForceEvaluationContext context, Span<double> dadr, Span<double> dadv, double positionRelativeStep,
        double velocityRelativeStep)
    {
        ValidateLength(dadr, 9, nameof(dadr));
        ValidateLength(dadv, 9, nameof(dadv));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(positionRelativeStep);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(velocityRelativeStep);
        CentralDifferenceStatePartials(stateVector, context, dadr, dadv, positionRelativeStep, velocityRelativeStep);
    }

    /// <summary>
    /// Adds the state partials. The default is <see cref="CentralDifferenceStatePartials"/> with the default steps;
    /// a force with analytic partials overrides it.
    /// </summary>
    private protected virtual void AccumulateStatePartialsCore(StateVector stateVector,
        in ForceEvaluationContext context, Span<double> dadr, Span<double> dadv)
    {
        CentralDifferenceStatePartials(stateVector, context, dadr, dadv, DefaultPositionRelativeStep,
            DefaultVelocityRelativeStep);
    }

    /// <summary>
    /// Adds the parameter partials: ∂a/∂C is the acceleration with C = 1, the other quantities of the context
    /// unchanged, for each coefficient C of <see cref="Parameters"/>.
    /// </summary>
    /// <remarks>
    /// Exact for an acceleration linear in its coefficient, which multiplies the rest of it: drag in Cd, and SRP,
    /// albedo and thermal pressure in Cr, the only forces with a coefficient (<see cref="Parameters"/> is internal).
    /// No division by the coefficient, so C = 0 is covered, no step and no truncation, and one evaluation per
    /// coefficient against two for a central difference. A force whose acceleration is not linear in a coefficient must
    /// override this method.
    /// </remarks>
    private protected virtual void AccumulateParameterPartialsCore(StateVector stateVector,
        in ForceEvaluationContext context, Span<double> dadCd, Span<double> dadCr)
    {
        if ((Parameters & ForceParameters.DragCoefficient) != 0)
        {
            AddVector(dadCd, Apply(stateVector, context with { DragCoefficient = 1.0 }));
        }

        if ((Parameters & ForceParameters.ReflectivityCoefficient) != 0)
        {
            AddVector(dadCr, Apply(stateVector, context with { ReflectivityCoefficient = 1.0 }));
        }
    }

    /// <summary>
    /// The length L on which the acceleration varies, which sets the position step of the default central differences,
    /// h_r = δ_r max(L, 1 m). The default is |r|, the distance to the observer of the state: the central body.
    /// </summary>
    /// <remarks>
    /// A force whose acceleration varies on the distance to another body overrides it, so that the step does not depend
    /// on the observer the state is expressed relative to. In SSB mode the observer is the Sun, and |r| ≈ 1.5e11 m
    /// gives a step of 450 km for a spacecraft near the Earth (H3 review of #378): the albedo partials were then off by
    /// 7e-3, and the SRP partials in the penumbra of the Earth, some 20 km wide in LEO, by 100 %. In the geocentric
    /// mode the overrides give |r| bit for bit, so the step study is unchanged.
    /// </remarks>
    /// <param name="stateVector">The state, relative to the observer of the propagation.</param>
    /// <returns>L, in m.</returns>
    private protected virtual double PositionStepScale(StateVector stateVector)
    {
        return stateVector.Position.Magnitude();
    }

    private protected static void AddVector(Span<double> vector, in Vector3 value)
    {
        vector[0] += value.X;
        vector[1] += value.Y;
        vector[2] += value.Z;
    }

    /// <summary>
    /// Central differences of <see cref="Apply(StateVector, in ForceEvaluationContext)"/> on each position component,
    /// then on each velocity component when <see cref="DependsOnVelocity"/>, at the fixed epoch of the state.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Column j of ∂a/∂r is (a(r + h e_j) − a(r − h e_j)) / ((r_j + h) − (r_j − h)). Dividing by the difference of the
    /// perturbed components as they are stored, rather than by 2h, removes the representation error of the step.
    /// Reference: Press, Teukolsky, Vetterling and Flannery, Numerical Recipes, 3rd edition (2007), section 5.7,
    /// confirmed by S. Guillet (2026-10-07).
    /// </para>
    /// <para>
    /// The perturbed states go through a work state vector kept by the force and updated in place, so the differences
    /// allocate nothing beyond what <see cref="Apply(StateVector, in ForceEvaluationContext)"/> itself allocates. A
    /// force is therefore not thread-safe, as the integrator that owns it.
    /// </para>
    /// </remarks>
    private void CentralDifferenceStatePartials(StateVector stateVector, in ForceEvaluationContext context,
        Span<double> dadr, Span<double> dadv, double positionRelativeStep, double velocityRelativeStep)
    {
        var position = stateVector.Position;
        var velocity = stateVector.Velocity;
        var work = GetPartialsWorkState(stateVector);
        work.UpdateEpoch(stateVector.Epoch);

        double positionStep = positionRelativeStep * System.Math.Max(PositionStepScale(stateVector), 1.0);
        work.UpdateVelocity(velocity);
        for (int j = 0; j < 3; j++)
        {
            double component = Component(position, j);
            double plus = component + positionStep;
            double minus = component - positionStep;
            work.UpdatePosition(WithComponent(position, j, plus));
            var accelerationPlus = Apply(work, context);
            work.UpdatePosition(WithComponent(position, j, minus));
            var accelerationMinus = Apply(work, context);
            AddDifferenceColumn(dadr, j, accelerationPlus, accelerationMinus, plus - minus);
        }

        if (!DependsOnVelocity)
        {
            return;
        }

        double velocityStep = velocityRelativeStep * System.Math.Max(velocity.Magnitude(), 1.0);
        work.UpdatePosition(position);
        for (int j = 0; j < 3; j++)
        {
            double component = Component(velocity, j);
            double plus = component + velocityStep;
            double minus = component - velocityStep;
            work.UpdateVelocity(WithComponent(velocity, j, plus));
            var accelerationPlus = Apply(work, context);
            work.UpdateVelocity(WithComponent(velocity, j, minus));
            var accelerationMinus = Apply(work, context);
            AddDifferenceColumn(dadv, j, accelerationPlus, accelerationMinus, plus - minus);
        }
    }

    /// <summary>
    /// The work state of the finite differences, created at the first use and again only if the observer or the frame
    /// changes.
    /// </summary>
    private StateVector GetPartialsWorkState(StateVector stateVector)
    {
        if (_partialsWorkState == null || !ReferenceEquals(_partialsWorkState.Observer, stateVector.Observer) ||
            !ReferenceEquals(_partialsWorkState.Frame, stateVector.Frame))
        {
            _partialsWorkState = new StateVector(stateVector.Position, stateVector.Velocity, stateVector.Observer,
                stateVector.Epoch, stateVector.Frame);
        }

        return _partialsWorkState;
    }

    private static void AddDifferenceColumn(Span<double> block, int column, in Vector3 plus, in Vector3 minus,
        double step)
    {
        block[column] += (plus.X - minus.X) / step;
        block[3 + column] += (plus.Y - minus.Y) / step;
        block[6 + column] += (plus.Z - minus.Z) / step;
    }

    private static double Component(in Vector3 vector, int index)
    {
        return index switch
        {
            0 => vector.X,
            1 => vector.Y,
            _ => vector.Z
        };
    }

    private static Vector3 WithComponent(in Vector3 vector, int index, double value)
    {
        return index switch
        {
            0 => new Vector3(value, vector.Y, vector.Z),
            1 => new Vector3(vector.X, value, vector.Z),
            _ => new Vector3(vector.X, vector.Y, value)
        };
    }

    private static void ValidateLength(Span<double> buffer, int length, string name)
    {
        if (buffer.Length != length)
        {
            throw new ArgumentException($"The buffer must hold exactly {length} values, not {buffer.Length}.", name);
        }
    }
}
