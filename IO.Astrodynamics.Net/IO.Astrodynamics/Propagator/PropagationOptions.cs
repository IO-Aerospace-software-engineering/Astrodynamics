// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;

namespace IO.Astrodynamics.Propagator;

/// <summary>
/// The settings of a numerical propagation (R06 of #668, D1): the integrator, the third bodies, the forces,
/// the geopotential and atmosphere of the central body, and the propagation of the covariance. One record for
/// every options entry point: <see cref="Body.Spacecraft.Spacecraft.Propagate(TimeSystem.Window, PropagationOptions, System.Threading.CancellationToken)"/>,
/// <see cref="CentralBodyPropagator(in TimeSystem.Window, Body.Spacecraft.Spacecraft, PropagationOptions)"/>,
/// <see cref="Mission.Scenario.Simulate(PropagationOptions, System.Threading.CancellationToken)"/>, <see cref="PropagationTask"/> (with
/// <see cref="BatchPropagator"/>) and <see cref="MonteCarlo.MonteCarloConfiguration.Propagation"/>.
/// </summary>
/// <remarks>
/// <para>
/// Values only, set at init (<c>PropagationOptions.Default with { … }</c>): each propagation builds its own integrator,
/// forces and geopotential field from them, so one record serves any number of propagations, on any thread. A setting of
/// one property is checked in its <c>init</c> (so a <c>with</c> checks it again); the rules between the settings and the
/// inputs at the start of the call, before anything changes.
/// </para>
/// <para>
/// The central body always takes part, with the models of the observer of the initial orbit (#674): its GM, its
/// geopotential and its atmosphere are the body's. <see cref="Geopotential"/> and <see cref="Atmosphere"/> are fallbacks
/// (D1 rule 6): a body without a model takes the option's; a body with a model and the option equal, that model; a body
/// with another model throws <see cref="ArgumentException"/> naming both; neither, the body's (a point mass; for the drag
/// of the Earth and of Mars, the atmosphere the library knows, <see cref="CelestialBody.Atmosphere"/>). A body without a model counts as "not given" (R12 of #668), so the
/// option fills the point-mass Earth of a TLE.
/// </para>
/// <para>
/// The resolved settings of a run, with no null left where a value applies, are on
/// <see cref="PropagationSolution.Options"/>, which can be passed back to repeat the run.
/// </para>
/// </remarks>
public sealed record PropagationOptions
{
    private readonly RK78IntegratorOptions _integrator = RK78IntegratorOptions.Default;
    private readonly ValueList<CelestialItem> _thirdBodies;

    /// <summary>The default settings, equal to <c>new()</c>: RK7(8) at 1e-9, the central body alone,
    /// no other force, the models of the central body and the covariance Auto.</summary>
    public static PropagationOptions Default { get; } = new();

    /// <summary>
    /// The settings of the integrator, RK7(8): <see cref="RK78IntegratorOptions.Default"/> by default, 1e-9/1e-9 as
    /// <c>new RK78Integrator()</c>. An integrator of one's own is given to the constructor of
    /// <see cref="CentralBodyPropagator"/> that takes an <see cref="IIntegrator"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public RK78IntegratorOptions Integrator
    {
        get => _integrator;
        init => _integrator = value ?? throw new ArgumentNullException(nameof(Integrator),
            "The integrator cannot be null: RK78IntegratorOptions.Default is the default.");
    }

    /// <summary>
    /// The bodies other than the central body that take part: their third-body perturbation, their shadow for solar
    /// radiation pressure, and the drag of those with an atmosphere (an Earth always has one). Null by default, which
    /// means none on <see cref="Body.Spacecraft.Spacecraft.Propagate(TimeSystem.Window, PropagationOptions, System.Threading.CancellationToken)"/>,
    /// <see cref="CentralBodyPropagator"/>, <see cref="PropagationTask"/> and
    /// <see cref="MonteCarlo.MonteCarloConfiguration.Propagation"/> (the central body alone, D4 sub-choice 4), and the
    /// bodies added to the scenario on <see cref="Mission.Scenario.Simulate(PropagationOptions, System.Threading.CancellationToken)"/>, where a list that
    /// differs from them throws (section A of the re-baseline of #668).
    /// </summary>
    /// <remarks>
    /// Held as a copy, compared by value: changing the caller's list after init does not change the options. A body of
    /// the central body's NAIF identifier may be listed, with the models of the central body (#674). The list of a run,
    /// without the central body, is on <see cref="PropagationSolution.Options"/>.
    /// </remarks>
    /// <exception cref="ArgumentException">The list holds a null body.</exception>
    public IReadOnlyList<CelestialItem> ThirdBodies
    {
        get => _thirdBodies;
        init => _thirdBodies = value == null ? null : new ValueList<CelestialItem>(value, nameof(ThirdBodies));
    }

    /// <summary>
    /// Whether atmospheric drag takes part, false by default: the drag of the central body's atmosphere (its model,
    /// <see cref="Atmosphere"/>, or the one the library knows for a body without one,
    /// NRLMSISE-00 at nominal space weather for the Earth and <see cref="MarsStandardAtmosphere"/> for Mars; another central body
    /// without one throws), and of each third body with an atmosphere,
    /// within its sphere of influence.
    /// </summary>
    public bool AtmosphericDrag { get; init; }

    /// <summary>Whether solar radiation pressure takes part, false by default, the shadow of every body of the run.</summary>
    public bool SolarRadiationPressure { get; init; }

    /// <summary>
    /// Whether the albedo radiation pressure of the central body takes part, false by default. It needs the central
    /// body's albedo (the <c>albedo</c> parameter of its <see cref="CelestialBody"/> constructor): a coefficient of 0, the
    /// value of every predefined body, throws <see cref="ArgumentException"/> (section A of the re-baseline of #668). The
    /// albedo of another body goes through the <see cref="CentralBodyPropagator"/> constructor that takes an integrator
    /// with its forces.
    /// </summary>
    public bool AlbedoRadiationPressure { get; init; }

    /// <summary>
    /// Whether the thermal radiation pressure of the central body takes part, false by default. It needs the central
    /// body's effective temperature and emissivity (the <c>thermalEffectiveTemperature</c> and <c>thermalEmissivity</c>
    /// parameters of its <see cref="CelestialBody"/> constructor): a coefficient of 0 throws
    /// <see cref="ArgumentException"/>.
    /// </summary>
    public bool ThermalRadiationPressure { get; init; }

    /// <summary>
    /// Whether the relativistic correction of the central body takes part, false by default: the Schwarzschild term
    /// (<see cref="Forces.RelativisticCorrection"/>), 2.6 m along the track after a day at 400 km, for an orbit wanted to a few
    /// metres over days.
    /// </summary>
    public bool RelativisticCorrection { get; init; }

    // The parameters of the forces a run of these settings builds, the columns of Ψ when its variational equations are
    // enabled (#923): Cd with atmospheric drag, Cr with a radiation force (BuildCentralBodyForces, AddRadiationForces of
    // CentralBodyPropagator, which add these forces when asked or throw)
    internal int VariationalParameterCount() =>
        (AtmosphericDrag ? 1 : 0) + (SolarRadiationPressure || AlbedoRadiationPressure || ThermalRadiationPressure ? 1 : 0);

    // The forces of these settings that divide by the total mass of the spacecraft, by their names (#813)
    internal IReadOnlyList<string> MassDependentForces()
    {
        var forces = new List<string>(4);
        if (AtmosphericDrag) forces.Add(nameof(AtmosphericDrag));
        if (SolarRadiationPressure) forces.Add(nameof(SolarRadiationPressure));
        if (AlbedoRadiationPressure) forces.Add(nameof(AlbedoRadiationPressure));
        if (ThermalRadiationPressure) forces.Add(nameof(ThermalRadiationPressure));
        return forces;
    }

    /// <summary>
    /// Whether an initial state given at another date than the start of the window is carried from its date with every
    /// force of these options, true by default since 14.0.0. With false, the state is moved to the start of the window by
    /// two-body motion, without the forces: 230 km to 310 km off after one day in LEO.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The state is used at its own date T, such as the closest approach of a conjunction data message, and one
    /// propagation gives both the past, back from T to the start of the window, and the future, forwards to its end. The
    /// covariance is the one given, at T, and <see cref="PropagationSolution.GetStateTransitionMatrix"/> counts from T. A T
    /// before the window is carried forwards to its start; a T after its end, back into it. A state at the start of the
    /// window, or a TLE, which SGP4 gives at any date, is propagated from there.
    /// </para>
    /// <para>
    /// The state is that of the object without the maneuvers of its plan: a maneuver of the plan before T changes the
    /// trajectory after it, so the propagated state at T is then no longer the state given. The past goes back from the date
    /// the first maneuver can act from (the date of a <see cref="Maneuver.DeltaVManeuver"/>, the minimum epoch of another,
    /// the start of the window for one without), or from T when it is earlier. Nothing tells a maneuver the object made
    /// before T that is not in its plan.
    /// </para>
    /// <para>
    /// The run covers the time between T and the window too: give the state near its window. Going back in time takes no
    /// process noise. The mass of the past is that of a start of run, the tanks full.
    /// The parts of a round trip add their errors: 1e-10 on the tolerances of <see cref="RK78IntegratorOptions"/> suits a
    /// state a week away from the start.
    /// </para>
    /// </remarks>
    public bool CarryInitialState { get; init; } = true;

    /// <summary>
    /// The geopotential of the central body, null by default for the body's: a fallback (see the remarks of the type).
    /// Each run builds its own field from the model, over its shared coefficients, so propagations sharing a body never
    /// share a field (section A of the re-baseline of #668).
    /// </summary>
    public GeopotentialModelParameters Geopotential { get; init; }

    /// <summary>
    /// The atmosphere of the central body's drag, null by default for the body's: a fallback (see the remarks of the
    /// type), compared as <see cref="Mission.Scenario.AddCelestialItem"/> compares models (NRLMSISE-00 by its switches and space weather). A
    /// body without a model counts as not given: the option replaces the atmosphere the library knows for it.
    /// </summary>
    public IAtmosphericModel Atmosphere { get; init; }

    /// <summary>
    /// The propagation of the state transition matrix and of the covariance; null by default for Auto (R06 of #668,
    /// structuring choice 3, decided by S. Guillet, 2026-11-19): the covariance of the initial orbital parameters is
    /// propagated (<see cref="CovariancePropagationMode.Covariance"/>) when it is given, at the start of the window or at any
    /// epoch with <see cref="CarryInitialState"/>, the default; without that option a covariance at another epoch is not, and
    /// <see cref="PropagationSolution.GetCovariance"/> says why; a covariance that is not positive semi-definite throws
    /// <see cref="InvalidOperationException"/> naming <see cref="OrbitalParameters.StateVector.WithRemediatedCovariance"/>
    /// and <see cref="CovariancePropagationOptions.None"/>, which turns the propagation off.
    /// </summary>
    /// <remarks>
    /// Auto leaves the trajectory unchanged (the steps are controlled on the state only) and costs the integration of the
    /// variational equations: over a LEO day at the RK7(8) defaults, 1.5 to 1.8 times the run about a point-mass Earth,
    /// 5.2 times with EGM2008 10×10 and drag, 1.2 times in SSB mode (R06 of #668, best of five, measured alone in CI run
    /// 48975625243 of #955 on Linux x64, Windows x64 and macOS arm64, <c>DefaultIntegratorFiguresTests</c>, no threshold;
    /// 1.4 to 1.5, 7.4 to 8.7 and 1.4 to 1.5 times in the CI of #789, before #956 and #955; decision 30 of lot L4).
    /// </remarks>
    public CovariancePropagationOptions CovariancePropagation { get; init; }

    /// <summary>A list held by value: a copy of the caller's, equal to another of the same items in the same order.</summary>
    private sealed class ValueList<T> : IReadOnlyList<T>, IEquatable<ValueList<T>>
    {
        private readonly T[] _items;

        internal ValueList(IEnumerable<T> items, string paramName)
        {
            _items = items.ToArray();
            if (_items.Any(item => item == null))
            {
                throw new ArgumentException("The list cannot hold a null item.", paramName);
            }
        }

        public T this[int index] => _items[index];

        public int Count => _items.Length;

        public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_items).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();

        public bool Equals(ValueList<T> other) => other != null && _items.SequenceEqual(other._items);

        public override bool Equals(object obj) => Equals(obj as ValueList<T>);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            foreach (var item in _items)
            {
                hash.Add(item);
            }

            return hash.ToHashCode();
        }
    }
}
